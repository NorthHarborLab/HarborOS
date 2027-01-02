using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 描述本机 AI CLI 的 Bubblewrap 洁净室隔离执行配置
/// </summary>
/// <param name="DisableNetwork">是否附加 --unshare-net 彻底禁用沙箱网络访问</param>
/// <param name="McpStdioBridgeEnv">显式注入沙箱的 MCP stdio 桥接环境变量键值集合</param>
/// <param name="ReadOnlyBinds">额外允许只读挂载进入沙箱的宿主机绝对路径列表</param>
/// <param name="RequireBubblewrap">当宿主机未安装 bwrap 时是否强制拒绝执行而非降级</param>
public sealed record AiCliCleanroomOptions(
    bool DisableNetwork = false,
    IReadOnlyDictionary<string, string>? McpStdioBridgeEnv = null,
    IReadOnlyList<string>? ReadOnlyBinds = null,
    bool RequireBubblewrap = true);

/// <summary>
/// 统一托管本机 agy 与 codex CLI 的配置, 探测, 模型与配额发现, 扩展管理与只读纯文本调用
/// </summary>
public sealed partial class AiCliService
{
    /// <summary>
    /// 支持的 Antigravity 引擎代码
    /// </summary>
    public const string EngineAgy = "agy";

    /// <summary>
    /// 支持的 Codex 引擎代码
    /// </summary>
    public const string EngineCodex = "codex";

    /// <summary>
    /// Antigravity 默认执行模式集合
    /// </summary>
    private static readonly string[] AgyModes = ["plan", "accept-edits", "auto", "default"];

    /// <summary>
    /// Antigravity 默认思考强度集合
    /// </summary>
    private static readonly string[] AgyEfforts = ["low", "medium", "high", "max"];

    /// <summary>
    /// Codex 默认执行模式集合
    /// </summary>
    private static readonly string[] CodexModes = ["plan", "accept-edits", "auto"];

    /// <summary>
    /// Codex 默认推理强度集合
    /// </summary>
    private static readonly string[] CodexEfforts = ["minimal", "low", "medium", "high", "xhigh"];

    /// <summary>
    /// 约束内核允许启动的本机 CLI, 模型与协议协商由运行时负责
    /// </summary>
    /// <param name="Id">保存配置与绑定账本的稳定代码</param>
    /// <param name="Name">默认显示名称</param>
    /// <param name="Binary">在目标账号搜索路径下解析的文件名</param>
    /// <param name="Arguments">固定服务启动参数</param>
    /// <param name="Modes">未获取会话目录前的模式提示</param>
    /// <param name="Efforts">未获取会话目录前的推理强度提示</param>
    private sealed record CliLaunch(string Id, string Name, string Binary, string[] Arguments, string[] Modes, string[] Efforts);

    /// <summary>
    /// 唯一允许的启动项, 禁止从应用传入可执行文件或命令行参数
    /// </summary>
    private static readonly CliLaunch[] Launches =
    [
        new(EngineAgy, "Antigravity CLI", "agy", ["acp", "--stdio", "--disable-telemetry", "--sandbox"], AgyModes, AgyEfforts),
        new(EngineCodex, "Codex App Server", "codex", ["app-server", "--stdio"], CodexModes, CodexEfforts),
        new("opencode", "OpenCode", "opencode", ["acp"], [], []),
        new("deepseek-harness", "DeepSeek Harness", "dsh", ["acp"], [], []),
        new("cursor", "Cursor", "cursor-agent", ["acp"], [], [])
    ];

    /// <summary>
    /// 匹配已登记的引擎代码, 未知值一律拒绝
    /// </summary>
    /// <param name="id">请求的引擎代码</param>
    /// <returns>是否有允许的程序</returns>
    internal static bool IsEngine(string? id) => Launches.Any(entry => entry.Id == id);

    /// <summary>
    /// 新增 ACP 适配器仅允许用户在前台工作区发起轮次
    /// </summary>
    /// <param name="id">已核验的引擎代码</param>
    /// <returns>是否禁止委托与后台执行</returns>
    internal static bool WorkspaceOnly(string? id) => IsEngine(id) && id is not (EngineCodex or EngineAgy);

    /// <summary>
    /// 仅从固定表返回启动信息, 不提供缺省引擎回退
    /// </summary>
    /// <param name="id">引擎代码</param>
    /// <returns>已登记程序与参数</returns>
    private static CliLaunch Launch(string id) =>
        Launches.FirstOrDefault(item => item.Id == id) ?? throw new ArgumentException("Unsupported CLI engine");

    /// <summary>
    /// 实时订阅余量缓存有效期
    /// </summary>
    private static readonly TimeSpan QuotaCacheTtl = TimeSpan.FromSeconds(45);

    /// <summary>
    /// 瞬时失败时沿用最近有效未重置配额窗口的最长宽限期
    /// </summary>
    internal static readonly TimeSpan QuotaStaleFallbackTtl = TimeSpan.FromMinutes(30);

    /// <summary>
    /// 配额采样复用二进制探测版本信息的有效期
    /// </summary>
    private static readonly TimeSpan QuotaProbeCacheTtl = TimeSpan.FromMinutes(10);

    /// <summary>
    /// 配额采样瞬时失败后的短间隔重试等待
    /// </summary>
    private static readonly TimeSpan QuotaTransientRetryDelay = TimeSpan.FromMilliseconds(600);

    /// <summary>
    /// 扩展变更二次确认码有效期
    /// </summary>
    private static readonly TimeSpan ReviewTtl = TimeSpan.FromMinutes(5);

    /// <summary>
    /// 系统 AI 数据库
    /// </summary>
    private readonly SqliteDatabase _aiDb;

    /// <summary>
    /// 系统核心账号数据库
    /// </summary>
    private readonly SqliteDatabase _coreDb;

    /// <summary>
    /// 审计存储服务
    /// </summary>
    private readonly RollingAuditStore _auditStore;

    /// <summary>
    /// 内核配置选项
    /// </summary>
    private readonly KernelOptions _options;

    /// <summary>
    /// 连接签名运行时的受控服务入口
    /// </summary>
    private readonly AppProcessSupervisor _supervisor;

    /// <summary>
    /// 按 UID, 配置摘要与 UTC 日期索引的探测缓存
    /// </summary>
    private readonly ConcurrentDictionary<string, AiCliEnginesResultDto> _probeCache = new(StringComparer.Ordinal);

    /// <summary>
    /// 按 UID, 引擎, 工作区与 UTC 日期索引的目录缓存
    /// </summary>
    private readonly ConcurrentDictionary<string, AiCliCatalogDto> _catalogCache = new(StringComparer.Ordinal);

    /// <summary>
    /// 按账号, UID 与引擎索引的短时余量缓存
    /// </summary>
    private readonly ConcurrentDictionary<string, CachedQuotaEntry> _quotaCache = new(StringComparer.Ordinal);

    /// <summary>
    /// 按账号, UID 与引擎保留最近一次非空有效配额快照, 避免瞬时失败擦除未过期窗口
    /// </summary>
    private readonly ConcurrentDictionary<string, AiCliEngineQuotaStatusDto> _lastGoodQuotas = new(StringComparer.Ordinal);

    /// <summary>
    /// 按 UID, 引擎与路径索引的短时版本探测缓存, 避免每次余量查询重复启动 --version 子进程
    /// </summary>
    private readonly ConcurrentDictionary<string, CachedProbeEntry> _quotaProbeCache = new(StringComparer.Ordinal);

    /// <summary>
    /// 按余量缓存键记录在途单飞采样任务, 防止单个请求断开取消同引擎其他调用方的采集
    /// </summary>
    private readonly ConcurrentDictionary<string, Lazy<Task<AiCliEngineQuotaStatusDto>>> _inFlightQuotas = new(StringComparer.Ordinal);

    /// <summary>
    /// 按余量缓存键串行采样, 防止小组件与主窗口同时启动同一引擎
    /// </summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _quotaLocks = new(StringComparer.Ordinal);

    /// <summary>
    /// 扩展变更二次确认票据表
    /// </summary>
    private readonly ConcurrentDictionary<string, ReviewTicket> _reviews = new(StringComparer.Ordinal);

    /// <summary>
    /// 可选桌面内存实时广播中心, 用于在 CLI 调用落账后按 2 秒窗口合并推送 ai.usage 失效
    /// </summary>
    internal DesktopRealtimeHub? RealtimeHub { get; set; }

    /// <summary>
    /// 初始化本机 CLI 托管服务
    /// </summary>
    /// <param name="aiDb">AI 路由与账本数据库</param>
    /// <param name="coreDb">核心账号数据库</param>
    /// <param name="auditStore">滚动审计库</param>
    /// <param name="options">内核配置</param>
    /// <param name="supervisor">内核管理的软件进程</param>
    public AiCliService(
        [FromKeyedServices("Ai")] SqliteDatabase aiDb,
        SqliteDatabase coreDb,
        RollingAuditStore auditStore,
        KernelOptions options,
        AppProcessSupervisor supervisor)
    {
        _supervisor = supervisor;
        supervisor.RegisterAppStoppedHook((app, _) =>
        {
            if (app == AppProcessSupervisor.RuntimeId)
            {
                InvalidateCaches();
            }
            return Task.CompletedTask;
        });
        _aiDb = aiDb;
        _coreDb = coreDb;
        _auditStore = auditStore;
        _options = options;
    }

    /// <summary>
    /// 读取已持久化的本机 CLI 引擎配置列表
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>按 agy, codex 排序的配置集合</returns>
    public async Task<AiCliEngineConfigItem[]> GetConfigItemsAsync(CancellationToken ct)
    {
        var rows = await _aiDb.QueryListAsync(
            "SELECT code,display_name,enabled,executable_path,updated_at_ms FROM ai_cli_engines ORDER BY code ASC",
            r => new AiCliEngineConfigItem(
                r.GetString(0),
                r.GetString(1),
                r.GetBoolean(2),
                r.GetNullableString(3),
                r.GetInt64(4)),
            cancellationToken: ct).ConfigureAwait(false);

        var byCode = rows.ToDictionary(item => item.Code, StringComparer.Ordinal);
        return Launches.Select(item => byCode.GetValueOrDefault(item.Id)
            ?? new AiCliEngineConfigItem(item.Id, item.Name, true, null, 0)).ToArray();
    }

