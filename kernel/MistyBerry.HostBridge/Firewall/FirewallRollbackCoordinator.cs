using System.Collections.Frozen;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.HostBridge.Firewall;

/// <summary>
/// 定义防火墙协调器读写宿主机内核规则表的底层命令执行后端接口以便特权生产运行与确定性单元测试隔离
/// </summary>
public interface IFirewallCommandBackend
{
    /// <summary>
    /// 检测当前宿主机是否安装了可用的 iptables-save 与 iptables-restore 工具
    /// </summary>
    /// <returns>满足条件时返回 true, 否则返回 false</returns>
    bool IsAvailable();

    /// <summary>
    /// 获取当前进程是否具备操作内核 netfilter 规则表的特权权限
    /// </summary>
    /// <returns>具备权限时返回 true, 否则返回 false</returns>
    bool HasPrivilege();

    /// <summary>
    /// 读取宿主机当前生效的完整带计数器 iptables-save -c 快照文本
    /// </summary>
    /// <param name="cancellationToken">用于取消异步操作的令牌</param>
    /// <returns>完整的 iptables-save 文本</returns>
    Task<string> SaveCurrentRulesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 执行 iptables-restore --test 语法与内核模块兼容性预检而不改动当前活动规则
    /// </summary>
    /// <param name="restorePayload">待预检的完整快照文本</param>
    /// <param name="cancellationToken">用于取消异步操作的令牌</param>
    /// <returns>预检结果, Success 为 false 时包含详细语法错误</returns>
    Task<HostOperationResult> TestRestoreAsync(string restorePayload, CancellationToken cancellationToken = default);

    /// <summary>
    /// 原子调用 iptables-restore 加载整份多表规则快照
    /// </summary>
    /// <param name="restorePayload">待应用的完整快照文本</param>
    /// <param name="cancellationToken">用于取消异步操作的令牌</param>
    /// <returns>加载结果</returns>
    Task<HostOperationResult> ApplyRestoreAsync(string restorePayload, CancellationToken cancellationToken = default);
}

