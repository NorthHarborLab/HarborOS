using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.HostBridge.Network;

/// <summary>
/// 驻留于特权守护进程内, 统一协调宿主机网络快照采样, 防自锁死拦截, 4 类持久化后端写入, WireGuard 组网与 30 秒死人开关超时自动回滚
/// </summary>
public sealed class HostNetworkRollbackCoordinator : IAsyncDisposable, IDisposable
{
    /// <summary>
    /// 定义未确认网络变更自动回滚的默认窗口秒数常量 30 秒
    /// </summary>
    public const int DefaultRollbackTimeoutSeconds = 30;

    /// <summary>
    /// 保存宿主机文件系统与命令执行环境
    /// </summary>
    private readonly IHostNetworkEnvironment _env;

    /// <summary>
    /// 保存时钟提供程序用于倒计时计算与单元测试时间推进
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// 保存可选覆盖回滚等待时长以便毫秒级自动化单元测试验证超时回滚
    /// </summary>
    private readonly TimeSpan? _overrideRollbackDelay;

    /// <summary>
    /// 保存宿主机网络状态检查器
    /// </summary>
    private readonly HostNetworkInspector _inspector;

    /// <summary>
    /// 保存 4 类 Linux 网络持久化后端适配器
    /// </summary>
    private readonly HostNetworkPersistenceAdapter _persistenceAdapter;

    /// <summary>
    /// 保存 WireGuard 虚拟网卡与策略路由管理器
    /// </summary>
    private readonly HostWireGuardManager _wireGuardManager;

    /// <summary>
    /// 保存受控网络连通诊断器
    /// </summary>
    private readonly HostNetworkDiagnoser _diagnoser;

    /// <summary>
    /// 保存串行化网络采样, 变更应用, 确认与回滚动作的异步互斥信号量
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// 保存当前处于待确认倒计时窗口内的挂起回滚会话
    /// </summary>
    private PendingNetworkRollbackSession? _pending;

    /// <summary>
    /// 保存协调器是否已释放的原子标记
    /// </summary>
    private int _disposed;

    /// <summary>
    /// 初始化宿主机网络配置与 30 秒死人开关防失联回滚协调器实例
    /// </summary>
    /// <param name="environment">可选注入的文件系统与命令执行环境, 默认为真实 Linux 环境</param>
    /// <param name="timeProvider">可选时钟提供程序, 默认为系统时钟</param>
    /// <param name="overrideRollbackDelay">可选覆盖回滚倒计时时长以便快速单元测试</param>
    public HostNetworkRollbackCoordinator(
        IHostNetworkEnvironment? environment = null,
        TimeProvider? timeProvider = null,
        TimeSpan? overrideRollbackDelay = null)
    {
        _env = environment ?? new LinuxHostNetworkEnvironment();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _overrideRollbackDelay = overrideRollbackDelay;
        _inspector = new HostNetworkInspector(_env, _timeProvider);
        _persistenceAdapter = new HostNetworkPersistenceAdapter(_env);
        _wireGuardManager = new HostWireGuardManager(_env);
        _diagnoser = new HostNetworkDiagnoser(_env);
    }

