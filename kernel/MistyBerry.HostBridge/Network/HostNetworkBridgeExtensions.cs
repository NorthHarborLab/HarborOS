using System.Text.Json;

namespace MistyBerry.HostBridge.Network;

/// <summary>
/// 为宿主机桥接客户端提供零反射的网卡配置, 回滚确认, WireGuard 组网与连通诊断强类型 RPC 扩展
/// </summary>
public static class HostNetworkBridgeExtensions
{
    /// <summary>
    /// 请求宿主机特权守护进程采样完整网络接口, 路由, DNS 与挂起回滚快照
    /// </summary>
    /// <param name="bridge">宿主机桥接客户端实例</param>
    /// <param name="query">可选客户端 IP 与管理端口上下文</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>宿主机完整网络快照</returns>
    public static Task<HostNetSnapshot> GetNetworkSnapshotAsync(
        this IMistyBerryHostBridge bridge,
        HostNetSnapshotQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        var json = HostBridgeJsonContext.Default;
        var payloadJson = query is null
            ? null
            : JsonSerializer.Serialize(query, json.HostNetSnapshotQuery);
        return bridge.InvokeAsync("host.net.snapshot", payloadJson, json.HostNetSnapshot, cancellationToken);
    }

    /// <summary>
    /// 请求宿主机特权守护进程对物理网卡写入持久化后端配置并同步运行时状态与 30 秒防失联保护
    /// </summary>
    /// <param name="bridge">宿主机桥接客户端实例</param>
    /// <param name="request">物理网卡配置变更请求</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>包含最新快照与可选回滚令牌的应用结果</returns>
    public static Task<HostNetApplyResult> ApplyNicAsync(
        this IMistyBerryHostBridge bridge,
        HostNetNicApplyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(request);
        var json = HostBridgeJsonContext.Default;
        return bridge.InvokeAsync(
            "host.net.nic.apply",
            JsonSerializer.Serialize(request, json.HostNetNicApplyRequest),
            json.HostNetApplyResult,
            cancellationToken);
    }

    /// <summary>
    /// 请求宿主机特权守护进程确认保留当前倒计时窗口内的网络变更并清理备份
    /// </summary>
    /// <param name="bridge">宿主机桥接客户端实例</param>
    /// <param name="payload">包含确认令牌的请求载荷</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>确认后的宿主机网络快照结果</returns>
    public static Task<HostNetApplyResult> ConfirmNetworkRollbackAsync(
        this IMistyBerryHostBridge bridge,
        HostNetRollbackTokenPayload payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(payload);
        var json = HostBridgeJsonContext.Default;
        return bridge.InvokeAsync(
            "host.net.rollback.confirm",
            JsonSerializer.Serialize(payload, json.HostNetRollbackTokenPayload),
            json.HostNetApplyResult,
            cancellationToken);
    }

    /// <summary>
    /// 请求宿主机特权守护进程立即撤销挂起网络变更并回滚持久化配置文件与运行时状态
    /// </summary>
    /// <param name="bridge">宿主机桥接客户端实例</param>
    /// <param name="payload">可选校验回滚令牌的请求载荷</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>回滚完成后的宿主机网络快照结果</returns>
    public static Task<HostNetApplyResult> RevertNetworkRollbackAsync(
        this IMistyBerryHostBridge bridge,
        HostNetRollbackTokenPayload? payload = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        var json = HostBridgeJsonContext.Default;
        var payloadJson = payload is null
            ? null
            : JsonSerializer.Serialize(payload, json.HostNetRollbackTokenPayload);
        return bridge.InvokeAsync("host.net.rollback.revert", payloadJson, json.HostNetApplyResult, cancellationToken);
    }

    /// <summary>
    /// 请求生成全新 WireGuard X25519 密钥对或根据给定私钥推导公钥
    /// </summary>
    /// <param name="bridge">宿主机桥接客户端实例</param>
    /// <param name="request">可选包含已有私钥的生成请求</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>包含私钥, 公钥与预共享密钥的结果</returns>
    public static Task<HostWireGuardKeyPair> GenerateWireGuardKeyPairAsync(
        this IMistyBerryHostBridge bridge,
        HostWireGuardKeygenRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        var json = HostBridgeJsonContext.Default;
        var payloadJson = request is null
            ? null
            : JsonSerializer.Serialize(request, json.HostWireGuardKeygenRequest);
        return bridge.InvokeAsync("host.net.wg.keygen", payloadJson, json.HostWireGuardKeyPair, cancellationToken);
    }

    /// <summary>
    /// 请求宿主机特权守护进程通过标准输入管道创建或热同步 WireGuard 虚拟网卡与路由规则
    /// </summary>
    /// <param name="bridge">宿主机桥接客户端实例</param>
    /// <param name="request">WireGuard 接口与对端完整同步参数</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>应用后的宿主机网络快照与可选防失联回滚令牌</returns>
    public static Task<HostNetApplyResult> ApplyWireGuardAsync(
        this IMistyBerryHostBridge bridge,
        HostWireGuardApplyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(request);
        var json = HostBridgeJsonContext.Default;
        return bridge.InvokeAsync(
            "host.net.wg.apply",
            JsonSerializer.Serialize(request, json.HostWireGuardApplyRequest),
            json.HostNetApplyResult,
            cancellationToken);
    }

    /// <summary>
    /// 请求宿主机特权守护进程清理指定 WireGuard 接口的转发链, 策略路由并移除内核虚拟接口
    /// </summary>
    /// <param name="bridge">宿主机桥接客户端实例</param>
    /// <param name="request">WireGuard 接口下线请求</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>清理完成后的宿主机网络快照结果</returns>
    public static Task<HostNetApplyResult> BringDownWireGuardAsync(
        this IMistyBerryHostBridge bridge,
        HostWireGuardDownRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(request);
        var json = HostBridgeJsonContext.Default;
        return bridge.InvokeAsync(
            "host.net.wg.down",
            JsonSerializer.Serialize(request, json.HostWireGuardDownRequest),
            json.HostNetApplyResult,
            cancellationToken);
    }

    /// <summary>
    /// 请求宿主机特权守护进程执行受控 Ping 或 TCP 端口连通测速诊断
    /// </summary>
    /// <param name="bridge">宿主机桥接客户端实例</param>
    /// <param name="request">连通诊断请求参数</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>结构化诊断摘要, 输出与延迟结果</returns>
    public static Task<HostNetDiagnoseResult> DiagnoseNetworkAsync(
        this IMistyBerryHostBridge bridge,
        HostNetDiagnoseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(request);
        var json = HostBridgeJsonContext.Default;
        return bridge.InvokeAsync(
            "host.net.diagnose",
            JsonSerializer.Serialize(request, json.HostNetDiagnoseRequest),
            json.HostNetDiagnoseResult,
            cancellationToken);
    }
}