/// <summary>
/// 调用宿主机真实 /usr/sbin/iptables-save 与 /usr/sbin/iptables-restore 的原生命令后端实现
/// </summary>
public sealed class ProcessFirewallCommandBackend : IFirewallCommandBackend
{
    /// <summary>
    /// 定义执行 iptables 命令时使用的净化 UTF8 环境变量映射
    /// </summary>
    private static readonly FrozenDictionary<string, string> CommandEnvironment =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["LC_ALL"] = "C.UTF-8",
        }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>
    /// 保存单次 iptables 命令超时时间
    /// </summary>
    private readonly TimeSpan _timeout;

    /// <summary>
    /// 初始化原生进程防火墙命令后端实例
    /// </summary>
    /// <param name="operationTimeoutMs">单次 iptables 命令超时毫秒数</param>
    public ProcessFirewallCommandBackend(int operationTimeoutMs = 30000)
    {
        _timeout = TimeSpan.FromMilliseconds(Math.Clamp(operationTimeoutMs, 2000, 60000));
    }

    /// <summary>
    /// 检测宿主机是否存在 iptables-save 与 iptables-restore 可执行文件
    /// </summary>
    /// <returns>满足条件时返回 true, 否则返回 false</returns>
    public bool IsAvailable()
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        return (File.Exists("/usr/sbin/iptables-save") || File.Exists("/sbin/iptables-save"))
               && (File.Exists("/usr/sbin/iptables-restore") || File.Exists("/sbin/iptables-restore"));
    }

    /// <summary>
    /// 判断当前进程有效 UID 是否为 root 0
    /// </summary>
    /// <returns>有效 UID 为 0 时返回 true, 否则返回 false</returns>
    public bool HasPrivilege() => OperatingSystem.IsLinux() && LinuxPeerCredentials.GetCurrentEffectiveUid() == 0;

    /// <summary>
    /// 调用 iptables-save -c 导出当前内核全部表与包字节计数快照
    /// </summary>
    /// <param name="cancellationToken">用于取消异步操作的令牌</param>
    /// <returns>导出的快照全文</returns>
    public async Task<string> SaveCurrentRulesAsync(CancellationToken cancellationToken = default)
    {
        EnsureRootAndAvailable();
        var binary = ResolveBinary("iptables-save");
        var (exitCode, stdOut, stdErr) = await RunAsync(binary, ["-c"], stdinText: null, cancellationToken)
            .ConfigureAwait(false);
        if (exitCode != 0)
        {
            throw new HostBridgeException(
                500,
                "iptables_save_failed",
                string.IsNullOrWhiteSpace(stdErr) ? $"iptables-save exited with code {exitCode}" : stdErr.Trim());
        }

        return stdOut;
    }

    /// <summary>
    /// 调用 iptables-restore --test 对目标规则文本执行无副作用语法预检
    /// </summary>
    /// <param name="restorePayload">待预检快照文本</param>
    /// <param name="cancellationToken">用于取消异步操作的令牌</param>
    /// <returns>结构化预检结果</returns>
    public async Task<HostOperationResult> TestRestoreAsync(
        string restorePayload,
        CancellationToken cancellationToken = default)
    {
        EnsureRootAndAvailable();
        var binary = ResolveBinary("iptables-restore");
        var (exitCode, stdOut, stdErr) = await RunAsync(binary, ["--test"], restorePayload, cancellationToken)
            .ConfigureAwait(false);
        if (exitCode != 0)
        {
            var detail = !string.IsNullOrWhiteSpace(stdErr) ? stdErr.Trim() : stdOut.Trim();
            return HostOperationResult.Fail(
                "firewall_syntax_invalid",
                string.IsNullOrEmpty(detail) ? $"iptables-restore --test failed ({exitCode})" : detail);
        }

        return HostOperationResult.Ok();
    }

    /// <summary>
    /// 调用 iptables-restore 将快照文本通过标准输入原子刷入内核 netfilter 表
    /// </summary>
    /// <param name="restorePayload">待应用快照文本</param>
    /// <param name="cancellationToken">用于取消异步操作的令牌</param>
    /// <returns>结构化执行结果</returns>
    public async Task<HostOperationResult> ApplyRestoreAsync(
        string restorePayload,
        CancellationToken cancellationToken = default)
    {
        EnsureRootAndAvailable();
        var binary = ResolveBinary("iptables-restore");
        var (exitCode, stdOut, stdErr) = await RunAsync(binary, [], restorePayload, cancellationToken)
            .ConfigureAwait(false);
        if (exitCode != 0)
        {
            var detail = !string.IsNullOrWhiteSpace(stdErr) ? stdErr.Trim() : stdOut.Trim();
            return HostOperationResult.Fail(
                "firewall_restore_failed",
                string.IsNullOrEmpty(detail) ? $"iptables-restore failed ({exitCode})" : detail);
        }

        return HostOperationResult.Ok();
    }

    /// <summary>
    /// 校验当前宿主机具备 iptables 工具且运行于 root 特权守护进程内
    /// </summary>
    private void EnsureRootAndAvailable()
    {
        if (!IsAvailable())
        {
            throw new HostBridgeException(501, "firewall_backend_unavailable", "当前宿主机未安装 iptables-save 或 iptables-restore");
        }

        if (!HasPrivilege())
        {
            throw new HostBridgeException(
                503,
                "host_agent_required",
                "读取或变更宿主机内核 iptables 防火墙需要启动 root 特权守护进程 MistyBerry.HostAgent");
        }
    }

    /// <summary>
    /// 解析 /usr/sbin 或 /sbin 下的命令绝对路径
    /// </summary>
    /// <param name="name">二进制名称</param>
    /// <returns>可执行文件绝对路径</returns>
    private static string ResolveBinary(string name)
    {
        var usrSbin = $"/usr/sbin/{name}";
        if (File.Exists(usrSbin))
        {
            return usrSbin;
        }

        var sbin = $"/sbin/{name}";
        return File.Exists(sbin) ? sbin : name;
    }

    /// <summary>
    /// 启动隔离环境的外部 iptables 子进程并传输可选标准输入文本
    /// </summary>
    /// <param name="fileName">命令路径</param>
    /// <param name="args">参数列表</param>
    /// <param name="stdinText">可选标准输入文本</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>退出码与标准输出及错误元组</returns>
    private async Task<(int ExitCode, string StdOut, string StdErr)> RunAsync(
        string fileName,
        IReadOnlyList<string> args,
        string? stdinText,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = stdinText is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        HostEnvironmentSanitizer.Sanitize(psi, CommandEnvironment);
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = psi };
        try
        {
            if (!process.Start())
            {
                return (-1, string.Empty, $"Failed to start {fileName}");
            }
        }
        catch (Win32Exception ex)
        {
            return (-1, string.Empty, ex.Message);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_timeout);
        try
        {
            if (stdinText is not null)
            {
                var utf8Bytes = Encoding.UTF8.GetBytes(stdinText);
                await process.StandardInput.BaseStream.WriteAsync(utf8Bytes, timeoutCts.Token).ConfigureAwait(false);
                await process.StandardInput.BaseStream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);
                process.StandardInput.Close();
            }

            var outTask = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            var errTask = process.StandardError.ReadToEndAsync(timeoutCts.Token);
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            return (process.ExitCode, await outTask.ConfigureAwait(false), await errTask.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
            }

            cancellationToken.ThrowIfCancellationRequested();
            return (-1, string.Empty, $"{fileName} timed out");
        }
    }
}