    /// <summary>
    /// 校验并更新本机 CLI 引擎配置, 保存后主动清空缓存
    /// </summary>
    /// <param name="items">待保存的配置条目集合</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>保存后的完整配置列表</returns>
    public async Task<AiCliEngineConfigItem[]> UpdateConfigItemsAsync(
        IReadOnlyList<AiCliEngineConfigItem> items,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach (var item in items)
        {
            if (!IsEngine(item.Code))
            {
                throw new ArgumentException("Unsupported CLI engine");
            }

            if (item.DisplayName is { Length: > 80 })
            {
                throw new ArgumentException("Display name too long");
            }

            if (!string.IsNullOrWhiteSpace(item.ExecutablePath))
            {
                var trimmed = item.ExecutablePath.Trim();
                if (trimmed.Length > 1024 ||
                    !Path.IsPathFullyQualified(trimmed) ||
                    trimmed.Contains('\0') ||
                    trimmed.Contains('\r') ||
                    trimmed.Contains('\n') ||
                    trimmed.Split('/').Contains(".."))
                {
                    throw new ArgumentException("Executable path must be a safe absolute path");
                }
            }
        }

        await _aiDb.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            foreach (var item in items)
            {
                var display = string.IsNullOrWhiteSpace(item.DisplayName)
                    ? Launch(item.Code).Name
                    : item.DisplayName.Trim();
                var exe = string.IsNullOrWhiteSpace(item.ExecutablePath) ? null : item.ExecutablePath.Trim();
                await tx.ExecuteAsync("""
                    INSERT INTO ai_cli_engines(code,display_name,enabled,executable_path,updated_at_ms)
                    VALUES($code,$name,$enabled,$exe,$now)
                    ON CONFLICT(code) DO UPDATE SET
                        display_name=$name,
                        enabled=$enabled,
                        executable_path=$exe,
                        updated_at_ms=$now
                    """, p =>
                {
                    p.AddWithValue("$code", item.Code);
                    p.AddWithValue("$name", display);
                    p.AddWithValue("$enabled", item.Enabled);
                    p.AddWithValue("$exe", (object?)exe ?? DBNull.Value);
                    p.AddWithValue("$now", now);
                }, token).ConfigureAwait(false);
            }
        }, ct).ConfigureAwait(false);

        InvalidateCaches();
        return await GetConfigItemsAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 探测本机 agy 与 codex CLI 的可用状态与版本号
    /// </summary>
    /// <param name="accountId">调用者 MistyBerry 账号标识</param>
    /// <param name="linuxUid">可选调用者 Linux UID</param>
    /// <param name="sudoActive">是否处于短时 sudo 状态</param>
    /// <param name="refresh">是否忽略当日缓存强制重探</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>探测汇总结果</returns>
    public async Task<AiCliEnginesResultDto> ProbeEnginesAsync(
        long accountId,
        uint? linuxUid,
        bool sudoActive,
        bool refresh,
        CancellationToken ct)
    {
        var actor = await ResolveActorAsync(accountId, linuxUid, sudoActive, ct).ConfigureAwait(false);
        var configs = await GetConfigItemsAsync(ct).ConfigureAwait(false);
        var digest = ConfigDigest(configs);
        var dateKey = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var cacheKey = $"{actor.LinuxUid}|{digest}|{dateKey}";

        if (!refresh && _probeCache.TryGetValue(cacheKey, out var cached))
        {
            return cached with { FromCache = true };
        }

        var entries = new List<AiCliEngineProbeItemDto>(configs.Length);
        foreach (var cfg in configs)
        {
            entries.Add(await ProbeSingleAsync(actor, cfg, ct).ConfigureAwait(false));
        }

        var result = new AiCliEnginesResultDto(
            entries.ToArray(),
            DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            FromCache: false);
        _probeCache[cacheKey] = result;
        return result;
    }

    /// <summary>
    /// 发现指定 CLI 引擎的可用模型, 执行模式, 命令技能与订阅配额窗口
    /// </summary>
    /// <param name="accountId">调用者 MistyBerry 账号标识</param>
    /// <param name="linuxUid">可选调用者 Linux UID</param>
    /// <param name="sudoActive">是否处于短时 sudo 状态</param>
    /// <param name="engine">引擎代码</param>
    /// <param name="workingDirectory">可选工作区绝对路径</param>
    /// <param name="refresh">是否绕过当日缓存</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完整引擎目录快照</returns>
    public async Task<AiCliCatalogDto> DiscoverEngineAsync(
        long accountId,
        uint? linuxUid,
        bool sudoActive,
        string engine,
        string? workingDirectory,
        bool refresh,
        CancellationToken ct)
    {
        ValidateEngine(engine);
        var actor = await ResolveActorAsync(accountId, linuxUid, sudoActive, ct).ConfigureAwait(false);
        var configs = await GetConfigItemsAsync(ct).ConfigureAwait(false);
        var cfg = configs.First(item => item.Code == engine);
        var normCwd = NormalizeWorkingDirectory(workingDirectory);
        var dateKey = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var cacheKey = $"{actor.LinuxUid}|{engine}|{normCwd ?? string.Empty}|{ConfigDigest(configs)}|{dateKey}";

        if (!refresh && _catalogCache.TryGetValue(cacheKey, out var cached))
        {
            return cached with { FromCache = true };
        }

        var probe = await ProbeSingleAsync(actor, cfg, ct).ConfigureAwait(false);
        var nowIso = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        if (!cfg.Enabled)
        {
            return new AiCliCatalogDto(
                engine,
                engine == EngineCodex ? "app-server" : "acp",
                null,
                false,
                [],
                Launch(engine).Modes,
                [],
                [],
                nowIso,
                false,
                ["该 CLI 引擎已在 AI 设置中停用"]);
        }

        if (!probe.Available || string.IsNullOrWhiteSpace(probe.ExecutablePath))
        {
            return new AiCliCatalogDto(
                engine,
                engine == EngineCodex ? "app-server" : "acp",
                null,
                false,
                [],
                Launch(engine).Modes,
                [],
                [],
                nowIso,
                false,
                [$"未在宿主机探测到 {engine} 可执行文件"]);
        }

        if (engine == "cursor" && await CursorRequiresLoginAsync(actor, probe.ExecutablePath, ct))
        {
            return new(engine, "acp", null, true, [], [], [], [], nowIso, false, ["acp_login_required"]);
        }
        var catalog = await DiscoverRuntimeAsync(actor, probe.ExecutablePath, engine, normCwd, nowIso, ct);

        if (!catalog.LoginRequired && catalog.Models.Length > 0)
        {
            _catalogCache[cacheKey] = catalog;
        }

        return catalog;
    }

    /// <summary>
    /// 并行查询本机 CLI 余量, 成功缓存 45 秒, 短暂失败时返回带原始采样时间的最近有效窗口
    /// </summary>
    /// <param name="accountId">调用者 MistyBerry 账号标识</param>
    /// <param name="linuxUid">可选调用者 Linux UID</param>
    /// <param name="sudoActive">是否处于短时 sudo 状态</param>
    /// <param name="engineFilter">可选引擎代码筛选</param>
    /// <param name="refresh">是否忽略 45 秒缓存强制采样</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>配额状态汇总</returns>
    public async Task<AiCliQuotasResultDto> QuotasAsync(
        long accountId,
        uint? linuxUid,
        bool sudoActive,
        string? engineFilter,
        bool refresh,
        CancellationToken ct)
    {
        var actor = await ResolveActorAsync(accountId, linuxUid, sudoActive, ct).ConfigureAwait(false);
        var configs = await GetConfigItemsAsync(ct).ConfigureAwait(false);
        var targets = string.IsNullOrWhiteSpace(engineFilter)
            ? configs
            : configs.Where(item => string.Equals(item.Code, engineFilter.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();

        var results = await Task.WhenAll(targets.Select(cfg =>
            ReadQuotaAsync($"{accountId}|{actor.LinuxUid}|{cfg.Code}", actor, cfg, refresh, ct))).ConfigureAwait(false);
        return new AiCliQuotasResultDto(results, DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// 仅在同一账户与引擎内复用余量快照, 单飞采样独立于单个请求断开以避免取消污染缓存
    /// </summary>
    /// <param name="cacheKey">绑定账号, UID 与引擎的键</param>
    /// <param name="actor">当前请求的宿主机身份</param>
    /// <param name="cfg">当前引擎设置</param>
    /// <param name="refresh">是否跳过调用前已有的缓存</param>
    /// <param name="ct">仅取消当前调用方等待, 不中断已启动的共享采样</param>
    /// <returns>当前引擎的余量状态</returns>
    private async Task<AiCliEngineQuotaStatusDto> ReadQuotaAsync(
        string cacheKey, AiCliActor actor, AiCliEngineConfigItem cfg, bool refresh, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        if (!refresh && _quotaCache.TryGetValue(cacheKey, out var fastCached) && fastCached.ExpiresAt > now)
        {
            return fastCached.Status with { FromCache = true };
        }

        if (_inFlightQuotas.TryGetValue(cacheKey, out var existingEntry))
        {
            return await existingEntry.Value.WaitAsync(ct).ConfigureAwait(false);
        }

        _quotaCache.TryGetValue(cacheKey, out var before);
        Lazy<Task<AiCliEngineQuotaStatusDto>>? created = null;
        created = new Lazy<Task<AiCliEngineQuotaStatusDto>>(
            () => SampleQuotaSingleFlightAsync(cacheKey, actor, cfg, refresh, before, created!),
            LazyThreadSafetyMode.ExecutionAndPublication);
        var entry = _inFlightQuotas.GetOrAdd(cacheKey, created);
        return await entry.Value.WaitAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 在单飞门控内执行带超时上限的余量采样并更新缓存与最近有效快照
    /// </summary>
    /// <param name="cacheKey">绑定账号, UID 与引擎的键</param>
    /// <param name="actor">当前请求的宿主机身份</param>
    /// <param name="cfg">当前引擎设置</param>
    /// <param name="refresh">是否跳过调用前已有的缓存</param>
    /// <param name="before">发起单飞前已存在的缓存项</param>
    /// <param name="owner">当前单飞登记项引用</param>
    /// <returns>当前引擎的余量状态</returns>
    private async Task<AiCliEngineQuotaStatusDto> SampleQuotaSingleFlightAsync(
        string cacheKey,
        AiCliActor actor,
        AiCliEngineConfigItem cfg,
        bool refresh,
        CachedQuotaEntry? before,
        Lazy<Task<AiCliEngineQuotaStatusDto>> owner)
    {
        var gate = _quotaLocks.GetOrAdd(cacheKey, static _ => new SemaphoreSlim(1, 1));
        using var sampleTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var sampleCt = sampleTimeout.Token;
        try
        {
            await gate.WaitAsync(sampleCt).ConfigureAwait(false);
            try
            {
                var now = DateTimeOffset.UtcNow;
                if (_quotaCache.TryGetValue(cacheKey, out var cached) && cached.ExpiresAt > now &&
                    (!refresh || !ReferenceEquals(before, cached)))
                {
                    return cached.Status with { FromCache = true };
                }

                var probe = await ProbeForQuotaAsync(actor, cfg, sampleCt).ConfigureAwait(false);
                var nowIso = now.ToString("O", CultureInfo.InvariantCulture);
                AiCliEngineQuotaStatusDto status;
                if (!cfg.Enabled)
                {
                    status = new AiCliEngineQuotaStatusDto(
                        cfg.Code,
                        probe.DisplayName,
                        false,
                        probe.Available,
                        probe.Version,
                        null,
                        false,
                        [],
                        nowIso,
                        false,
                        ["引擎已停用"]);
                }
                else if (!probe.Available || string.IsNullOrWhiteSpace(probe.ExecutablePath))
                {
                    status = new AiCliEngineQuotaStatusDto(
                        cfg.Code,
                        probe.DisplayName,
                        true,
                        false,
                        null,
                        null,
                        false,
                        [],
                        nowIso,
                        false,
                        [$"宿主机未找到 {cfg.Code} 可执行文件"]);
                }
                else if (WorkspaceOnly(cfg.Code))
                {
                    status = new(cfg.Code, probe.DisplayName, true, true, probe.Version, null, false, [], nowIso, false, ["quota_not_reported"]);
                }
                else
                {
                    status = cfg.Code == EngineAgy
                        ? await QueryAgyQuotasAsync(actor, probe, nowIso, sampleCt).ConfigureAwait(false)
                        : await QueryCodexQuotasAsync(actor, probe, nowIso, sampleCt).ConfigureAwait(false);
                }

                var completed = DateTimeOffset.UtcNow;
                if (status.Quotas.Length > 0)
                {
                    _lastGoodQuotas[cacheKey] = status;
                }
                else if (!status.Enabled || !status.Available || status.LoginRequired || IsRegionDenied(status))
                {
                    _lastGoodQuotas.TryRemove(cacheKey, out _);
                }

                var previous = _lastGoodQuotas.TryGetValue(cacheKey, out var lastGood)
                    ? lastGood
                    : cached?.Status;
                var selected = SelectQuotaSnapshot(status, previous, completed);
                _quotaCache[cacheKey] = new CachedQuotaEntry(selected, completed.Add(QuotaLifetime(status)));
                return selected;
            }
            finally
            {
                gate.Release();
            }
        }
        finally
        {
            _inFlightQuotas.TryRemove(new KeyValuePair<string, Lazy<Task<AiCliEngineQuotaStatusDto>>>(cacheKey, owner));
        }
    }

    /// <summary>
    /// 复用短时版本探测缓存解析配额采集所需的 CLI 二进制与版本, 避免每次轮询重复执行 --version
    /// </summary>
    /// <param name="actor">目标 Linux 用户</param>
    /// <param name="cfg">引擎配置</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>探测结果 DTO</returns>
    private async Task<AiCliEngineProbeItemDto> ProbeForQuotaAsync(
        AiCliActor actor, AiCliEngineConfigItem cfg, CancellationToken ct)
    {
        var modes = Launch(cfg.Code).Modes;
        var efforts = Launch(cfg.Code).Efforts;
        var display = string.IsNullOrWhiteSpace(cfg.DisplayName)
            ? Launch(cfg.Code).Name
            : cfg.DisplayName.Trim();

        var resolved = ResolveBinary(Launch(cfg.Code).Binary, cfg.ExecutablePath, actor.HomeDirectory);
        if (resolved is null)
        {
            return new AiCliEngineProbeItemDto(cfg.Code, display, cfg.Enabled, false, null, cfg.ExecutablePath, null, modes, efforts);
        }

        var probeKey = $"{actor.LinuxUid}|{cfg.Code}|{resolved}";
        var now = DateTimeOffset.UtcNow;
        if (_quotaProbeCache.TryGetValue(probeKey, out var cachedProbe) && cachedProbe.ExpiresAt > now)
        {
            return cachedProbe.Probe with
            {
                DisplayName = display,
                Enabled = cfg.Enabled,
                ConfiguredExecutablePath = cfg.ExecutablePath,
            };
        }

        var probe = await ProbeSingleAsync(actor, cfg, ct).ConfigureAwait(false);
        if (probe.Available && !string.IsNullOrWhiteSpace(probe.ExecutablePath))
        {
            _quotaProbeCache[probeKey] = new CachedProbeEntry(probe, now.Add(QuotaProbeCacheTtl));
        }

        return probe;
    }

    /// <summary>
    /// 短暂空响应最多沿用宽限期内同一引擎未重置的窗口, 不覆盖注销, 停用或套餐变化
    /// </summary>
    /// <param name="current">最新一次采样</param>
    /// <param name="previous">当前账号同一引擎的旧快照, 首次为空</param>
    /// <param name="now">计算窗口有效性的当前时间</param>
    /// <returns>最新快照或带缓存标记和原始时间的有效窗口</returns>
    internal static AiCliEngineQuotaStatusDto SelectQuotaSnapshot(
        AiCliEngineQuotaStatusDto current, AiCliEngineQuotaStatusDto? previous, DateTimeOffset now)
    {
        if (previous is null || current.Engine != previous.Engine || !current.Enabled || !current.Available ||
            current.LoginRequired || IsRegionDenied(current) || current.Quotas.Length != 0 || previous.Quotas.Length == 0 ||
            (current.AccountType is not null && current.AccountType != previous.AccountType) ||
            !DateTimeOffset.TryParse(previous.CapturedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var captured) ||
            now - captured >= QuotaStaleFallbackTtl)
        {
            return current;
        }

        var valid = previous.Quotas.Where(window => window.ResetsAt is null ||
            (DateTimeOffset.TryParse(window.ResetsAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var reset) && reset > now)).ToArray();
        return valid.Length == 0 ? current : previous with { FromCache = true, Quotas = valid, Warnings = current.Warnings };
    }

    /// <summary>
    /// 非阻塞读取进程内已缓存的本机 CLI 引擎配额快照, 避免在心跳或后台只读查询时拉起子进程
    /// </summary>
    /// <param name="accountId">经授权的调用账号</param>
    /// <param name="ct">读取当前本机身份的取消令牌</param>
    /// <returns>当前账号及绑定身份的有效缓存配额快照列表</returns>
    internal async Task<AiCliEngineQuotaStatusDto[]> GetCachedQuotasSnapshotAsync(long accountId, CancellationToken ct)
    {
        if (accountId <= 0 || _quotaCache.IsEmpty)
        {
            return [];
        }
        var actor = await ResolveActorAsync(accountId, null, false, ct).ConfigureAwait(false);
        var prefix = $"{accountId}|{actor.LinuxUid}|";
        var now = DateTimeOffset.UtcNow;
        return _quotaCache.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal) && pair.Value.ExpiresAt > now)
            .OrderBy(pair => pair.Value.Status.Engine, StringComparer.OrdinalIgnoreCase)
            .Select(pair => pair.Value.Status with { FromCache = true })
            .ToArray();
    }

    /// <summary>
    /// 列出指定 CLI 引擎在当前 Linux 账号下的 MCP, 插件或钩子清单
    /// </summary>
    /// <param name="accountId">调用者账号标识</param>
    /// <param name="linuxUid">可选 Linux UID</param>
    /// <param name="sudoActive">是否提权</param>
    /// <param name="engine">引擎代码</param>
    /// <param name="kind">扩展类别 (mcp, plugin 或 hook)</param>
    /// <param name="workingDirectory">可选工作区路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>扩展清单响应</returns>
    public async Task<AiCliExtensionsResultDto> ListExtensionsAsync(
        long accountId,
        uint? linuxUid,
        bool sudoActive,
        string engine,
        string kind,
        string? workingDirectory,
        CancellationToken ct)
    {
        ValidateEngine(engine);
        if (WorkspaceOnly(engine))
        {
            throw new ArgumentException("unsupported_operation");
        }
        ValidateExtensionKind(kind);
        var actor = await ResolveActorAsync(accountId, linuxUid, sudoActive, ct).ConfigureAwait(false);
        var configs = await GetConfigItemsAsync(ct).ConfigureAwait(false);
        var cfg = configs.First(item => item.Code == engine);
        var probe = await ProbeSingleAsync(actor, cfg, ct).ConfigureAwait(false);
        if (!probe.Available || string.IsNullOrWhiteSpace(probe.ExecutablePath))
        {
            return new AiCliExtensionsResultDto(engine, kind, []);
        }

        var cwd = NormalizeWorkingDirectory(workingDirectory) ?? SafeWorkingDirectory(actor.HomeDirectory);
        AiCliExtensionItemDto[] items;
        if (engine == EngineAgy)
        {
            items = kind switch
            {
                "mcp" => AiCliParsers.ParseAgyMcpList((await AiCliRpcClient.RunOnceAsync(
                    _options.HostAgentSocketPath, actor, probe.ExecutablePath, ["mcp", "list"], cwd,
                    TimeSpan.FromSeconds(20), ct).ConfigureAwait(false)).Stdout),
                "plugin" => AiCliParsers.ParseAgyPluginsJson((await AiCliRpcClient.RunOnceAsync(
                    _options.HostAgentSocketPath, actor, probe.ExecutablePath, ["plugin", "list", "--json"], cwd,
                    TimeSpan.FromSeconds(20), ct).ConfigureAwait(false)).Stdout),
                _ => AiCliParsers.ScanAgyHooks(actor.HomeDirectory, workingDirectory),
            };
        }
        else
        {
            items = kind switch
            {
                "mcp" => AiCliParsers.ParseCodexMcpJson((await AiCliRpcClient.RunOnceAsync(
                    _options.HostAgentSocketPath, actor, probe.ExecutablePath, ["mcp", "list", "--json"], cwd,
                    TimeSpan.FromSeconds(25), ct).ConfigureAwait(false)).Stdout),
                _ => await ReadCodexExtensionsAsync(actor, probe.ExecutablePath, kind, cwd, ct),
            };
        }

        return new AiCliExtensionsResultDto(engine, kind, items);
    }

    /// <summary>
    /// 通过两阶段确认码安全切换账号级 CLI 扩展启停状态
    /// </summary>
    /// <param name="accountId">调用者账号标识</param>
    /// <param name="linuxUid">可选 Linux UID</param>
    /// <param name="sudoActive">是否提权</param>
    /// <param name="engine">引擎代码</param>
    /// <param name="kind">扩展类别</param>
    /// <param name="request">变更请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>预览确认码或完成结果</returns>
    public async Task<AiCliExtensionChangeResultDto> ChangeExtensionAsync(
        long accountId,
        uint? linuxUid,
        bool sudoActive,
        string engine,
        string kind,
        AiCliExtensionChangeRequest request,
        CancellationToken ct)
    {
        ValidateEngine(engine);
        if (WorkspaceOnly(engine))
        {
            throw new ArgumentException("unsupported_operation");
        }
        ValidateExtensionKind(kind);
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 160 ||
            request.Name.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not ('_' or '.' or '-' or '@')))
        {
            throw new ArgumentException("Invalid extension name");
        }

        var actor = await ResolveActorAsync(accountId, linuxUid, sudoActive, ct).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;
        PruneExpiredReviews(now);

        if (string.IsNullOrWhiteSpace(request.ReviewId))
        {
            var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            _reviews[token] = new ReviewTicket(actor.LinuxUid, engine, kind, request.Name, request.Enabled ? "enable" : "disable", now.Add(ReviewTtl));
            return new AiCliExtensionChangeResultDto(engine, kind, request.Name, request.Enabled, token);
        }

        if (!_reviews.TryRemove(request.ReviewId, out var ticket) ||
            ticket.ExpiresAt <= now ||
            ticket.LinuxUid != actor.LinuxUid ||
            ticket.Engine != engine ||
            ticket.Kind != kind ||
            ticket.Name != request.Name ||
            ticket.Operation != (request.Enabled ? "enable" : "disable"))
        {
            throw new InvalidOperationException("review_expired");
        }

        var configs = await GetConfigItemsAsync(ct).ConfigureAwait(false);
        var cfg = configs.First(item => item.Code == engine);
        var probe = await ProbeSingleAsync(actor, cfg, ct).ConfigureAwait(false);
        if (!probe.Available || string.IsNullOrWhiteSpace(probe.ExecutablePath))
        {
            throw new FileNotFoundException($"CLI executable for {engine} not found");
        }

        var cwd = SafeWorkingDirectory(actor.HomeDirectory);
        if (engine == EngineAgy)
        {
            if (kind == "hook")
            {
                throw new NotSupportedException("Antigravity hooks are read-only");
            }

            var (exit, _, stderr) = await AiCliRpcClient.RunOnceAsync(
                _options.HostAgentSocketPath,
                actor,
                probe.ExecutablePath,
                [kind, request.Enabled ? "enable" : "disable", request.Name],
                cwd,
                TimeSpan.FromSeconds(30),
                ct).ConfigureAwait(false);
            if (exit != 0)
            {
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr) ? "agy extension command failed" : stderr.Trim());
            }
        }
        else
        {
            await ToggleCodexExtensionAsync(actor, probe.ExecutablePath, cwd, kind, request.Name, request.Enabled, ct).ConfigureAwait(false);
        }

        InvalidateCaches();
        await _auditStore.RecordAsync(
            "ai.cli",
            "ai.cli.extension.changed",
            actor.Username,
            actor.AccountId,
            $"{engine}:{kind}:{request.Name}",
            "success",
            request.Enabled ? "enabled" : "disabled",
            "kernel",
            ct: ct).ConfigureAwait(false);
        return new AiCliExtensionChangeResultDto(engine, kind, request.Name, request.Enabled, null);
    }

    /// <summary>
    /// 在只读目录或 Bubblewrap 洁净室沙箱中执行无状态单轮 CLI 纯文本生成并记录准确 Token 遥测
    /// </summary>
    /// <param name="accountId">调用者账号标识</param>
    /// <param name="linuxUid">可选 Linux UID</param>
    /// <param name="sudoActive">是否提权</param>
    /// <param name="engine">引擎代码</param>
    /// <param name="model">目标模型标识</param>
    /// <param name="prompt">输入提示词</param>
    /// <param name="reservation">可选内核预占的唯一调用编号</param>
    /// <param name="dispatch">即将执行命令的计费通知</param>
    /// <param name="cleanroom">可选 Bubblewrap 洁净室执行选项</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="callerSource">无预占交互式调用的账本来源标识</param>
    /// <returns>净化后的文本回复与完成时间</returns>
    public async Task<(string Text, string CompletedAt)> CompleteTextAsync(
        long accountId,
        uint? linuxUid,
        bool sudoActive,
        string engine,
        string model,
        string prompt,
        long? reservation,
        Func<Task> dispatch,
        AiCliCleanroomOptions? cleanroom,
        CancellationToken ct,
        string? callerSource = null)
    {
        ValidateEngine(engine);
        if (WorkspaceOnly(engine))
        {
            throw new ArgumentException("workspace_required");
        }
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > 64000)
        {
            throw new ArgumentException("Prompt length invalid");
        }

        var actor = await ResolveActorAsync(accountId, linuxUid, sudoActive, ct).ConfigureAwait(false);
        var configs = await GetConfigItemsAsync(ct).ConfigureAwait(false);
        var cfg = configs.First(item => item.Code == engine);
        if (!cfg.Enabled)
        {
            throw new InvalidOperationException($"CLI engine {engine} is disabled");
        }

        var probe = await ProbeSingleAsync(actor, cfg, ct).ConfigureAwait(false);
        if (!probe.Available || string.IsNullOrWhiteSpace(probe.ExecutablePath))
        {
            throw new FileNotFoundException($"CLI executable for {engine} not found");
        }

        var sandboxRoot = Path.Combine(Path.GetTempPath(), $"mistyberry-ai-cli-{Guid.NewGuid():N}");
        var sandboxDir = Path.Combine(sandboxRoot, "work");
        var tempHome = Path.Combine(sandboxRoot, "home");
        Directory.CreateDirectory(sandboxDir);
        Directory.CreateDirectory(tempHome);
        if (OperatingSystem.IsLinux())
        {
            try
            {
                File.SetUnixFileMode(sandboxDir, UnixFileMode.UserRead | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                File.SetUnixFileMode(tempHome, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        var estimatedPromptTokens = EstimateTokenCount(prompt);
        var sw = Stopwatch.StartNew();
        var dispatched = false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        try
        {
            var effectiveExe = probe.ExecutablePath;
            string[]? bwrapPrefix = null;
            if (cleanroom is not null)
            {
                var bwrapPath = ResolveBwrapBinary();
                if (bwrapPath is null)
                {
                    if (cleanroom.RequireBubblewrap)
                    {
                        throw new InvalidOperationException("Bubblewrap (bwrap) is required for cleanroom execution");
                    }
                }
                else
                {
                    var effectivePath = AiCliRpcClient.BuildPathVar(actor.HomeDirectory);
                    bwrapPrefix = BuildCleanroomArguments(
                        probe.ExecutablePath,
                        [],
                        sandboxDir,
                        tempHome,
                        cleanroom,
                        effectivePath);
                    effectiveExe = bwrapPath;
                }
            }

            timeout.Token.ThrowIfCancellationRequested();
            string[] cliArgs = Launch(engine).Arguments;
            var reply = await RpcAsync(new JsonObject
            {
                ["operation"] = "complete", ["engine"] = engine, ["model"] = model, ["prompt"] = prompt,
                ["cwd"] = bwrapPrefix is null ? sandboxDir : "/workspace"
            }, actor, effectiveExe, [.. bwrapPrefix ?? [], .. cliArgs], sandboxDir, timeout.Token, dispatch: async () =>
            {
                await dispatch().ConfigureAwait(false);
                dispatched = true;
            });
            var text = reply["text"]!.ToString();
            var reportedPromptTokens = reply["promptTokens"]?.GetValue<int>();
            var reportedCompletionTokens = reply["completionTokens"]?.GetValue<int>();
            var cleaned = text.Trim();
            if (string.IsNullOrWhiteSpace(cleaned))
            {
                throw new InvalidOperationException("CLI returned empty reply");
            }

            var promptTokens = reportedPromptTokens is > 0 ? reportedPromptTokens.Value : estimatedPromptTokens;
            var completionTokens = reportedCompletionTokens is > 0 ? reportedCompletionTokens.Value : EstimateTokenCount(cleaned);
            if (reservation is { } reservationId)
            {
                // 引擎只报告令牌数, 实际费用由管理员按原调用号对账, 不重复新增记录
                await _aiDb.ExecuteWriteAsync("""
                    UPDATE ai_invocations SET prompt_tokens=$prompt,completion_tokens=$completion,duration_ms=$duration
                    WHERE id=$id AND account_id=$account AND status='reserved' AND meter='cli'
                    """, p =>
                {
                    p.AddWithValue("$id", reservationId);
                    p.AddWithValue("$account", accountId);
                    p.AddWithValue("$prompt", promptTokens);
                    p.AddWithValue("$completion", completionTokens);
                    p.AddWithValue("$duration", sw.ElapsedMilliseconds);
                }, CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                await RecordInvocationAsync(
                    accountId,
                    string.IsNullOrWhiteSpace(callerSource) ? "mistyberry-cli" : callerSource,
                    engine,
                    model,
                    promptTokens,
                    completionTokens,
                    sw.ElapsedMilliseconds,
                    "success",
                    null,
                    CancellationToken.None).ConfigureAwait(false);
            }

            return (cleaned, DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (dispatched && reservation is null)
            {
                var errorSummary = ex is OperationCanceledException
                    ? (ct.IsCancellationRequested ? "cancelled" : "timeout")
                    : "cli_failed";
                try
                {
                    await RecordInvocationAsync(
                        accountId,
                        string.IsNullOrWhiteSpace(callerSource) ? "mistyberry-cli" : callerSource,
                        engine,
                        model,
                        estimatedPromptTokens,
                        0,
                        sw.ElapsedMilliseconds,
                        "failed",
                        errorSummary,
                        CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception recordEx) when (recordEx is not OutOfMemoryException)
                {
                }
            }

            throw;
        }
        finally
        {
            CleanupDirectoryTree(sandboxRoot);
        }
    }

    /// <summary>
    /// 构造基于 Bubblewrap 的无污染 CLI 隔离参数数组 (空白只读工作区, 隔离临时 HOME, 可选断网与显式 MCP stdio 桥接环境)
    /// </summary>
    /// <param name="executable">沙箱内目标可执行程序绝对路径</param>
    /// <param name="arguments">目标程序独立参数列表</param>
    /// <param name="emptyWorkdir">空白宿主机临时目录 (以只读方式挂载至 /workspace)</param>
    /// <param name="tempHome">独立宿主机临时目录 (挂载至 /cleanroom/home)</param>
    /// <param name="options">洁净室隔离选项</param>
    /// <param name="effectivePath">沙箱内受控 PATH 环境变量</param>
    /// <returns>可直接传递给 /usr/bin/bwrap 的参数数组</returns>
    public static string[] BuildCleanroomArguments(
        string executable,
        IReadOnlyList<string> arguments,
        string emptyWorkdir,
        string tempHome,
        AiCliCleanroomOptions options,
        string effectivePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentNullException.ThrowIfNull(options);

        var args = new List<string>
        {
            "--unshare-pid",
            "--die-with-parent",
            "--clearenv",
        };

        if (options.DisableNetwork)
        {
            args.Add("--unshare-net");
        }

        var bound = new HashSet<string>(StringComparer.Ordinal);
        void AddRoBind(string hostPath)
        {
            if (string.IsNullOrWhiteSpace(hostPath) ||
                !Path.IsPathFullyQualified(hostPath) ||
                hostPath.Contains('\0') ||
                hostPath.Split('/').Contains(".."))
            {
                return;
            }

            if ((Directory.Exists(hostPath) || File.Exists(hostPath)) && bound.Add(hostPath))
            {
                args.Add("--ro-bind");
                args.Add(hostPath);
                args.Add(hostPath);
            }
        }

        foreach (var sysPath in new[]
                 {
                     "/usr",
                     "/lib",
                     "/lib64",
                     "/bin",
                     "/sbin",
                     "/etc/alternatives",
                     "/etc/ld.so.cache",
                     "/etc/ld.so.conf",
                     "/etc/ld.so.conf.d",
                     "/etc/ssl",
                     "/etc/ca-certificates",
                 })
        {
            AddRoBind(sysPath);
        }

        if (!options.DisableNetwork)
        {
            AddRoBind("/etc/resolv.conf");
            AddRoBind("/etc/hosts");
            AddRoBind("/etc/nsswitch.conf");
        }

        if (Path.IsPathFullyQualified(executable))
        {
            var exeDir = Path.GetDirectoryName(executable);
            if (!string.IsNullOrWhiteSpace(exeDir) &&
                !exeDir.StartsWith("/usr", StringComparison.Ordinal) &&
                !exeDir.StartsWith("/bin", StringComparison.Ordinal) &&
                !exeDir.StartsWith("/sbin", StringComparison.Ordinal))
            {
                AddRoBind(exeDir);
            }
        }

        if (options.ReadOnlyBinds is not null)
        {
            foreach (var bindPath in options.ReadOnlyBinds)
            {
                if (string.IsNullOrWhiteSpace(bindPath) ||
                    !Path.IsPathFullyQualified(bindPath) ||
                    bindPath.Contains('\0') ||
                    bindPath.Split('/').Contains(".."))
                {
                    throw new ArgumentException($"Invalid cleanroom read-only bind path: {bindPath}");
                }

                AddRoBind(bindPath);
            }
        }

        args.Add("--proc");
        args.Add("/proc");
        args.Add("--dev");
        args.Add("/dev");
        args.Add("--tmpfs");
        args.Add("/tmp");
        args.Add("--bind");
        args.Add(tempHome);
        args.Add("/cleanroom/home");
        args.Add("--ro-bind");
        args.Add(emptyWorkdir);
        args.Add("/workspace");
        args.Add("--chdir");
        args.Add("/workspace");

        args.Add("--setenv");
        args.Add("HOME");
        args.Add("/cleanroom/home");
        args.Add("--setenv");
        args.Add("PATH");
        args.Add(string.IsNullOrWhiteSpace(effectivePath) ? HostEnvironmentSanitizer.DefaultUnixPath : effectivePath);
        args.Add("--setenv");
        args.Add("LANG");
        args.Add("C.UTF-8");
        args.Add("--setenv");
        args.Add("TMPDIR");
        args.Add("/tmp");
        args.Add("--setenv");
        args.Add("MISTYBERRY_AI_CLEANROOM");
        args.Add("1");

        if (options.McpStdioBridgeEnv is not null)
        {
            foreach (var pair in options.McpStdioBridgeEnv)
            {
                if (string.IsNullOrWhiteSpace(pair.Key) ||
                    pair.Key.Contains('=') ||
                    pair.Key.Contains('\0') ||
                    pair.Value is null ||
                    pair.Value.Contains('\0'))
                {
                    throw new ArgumentException($"Invalid MCP bridge environment variable: {pair.Key}");
                }

                args.Add("--setenv");
                args.Add(pair.Key);
                args.Add(pair.Value);
            }
        }

        args.Add("--");
        args.Add(executable);
        foreach (var arg in arguments)
        {
            args.Add(arg);
        }

        return args.ToArray();
    }

    /// <summary>
    /// 在真实 Bubblewrap 洁净室沙箱中执行一次性命令并返回退出码与输出, 退出后自动清理全部临时目录
    /// </summary>
    /// <param name="executable">沙箱内目标可执行程序绝对路径</param>
    /// <param name="arguments">程序参数</param>
    /// <param name="options">洁净室隔离配置</param>
    /// <param name="timeout">最长超时时间</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>退出码, 标准输出与标准错误元组</returns>
    public static async Task<(int ExitCode, string Stdout, string Stderr)> RunCommandInCleanroomAsync(
        string executable,
        string[] arguments,
        AiCliCleanroomOptions options,
        TimeSpan timeout,
        CancellationToken ct = default)
    {
        var bwrapPath = ResolveBwrapBinary()
            ?? throw new FileNotFoundException("Bubblewrap (bwrap) binary not found on host");

        var sandboxRoot = Path.Combine(Path.GetTempPath(), $"mistyberry-ai-cleanroom-{Guid.NewGuid():N}");
        var emptyWorkdir = Path.Combine(sandboxRoot, "work");
        var tempHome = Path.Combine(sandboxRoot, "home");
        Directory.CreateDirectory(emptyWorkdir);
        Directory.CreateDirectory(tempHome);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(sandboxRoot, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.SetUnixFileMode(tempHome, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            File.SetUnixFileMode(emptyWorkdir, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        try
        {
            var bwrapArgs = BuildCleanroomArguments(
                executable,
                arguments,
                emptyWorkdir,
                tempHome,
                options,
                HostEnvironmentSanitizer.DefaultUnixPath);
            var psi = new ProcessStartInfo(bwrapPath)
            {
                WorkingDirectory = sandboxRoot,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var arg in bwrapArgs)
            {
                psi.ArgumentList.Add(arg);
            }

            HostEnvironmentSanitizer.Sanitize(psi);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(timeout);
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start cleanroom process");
            proc.StandardInput.Close();
            try
            {
                var stdoutTask = proc.StandardOutput.ReadToEndAsync(linked.Token);
                var stderrTask = proc.StandardError.ReadToEndAsync(linked.Token);
                await proc.WaitForExitAsync(linked.Token).ConfigureAwait(false);
                return (proc.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
            }
            catch (OperationCanceledException)
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }

                throw;
            }
        }
        finally
        {
            CleanupDirectoryTree(sandboxRoot);
        }
    }

    /// <summary>
    /// 按 UTF-8 字节与标点密度估算中英文混合提示词或回复的非零令牌数量
    /// </summary>
    /// <param name="text">输入文本</param>
    /// <returns>非空文本保证至少返回 1 的估算令牌数</returns>
    public static int EstimateTokenCount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        var cjkCount = 0;
        var asciiChars = 0;
        foreach (var ch in text)
        {
            if (ch > 0x7F)
            {
                cjkCount++;
            }
            else if (!char.IsWhiteSpace(ch))
            {
                asciiChars++;
            }
        }

        var estimated = cjkCount + (int)Math.Ceiling(asciiChars / 3.8);
        return Math.Max(1, estimated);
    }

    /// <summary>
    /// 向 os_ai.db 的 ai_invocations 账本写入一条 CLI 调用记录
    /// </summary>
    /// <param name="accountId">调用账号标识</param>
    /// <param name="callerSource">调用来源标识</param>
    /// <param name="engine">引擎代码</param>
    /// <param name="model">模型名称</param>
    /// <param name="promptTokens">输入令牌数</param>
    /// <param name="completionTokens">输出令牌数</param>
    /// <param name="durationMs">耗时毫秒数</param>
    /// <param name="status">执行状态 (success 或 failed)</param>
    /// <param name="errorMessage">可选错误摘要</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="reportedCost">当前轮次明确报告的美元费用, 缺失时沿用订阅账本默认值</param>
    /// <returns>异步写入任务</returns>
    public async Task RecordInvocationAsync(
        long accountId,
        string callerSource,
        string engine,
        string model,
        int promptTokens,
        int completionTokens,
        long durationMs,
        string status,
        string? errorMessage,
        CancellationToken ct,
        string? reportedCost = null)
    {
        var safeEngine = IsEngine(engine) ? engine : "cli";
        var safeModel = string.IsNullOrWhiteSpace(model) ? "default" : model.Trim();
        var logical = $"{safeEngine}:{safeModel}";
        var safeStatus = status is "success" or "succeeded" ? "success" : "failed";
        var safeSource = string.IsNullOrWhiteSpace(callerSource) ? "mistyberry-cli" : callerSource.Trim();
        await _aiDb.ExecuteWriteAsync("""
            INSERT INTO ai_invocations(id,account_id,caller_source,model_logical_name,upstream_model,prompt_tokens,
                completion_tokens,cost_decimal,duration_ms,status,error_message,created_at_ms,meter)
            VALUES($id,$account,$source,$logical,$upstream,$prompt,$completion,$cost,$duration,$status,$error,$now,'cli')
            """, p =>
        {
            p.AddWithValue("$id", SnowflakeId.NewId());
            p.AddWithValue("$account", accountId);
            p.AddWithValue("$source", safeSource);
            p.AddWithValue("$logical", logical);
            p.AddWithValue("$cost", reportedCost ?? "0");
            p.AddWithValue("$upstream", safeModel);
            p.AddWithValue("$prompt", Math.Max(0, promptTokens));
            p.AddWithValue("$completion", Math.Max(0, completionTokens));
            p.AddWithValue("$duration", Math.Max(0, durationMs));
            p.AddWithValue("$status", safeStatus);
            p.AddWithValue("$error", (object?)errorMessage ?? DBNull.Value);
            p.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }, ct).ConfigureAwait(false);
        RealtimeHub?.PublishTransientInvalidation(
            "ai.usage",
            accountId > 0 ? accountId : null,
            TimeSpan.FromSeconds(2));
    }

    /// <summary>
    /// 清空全部探测, 目录与余量缓存
    /// </summary>
    public void InvalidateCaches()
    {
        _probeCache.Clear();
        _catalogCache.Clear();
        _quotaCache.Clear();
        _lastGoodQuotas.Clear();
        _quotaProbeCache.Clear();
    }

    /// <summary>
    /// 探测单个 CLI 引擎的二进制路径与版本
    /// </summary>
    /// <param name="actor">目标 Linux 用户</param>
    /// <param name="cfg">引擎配置</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>探测结果 DTO</returns>
    private async Task<AiCliEngineProbeItemDto> ProbeSingleAsync(
        AiCliActor actor,
        AiCliEngineConfigItem cfg,
        CancellationToken ct)
    {
        var modes = Launch(cfg.Code).Modes;
        var efforts = Launch(cfg.Code).Efforts;
        var display = string.IsNullOrWhiteSpace(cfg.DisplayName)
            ? Launch(cfg.Code).Name
            : cfg.DisplayName.Trim();

        var resolved = ResolveBinary(Launch(cfg.Code).Binary, cfg.ExecutablePath, actor.HomeDirectory);
        if (resolved is null)
        {
            return new AiCliEngineProbeItemDto(cfg.Code, display, cfg.Enabled, false, null, cfg.ExecutablePath, null, modes, efforts);
        }

        if (!cfg.Enabled)
        {
            return new(cfg.Code, display, false, false, resolved, cfg.ExecutablePath, null, modes, efforts);
        }
        string? version = null;
        try
        {
            var cwd = SafeWorkingDirectory(actor.HomeDirectory);
            var (exit, stdout, stderr) = await AiCliRpcClient.RunOnceAsync(
                _options.HostAgentSocketPath,
                actor,
                resolved,
                ["--version"],
                cwd,
                TimeSpan.FromSeconds(8),
                ct).ConfigureAwait(false);
            if (exit == 0)
            {
                var raw = string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
                version = raw.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
                if (version is { Length: > 80 })
                {
                    version = version[..80];
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException or HostBridgeException or System.ComponentModel.Win32Exception)
        {
        }

        return new AiCliEngineProbeItemDto(cfg.Code, display, cfg.Enabled, !WorkspaceOnly(cfg.Code) || version is not null, resolved, cfg.ExecutablePath, version, modes, efforts);
    }

    /// <summary>
    /// 在请求 ACP 认证前识别明确未登录的 Cursor, 避免探测触发交互式授权
    /// </summary>
    /// <param name="actor">此次授权的本机用户</param>
    /// <param name="executable">已通过探测的程序</param>
    /// <param name="ct">调用取消信号</param>
    /// <returns>本机程序是否明确提示需要登录</returns>
    private async Task<bool> CursorRequiresLoginAsync(AiCliActor actor, string executable, CancellationToken ct)
    {
        var (_, output, error) = await AiCliRpcClient.RunOnceAsync(_options.HostAgentSocketPath, actor, executable,
            ["status"], SafeWorkingDirectory(actor.HomeDirectory), TimeSpan.FromSeconds(8), ct);
        return output.Contains("not logged in", StringComparison.OrdinalIgnoreCase) ||
            error.Contains("not logged in", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 将模型与技能协议委托给运行时, 本机文件仅在内核中扫描
    /// </summary>
    /// <param name="actor">目标 Linux 用户</param>
    /// <param name="executable">CLI 可执行文件绝对路径</param>
    /// <param name="engine">已验证的引擎代码</param>
    /// <param name="workingDirectory">可选工作区路径</param>
    /// <param name="nowIso">采样时间文本</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>引擎目录</returns>
    private async Task<AiCliCatalogDto> DiscoverRuntimeAsync(
        AiCliActor actor,
        string executable,
        string engine,
        string? workingDirectory,
        string nowIso,
        CancellationToken ct)
    {
        var warnings = new List<string>();
        var cwd = workingDirectory ?? SafeWorkingDirectory(actor.HomeDirectory);
        AiCliCatalogDto catalog;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var reply = await RpcAsync(new JsonObject
            {
                ["operation"] = "discovery", ["engine"] = engine, ["cwd"] = cwd, ["captured"] = nowIso
            }, actor, executable, Launch(engine).Arguments, cwd, timeout.Token);
            catalog = reply.Deserialize(KernelJsonContext.Default.AiCliCatalogDto) ?? throw new InvalidDataException();
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException or HostBridgeException)
        {
            if (WorkspaceOnly(engine))
            {
                ct.ThrowIfCancellationRequested();
                var auth = ex.Message.Contains("auth", StringComparison.OrdinalIgnoreCase) ||
                    ex.Message.Contains("login", StringComparison.OrdinalIgnoreCase);
                return new(engine, "acp", null, auth, [], [], [], [], nowIso, false,
                    [auth ? "acp_login_required" : "acp_discovery_failed"]);
            }
            if (engine == EngineCodex)
            {
                return new(engine, "app-server", null, false, [], CodexModes, [], [], nowIso, false, [$"Codex app-server 探测未完成: {ex.Message}"]);
            }
            if (!ex.Message.Contains("login", StringComparison.OrdinalIgnoreCase) && !ex.Message.Contains("auth", StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add($"Antigravity ACP 探测未完成: {ex.Message}");
            }
            catalog = new(engine, "acp", null, true, [], AgyModes, [], [], nowIso, false, []);
        }

        if (engine != EngineAgy)
        {
            return catalog;
        }
        warnings.AddRange(catalog.Warnings);
        var discoveredCommands = catalog.Commands.ToList();
        foreach (var skill in AiCliParsers.ScanAgySkills(actor.HomeDirectory, workingDirectory))
        {
            if (!discoveredCommands.Any(c => c.Name == skill.Name))
            {
                discoveredCommands.Add(skill);
            }
        }

        AiCliQuotaWindowDto[] quotas = [];
        try
        {
            var (exit, stdout, _) = await AiCliRpcClient.RunOnceAsync(
                _options.HostAgentSocketPath,
                actor,
                executable,
                ["usage", "--json"],
                cwd,
                TimeSpan.FromSeconds(15),
                ct).ConfigureAwait(false);
            if (exit == 0)
            {
                quotas = await ParseUsageAsync(stdout, ct);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException or HostBridgeException)
        {
            warnings.Add("未能读取 Antigravity 配额信息");
        }

        return catalog with { Commands = discoveredCommands.ToArray(), Quotas = quotas, Warnings = warnings.ToArray() };
    }

    /// <summary>
    /// 仅转发成功的用量输出, 标准错误在宿主侧脱敏
    /// </summary>
    /// <param name="stdout">用量正文</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>订阅窗口</returns>
    private async Task<AiCliQuotaWindowDto[]> ParseUsageAsync(string stdout, CancellationToken ct)
    {
        var result = await _supervisor.InvokeRuntimeAsync(new JsonObject
        {
            ["operation"] = "quotas", ["engine"] = EngineAgy, ["usage"] = stdout
        }, null, ct);
        return result["quotas"].Deserialize(KernelJsonContext.Default.AiCliQuotaWindowDtoArray) ?? [];
    }

    /// <summary>
    /// 地区拒绝使用固定摘要, 避免透传命令行中可能包含的账号信息
    /// </summary>
    private const string AgyRegionDenied = "Antigravity is not available in your region";

    /// <summary>
    /// 仅识别明确的地区限制, 不把普通超时或登录失败判为长期拒绝
    /// </summary>
    /// <param name="text">命令的标准输出或错误流</param>
    /// <returns>是否已确定当前地区不可用</returns>
    private static bool HasRegionDenial(string text) =>
        text.Contains("not currently available in your location", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("region not eligible", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("region is not eligible", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("not available in your region", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("not available in your current location", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("not available in your country", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("not supported in your region", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("unsupported_country_region_territory", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 仅对无窗口的 Antigravity 地区拒绝应用退避
    /// </summary>
    /// <param name="status">本次实际采样</param>
    /// <returns>是否应禁止旧窗口回填</returns>
    private static bool IsRegionDenied(AiCliEngineQuotaStatusDto status) =>
        status.Engine == EngineAgy && status.Quotas.Length == 0 && status.Warnings.Contains(AgyRegionDenied);

    /// <summary>
    /// 地区拒绝等待五分钟, 瞬态失败五秒后可重试, 手动刷新仍可绕过缓存
    /// </summary>
    /// <param name="status">本次实际采样</param>
    /// <returns>当前账号和引擎的缓存期限</returns>
    internal static TimeSpan QuotaLifetime(AiCliEngineQuotaStatusDto status)
    {
        if (IsRegionDenied(status))
        {
            return TimeSpan.FromMinutes(5);
        }

        return status.Enabled && status.Available && !status.LoginRequired && status.Quotas.Length == 0
            ? TimeSpan.FromSeconds(5) : QuotaCacheTtl;
    }

    /// <summary>
    /// 采集 Antigravity 实时配额状态, 遇到瞬时错误或空窗口时自动重试一次并保留可读错误摘要
    /// </summary>
    /// <param name="actor">目标 Linux 用户</param>
    /// <param name="probe">探测信息</param>
    /// <param name="nowIso">采样时间</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>配额状态 DTO</returns>
    private async Task<AiCliEngineQuotaStatusDto> QueryAgyQuotasAsync(
        AiCliActor actor,
        AiCliEngineProbeItemDto probe,
        string nowIso,
        CancellationToken ct)
    {
        var cwd = SafeWorkingDirectory(actor.HomeDirectory);
        AiCliQuotaWindowDto[] quotas = [];
        var loginRequired = false;
        string? lastWarning = null;

        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (attempt > 0)
            {
                try
                {
                    await Task.Delay(QuotaTransientRetryDelay, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }

            lastWarning = null;
            try
            {
                var (exit, stdout, stderr) = await AiCliRpcClient.RunOnceAsync(
                    _options.HostAgentSocketPath,
                    actor,
                    probe.ExecutablePath!,
                    ["usage", "--json"],
                    cwd,
                    TimeSpan.FromSeconds(15),
                    ct).ConfigureAwait(false);
                if (exit == 0)
                {
                    quotas = await ParseUsageAsync(stdout, ct);
                    if (quotas.Length > 0)
                    {
                        break;
                    }
                }

                if (HasRegionDenial(stderr) || HasRegionDenial(stdout))
                {
                    lastWarning = AgyRegionDenied;
                    break;
                }

                if (exit == 0)
                {
                    lastWarning = SummarizeCliWarning(stderr, stdout, "Antigravity 未返回有效配额窗口");
                }
                else if (stderr.Contains("login", StringComparison.OrdinalIgnoreCase) ||
                         stdout.Contains("login", StringComparison.OrdinalIgnoreCase))
                {
                    loginRequired = true;
                    break;
                }
                else
                {
                    lastWarning = SummarizeCliWarning(stderr, stdout, "Antigravity 配额查询返回非零状态");
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException or HostBridgeException)
            {
                if (ct.IsCancellationRequested)
                {
                    lastWarning = "Antigravity 配额读取超时";
                    break;
                }

                lastWarning = $"Antigravity 配额读取失败: {ex.Message}";
            }
        }

        var warnings = lastWarning is null || quotas.Length > 0 || loginRequired
            ? Array.Empty<string>()
            : [lastWarning];

        return new AiCliEngineQuotaStatusDto(
            EngineAgy,
            probe.DisplayName,
            probe.Enabled,
            probe.Available,
            probe.Version,
            loginRequired ? null : "antigravity",
            loginRequired,
            quotas,
            nowIso,
            false,
            warnings);
    }

    /// <summary>
    /// 采集 Codex 实时订阅额度与账号状态, 支持令牌过期自动刷新与瞬时故障重试
    /// </summary>
    /// <param name="actor">目标 Linux 用户</param>
    /// <param name="probe">探测信息</param>
    /// <param name="nowIso">采样时间</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>配额状态 DTO</returns>
    private async Task<AiCliEngineQuotaStatusDto> QueryCodexQuotasAsync(
        AiCliActor actor,
        AiCliEngineProbeItemDto probe,
        string nowIso,
        CancellationToken ct)
    {
        var cwd = SafeWorkingDirectory(actor.HomeDirectory);
        AiCliQuotaWindowDto[] quotas = [];
        string? accountType = null;
        var loginRequired = false;
        string? lastWarning = null;

        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (attempt > 0)
            {
                try
                {
                    await Task.Delay(QuotaTransientRetryDelay, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }

            (quotas, accountType, loginRequired, lastWarning) =
                await TryQueryCodexQuotasOnceAsync(actor, probe.ExecutablePath!, cwd, ct).ConfigureAwait(false);
            if (quotas.Length > 0 || loginRequired || ct.IsCancellationRequested)
            {
                break;
            }
        }

        var warnings = lastWarning is null || quotas.Length > 0 || loginRequired
            ? Array.Empty<string>()
            : [lastWarning];

        return new AiCliEngineQuotaStatusDto(
            EngineCodex,
            probe.DisplayName,
            probe.Enabled,
            probe.Available,
            probe.Version,
            accountType,
            loginRequired,
            quotas,
            nowIso,
            false,
            warnings);
    }

    /// <summary>
    /// 执行单次 Codex app-server 配额查询, 若初次额度为空或失败则尝试刷新访问令牌后再读一次
    /// </summary>
    /// <param name="actor">目标 Linux 用户</param>
    /// <param name="executable">codex 可执行文件绝对路径</param>
    /// <param name="cwd">工作目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>配额窗口, 账号类型, 是否需登录与可选告警</returns>
    private async Task<(AiCliQuotaWindowDto[] Quotas, string? AccountType, bool LoginRequired, string? Warning)> TryQueryCodexQuotasOnceAsync(
        AiCliActor actor,
        string executable,
        string cwd,
        CancellationToken ct)
    {
        AiCliQuotaWindowDto[] quotas = [];
        string? accountType = null;
        var loginRequired = false;
        string? warning = null;

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(18));
            var result = await RpcAsync(new JsonObject { ["operation"] = "quotas", ["engine"] = EngineCodex },
                actor, executable, ["app-server", "--stdio"], cwd, timeout.Token);
            quotas = result["quotas"].Deserialize(KernelJsonContext.Default.AiCliQuotaWindowDtoArray) ?? [];
            accountType = result["accountType"]?.ToString();
            loginRequired = result["loginRequired"]!.GetValue<bool>();
            warning = result["warning"]?.ToString();
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException or HostBridgeException)
        {
            warning = ct.IsCancellationRequested
                ? "Codex 配额读取超时"
                : $"Codex 配额读取失败: {ex.Message}";
        }

        return (quotas, accountType, loginRequired, warning);
    }

    /// <summary>
    /// 提取并净化 CLI 标准错误或标准输出中的首条可读诊断摘要, 限制长度并去除控制字符
    /// </summary>
    /// <param name="stderr">命令标准错误</param>
    /// <param name="stdout">命令标准输出</param>
    /// <param name="fallback">缺少可读文本时的兜底说明</param>
    /// <returns>单行脱敏告警文本</returns>
    internal static string SummarizeCliWarning(string? stderr, string? stdout, string fallback)
    {
        var source = !string.IsNullOrWhiteSpace(stderr) ? stderr : stdout;
        if (string.IsNullOrWhiteSpace(source))
        {
            return fallback;
        }

        string? picked = null;
        foreach (var rawLine in source.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = rawLine.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('{') || trimmed.StartsWith('['))
            {
                continue;
            }

            if (picked is null)
            {
                picked = trimmed;
            }

            if (trimmed.StartsWith("Error:", StringComparison.OrdinalIgnoreCase))
            {
                picked = trimmed;
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(picked))
        {
            return fallback;
        }

        var sb = new StringBuilder(Math.Min(picked.Length, 160));
        var lastSpace = false;
        foreach (var ch in picked)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!lastSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    lastSpace = true;
                }

                continue;
            }

            if (char.IsControl(ch))
            {
                continue;
            }

            sb.Append(ch);
            lastSpace = false;
            if (sb.Length >= 160)
            {
                break;
            }
        }

        var clean = sb.ToString().Trim();
        return clean.Length > 0 ? clean : fallback;
    }

    /// <summary>
    /// 通过 Codex app-server 读取插件及钩子清单
    /// </summary>
    /// <param name="actor">目标 Linux 用户</param>
    /// <param name="executable">codex 路径</param>
    /// <param name="kind">扩展类型</param>
    /// <param name="cwd">工作目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>插件及钩子数组</returns>
    private async Task<AiCliExtensionItemDto[]> ReadCodexExtensionsAsync(
        AiCliActor actor,
        string executable,
        string kind,
        string cwd,
        CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(kind == "plugin" ? 25 : 20));
            var reply = await RpcAsync(new JsonObject { ["operation"] = "extensions", ["cwd"] = cwd, ["kind"] = kind },
                actor, executable, ["app-server", "--stdio"], cwd, timeout.Token);
            return reply.Deserialize(KernelJsonContext.Default.AiCliExtensionsResultDto)?.Items ?? [];
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException or HostBridgeException)
        {
            return [];
        }
    }

    /// <summary>
    /// 通过 Codex app-server config/value/write 切换 MCP 或插件启用态
    /// </summary>
    /// <param name="actor">目标 Linux 用户</param>
    /// <param name="executable">codex 路径</param>
    /// <param name="cwd">工作目录</param>
    /// <param name="kind">扩展类别</param>
    /// <param name="name">扩展名称</param>
    /// <param name="enabled">目标状态</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    private async Task ToggleCodexExtensionAsync(
        AiCliActor actor,
        string executable,
        string cwd,
        string kind,
        string name,
        bool enabled,
        CancellationToken ct)
    {
        var section = kind switch
        {
            "mcp" => "mcp_servers",
            "plugin" => "plugins",
            _ => throw new NotSupportedException("Codex hooks are read-only"),
        };

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        await using var rpc = await AiCliRpcClient.StartAsync(
            _options.HostAgentSocketPath, actor, executable, ["app-server", "--stdio"], cwd, null, timeout.Token).ConfigureAwait(false);
        await InitializeCodexAsync(rpc, timeout.Token).ConfigureAwait(false);

        var cfg = await rpc.RequestAsync("config/read", w =>
        {
            w.WriteStartObject();
            w.WriteBoolean("includeLayers", true);
            w.WriteString("cwd", cwd);
            w.WriteEndObject();
        }, timeout.Token).ConfigureAwait(false);

        var userLayer = cfg.GetItems("layers").FirstOrDefault(layer => layer.GetField("name").GetString("type") == "user");
        var version = userLayer.GetString("version");
        _ = await rpc.RequestAsync("config/value/write", w =>
        {
            w.WriteStartObject();
            w.WriteString("keyPath", $"{section}.\"{name}\".enabled");
            w.WriteBoolean("value", enabled);
            w.WriteString("mergeStrategy", "upsert");
            if (version is not null)
            {
                w.WriteString("expectedVersion", version);
            }

            w.WriteEndObject();
        }, timeout.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// 解析宿主机 Bubblewrap 二进制绝对路径
    /// </summary>
    /// <returns>存在时返回路径, 否则返回空</returns>
    public static string? ResolveBwrapBinary()
    {
        foreach (var path in new[] { "/usr/bin/bwrap", "/bin/bwrap", "/usr/local/bin/bwrap" })
        {
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>
    /// 恢复目录写权限并递归清理临时沙箱目录树
    /// </summary>
    /// <param name="rootDir">临时沙箱根目录</param>
    private static void CleanupDirectoryTree(string rootDir)
    {
        if (!Directory.Exists(rootDir))
        {
            return;
        }

        try
        {
            if (OperatingSystem.IsLinux())
            {
                foreach (var dir in Directory.EnumerateDirectories(rootDir, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                }

                try
                {
                    File.SetUnixFileMode(rootDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }

            Directory.Delete(rootDir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// 执行 Codex app-server initialize 与 initialized 握手
    /// </summary>
    /// <param name="rpc">活动 RPC 客户端</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步完成任务</returns>
    private static async Task InitializeCodexAsync(AiCliRpcClient rpc, CancellationToken ct)
    {
        _ = await rpc.RequestAsync("initialize", w =>
        {
            w.WriteStartObject();
            w.WriteStartObject("clientInfo");
            w.WriteString("name", "mistyberry-os");
            w.WriteString("version", "1.0.0");
            w.WriteEndObject();
            w.WriteStartObject("capabilities");
            w.WriteBoolean("experimentalApi", true);
            w.WriteEndObject();
            w.WriteEndObject();
        }, ct).ConfigureAwait(false);
        await rpc.SendFrameAsync(w =>
        {
            w.WriteStartObject();
            w.WriteString("jsonrpc", "2.0");
            w.WriteString("method", "initialized");
            w.WriteStartObject("params");
            w.WriteEndObject();
            w.WriteEndObject();
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 将 MistyBerry 账号解析为目标 Linux 用户身份
    /// </summary>
    /// <param name="accountId">MistyBerry 账号雪花标识</param>
    /// <param name="explicitUid">调用方显式携带的 Linux UID</param>
    /// <param name="sudoActive">是否处于短时 sudo 提权态</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>目标 Linux 用户快照</returns>
    private async Task<AiCliActor> ResolveActorAsync(
        long accountId,
        uint? explicitUid,
        bool sudoActive,
        CancellationToken ct)
    {
        var effectiveUid = LinuxPeerCredentials.GetCurrentEffectiveUid();
        var uid = explicitUid;
        if (!uid.HasValue && accountId > 0)
        {
            var dbUid = await _coreDb.QuerySingleOrDefaultAsync(
                "SELECT linux_uid FROM accounts WHERE id=$id",
                r => r.GetNullableInt64(0),
                p => p.AddWithValue("$id", accountId),
                ct).ConfigureAwait(false);
            if (dbUid is > 0)
            {
                uid = checked((uint)dbUid.Value);
            }
        }

        var targetUid = uid ?? effectiveUid;
        var entry = OperatingSystem.IsLinux() ? new LinuxPasswdReader(shadowPath: null).FindByUid(checked((int)targetUid)) : null;
        var username = entry?.Username ?? Environment.UserName;
        var home = !string.IsNullOrWhiteSpace(entry?.HomeDirectory)
            ? entry.HomeDirectory
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new AiCliActor(accountId, targetUid, username, home, sudoActive);
    }

    /// <summary>
    /// 解析 CLI 可执行文件绝对路径
    /// </summary>
    /// <param name="binaryName">引擎二进制名</param>
    /// <param name="configuredPath">可选管理员覆写路径</param>
    /// <param name="homeDirectory">Linux 用户主目录</param>
    /// <returns>存在的可执行文件绝对路径或 null</returns>
    private static string? ResolveBinary(string binaryName, string? configuredPath, string? homeDirectory)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            var trimmed = configuredPath.Trim();
            return File.Exists(trimmed) ? trimmed : null;
        }

        var pathVar = AiCliRpcClient.BuildPathVar(homeDirectory);
        foreach (var dir in pathVar.Split(':', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, binaryName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        if (binaryName == "opencode" && !string.IsNullOrWhiteSpace(homeDirectory))
        {
            var installed = Path.Combine(homeDirectory, ".opencode", "bin", binaryName);
            return File.Exists(installed) ? installed : null;
        }
        return null;
    }

    /// <summary>
    /// 返回一定存在且安全的工作目录路径
    /// </summary>
    /// <param name="homeDirectory">用户主目录</param>
    /// <returns>可用目录绝对路径</returns>
    private static string SafeWorkingDirectory(string? homeDirectory) =>
        !string.IsNullOrWhiteSpace(homeDirectory) && Directory.Exists(homeDirectory)
            ? homeDirectory
            : Path.GetTempPath();

    /// <summary>
    /// 校验并规范化可选工作区路径
    /// </summary>
    /// <param name="path">待校验路径</param>
    /// <returns>有效目录绝对路径或 null</returns>
    private static string? NormalizeWorkingDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var full = Path.GetFullPath(path.Trim());
        return Directory.Exists(full) ? full : null;
    }

    /// <summary>
    /// 生成配置集合的稳定摘要
    /// </summary>
    /// <param name="items">配置列表</param>
    /// <returns>SHA-256 十六进制字符串</returns>
    private static string ConfigDigest(AiCliEngineConfigItem[] items)
    {
        var sb = new StringBuilder();
        foreach (var item in items.OrderBy(i => i.Code, StringComparer.Ordinal))
        {
            sb.Append(item.Code).Append('|').Append(item.Enabled).Append('|').Append(item.DisplayName).Append('|').Append(item.ExecutablePath).Append(';');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    /// <summary>
    /// 校验引擎标识合法性
    /// </summary>
    /// <param name="engine">引擎代码</param>
    private static void ValidateEngine(string engine)
    {
        if (!IsEngine(engine))
        {
            throw new ArgumentException("Unsupported CLI engine");
        }
    }

    /// <summary>
    /// 校验扩展类别合法性
    /// </summary>
    /// <param name="kind">扩展类别</param>
    private static void ValidateExtensionKind(string kind)
    {
        if (kind is not ("mcp" or "plugin" or "hook"))
        {
            throw new ArgumentException("Unsupported extension kind");
        }
    }

    /// <summary>
    /// 清理已过期的二次确认票据
    /// </summary>
    /// <param name="now">当前时间</param>
    private void PruneExpiredReviews(DateTimeOffset now)
    {
        foreach (var pair in _reviews)
        {
            if (pair.Value.ExpiresAt <= now)
            {
                _reviews.TryRemove(pair.Key, out _);
            }
        }
    }

    /// <summary>
    /// 表示一条短时余量缓存记录
    /// </summary>
    /// <param name="Status">配额状态快照</param>
    /// <param name="ExpiresAt">缓存过期时刻</param>
    private sealed record CachedQuotaEntry(AiCliEngineQuotaStatusDto Status, DateTimeOffset ExpiresAt);

    /// <summary>
    /// 表示一条短时 CLI 二进制探测缓存记录
    /// </summary>
    /// <param name="Probe">探测结果快照</param>
    /// <param name="ExpiresAt">缓存过期时刻</param>
    private sealed record CachedProbeEntry(AiCliEngineProbeItemDto Probe, DateTimeOffset ExpiresAt);

    /// <summary>
    /// 表示一条扩展变更确认票据
    /// </summary>
    /// <param name="LinuxUid">绑定 Linux UID</param>
    /// <param name="Engine">引擎代码</param>
    /// <param name="Kind">扩展类别</param>
    /// <param name="Name">扩展名称</param>
    /// <param name="Operation">操作名</param>
    /// <param name="ExpiresAt">过期时间</param>
    private sealed record ReviewTicket(
        uint LinuxUid,
        string Engine,
        string Kind,
        string Name,
        string Operation,
        DateTimeOffset ExpiresAt);
}