    /// <summary>
    /// 采样宿主机当前完整网络接口, 路由表, DNS, 持久化后端及挂起回滚倒计时快照
    /// </summary>
    /// <param name="query">可选客户端 IP 与管理端口上下文</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>宿主机完整网络快照</returns>
    public async Task<HostNetSnapshot> GetSnapshotAsync(
        HostNetSnapshotQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await CaptureSnapshotLockedAsync(query, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 执行防自锁死预检, 备份原持久化文件与运行时快照, 应用物理网卡配置并按需启动 30 秒自动回滚定时器
    /// </summary>
    /// <param name="request">物理网卡配置变更请求</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>包含最新快照与可选回滚令牌的应用结果</returns>
    public async Task<HostNetApplyResult> ApplyNicAsync(
        HostNetNicApplyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var targetName = HostNetworkValidation.ValidateInterfaceName(request.InterfaceName);
        var query = new HostNetSnapshotQuery(request.ClientIp, request.ManagementPorts);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureNoPendingConfirmationLocked();
            var baseline = await CaptureSnapshotLockedAsync(query, cancellationToken).ConfigureAwait(false);

            var targetIface = baseline.Interfaces.FirstOrDefault(
                i => string.Equals(i.Name, targetName, StringComparison.Ordinal));
            if (targetIface is null)
            {
                throw new HostBridgeException(404, "interface_not_found", $"宿主机不存在网卡 {targetName}");
            }

            if (targetIface.Kind is "loopback" or "wireguard")
            {
                throw new HostBridgeException(
                    400,
                    "nic_invalid_kind",
                    $"接口 {targetName} 类型为 {targetIface.Kind}, 不支持作为物理网卡配置持久化后端");
            }

            EnforceAntiLockoutForNicApply(request, targetIface, baseline);

            var checkpoint = await _persistenceAdapter.ApplyNicConfigurationAsync(
                    request,
                    targetIface,
                    baseline.PrimaryPersistenceBackend,
                    cancellationToken)
                .ConfigureAwait(false);

            HostNetPendingRollback? pendingView = null;
            if (request.RequireConfirm)
            {
                pendingView = StartRollbackTimerLocked(
                    checkpoint,
                    reason: $"nic.apply:{targetName}",
                    requestedTimeoutSec: request.RollbackTimeoutSeconds);
            }

            var updatedSnapshot = await CaptureSnapshotLockedAsync(query, cancellationToken).ConfigureAwait(false);
            return new HostNetApplyResult(updatedSnapshot, pendingView);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 在 30 秒倒计时窗口内校验匹配的确认令牌, 取消自动回滚定时器并固化当前网络变更
    /// </summary>
    /// <param name="payload">包含确认令牌的载荷</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>确认后的最新宿主机网络快照结果</returns>
    public async Task<HostNetApplyResult> ConfirmRollbackAsync(
        HostNetRollbackTokenPayload payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (string.IsNullOrWhiteSpace(payload.RollbackToken))
        {
            throw new HostBridgeException(400, "network_rollback_token_required", "确认保留网络变更必须提供有效的 rollbackToken");
        }

        var trimmedToken = payload.RollbackToken.Trim();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_pending is null)
            {
                throw new HostBridgeException(
                    409,
                    "network_no_pending_rollback",
                    "当前没有待确认的网络变更或变更已因超时自动回滚");
            }

            if (!ConstantTimeEquals(_pending.RollbackToken, trimmedToken))
            {
                throw new HostBridgeException(
                    400,
                    "network_rollback_token_mismatch",
                    "提交的网络确认令牌与当前挂起变更不匹配");
            }

            var confirmed = _pending;
            _pending = null;
            await confirmed.CancelTimerAsync().ConfigureAwait(false);

            var snapshot = await CaptureSnapshotLockedAsync(query: null, cancellationToken).ConfigureAwait(false);
            return new HostNetApplyResult(snapshot, PendingRollback: null);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 立即取消倒计时定时器并执行持久化配置文件与内核运行时状态的完整回滚恢复
    /// </summary>
    /// <param name="payload">可选校验回滚令牌的载荷</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>回滚完成后的最新宿主机网络快照结果</returns>
    public async Task<HostNetApplyResult> RevertRollbackAsync(
        HostNetRollbackTokenPayload? payload = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_pending is null)
            {
                throw new HostBridgeException(
                    409,
                    "network_no_pending_rollback",
                    "当前没有处于待确认窗口的可回滚网络变更");
            }

            if (!string.IsNullOrWhiteSpace(payload?.RollbackToken)
                && !ConstantTimeEquals(_pending.RollbackToken, payload.RollbackToken.Trim()))
            {
                throw new HostBridgeException(
                    400,
                    "network_rollback_token_mismatch",
                    "提交的网络回滚令牌与当前挂起变更不匹配");
            }

            var toRestore = _pending;
            _pending = null;
            await toRestore.CancelTimerAsync().ConfigureAwait(false);
            await toRestore.RollbackAction.RestoreAsync(cancellationToken).ConfigureAwait(false);

            var snapshot = await CaptureSnapshotLockedAsync(query: null, cancellationToken).ConfigureAwait(false);
            return new HostNetApplyResult(snapshot, PendingRollback: null);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 使用纯 C# RFC 7748 X25519 实现生成全新 WireGuard 密钥对或由传入私钥推导公钥
    /// </summary>
    /// <param name="request">可选携带已有私钥的密钥生成请求</param>
    /// <returns>包含私钥, 公钥与预共享对称密钥的密钥组</returns>
    public HostWireGuardKeyPair GenerateWireGuardKeyPair(HostWireGuardKeygenRequest? request = null)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return WireGuardCrypto.GenerateOrDeriveKeyPair(request?.PrivateKey);
    }

    /// <summary>
    /// 创建或热同步 WireGuard 虚拟网卡, 经标准输入喂入密钥, 配置全局策略路由保护并按需纳入 30 秒回滚保护
    /// </summary>
    /// <param name="request">WireGuard 同步应用请求</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>应用完成后的宿主机网络快照与可选回滚令牌</returns>
    public async Task<HostNetApplyResult> ApplyWireGuardAsync(
        HostWireGuardApplyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var query = new HostNetSnapshotQuery(request.ClientIp, request.ManagementPorts);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (request.RequireConfirm)
            {
                EnsureNoPendingConfirmationLocked();
            }

            var baseline = await CaptureSnapshotLockedAsync(query, cancellationToken).ConfigureAwait(false);
            var checkpoint = await _wireGuardManager.ApplyAsync(request, baseline, cancellationToken).ConfigureAwait(false);

            HostNetPendingRollback? pendingView = null;
            if (request.RequireConfirm)
            {
                pendingView = StartRollbackTimerLocked(
                    checkpoint,
                    reason: $"wg.apply:{request.InterfaceName.Trim()}",
                    requestedTimeoutSec: request.RollbackTimeoutSeconds);
            }

            var updated = await CaptureSnapshotLockedAsync(query, cancellationToken).ConfigureAwait(false);
            return new HostNetApplyResult(updated, pendingView);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 校验并移除指定 WireGuard 虚拟网卡及其专属策略路由和 MISTYBERRY-WG-* 转发链规则
    /// </summary>
    /// <param name="request">WireGuard 下线请求</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>清理完成后的最新宿主机网络快照结果</returns>
    public async Task<HostNetApplyResult> BringDownWireGuardAsync(
        HostWireGuardDownRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var baseline = await CaptureSnapshotLockedAsync(query: null, cancellationToken).ConfigureAwait(false);
            await _wireGuardManager.BringDownAsync(request.InterfaceName, baseline, cancellationToken).ConfigureAwait(false);
            var updated = await CaptureSnapshotLockedAsync(query: null, cancellationToken).ConfigureAwait(false);
            return new HostNetApplyResult(updated, BuildPendingRollbackViewLocked());
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 对严格校验过的目标 IP 或 RFC 域名执行受控 ICMP Ping 或 TCP 建连测速
    /// </summary>
    /// <param name="request">连通诊断请求</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>诊断结果与往返延迟</returns>
    public async Task<HostNetDiagnoseResult> DiagnoseAsync(
        HostNetDiagnoseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        HostNetSnapshot snapshot;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            snapshot = await CaptureSnapshotLockedAsync(query: null, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }

        return await _diagnoser.DiagnoseAsync(request, snapshot, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 异步释放协调器资源, 若退出时仍存在未确认的挂起网络变更则立即恢复原配置以防宿主机永久失联
    /// </summary>
    /// <returns>表示异步清理完成的值任务</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        PendingNetworkRollbackSession? unconfirmed;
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
                await unconfirmed.RollbackAction.RestoreAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
            }
        }

        _gate.Dispose();
    }

    /// <summary>
    /// 同步释放协调器资源并在存在未确认网络变更时尽力执行回滚恢复
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        PendingNetworkRollbackSession? unconfirmed;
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
                unconfirmed.RollbackAction.RestoreAsync(CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (Exception)
            {
            }
        }

        _gate.Dispose();
    }

    /// <summary>
    /// 强制执行物理网卡防自锁死校验, 拒绝直接关闭承载当前管理客户端路由或唯一管理端口的网卡
    /// </summary>
    /// <param name="request">网卡变更请求</param>
    /// <param name="targetIface">目标网卡当前快照</param>
    /// <param name="snapshot">宿主机完整网络快照</param>
    private static void EnforceAntiLockoutForNicApply(
        HostNetNicApplyRequest request,
        HostNetInterfaceSnapshot targetIface,
        HostNetSnapshot snapshot)
    {
        if (request.IsUp)
        {
            return;
        }

        // 1. 若提供了非回环 ClientIp 且最长前缀路由命中目标网卡, 无条件拒绝将其设为 down
        if (!string.IsNullOrWhiteSpace(request.ClientIp)
            && IPAddress.TryParse(request.ClientIp.Trim(), out var clientIp)
            && !IPAddress.IsLoopback(clientIp))
        {
            var clientRoutedIface = ResolveClientRouteInterface(clientIp, snapshot);
            if (string.Equals(clientRoutedIface, targetIface.Name, StringComparison.Ordinal))
            {
                throw new HostBridgeException(
                    400,
                    "network_anti_lockout_blocked",
                    $"防自锁死保护已拦截: 网卡 {targetIface.Name} 当前承载管理会话客户端 {clientIp} 的连接路由, 严禁直接关闭");
            }
        }

        // 2. 若目标网卡属于受保护管理网卡且关闭后不再剩余任何其他 UP 状态的管理网卡, 拒绝关闭
        if (targetIface.IsManagementInterface
            || snapshot.ManagementInterfaces.Contains(targetIface.Name, StringComparer.Ordinal))
        {
            var remainingActiveMgmt = snapshot.Interfaces.Count(
                i => !string.Equals(i.Name, targetIface.Name, StringComparison.Ordinal)
                     && i.IsUp
                     && (i.IsManagementInterface || snapshot.ManagementInterfaces.Contains(i.Name, StringComparer.Ordinal)));
            if (remainingActiveMgmt == 0)
            {
                throw new HostBridgeException(
                    400,
                    "network_anti_lockout_blocked",
                    $"防自锁死保护已拦截: 网卡 {targetIface.Name} 是当前唯一承载管理端口 (81/22) 的活跃物理网卡, 严禁直接关闭");
            }
        }
    }

    /// <summary>
    /// 在快照主路由表与直连网卡网段中查找承载指定客户端 IP 的接口名
    /// </summary>
    /// <param name="clientIp">客户端源 IP</param>
    /// <param name="snapshot">当前网络快照</param>
    /// <returns>匹配的网卡名称或 null</returns>
    private static string? ResolveClientRouteInterface(IPAddress clientIp, HostNetSnapshot snapshot)
    {
        string? bestIface = null;
        var bestPrefix = -1;
        var bestMetric = int.MaxValue;

        foreach (var route in snapshot.Routes)
        {
            if (!string.Equals(route.Table, "main", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (HostNetworkValidation.TryMatchRoutePrefix(clientIp, route.Destination, route.IsIpv6, out var prefix)
                && (prefix > bestPrefix || (prefix == bestPrefix && route.Metric < bestMetric)))
            {
                bestPrefix = prefix;
                bestMetric = route.Metric;
                bestIface = route.InterfaceName;
            }
        }

        if (bestPrefix <= 0)
        {
            var isV6 = clientIp.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;
            foreach (var iface in snapshot.Interfaces)
            {
                if (iface.Kind == "loopback" || !iface.IsUp)
                {
                    continue;
                }

                var cidrs = isV6 ? iface.Ipv6Addresses : iface.Ipv4Addresses;
                foreach (var cidr in cidrs)
                {
                    if (HostNetworkValidation.TryMatchRoutePrefix(clientIp, cidr, isV6, out var prefix) && prefix > bestPrefix)
                    {
                        bestPrefix = prefix;
                        bestIface = iface.Name;
                    }
                }
            }
        }

        return bestIface;
    }

    /// <summary>
    /// 校验当前无尚未确认的挂起回滚会话, 否则抛出 409 冲突异常
    /// </summary>
    private void EnsureNoPendingConfirmationLocked()
    {
        if (_pending is not null)
        {
            throw new HostBridgeException(
                409,
                "network_confirmation_pending",
                "当前已有尚未确认的网络变更正在倒计时, 请先确认保留或立即回滚后再提交新变更");
        }
    }

    /// <summary>
    /// 在持有互斥锁的前提下采样宿主机网络快照并附带最新剩余倒计时秒数
    /// </summary>
    /// <param name="query">可选客户端上下文</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完整网络快照</returns>
    private Task<HostNetSnapshot> CaptureSnapshotLockedAsync(
        HostNetSnapshotQuery? query,
        CancellationToken cancellationToken)
    {
        var pendingView = BuildPendingRollbackViewLocked();
        return _inspector.CaptureSnapshotAsync(query, pendingView, cancellationToken);
    }

    /// <summary>
    /// 创建高熵随机确认令牌并启动后台 30 秒死人开关定时器
    /// </summary>
    /// <param name="rollbackAction">预备好的回滚恢复动作</param>
    /// <param name="reason">变更原因标识</param>
    /// <param name="requestedTimeoutSec">请求的超时秒数</param>
    /// <returns>面向调用方的挂起回滚倒计时状态</returns>
    private HostNetPendingRollback StartRollbackTimerLocked(
        INetworkRollbackAction rollbackAction,
        string reason,
        int requestedTimeoutSec)
    {
        var clampedSeconds = Math.Clamp(
            requestedTimeoutSec <= 0 ? DefaultRollbackTimeoutSeconds : requestedTimeoutSec,
            5,
            120);
        var delay = _overrideRollbackDelay ?? TimeSpan.FromSeconds(clampedSeconds);
        var now = _timeProvider.GetUtcNow();
        var expiresAt = now.Add(delay);
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

        var timerCts = new CancellationTokenSource();
        var session = new PendingNetworkRollbackSession(token, reason, expiresAt, rollbackAction, timerCts);
        _pending = session;
        session.TimerTask = Task.Run(() => RunDeadManSwitchTimerAsync(session, delay), CancellationToken.None);

        return BuildPendingRollbackViewLocked()!;
    }

    /// <summary>
    /// 计算当前挂起回滚会话的实时剩余秒数视图
    /// </summary>
    /// <returns>挂起回滚契约对象, 无挂起会话时返回 null</returns>
    private HostNetPendingRollback? BuildPendingRollbackViewLocked()
    {
        if (_pending is null)
        {
            return null;
        }

        var now = _timeProvider.GetUtcNow();
        var remaining = Math.Max(0, (int)Math.Ceiling((_pending.ExpiresAtUtc - now).TotalSeconds));
        return new HostNetPendingRollback(
            RollbackToken: _pending.RollbackToken,
            Reason: _pending.Reason,
            ExpiresAtUnixMs: _pending.ExpiresAtUtc.ToUnixTimeMilliseconds(),
            RemainingSeconds: remaining);
    }

    /// <summary>
    /// 在后台等待确认窗口到期, 若仍未收到确认则获取锁并自动回滚持久化文件与内核运行时状态
    /// </summary>
    /// <param name="session">关联的挂起会话</param>
    /// <param name="delay">倒计时等待时长</param>
    /// <returns>后台死人开关任务</returns>
    private async Task RunDeadManSwitchTimerAsync(PendingNetworkRollbackSession session, TimeSpan delay)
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
            await session.RollbackAction.RestoreAsync(CancellationToken.None).ConfigureAwait(false);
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
    /// 使用恒定时间比较两个令牌字符串以防御时序侧信道探测
    /// </summary>
    /// <param name="expected">预期令牌</param>
    /// <param name="actual">提交令牌</param>
    /// <returns>完全相等时返回 true</returns>
    private static bool ConstantTimeEquals(string expected, string actual)
    {
        var a = Encoding.UTF8.GetBytes(expected);
        var b = Encoding.UTF8.GetBytes(actual);
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    /// <summary>
    /// 保存单次处于 30 秒待确认倒计时窗口内的网络回滚会话上下文
    /// </summary>
    private sealed class PendingNetworkRollbackSession
    {
        /// <summary>
        /// 初始化挂起网络回滚会话
        /// </summary>
        /// <param name="rollbackToken">一次性确认令牌</param>
        /// <param name="reason">变更原因摘要</param>
        /// <param name="expiresAtUtc">超时截止 UTC 时间</param>
        /// <param name="rollbackAction">回滚恢复动作</param>
        /// <param name="timerCts">定时器取消源</param>
        public PendingNetworkRollbackSession(
            string rollbackToken,
            string reason,
            DateTimeOffset expiresAtUtc,
            INetworkRollbackAction rollbackAction,
            CancellationTokenSource timerCts)
        {
            RollbackToken = rollbackToken;
            Reason = reason;
            ExpiresAtUtc = expiresAtUtc;
            RollbackAction = rollbackAction;
            TimerCts = timerCts;
        }

        /// <summary>
        /// 获取一次性随机确认令牌
        /// </summary>
        public string RollbackToken { get; }

        /// <summary>
        /// 获取触发回滚保护的变更摘要
        /// </summary>
        public string Reason { get; }

        /// <summary>
        /// 获取自动回滚触发的截止 UTC 时间
        /// </summary>
        public DateTimeOffset ExpiresAtUtc { get; }

        /// <summary>
        /// 获取原配置与运行时恢复动作
        /// </summary>
        public INetworkRollbackAction RollbackAction { get; }

        /// <summary>
        /// 获取控制死人开关计时器的取消令牌源
        /// </summary>
        public CancellationTokenSource TimerCts { get; }

        /// <summary>
        /// 获取或设置后台计时器任务句柄
        /// </summary>
        public Task? TimerTask { get; set; }

        /// <summary>
        /// 取消后台倒计时任务并安全释放取消源
        /// </summary>
        /// <returns>异步清理任务</returns>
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
                catch (OperationCanceledException)
                {
                }
            }

            DisposeTimerOnly();
        }

        /// <summary>
        /// 仅释放定时器关联的 CancellationTokenSource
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