/// <summary>
/// 驻留于 mistyberry-host-agent root 守护进程内, 负责执行语法预检, 内存备份快照, 原子应用与 30 秒死人开关超时自动回滚的防火墙协调器
/// </summary>
public sealed class FirewallRollbackCoordinator : IAsyncDisposable, IDisposable
{
    /// <summary>
    /// 定义默认未确认自动回滚超时秒数常量 30 秒
    /// </summary>
    public const int DefaultRollbackTimeoutSeconds = 30;

    /// <summary>
    /// 保存底层 iptables 命令执行后端
    /// </summary>
    private readonly IFirewallCommandBackend _backend;

    /// <summary>
    /// 保存时钟提供程序用于倒计时计算与超时定时器驱动
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// 保存可选覆盖的超时时长用于毫秒级自动化单元测试
    /// </summary>
    private readonly TimeSpan? _overrideRollbackDelay;

    /// <summary>
    /// 保存可选固定的 SSH 端口覆盖集合用于离线单元测试
    /// </summary>
    private readonly IReadOnlyList<int>? _overrideSshPorts;

    /// <summary>
    /// 保存串行化规则读取, 应用, 确认与回滚动作的异步信号量
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// 保存当前处于待确认倒计时窗口内的内存备份会话
    /// </summary>
    private PendingRollbackSession? _pending;

    /// <summary>
    /// 保存最近一次发生死人开关超时自动回滚的 UTC 时间
    /// </summary>
    private DateTimeOffset? _lastAutoRollbackAtUtc;

    /// <summary>
    /// 保存协调器是否已释放的原子标记
    /// </summary>
    private int _disposed;

    /// <summary>
    /// 初始化防火墙变更与 30 秒死人开关自动回滚协调器实例
    /// </summary>
    /// <param name="backend">可选自定义 iptables 命令执行后端</param>
    /// <param name="timeProvider">可选时钟提供程序</param>
    /// <param name="overrideRollbackDelay">可选覆盖回滚等待时长以便快速测试</param>
    /// <param name="overrideSshPorts">可选指定探测到的 SSH 监听端口集合</param>
    public FirewallRollbackCoordinator(
        IFirewallCommandBackend? backend = null,
        TimeProvider? timeProvider = null,
        TimeSpan? overrideRollbackDelay = null,
        IReadOnlyList<int>? overrideSshPorts = null)
    {
        _backend = backend ?? new ProcessFirewallCommandBackend();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _overrideRollbackDelay = overrideRollbackDelay;
        _overrideSshPorts = overrideSshPorts;
    }

