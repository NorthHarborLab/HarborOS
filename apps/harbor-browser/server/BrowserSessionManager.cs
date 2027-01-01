using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using Harbor.AppSdk;

namespace Harbor.Browser.Server;

/// <summary>
/// 管理账号私有浏览器单元, 串行处理会话仓装载与封存
/// </summary>
internal sealed partial class BrowserSessionManager : IAsyncDisposable
{
    /// <summary>
    /// 当前应用私有数据与运行模式
    /// </summary>
    private readonly HarborAppRuntime _runtime;

    /// <summary>
    /// 按账号过滤会话仓与授权的私库
    /// </summary>
    private readonly BrowserStore _store;

    /// <summary>
    /// 每次前台调用前显式绑定追踪编号的内核客户端
    /// </summary>
    private readonly IHarborKernelSdkClient _sdk;

    /// <summary>
    /// 管理宿主机隔离单元与桥接目录的客户端
    /// </summary>
    private readonly ISandboxUnitClient _sandboxClient;

    /// <summary>
    /// 仅负责固定容器规格的读取与实例化
    /// </summary>
    private readonly ISelkiesRuntime _selkies;

    /// <summary>
    /// 可选的管道控制器构造器, 输入为单元桥接目录
    /// </summary>
    private readonly Func<string, ICdpSessionController>? _cdpFactory;

    /// <summary>
    /// 可选的出站连接器, 默认使用经校验的套接字连接
    /// </summary>
    private readonly IEgressUpstreamConnector? _egressConnector;

    /// <summary>
    /// 最后一名观看者离开后允许的空闲时长
    /// </summary>
    private readonly TimeSpan _idleTimeout;

    /// <summary>
    /// 所有会话共用的可替换时钟
    /// </summary>
    private readonly Func<DateTimeOffset> _clock;

    /// <summary>
    /// 仅发布已经完成控制器初始化的会话, 查找必须同时匹配账号与编号
    /// </summary>
    private readonly ConcurrentDictionary<(long Account, string Id), Session> _sessions = new();

    /// <summary>
    /// 排斥会话仓启动, 删除和归档, 防止并发覆盖主密钥或已封存数据
    /// </summary>
    private readonly SemaphoreSlim _lifecycle = new(1, 1);

    /// <summary>
    /// 停机开始后拒绝新建单元, 避免清理快照遗漏并发启动
    /// </summary>
    private bool _stopping;

