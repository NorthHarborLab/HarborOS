using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace MistyBerry.HostBridge;

/// <summary>
/// 定义内核与宿主机特权守护进程通信的受控客户端抽象
/// </summary>
public interface IMistyBerryHostBridge
{
    /// <summary>
    /// 获取宿主机特权守护进程套接字文件当前是否存在
    /// </summary>
    bool IsSocketPresent { get; }

    /// <summary>
    /// 探测宿主机特权守护进程当前在线状态与进程身份信息
    /// </summary>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>守护进程状态快照</returns>
    Task<HostAgentStatus> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 发送强类型 RPC 请求并按源生成类型信息解析响应结果
    /// </summary>
    /// <param name="operation">目标操作名称</param>
    /// <param name="payloadJson">可选序列化后的请求参数 JSON</param>
    /// <param name="resultTypeInfo">响应结果源生成 JSON 类型元数据</param>
    /// <param name="cancellationToken">外部取消令牌</param>
    /// <typeparam name="TResult">期望的返回结果类型</typeparam>
    /// <returns>守护进程返回的强类型结果</returns>
    Task<TResult> InvokeAsync<TResult>(
        string operation,
        string? payloadJson,
        JsonTypeInfo<TResult> resultTypeInfo,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// 通过 Unix 域套接字连接 MistyBerry.HostAgent 的零反射 RPC 客户端实现
/// </summary>
public sealed class UnixSocketHostClient : IMistyBerryHostBridge
{
    /// <summary>
    /// 目标守护进程 Unix 域套接字文件绝对路径
    /// </summary>
    private readonly string _socketPath;

    /// <summary>
    /// 单次 RPC 连接与响应超时时间
    /// </summary>
    private readonly TimeSpan _timeout;

    /// <summary>
    /// 可选发往 HostAgent 的共享认证令牌
    /// </summary>
    private readonly string? _authToken;

    /// <summary>
    /// 初始化指向指定 Unix 域套接字路径的宿主机桥接客户端
    /// </summary>
    /// <param name="socketPath">守护进程监听的 Unix 域套接字路径</param>
    /// <param name="timeout">可选单次请求超时时间, 默认 15 秒</param>
    /// <param name="authToken">可选与 HostAgent 约定的共享认证令牌</param>
    public UnixSocketHostClient(string socketPath, TimeSpan? timeout = null, string? authToken = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        _socketPath = Path.GetFullPath(socketPath);
        _timeout = timeout ?? TimeSpan.FromSeconds(15);
        _authToken = string.IsNullOrWhiteSpace(authToken) ? null : authToken.Trim();
    }

    /// <summary>
    /// 从可选令牌文件读取共享密钥并构造宿主机桥接客户端
    /// </summary>
    /// <param name="socketPath">守护进程监听的 Unix 域套接字路径</param>
    /// <param name="authTokenFile">可选令牌文件绝对路径</param>
    /// <param name="timeout">可选单次请求超时时间</param>
    /// <returns>配置完成的宿主机桥接客户端</returns>
    public static UnixSocketHostClient CreateFromTokenFile(
        string socketPath,
        string? authTokenFile,
        TimeSpan? timeout = null) =>
        new(socketPath, timeout, ReadAuthTokenFile(authTokenFile));

    /// <summary>
    /// 安全读取宿主机守护进程共享认证令牌文件内容
    /// </summary>
    /// <param name="authTokenFile">令牌文件路径</param>
    /// <returns>去除首尾空白后的令牌文本, 文件缺失或不可读时返回空</returns>
    public static string? ReadAuthTokenFile(string? authTokenFile)
    {
        if (string.IsNullOrWhiteSpace(authTokenFile))
        {
            return null;
        }

        try
        {
            if (!File.Exists(authTokenFile))
            {
                return null;
            }

            var content = File.ReadAllText(authTokenFile).Trim();
            return string.IsNullOrEmpty(content) ? null : content;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 获取配置的 Unix 域套接字完整路径
    /// </summary>
    public string SocketPath => _socketPath;

    /// <summary>
    /// 获取当前客户端携带的可选共享认证令牌
    /// </summary>
    public string? AuthToken => _authToken;

    /// <summary>
    /// 获取宿主机特权守护进程套接字文件当前是否存在
    /// </summary>
    public bool IsSocketPresent => File.Exists(_socketPath);

    /// <summary>
    /// 探测宿主机特权守护进程当前在线状态与进程身份信息
    /// </summary>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>守护进程状态快照</returns>
    public Task<HostAgentStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
        InvokeAsync(
            "host.status",
            payloadJson: null,
            HostBridgeJsonContext.Default.HostAgentStatus,
            cancellationToken);

    /// <summary>
    /// 发送强类型 RPC 请求并按源生成类型信息解析响应结果
    /// </summary>
    /// <param name="operation">目标操作名称</param>
    /// <param name="payloadJson">可选序列化后的请求参数 JSON</param>
    /// <param name="resultTypeInfo">响应结果源生成 JSON 类型元数据</param>
    /// <param name="cancellationToken">外部取消令牌</param>
    /// <typeparam name="TResult">期望的返回结果类型</typeparam>
    /// <returns>守护进程返回的强类型结果</returns>
    public async Task<TResult> InvokeAsync<TResult>(
        string operation,
        string? payloadJson,
        JsonTypeInfo<TResult> resultTypeInfo,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentNullException.ThrowIfNull(resultTypeInfo);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(_timeout);

        if (!File.Exists(_socketPath))
        {
            throw new HostBridgeException(
                503,
                "host_agent_socket_missing",
                $"宿主机守护套接字不存在: {_socketPath}");
        }

        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(_socketPath), cts.Token).ConfigureAwait(false);
        await using var stream = new NetworkStream(socket, ownsSocket: false);

        var request = new HostRpcRequest(Guid.NewGuid().ToString("N"), operation, payloadJson, _authToken);
        await HostFrameCodec.WriteFrameAsync(
            stream,
            request,
            HostBridgeJsonContext.Default.HostRpcRequest,
            cts.Token).ConfigureAwait(false);

        var response = await HostFrameCodec.ReadFrameAsync(
            stream,
            HostBridgeJsonContext.Default.HostRpcResponse,
            cts.Token).ConfigureAwait(false);
        if (response is null)
        {
            throw new HostBridgeException(502, "host_agent_empty_response", "宿主机守护进程未返回响应帧即关闭连接");
        }

        if (!response.Ok)
        {
            throw new HostBridgeException(
                response.StatusCode > 0 ? response.StatusCode : 500,
                response.ErrorCode ?? "host_agent_operation_failed",
                response.ErrorMessage ?? "宿主机特权操作执行失败");
        }

        if (string.IsNullOrWhiteSpace(response.ResultJson))
        {
            throw new HostBridgeException(502, "host_agent_missing_result", "宿主机守护进程响应缺少结果负载");
        }

        var result = JsonSerializer.Deserialize(response.ResultJson, resultTypeInfo);
        if (result is null)
        {
            throw new HostBridgeException(502, "host_agent_null_result", "宿主机守护进程响应结果反序列化为空");
        }

        return result;
    }
}

/// <summary>
/// 为宿主机桥接客户端提供零反射的瞬态隔离服务单元强类型 RPC 调用扩展
/// </summary>
public static class HostIsolatedUnitBridgeExtensions
{
    /// <summary>
    /// 请求宿主机守护进程准备指定应用与隔离单元的专属 IPC 桥接目录
    /// </summary>
    /// <param name="bridge">宿主机桥接客户端实例</param>
    /// <param name="payload">桥接目录准备请求载荷</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>已准备就绪的桥接目录映射结果</returns>
    public static Task<HostIsolatedUnitBridgeResult> PrepareIsolatedUnitBridgeAsync(
        this IMistyBerryHostBridge bridge,
        HostIsolatedUnitPrepareBridgePayload payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(payload);
        var json = HostBridgeJsonContext.Default;
        return bridge.InvokeAsync(
            "host.isolated-unit.prepare-bridge",
            JsonSerializer.Serialize(payload, json.HostIsolatedUnitPrepareBridgePayload),
            json.HostIsolatedUnitBridgeResult,
            cancellationToken);
    }

    /// <summary>
    /// 请求宿主机守护进程启动受命名空间与 cgroup v2 约束的瞬态隔离服务单元
    /// </summary>
    /// <param name="bridge">宿主机桥接客户端实例</param>
    /// <param name="payload">隔离服务单元启动规格</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>已启动的瞬态服务单元元数据</returns>
    public static Task<HostIsolatedUnitStartResult> StartIsolatedUnitAsync(
        this IMistyBerryHostBridge bridge,
        HostIsolatedUnitStartPayload payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(payload);
        var json = HostBridgeJsonContext.Default;
        return bridge.InvokeAsync(
            "host.isolated-unit.start",
            JsonSerializer.Serialize(payload, json.HostIsolatedUnitStartPayload),
            json.HostIsolatedUnitStartResult,
            cancellationToken);
    }

    /// <summary>
    /// 请求宿主机守护进程原子停止指定瞬态隔离服务单元并按需清理桥接目录
    /// </summary>
    /// <param name="bridge">宿主机桥接客户端实例</param>
    /// <param name="payload">停止与清理参数</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>停止后的隔离单元状态快照</returns>
    public static Task<HostIsolatedUnitStatusResult> StopIsolatedUnitAsync(
        this IMistyBerryHostBridge bridge,
        HostIsolatedUnitStopPayload payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(payload);
        var json = HostBridgeJsonContext.Default;
        return bridge.InvokeAsync(
            "host.isolated-unit.stop",
            JsonSerializer.Serialize(payload, json.HostIsolatedUnitStopPayload),
            json.HostIsolatedUnitStatusResult,
            cancellationToken);
    }

    /// <summary>
    /// 查询宿主机上指定瞬态隔离服务单元的实时运行状态
    /// </summary>
    /// <param name="bridge">宿主机桥接客户端实例</param>
    /// <param name="query">状态查询参数</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>隔离单元当前存活与状态快照</returns>
    public static Task<HostIsolatedUnitStatusResult> GetIsolatedUnitStatusAsync(
        this IMistyBerryHostBridge bridge,
        HostIsolatedUnitStatusQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(query);
        var json = HostBridgeJsonContext.Default;
        return bridge.InvokeAsync(
            "host.isolated-unit.status",
            JsonSerializer.Serialize(query, json.HostIsolatedUnitStatusQuery),
            json.HostIsolatedUnitStatusResult,
            cancellationToken);
    }

    /// <summary>
    /// 请求宿主机守护进程停止并清理指定应用名下的全部残留瞬态隔离服务单元
    /// </summary>
    /// <param name="bridge">宿主机桥接客户端实例</param>
    /// <param name="payload">应用级批量清理载荷</param>
    /// <param name="cancellationToken">异步取消令牌</param>
    /// <returns>批量回收结果统计</returns>
    public static Task<HostIsolatedUnitCleanupAppResult> CleanupAppIsolatedUnitsAsync(
        this IMistyBerryHostBridge bridge,
        HostIsolatedUnitCleanupAppPayload payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bridge);
        ArgumentNullException.ThrowIfNull(payload);
        var json = HostBridgeJsonContext.Default;
        return bridge.InvokeAsync(
            "host.isolated-unit.cleanup-app",
            JsonSerializer.Serialize(payload, json.HostIsolatedUnitCleanupAppPayload),
            json.HostIsolatedUnitCleanupAppResult,
            cancellationToken);
    }
}