    /// <summary>
    /// 读取并解析宿主机当前生效的 iptables 状态及待确认回滚倒计时信息
    /// </summary>
    /// <param name="hostAgentConnected">当前调用是否经由特权守护进程完成</param>
    /// <param name="cancellationToken">用于取消异步操作的令牌</param>
    /// <returns>宿主机防火墙完整状态快照</returns>
    public async Task<HostFirewallState> GetStateAsync(
        bool hostAgentConnected = true,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var sshPorts = _overrideSshPorts ?? HostIptablesEngine.DetectListeningSshPorts();
        if (!_backend.IsAvailable() || !_backend.HasPrivilege())
        {
            return HostIptablesEngine.BuildStateView(
                HostIptablesEngine.ParseSaveOutput(null),
                available: _backend.IsAvailable(),
                hostAgentConnected: hostAgentConnected && _backend.HasPrivilege(),
                detectedSshPorts: sshPorts,
                pendingRollback: new HostFirewallPendingRollback(Active: false),
                lastAutoRollbackAtUtc: _lastAutoRollbackAtUtc);
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await CaptureCurrentStateLockedAsync(hostAgentConnected, sshPorts, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 基于当前宿主机快照编译变更请求, 执行防自锁死校验并在具备特权时运行 iptables-restore --test 语法预检
    /// </summary>
    /// <param name="request">防火墙变更预览请求</param>
    /// <param name="cancellationToken">用于取消异步操作的令牌</param>
    /// <returns>结构化预览结果</returns>
    public async Task<HostFirewallPreviewResult> PreviewAsync(
        HostFirewallChangeSetRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var sshPorts = _overrideSshPorts ?? HostIptablesEngine.DetectListeningSshPorts();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_backend.IsAvailable() || !_backend.HasPrivilege())
            {
                return HostIptablesEngine.CompileAndValidateChangeSet(
                    HostIptablesEngine.ParseSaveOutput(null),
                    request,
                    sshPorts);
            }

            var rawSnapshot = await _backend.SaveCurrentRulesAsync(cancellationToken).ConfigureAwait(false);
            var baselineDoc = HostIptablesEngine.ParseSaveOutput(rawSnapshot);
            var compiled = HostIptablesEngine.CompileAndValidateChangeSet(baselineDoc, request, sshPorts);

            var testResult = await _backend.TestRestoreAsync(compiled.CompiledRestoreText, cancellationToken)
                .ConfigureAwait(false);
            if (!testResult.Success)
            {
                var warnings = compiled.Warnings.ToList();
                warnings.Add(testResult.Message ?? "iptables-restore --test 语法预检未通过");
                return compiled with
                {
                    Valid = false,
                    Warnings = warnings,
                };
            }

            return compiled;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 执行防自锁死校验与语法预检, 备份当前内存快照, 原子应用新规则并启动独立 30 秒后台自动回滚计时器
    /// </summary>
    /// <param name="request">防火墙变更应用请求</param>
    /// <param name="hostAgentConnected">是否经由特权守护进程连接</param>
    /// <param name="cancellationToken">用于取消异步操作的令牌</param>
    /// <returns>包含一次性确认令牌与截止时间的应用结果</returns>
    public async Task<HostFirewallApplyResult> ApplyAsync(
        HostFirewallChangeSetRequest request,
        bool hostAgentConnected = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var sshPorts = _overrideSshPorts ?? HostIptablesEngine.DetectListeningSshPorts();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_pending is not null)
            {
                throw new HostBridgeException(
                    409,
                    "firewall_confirmation_pending",
                    "当前已有尚未确认的防火墙变更正在倒计时, 请先确认或立即回滚后再提交新变更");
            }

            // 1. 导出当前完好运行的 iptables-save 内存备份快照
            var backupSnapshot = await _backend.SaveCurrentRulesAsync(cancellationToken).ConfigureAwait(false);
            var baselineDoc = HostIptablesEngine.ParseSaveOutput(backupSnapshot);

            // 2. 无损编译并强制执行防自锁死校验
            var preview = HostIptablesEngine.CompileAndValidateChangeSet(baselineDoc, request, sshPorts);
            if (!preview.AntiLockoutPassed)
            {
                throw new HostBridgeException(
                    400,
                    "firewall_anti_lockout_blocked",
                    string.Join("; ", preview.LockoutViolations));
            }

            // 3. 先执行 iptables-restore --test 无副作用语法预检
            var testResult = await _backend.TestRestoreAsync(preview.CompiledRestoreText, cancellationToken)
                .ConfigureAwait(false);
            if (!testResult.Success)
            {
                throw new HostBridgeException(
                    400,
                    testResult.ErrorCode ?? "firewall_syntax_invalid",
                    testResult.Message ?? "iptables-restore --test 语法预检失败");
            }

            // 4. 原子调用 iptables-restore 切换规则
            var applyResult = await _backend.ApplyRestoreAsync(preview.CompiledRestoreText, cancellationToken)
                .ConfigureAwait(false);
            if (!applyResult.Success)
            {
                _ = await _backend.ApplyRestoreAsync(backupSnapshot, CancellationToken.None).ConfigureAwait(false);
                throw new HostBridgeException(
                    500,
                    applyResult.ErrorCode ?? "firewall_apply_failed",
                    applyResult.Message ?? "原子加载新防火墙规则失败, 已恢复原快照");
            }

            // 5. 生成高熵 rollbackToken 并启动独立于调用连接的后台死人开关回滚定时器
            var timeoutSeconds = Math.Clamp(
                request.RollbackTimeoutSeconds <= 0 ? DefaultRollbackTimeoutSeconds : request.RollbackTimeoutSeconds,
                5,
                120);
            var delay = _overrideRollbackDelay ?? TimeSpan.FromSeconds(timeoutSeconds);
            var appliedAt = _timeProvider.GetUtcNow();
            var expiresAt = appliedAt.Add(delay);
            var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

            var timerCts = new CancellationTokenSource();
            var session = new PendingRollbackSession(token, backupSnapshot, appliedAt, expiresAt, timerCts);
            _pending = session;
            session.TimerTask = Task.Run(() => RunDeadManSwitchTimerAsync(session, delay), CancellationToken.None);

            var currentState = await CaptureCurrentStateLockedAsync(hostAgentConnected, sshPorts, cancellationToken)
                .ConfigureAwait(false);

            return new HostFirewallApplyResult(
                Applied: true,
                RollbackToken: token,
                AppliedAtUtc: appliedAt,
                ExpiresAtUtc: expiresAt,
                TimeoutSeconds: (int)Math.Ceiling(delay.TotalSeconds),
                State: currentState);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 在倒计时窗口内校验匹配的一次性 rollbackToken, 取消自动回滚定时器并正式固化当前防火墙变更
    /// </summary>
    /// <param name="rollbackToken">Apply 返回的确认令牌</param>
    /// <param name="hostAgentConnected">是否经由特权守护进程连接</param>
    /// <param name="cancellationToken">用于取消异步操作的令牌</param>
    /// <returns>确认后的最新防火墙状态结果</returns>
    public async Task<HostFirewallRollbackActionResult> ConfirmAsync(
        string rollbackToken,
        bool hostAgentConnected = true,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (string.IsNullOrWhiteSpace(rollbackToken))
        {
            throw new HostBridgeException(400, "firewall_token_required", "确认防火墙变更必须提供有效的 rollbackToken");
        }

        var trimmedToken = rollbackToken.Trim();
        var sshPorts = _overrideSshPorts ?? HostIptablesEngine.DetectListeningSshPorts();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_pending is null)
            {
                throw new HostBridgeException(
                    409,
                    "firewall_no_pending_confirmation",
                    "当前没有待确认的防火墙变更或变更已因超时自动回滚");
            }

            if (!CryptographicEquals(_pending.RollbackToken, trimmedToken))
            {
                throw new HostBridgeException(
                    400,
                    "firewall_rollback_token_mismatch",
                    "提交的防火墙确认令牌与当前待确认变更不匹配");
            }

            var confirmedSession = _pending;
            _pending = null;
            await confirmedSession.CancelTimerAsync().ConfigureAwait(false);

            var now = _timeProvider.GetUtcNow();
            var state = await CaptureCurrentStateLockedAsync(hostAgentConnected, sshPorts, cancellationToken)
                .ConfigureAwait(false);

            return new HostFirewallRollbackActionResult(
                Success: true,
                Status: "confirmed",
                TimestampUtc: now,
                State: state);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 立即取消待确认定时器并调用 iptables-restore 原子恢复变更前的内存备份快照
    /// </summary>
    /// <param name="rollbackToken">可选校验令牌, 传空时直接回滚当前挂起变更</param>
    /// <param name="hostAgentConnected">是否经由特权守护进程连接</param>
    /// <param name="cancellationToken">用于取消异步操作的令牌</param>
    /// <returns>回滚完成后的最新防火墙状态结果</returns>
    public async Task<HostFirewallRollbackActionResult> RollbackAsync(
        string? rollbackToken = null,
        bool hostAgentConnected = true,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var sshPorts = _overrideSshPorts ?? HostIptablesEngine.DetectListeningSshPorts();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_pending is null)
            {
                throw new HostBridgeException(
                    409,
                    "firewall_no_pending_rollback",
                    "当前没有处于待确认窗口的可回滚防火墙快照");
            }

            if (!string.IsNullOrWhiteSpace(rollbackToken)
                && !CryptographicEquals(_pending.RollbackToken, rollbackToken.Trim()))
            {
                throw new HostBridgeException(
                    400,
                    "firewall_rollback_token_mismatch",
                    "提交的回滚令牌与当前挂起的防火墙变更不匹配");
            }

            var sessionToRestore = _pending;
            _pending = null;
            await sessionToRestore.CancelTimerAsync().ConfigureAwait(false);

            var restoreResult = await _backend.ApplyRestoreAsync(sessionToRestore.BackupSnapshot, cancellationToken)
                .ConfigureAwait(false);
            if (!restoreResult.Success)
            {
                throw new HostBridgeException(
                    500,
                    restoreResult.ErrorCode ?? "firewall_rollback_failed",
                    restoreResult.Message ?? "执行手动防火墙快照回滚失败");
            }

            var now = _timeProvider.GetUtcNow();
            var state = await CaptureCurrentStateLockedAsync(hostAgentConnected, sshPorts, cancellationToken)
                .ConfigureAwait(false);

            return new HostFirewallRollbackActionResult(
                Success: true,
                Status: "rolled_back",
                TimestampUtc: now,
                State: state);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 释放协调器并在守护进程退出时若仍存在未确认的防火墙变更则安全恢复备份快照防止永久锁死
    /// </summary>
    /// <returns>表示异步清理完成的值任务</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        PendingRollbackSession? unconfirmed;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            unconfirmed = _pending;
            _pending = null;
        }
        finally
        {
            _gate.Release();
        }

        if (unconfirmed is not null)
        {
            await unconfirmed.CancelTimerAsync().ConfigureAwait(false);
            try
            {
                _ = await _backend.ApplyRestoreAsync(unconfirmed.BackupSnapshot, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
        }

        _gate.Dispose();
    }

    /// <summary>
    /// 同步释放协调器资源并在仍存在未确认防火墙变更时尽力回滚旧快照以兼容同步容器释放
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        PendingRollbackSession? unconfirmed;
        _gate.Wait();
        try
        {
            unconfirmed = _pending;
            _pending = null;
        }
        finally
        {
            _gate.Release();
        }

        if (unconfirmed is not null)
        {
            try
            {
                unconfirmed.TimerCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            unconfirmed.DisposeTimerOnly();
            try
            {
                _ = _backend.ApplyRestoreAsync(unconfirmed.BackupSnapshot, CancellationToken.None)
                    .GetAwaiter()
                    .GetResult();
            }
            catch (Exception)
            {
            }
        }

        _gate.Dispose();
    }

    /// <summary>
    /// 在后台等待超时窗口结束并在仍未收到确认时自动调用 iptables-restore 恢复旧快照
    /// </summary>
    /// <param name="session">关联的待确认备份会话</param>
    /// <param name="delay">倒计时时长</param>
    /// <returns>后台死人开关任务</returns>
    private async Task RunDeadManSwitchTimerAsync(PendingRollbackSession session, TimeSpan delay)
    {
        try
        {
            await Task.Delay(delay, _timeProvider, session.TimerCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        try
        {
            await _gate.WaitAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            if (!ReferenceEquals(_pending, session))
            {
                return;
            }

            _pending = null;
            _ = await _backend.ApplyRestoreAsync(session.BackupSnapshot, CancellationToken.None).ConfigureAwait(false);
            _lastAutoRollbackAtUtc = _timeProvider.GetUtcNow();
        }
        catch (Exception)
        {
        }
        finally
        {
            session.DisposeTimerOnly();
            try
            {
                _gate.Release();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    /// <summary>
    /// 在已持有协调器互斥锁的前提下抓取当前规则并拼装带倒计时信息的 HostFirewallState
    /// </summary>
    /// <param name="hostAgentConnected">守护进程在线状态</param>
    /// <param name="sshPorts">探测到的 SSH 端口列表</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>当前防火墙状态视图</returns>
    private async Task<HostFirewallState> CaptureCurrentStateLockedAsync(
        bool hostAgentConnected,
        IReadOnlyList<int> sshPorts,
        CancellationToken cancellationToken)
    {
        var raw = await _backend.SaveCurrentRulesAsync(cancellationToken).ConfigureAwait(false);
        var doc = HostIptablesEngine.ParseSaveOutput(raw);
        var pendingView = BuildPendingViewLocked();
        return HostIptablesEngine.BuildStateView(
            doc,
            available: true,
            hostAgentConnected: hostAgentConnected,
            detectedSshPorts: sshPorts,
            pendingRollback: pendingView,
            lastAutoRollbackAtUtc: _lastAutoRollbackAtUtc);
    }

    /// <summary>
    /// 构造当前待确认会话的剩余秒数倒计时快照
    /// </summary>
    /// <returns>待确认倒计时状态对象</returns>
    private HostFirewallPendingRollback BuildPendingViewLocked()
    {
        if (_pending is null)
        {
            return new HostFirewallPendingRollback(Active: false);
        }

        var now = _timeProvider.GetUtcNow();
        var remaining = (int)Math.Max(0, Math.Ceiling((_pending.ExpiresAtUtc - now).TotalSeconds));
        return new HostFirewallPendingRollback(
            Active: true,
            AppliedAtUtc: _pending.AppliedAtUtc,
            ExpiresAtUtc: _pending.ExpiresAtUtc,
            RemainingSeconds: remaining);
    }

    /// <summary>
    /// 以固定时间复杂度比较两个 ASCII 令牌字符串防止时序侧信道探测
    /// </summary>
    /// <param name="left">左侧令牌</param>
    /// <param name="right">右侧令牌</param>
    /// <returns>完全相等时返回 true</returns>
    private static bool CryptographicEquals(string left, string right)
    {
        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);
        return CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }

    /// <summary>
    /// 保存单次未确认防火墙变更的旧快照文本, 令牌与后台计时器取消句柄
    /// </summary>
    /// <param name="rollbackToken">随机确认令牌</param>
    /// <param name="backupSnapshot">变更前的完整 iptables-save 备份文本</param>
    /// <param name="appliedAtUtc">应用时间</param>
    /// <param name="expiresAtUtc">超时回滚时间</param>
    /// <param name="timerCts">后台定时器取消令牌源</param>
    private sealed class PendingRollbackSession(
        string rollbackToken,
        string backupSnapshot,
        DateTimeOffset appliedAtUtc,
        DateTimeOffset expiresAtUtc,
        CancellationTokenSource timerCts)
    {
        /// <summary>
        /// 获取一次性确认与回滚令牌
        /// </summary>
        public string RollbackToken { get; } = rollbackToken;

        /// <summary>
        /// 获取变更前备份的完整 iptables-save 快照
        /// </summary>
        public string BackupSnapshot { get; } = backupSnapshot;

        /// <summary>
        /// 获取规则应用的 UTC 时间
        /// </summary>
        public DateTimeOffset AppliedAtUtc { get; } = appliedAtUtc;

        /// <summary>
        /// 获取自动回滚截止 UTC 时间
        /// </summary>
        public DateTimeOffset ExpiresAtUtc { get; } = expiresAtUtc;

        /// <summary>
        /// 获取定时器取消源
        /// </summary>
        public CancellationTokenSource TimerCts { get; } = timerCts;

        /// <summary>
        /// 获取或设置后台计时任务引用
        /// </summary>
        public Task? TimerTask { get; set; }

        /// <summary>
        /// 取消后台定时器并等待计时协程退出后释放取消源
        /// </summary>
        /// <returns>异步取消任务</returns>
        public async Task CancelTimerAsync()
        {
            try
            {
                await TimerCts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
            }

            if (TimerTask is not null)
            {
                try
                {
                    await TimerTask.ConfigureAwait(false);
                }
                catch (Exception)
                {
                }
            }

            DisposeTimerOnly();
        }

        /// <summary>
        /// 仅释放定时器取消令牌源实例
        /// </summary>
        public void DisposeTimerOnly()
        {
            try
            {
                TimerCts.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }
}