    /// <summary>
    /// 绑定应用级依赖, 仅在明确的模拟沙箱模式下默认使用模拟控制器
    /// </summary>
    /// <param name="runtime">应用私有数据目录与托管模式</param>
    /// <param name="store">浏览器私库</param>
    /// <param name="sdk">内核能力入口</param>
    /// <param name="sandboxClient">隔离单元客户端</param>
    /// <param name="cdpFactory">可选控制器工厂</param>
    /// <param name="egressConnector">可选的代理连接实现</param>
    /// <param name="idleTimeout">无观看者时的空闲期限, 默认五分钟</param>
    /// <param name="clock">可选的统一时间源</param>
    /// <param name="scoutHandler">仅由离线测试宿主注入的传输工厂</param>
    /// <param name="selkies">可选容器运行环境, 默认根据真实宿主类型创建</param>
    public BrowserSessionManager(
        HarborAppRuntime runtime,
        BrowserStore store,
        IHarborKernelSdkClient sdk,
        ISandboxUnitClient sandboxClient,
        Func<string, ICdpSessionController>? cdpFactory = null,
        IEgressUpstreamConnector? egressConnector = null,
        TimeSpan? idleTimeout = null,
        Func<DateTimeOffset>? clock = null,
        Func<HttpMessageHandler>? scoutHandler = null, ISelkiesRuntime? selkies = null)
    {
        _scoutHandler = scoutHandler;
        _runtime = runtime;
        _store = store;
        _sdk = sdk;
        _sandboxClient = sandboxClient;
        _selkies = selkies ?? new SelkiesRuntime(sandboxClient);
        _cdpFactory = cdpFactory;
        _egressConnector = egressConnector;
        _idleTimeout = idleTimeout ?? TimeSpan.FromSeconds(300);
        _clock = clock ?? (static () => DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// 汇总当前账号的配置与活动会话, 不因轮询而延长空闲期限
    /// </summary>
    /// <param name="caller">网关验证的调用方</param>
    /// <param name="english">首次创建默认仓时是否采用英文</param>
    /// <param name="ct">请求取消令牌</param>
    /// <returns>当前账号的工作区与宿主机运行条件</returns>
    public async Task<BrowserStateDto> GetStateAsync(HarborCallerIdentity caller, bool english, CancellationToken ct)
    {
        var account = caller.AccountId;
        var probe = BrowserRuntimeProbe.Probe();
        var profiles = await _store.ListProfilesAsync(account, english, ct);
        var sessions = _sessions.Values.Where(s => s.Profile.AccountId == account)
            .Select(s => s.State).OrderByDescending(s => s.LastActiveAt, StringComparer.Ordinal).ToArray();
        return new BrowserStateDto(profiles, sessions,
            await _store.ListBookmarksAsync(account, ct), await _store.ListActiveIntranetGrantsAsync(account, ct),
            !_sandboxClient.IsRealKernelSandbox || probe.RuntimeAvailable, probe.BrowserBinary,
            !_sandboxClient.IsRealKernelSandbox || probe.XvfbAvailable, (await _store.GetEngineAsync(account, ct)).Engine);
    }

    /// <summary>
    /// 返回指定账号可见的活动会话快照
    /// </summary>
    /// <param name="caller">已验证的前台调用方</param>
    /// <param name="id">会话编号</param>
    /// <returns>当前状态, 跨账号与不存在时统一拒绝</returns>
    public BrowserSessionDto GetSession(HarborCallerIdentity caller, string id) => Find(caller, id).State;

    /// <summary>
    /// 在同一个字典键内核验账号和会话, 禁止回退至其他账号的同名会话
    /// </summary>
    /// <param name="caller">网关身份</param>
    /// <param name="id">会话标识</param>
    /// <returns>当前账号持有的活动会话</returns>
    private Session Find(HarborCallerIdentity caller, string id) =>
        _sessions.TryGetValue((caller.AccountId, id), out var session) ? session : throw MissingSession();

    /// <summary>
    /// 隐藏其他账号的会话存在性
    /// </summary>
    /// <returns>统一的会话缺失错误</returns>
    private static BrowserApiException MissingSession() =>
        new(404, "session_not_found", "未找到指定浏览器会话", "Browser session was not found");

    /// <summary>
    /// 限制会话仓查询与删除的错误信息范围
    /// </summary>
    /// <returns>统一的会话仓缺失错误</returns>
    private static BrowserApiException MissingProfile() =>
        new(404, "profile_not_found", "未找到指定会话仓", "Browser profile was not found");

    /// <summary>
    /// 仅由私库中的规范标识构造归档路径
    /// </summary>
    /// <param name="profile">经过账号校验的会话仓</param>
    /// <returns>账号专属加密文件绝对路径</returns>
    private string VaultPath(StoredBrowserProfile profile) =>
        Path.Combine(_runtime.DataDir, "vaults", profile.AccountId.ToString(CultureInfo.InvariantCulture), profile.Id + ".vault");

    /// <summary>
    /// 在获取生命周期锁后复核会话仓归属, 防止与删除并发
    /// </summary>
    /// <param name="caller">已验证调用方</param>
    /// <param name="request">会话仓与可选初始页面及像素尺寸</param>
    /// <param name="ct">等待或启动取消令牌</param>
    /// <returns>完成管道初始化的浏览器会话</returns>
    public async Task<BrowserSessionDto> StartSessionAsync(
        HarborCallerIdentity caller, BrowserCreateSessionRequest request, CancellationToken ct = default)
    {
        await _lifecycle.WaitAsync(ct);
        try
        {
            var profile = await _store.GetStoredProfileAsync(caller.AccountId, request.ProfileId, ct) ?? throw MissingProfile();
            return (await StartUnitAsync(caller, profile, request, ct)).State;
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// 在生命周期锁内准备私有桥接与代理, 启动失败时回收单元且不覆盖旧归档
    /// </summary>
    /// <param name="caller">提供密钥库与代理追踪上下文的调用方</param>
    /// <param name="profile">已核验归属的会话仓</param>
    /// <param name="request">会话启动配置</param>
    /// <param name="ct">启动取消信号, 不取消失败回收</param>
    /// <param name="scout">可选的临时人工浏览范围</param>
    /// <returns>已注册的会话</returns>
    private async Task<Session> StartUnitAsync(
        HarborCallerIdentity caller, StoredBrowserProfile profile, BrowserCreateSessionRequest request, CancellationToken ct,
        ScoutSource? scout = null)
    {
        if (_stopping)
        {
            throw new BrowserApiException(503, "shutting_down", "浏览器正在停止", "Browser is shutting down");
        }

        if (profile.Kind == "authenticated" && _sessions.Values.Any(s => s.Profile.Id == profile.Id))
        {
            throw new BrowserApiException(409, "profile_in_use", "已登录会话仓正在使用中", "Authenticated profile is already in use");
        }

        var width = Math.Clamp(request.ViewportWidth ?? 1280, 320, 3840);
        var height = Math.Clamp(request.ViewportHeight ?? 720, 240, 2160);
        var url = ValidateUrl(request.InitialUrl, allowBlank: true);
        var unitId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12));
        var id = "ses_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        var scoped = _sdk.WithCallerTrace(caller.TraceId);
        ICdpSessionController? cdp = null;
        EgressProxyServer? proxy = null;
        var template = scout is null ? await ApprovedTemplateAsync(caller.AccountId, scoped, ct) : null;
        var desktop = template is not null;
        var container = desktop ? new SelkiesContainer(_sdk.ProxyDockerAsync, unitId) : null;
        if (desktop)
        {
            width = Math.Clamp(width & ~1, 640, 2560);
            height = Math.Clamp(height & ~1, 480, 1440);
        }
        var starting = false;
        try
        {
            var bridge = (await _sandboxClient.PrepareBridgeAsync(unitId, ct)).BridgeHostPath;
            var probe = BrowserRuntimeProbe.Probe();
            if (!desktop && _sandboxClient.IsRealKernelSandbox && !probe.RuntimeAvailable)
            {
                throw new BrowserApiException(503, "browser_runtime_unavailable",
                    "宿主机缺少浏览器或 Xvfb 运行环境", "Browser or Xvfb runtime is unavailable");
            }

            var directory = Path.Combine(bridge, "profile");
            foreach (var name in new[] { "profile", "downloads", "uploads" })
            {
                var path = Directory.CreateDirectory(Path.Combine(bridge, name));
                if (OperatingSystem.IsLinux() && _sandboxClient.IsRealKernelSandbox)
                {
                    path.UnixFileMode |= UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute;
                }
            }

            if (profile.SealedArchiveName is not null && !File.Exists(VaultPath(profile)))
            {
                throw new BrowserApiException(409, "vault_missing", "会话仓归档缺失", "Profile archive is missing");
            }
            if (profile.Kind == "authenticated" && File.Exists(VaultPath(profile)))
            {
                var key = await ProfileVaultCrypto.GetOrCreateMasterKeyAsync(scoped, ct, allowCreate: false);
                try
                {
                    await ProfileVaultCrypto.UnsealFileToDirectoryAsync(
                        VaultPath(profile), directory, key, caller.AccountId, profile.Id, ct);
                }
                catch (Exception ex) when (ex is CryptographicException or InvalidDataException)
                {
                    throw new BrowserApiException(409, "vault_invalid", "会话仓归档验证失败", "Profile archive verification failed");
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(key);
                }
            }

            proxy = new EgressProxyServer(Path.Combine(bridge, "egress-proxy.sock"), caller.AccountId,
                profile.Id, profile.UpstreamProxyUrl, _store, scoped, _egressConnector, scout);
            proxy.Start();
            if (template is not null && container is not null)
            {
                try
                {
                    await _selkies.StartAsync(container, template, bridge, width, height, ct);
                }
                catch
                {
                    await scoped.WriteAuditAsync(new("host.docker", "browser.start", unitId, "failed"), CancellationToken.None);
                    throw;
                }
                await scoped.WriteAuditAsync(new("host.docker", "browser.start", unitId), ct);
            }
            else
            {
                starting = true;
                await _sandboxClient.StartUnitAsync(new IsolatedUnitStartRequest(
                    unitId, "/bin/bash",
                    ["/sandbox-ro/harbor-browser-sandbox-init.sh", probe.BrowserBinary ?? "/usr/bin/chromium",
                        width.ToString(CultureInfo.InvariantCulture), height.ToString(CultureInfo.InvariantCulture), url],
                    BridgeSubdir: null, ReadOnlyBindSource: BrowserRuntimeProbe.ResolveReadOnlySandboxAssetsDirectory(),
                    Environment: new Dictionary<string, string>
                    {
                        ["DISPLAY"] = ":99", ["HOME"] = "/tmp/browser-home", ["LANG"] = "C.UTF-8",
                        ["XDG_RUNTIME_DIR"] = "/tmp/xdg-runtime",
                    },
                    PrivateNetwork: true, AllowInnerUserNamespaceSandbox: true, PrivateShmSizeMb: 256,
                    MemoryHighMb: 640, MemoryMaxMb: 896, CpuQuotaPercent: 250, TasksMax: 256), ct);
            }

            cdp = _cdpFactory?.Invoke(bridge) ?? (_sandboxClient.IsRealKernelSandbox
                ? new CdpPipeClient(Path.Combine(bridge, "cdp.sock"), desktop)
                : new SimulatedCdpSessionController());
            var session = new Session(id, unitId, profile, bridge, cdp, proxy, width, height, _clock, container);
            using var startup = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (desktop)
            {
                startup.CancelAfter(TimeSpan.FromSeconds(45));
            }
            await cdp.InitializeAsync(width, height, url, session.PublishFrame, session.PublishTabs, startup.Token);
            if (scout is not null)
            {
                ChangeTakeover(session, true, "Harbor Scout Pod");
            }
            else
            {
                session.Update();
            }
            if (!_sessions.TryAdd((caller.AccountId, id), session))
            {
                throw new InvalidOperationException("会话标识冲突");
            }
            return session;
        }
        catch (Exception failure)
        {
            try
            {
                await StopResourcesAsync(cdp, proxy, starting ? unitId : null, container);
            }
            finally
            {
                await _sandboxClient.DeleteUnitAsync(unitId, CancellationToken.None);
            }
            if (desktop && !ct.IsCancellationRequested && failure is not BrowserApiException)
            {
                throw SelkiesContainer.Unavailable();
            }
            throw;
        }
    }

    /// <summary>
    /// 停止管道与网络代理, 即使释放异常也通知宿主机停止写入
    /// </summary>
    /// <param name="cdp">已创建的管道控制器, 可能为空</param>
    /// <param name="proxy">已创建的出站代理, 可能为空</param>
    /// <param name="unitId">已尝试启动的单元编号, 未启动时为空</param>
    /// <param name="container">可选的会话专属容器, 与系统单元互斥</param>
    /// <returns>保留桥接文件供安全封存的停止任务</returns>
    private async Task StopResourcesAsync(ICdpSessionController? cdp, EgressProxyServer? proxy, string? unitId, SelkiesContainer? container)
    {
        try
        {
            if (cdp is not null)
            {
                await cdp.DisposeAsync();
            }
        }
        finally
        {
            try
            {
                if (proxy is not null)
                {
                    await proxy.DisposeAsync();
                }
            }
            finally
            {
                if (container is not null)
                {
                    await container.StopAsync();
                }
                // 回收 Chrome 以 0600 创建的文件后再封存, 容器模式也使用内核准备的桥接目录
                if (unitId is not null)
                {
                    await _sandboxClient.StopUnitAsync(unitId, cleanupBridge: false, CancellationToken.None);
                }
            }
        }
    }

    /// <summary>
    /// 关闭所属会话, 同时到达的关闭请求只会执行一次清理
    /// </summary>
    /// <param name="caller">已验证调用方</param>
    /// <param name="id">会话编号</param>
    /// <param name="ct">仅在进入不可中断的清理前响应取消</param>
    /// <returns>单元销毁完成任务</returns>
    public async Task CloseSessionAsync(HarborCallerIdentity caller, string id, CancellationToken ct = default)
    {
        var session = Find(caller, id);
        await _lifecycle.WaitAsync(ct);
        try
        {
            await CloseLockedAsync(session, false, ct);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// 在生命周期锁内等待操作完成, 先停机再封存并始终清理明文目录
    /// </summary>
    /// <param name="session">已验证的会话</param>
    /// <param name="idleOnly">是否跳过忙碌或仍有人观看的会话</param>
    /// <param name="ct">等待操作锁的取消信号</param>
    /// <returns>关闭任务, 已移除会话不会重复封存</returns>
    private async Task CloseLockedAsync(Session session, bool idleOnly, CancellationToken ct)
    {
        if (!await session.Gate.WaitAsync(idleOnly ? 0 : Timeout.Infinite, ct))
        {
            return;
        }

        try
        {
            var expired = session.Proxy.Scout is { } scope && scope.ExpiresAt <= _store.NowMs();
            if (idleOnly && !expired && (session.HasViewers || _clock() - session.LastActivity < _idleTimeout))
            {
                return;
            }
            var profile = session.Profile;
            if (!_sessions.TryRemove((profile.AccountId, session.Id), out _))
            {
                return;
            }

            session.Closed = true;
            try
            {
                await session.Proxy.DisconnectScoutAsync();
                await session.CloseViewersAsync();
                await StopResourcesAsync(session.Cdp, session.Proxy, session.UnitId, session.Container);
                if (profile.Kind == "authenticated")
                {
                    var vault = VaultPath(profile);
                    var key = await ProfileVaultCrypto.GetOrCreateMasterKeyAsync(_sdk, allowCreate: !File.Exists(vault));
                    try
                    {
                        await ProfileVaultCrypto.SealDirectoryToFileAsync(Path.Combine(session.Bridge, "profile"),
                            vault, key, profile.AccountId, profile.Id);
                        await _store.MarkProfileSealedAsync(profile.AccountId, profile.Id, Path.GetFileName(vault));
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(key);
                    }
                }
            }
            finally
            {
                await _sandboxClient.DeleteUnitAsync(session.UnitId, CancellationToken.None);
            }
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <summary>
    /// 先关闭当前账号下该仓的全部会话, 删除归档和关联授权
    /// </summary>
    /// <param name="caller">经过网关确认的账号</param>
    /// <param name="id">会话仓标识</param>
    /// <param name="ct">获取锁与查询的取消信号</param>
    /// <returns>删除回执, 不存在时返回统一错误</returns>
    public async Task<BrowserDeleteResultDto> DeleteProfileAsync(HarborCallerIdentity caller, string id, CancellationToken ct)
    {
        await _lifecycle.WaitAsync(ct);
        try
        {
            var profile = await _store.GetStoredProfileAsync(caller.AccountId, id, ct) ?? throw MissingProfile();
            foreach (var session in _sessions.Values.Where(s => s.Profile.Id == profile.Id && s.Profile.AccountId == caller.AccountId))
            {
                await CloseLockedAsync(session, false, ct);
            }

            var vault = VaultPath(profile);
            if (File.Exists(vault))
            {
                File.Delete(vault);
            }
            var result = await _store.DeleteProfileAsync(caller.AccountId, profile.Id);
            return new BrowserDeleteResultDto(result.Deleted, profile.Id);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// 扫描无观看者的超时单元并在获得操作锁后复核
    /// </summary>
    /// <param name="ct">本轮扫描取消信号</param>
    /// <returns>空闲会话回收任务</returns>
    public Task ReapIdleSessionsOnceAsync(CancellationToken ct = default) => DrainAsync(true, ct);

    /// <summary>
    /// 禁止新建会话并等待当前全部单元退出
    /// </summary>
    /// <param name="ct">进入停机阶段前的取消令牌</param>
    /// <returns>可重复等待的停机清理任务</returns>
    public Task ShutdownAllAsync(CancellationToken ct = default) => DrainAsync(false, ct);

    /// <summary>
    /// 逐一清理单元, 单个归档异常不会阻断其余会话的销毁
    /// </summary>
    /// <param name="idleOnly">是否仅清理超时会话</param>
    /// <param name="ct">等待进入生命周期锁的取消令牌</param>
    /// <returns>全部尝试后汇总失败原因的清理任务</returns>
    private async Task DrainAsync(bool idleOnly, CancellationToken ct)
    {
        await _lifecycle.WaitAsync(ct);
        try
        {
            _stopping |= !idleOnly;
            List<Exception>? errors = null;
            foreach (var session in _sessions.Values)
            {
                try
                {
                    await CloseLockedAsync(session, idleOnly, idleOnly ? ct : CancellationToken.None);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    (errors ??= []).Add(ex);
                }
            }
            if (errors is not null)
            {
                throw new AggregateException(errors);
            }
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// 宿主释放服务时收回生命周期钩子尚未处理的会话
    /// </summary>
    /// <returns>停止和归档完成任务</returns>
    public ValueTask DisposeAsync() => new(ShutdownAllAsync());
}
