using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 描述挂载到洁净室 CLI 会话内的单轮 MCP stdio 桥接器配置
/// </summary>
/// <param name="ServerName">CLI 侧暴露的 MCP 服务名称</param>
/// <param name="HostBridgeBinaryPath">宿主机上 mistyberry-mcp-bridge 可执行文件绝对路径</param>
/// <param name="HostSocketDirectory">宿主机上存放 mcp.sock 的专用目录路径</param>
internal sealed record AiCliCleanroomMcpDescriptor(
    string ServerName,
    string HostBridgeBinaryPath,
    string HostSocketDirectory);

/// <summary>
/// 为单轮洁净室 CLI 提供绑定唯一票据的 Unix 套接字 MCP 宿主与撤票即时断路器
/// </summary>
internal sealed class AiCliCleanroomMcpSession : IAsyncDisposable
{
    /// <summary>
    /// 限制单个 JSON-RPC 帧的最大 UTF-8 字节数 (256 KiB)
    /// </summary>
    private const int MaxFrameBytes = 262144;

    /// <summary>
    /// 允许洁净室桥接器转发的 JSON-RPC 方法白名单
    /// </summary>
    private static readonly HashSet<string> AllowedMethods = new(StringComparer.Ordinal)
    {
        "initialize",
        "notifications/initialized",
        "ping",
        "tools/list",
        "tools/call"
    };

    /// <summary>
    /// 宿主机上单轮 MCP 套接字绝对路径
    /// </summary>
    private readonly string socketPath;

    /// <summary>
    /// 监听洁净室桥接连接的 Unix 套接字
    /// </summary>
    private readonly Socket listener;

    /// <summary>
    /// 单轮绑定的 MCP RPC 转发委托
    /// </summary>
    private readonly Func<MistyBerrySdkMcpRpcRequest, CancellationToken, Task<MistyBerrySdkMcpRpcResponse>> rpcHandler;

    /// <summary>
    /// 周期检查票据未撤销且未过期的健康校验委托
    /// </summary>
    private readonly Func<CancellationToken, Task<(bool Valid, string? ErrorCode)>> ticketHealthCheck;

    /// <summary>
    /// 用于在撤票, 过期或会话结束时立即中止本轮推理的断路令牌源
    /// </summary>
    private readonly CancellationTokenSource circuitBreakerCts = new();

    /// <summary>
    /// 记录当前活跃的桥接连接以便撤票时立即强制关闭
    /// </summary>
    private readonly ConcurrentDictionary<Socket, byte> activeSockets = new();

    /// <summary>
    /// 后台接收连接循环任务
    /// </summary>
    private readonly Task acceptTask;

    /// <summary>
    /// 后台票据有效性巡检任务
    /// </summary>
    private readonly Task watchTask;

    /// <summary>
    /// 防止重复释放套接字与目录资源的标志
    /// </summary>
    private int disposed;

    /// <summary>
    /// 触发断路器的原因错误码 (为空表示尚未断路)
    /// </summary>
    private string? trippedReason;

    /// <summary>
    /// 获取向 CLI 侧公开的沙箱挂载描述符
    /// </summary>
    internal AiCliCleanroomMcpDescriptor Descriptor { get; }

    /// <summary>
    /// 获取与撤票或过期即时联动的取消令牌
    /// </summary>
    internal CancellationToken CircuitBreakerToken => circuitBreakerCts.Token;

    /// <summary>
    /// 获取触发撤票或过期断路时的机器错误码
    /// </summary>
    internal string? TrippedReason => Volatile.Read(ref trippedReason);

    /// <summary>
    /// 创建并启动绑定单张能力票据的单轮洁净室 MCP Unix 套接字宿主
    /// </summary>
    /// <param name="socketDirectory">专用于本轮 mcp.sock 的空目录路径</param>
    /// <param name="serverName">暴露给 CLI 的 MCP 服务名称</param>
    /// <param name="bridgeBinaryPath">mistyberry-mcp-bridge 可执行文件路径</param>
    /// <param name="rpcHandler">绑定单票据的 JSON-RPC 处理委托</param>
    /// <param name="ticketHealthCheck">票据未撤销且未过期的巡检委托</param>
    /// <param name="parentCt">外层请求取消令牌</param>
    private AiCliCleanroomMcpSession(
        string socketDirectory,
        string serverName,
        string bridgeBinaryPath,
        Func<MistyBerrySdkMcpRpcRequest, CancellationToken, Task<MistyBerrySdkMcpRpcResponse>> rpcHandler,
        Func<CancellationToken, Task<(bool Valid, string? ErrorCode)>> ticketHealthCheck,
        CancellationToken parentCt)
    {
        this.rpcHandler = rpcHandler;
        this.ticketHealthCheck = ticketHealthCheck;
        socketPath = Path.Combine(socketDirectory, "mcp.sock");
        Descriptor = new AiCliCleanroomMcpDescriptor(serverName, bridgeBinaryPath, socketDirectory);

        if (File.Exists(socketPath))
        {
            File.Delete(socketPath);
        }

        listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(socketPath));
        listener.Listen(4);
        if (OperatingSystem.IsLinux())
        {
            try
            {
                File.SetUnixFileMode(socketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 文件系统不支持 chmod 时忽略
            }
        }

        acceptTask = Task.Run(() => AcceptLoopAsync(parentCt), CancellationToken.None);
        watchTask = Task.Run(() => WatchTicketAsync(parentCt), CancellationToken.None);
    }

    /// <summary>
    /// 启动单轮洁净室 MCP 套接字宿主并在必要时规范化服务名称
    /// </summary>
    /// <param name="socketDirectory">用于绑定 mcp.sock 的专用目录</param>
    /// <param name="serverName">可选服务名 (默认 mistyberry)</param>
    /// <param name="rpcHandler">绑定唯一票据的 JSON-RPC 处理回调</param>
    /// <param name="ticketHealthCheck">票据撤票与过期巡检回调</param>
    /// <param name="parentCt">外层取消令牌</param>
    /// <param name="bridgeBinaryOverride">可选测试指定桥接器二进制路径</param>
    /// <returns>已启动的宿主会话</returns>
    internal static AiCliCleanroomMcpSession Start(
        string socketDirectory,
        string? serverName,
        Func<MistyBerrySdkMcpRpcRequest, CancellationToken, Task<MistyBerrySdkMcpRpcResponse>> rpcHandler,
        Func<CancellationToken, Task<(bool Valid, string? ErrorCode)>> ticketHealthCheck,
        CancellationToken parentCt,
        string? bridgeBinaryOverride = null)
    {
        var bridgePath = bridgeBinaryOverride ?? ResolveBridgeBinaryPath()
            ?? throw new FileNotFoundException("mistyberry-mcp-bridge binary not found");
        Directory.CreateDirectory(socketDirectory);
        if (OperatingSystem.IsLinux())
        {
            try
            {
                File.SetUnixFileMode(socketDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 忽略不支持权限设置的挂载点
            }
        }

        var normalizedName = NormalizeServerName(serverName);
        return new AiCliCleanroomMcpSession(socketDirectory, normalizedName, bridgePath, rpcHandler, ticketHealthCheck, parentCt);
    }

    /// <summary>
    /// 按环境变量, 宿主目录与仓库构建输出顺序定位 mistyberry-mcp-bridge 可执行文件
    /// </summary>
    /// <returns>已存在的绝对路径, 未找到时返回空值</returns>
    internal static string? ResolveBridgeBinaryPath()
    {
        var env = Environment.GetEnvironmentVariable("MISTYBERRY_MCP_BRIDGE_PATH");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
        {
            return Path.GetFullPath(env);
        }

        var besideKernel = Path.Combine(AppContext.BaseDirectory, "mistyberry-mcp-bridge");
        if (File.Exists(besideKernel))
        {
            return besideKernel;
        }

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir is not null; i++)
        {
            var candidates = new[]
            {
                Path.Combine(dir.FullName, "sdk", "MistyBerry.McpBridge", "bin", "Release", "net11.0", "linux-x64", "publish", "mistyberry-mcp-bridge"),
                Path.Combine(dir.FullName, "sdk", "MistyBerry.McpBridge", "bin", "Release", "net11.0", "mistyberry-mcp-bridge"),
                Path.Combine(dir.FullName, "sdk", "MistyBerry.McpBridge", "bin", "Debug", "net11.0", "mistyberry-mcp-bridge")
            };
            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            dir = dir.Parent;
        }

        return null;
    }

    /// <summary>
    /// 将服务名限制为安全的 ASCII 标识符以避免 CLI 参数注入
    /// </summary>
    /// <param name="rawName">原始服务名</param>
    /// <returns>安全服务名</returns>
    private static string NormalizeServerName(string? rawName)
    {
        var trimmed = (rawName ?? string.Empty).Trim();
        if (trimmed.Length is > 0 and <= 32 &&
            trimmed.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))
        {
            return trimmed;
        }

        return "mistyberry";
    }

    /// <summary>
    /// 持续接收桥接器连接并按行处理白名单 JSON-RPC 请求
    /// </summary>
    /// <param name="parentCt">外层请求取消令牌</param>
    /// <returns>接收循环任务</returns>
    private async Task AcceptLoopAsync(CancellationToken parentCt)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(parentCt, circuitBreakerCts.Token);
        try
        {
            while (!linked.IsCancellationRequested)
            {
                var client = await listener.AcceptAsync(linked.Token).ConfigureAwait(false);
                activeSockets.TryAdd(client, 0);
                _ = Task.Run(() => ServeClientAsync(client, linked.Token), CancellationToken.None);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // 监听关闭或撤票中断时正常退出
        }
    }

    /// <summary>
    /// 周期性校验本轮绑定票据是否已被吊销或过期, 异常时立即触发断路器
    /// </summary>
    /// <param name="parentCt">外层请求取消令牌</param>
    /// <returns>巡检循环任务</returns>
    private async Task WatchTicketAsync(CancellationToken parentCt)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(parentCt, circuitBreakerCts.Token);
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
        try
        {
            while (await timer.WaitForNextTickAsync(linked.Token).ConfigureAwait(false))
            {
                var (valid, err) = await ticketHealthCheck(linked.Token).ConfigureAwait(false);
                if (!valid && err is "ticket_revoked" or "ticket_expired" or "ticket_not_found")
                {
                    TripCircuitBreaker(err);
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 会话结束或已触发断路
        }
    }

    /// <summary>
    /// 触发断路器: 记录原因, 取消 CLI 令牌并强制关闭全部活跃桥接套接字
    /// </summary>
    /// <param name="reason">导致断路的机器错误码</param>
    private void TripCircuitBreaker(string reason)
    {
        Interlocked.CompareExchange(ref trippedReason, reason, null);
        try
        {
            circuitBreakerCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 已释放时忽略
        }

        CloseAllActiveSockets();
    }

    /// <summary>
    /// 关闭所有当前连接的 MCP 桥接套接字
    /// </summary>
    private void CloseAllActiveSockets()
    {
        foreach (var sock in activeSockets.Keys)
        {
            if (activeSockets.TryRemove(sock, out _))
            {
                try
                {
                    sock.Dispose();
                }
                catch (ObjectDisposedException)
                {
                    // 忽略重复释放
                }
            }
        }
    }

    /// <summary>
    /// 处理单条桥接器连接上的逐行 JSON-RPC 2.0 协议帧
    /// </summary>
    /// <param name="client">已接收的 Unix 客户端套接字</param>
    /// <param name="ct">与撤票断路联动的取消令牌</param>
    /// <returns>客户端处理任务</returns>
    private async Task ServeClientAsync(Socket client, CancellationToken ct)
    {
        try
        {
            await using var stream = new NetworkStream(client, ownsSocket: false);
            using var reader = new StreamReader(stream, new UTF8Encoding(false, false), detectEncodingFromByteOrderMarks: false, bufferSize: 16384, leaveOpen: true);
            while (!ct.IsCancellationRequested)
            {
                var line = await ReadBoundedLineAsync(reader, ct).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                if (line.Length == 0)
                {
                    continue;
                }

                var (response, closeAfterSend, tripReason) = await HandleJsonRpcLineAsync(line, ct).ConfigureAwait(false);
                if (response is not null)
                {
                    var bytes = Encoding.UTF8.GetBytes(response + "\n");
                    await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
                    await stream.FlushAsync(ct).ConfigureAwait(false);
                }

                if (tripReason is not null)
                {
                    TripCircuitBreaker(tripReason);
                    break;
                }

                if (closeAfterSend)
                {
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or IOException or ObjectDisposedException or InvalidDataException)
        {
            // 断开或断路后正常清理
        }
        finally
        {
            activeSockets.TryRemove(client, out _);
            try
            {
                client.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // 忽略重复释放
            }
        }
    }

    /// <summary>
    /// 读取单行有字节上限的 JSON-RPC 请求文本
    /// </summary>
    /// <param name="reader">文本读取器</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>行文本或 EOF 时的空值</returns>
    private static async Task<string?> ReadBoundedLineAsync(StreamReader reader, CancellationToken ct)
    {
        var sb = new StringBuilder(256);
        var ch = new char[1];
        while (true)
        {
            var count = await reader.ReadAsync(ch.AsMemory(0, 1), ct).ConfigureAwait(false);
            if (count == 0)
            {
                return sb.Length == 0 ? null : sb.ToString();
            }

            if (ch[0] == '\n')
            {
                if (sb.Length > 0 && sb[^1] == '\r')
                {
                    sb.Length -= 1;
                }

                return sb.ToString();
            }

            sb.Append(ch[0]);
            if (sb.Length > MaxFrameBytes)
            {
                throw new InvalidDataException("MCP request frame too large");
            }
        }
    }

    /// <summary>
    /// 校验方法白名单并将受控工具请求转发给单票据绑定的 MCP 网关
    /// </summary>
    /// <param name="line">单行 JSON-RPC 请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>响应文本, 发送后是否关闭连接及可选断路原因</returns>
    private async Task<(string? Response, bool CloseAfterSend, string? TripReason)> HandleJsonRpcLineAsync(string line, CancellationToken ct)
    {
        MistyBerrySdkMcpRpcRequest? request;
        try
        {
            using var doc = JsonDocument.Parse(line, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 12 });
            request = doc.RootElement.Deserialize(KernelJsonContext.Default.MistyBerrySdkMcpRpcRequest);
        }
        catch (JsonException)
        {
            var parseErr = new MistyBerrySdkMcpRpcResponse("2.0", "", Error: new MistyBerrySdkMcpRpcError(-32700, "Parse error", "invalid_json"));
            return (JsonSerializer.Serialize(parseErr, KernelJsonContext.Default.MistyBerrySdkMcpRpcResponse), false, null);
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Method))
        {
            var invalid = new MistyBerrySdkMcpRpcResponse("2.0", request?.Id ?? "", Error: new MistyBerrySdkMcpRpcError(-32600, "Invalid request", "invalid_request"));
            return (JsonSerializer.Serialize(invalid, KernelJsonContext.Default.MistyBerrySdkMcpRpcResponse), false, null);
        }

        if (!AllowedMethods.Contains(request.Method))
        {
            var denied = new MistyBerrySdkMcpRpcResponse("2.0", request.Id, Error: new MistyBerrySdkMcpRpcError(-32601, "Method not allowed", "method_not_found"));
            return (JsonSerializer.Serialize(denied, KernelJsonContext.Default.MistyBerrySdkMcpRpcResponse), false, null);
        }

        if (request.Method == "notifications/initialized")
        {
            return (null, false, null);
        }

        if (request.Method == "ping")
        {
            var pong = new MistyBerrySdkMcpRpcResponse("2.0", request.Id, Result: new JsonObject());
            return (JsonSerializer.Serialize(pong, KernelJsonContext.Default.MistyBerrySdkMcpRpcResponse), false, null);
        }

        if (request.Method == "initialize")
        {
            var initResult = new JsonObject
            {
                ["protocolVersion"] = "2024-11-05",
                ["capabilities"] = new JsonObject
                {
                    ["tools"] = new JsonObject { ["listChanged"] = false }
                },
                ["serverInfo"] = new JsonObject
                {
                    ["name"] = "mistyberry-cleanroom-mcp",
                    ["version"] = "1.0.0"
                }
            };
            var resp = new MistyBerrySdkMcpRpcResponse("2.0", request.Id, Result: initResult);
            return (JsonSerializer.Serialize(resp, KernelJsonContext.Default.MistyBerrySdkMcpRpcResponse), false, null);
        }

        var rpcResponse = await rpcHandler(request, ct).ConfigureAwait(false);
        var errorCode = rpcResponse.Error?.ErrorCode;
        var closeAfter = errorCode == "ticket_budget_exceeded";
        var tripReason = errorCode is "ticket_revoked" or "ticket_expired" or "ticket_not_found" ? errorCode : null;
        return (JsonSerializer.Serialize(rpcResponse, KernelJsonContext.Default.MistyBerrySdkMcpRpcResponse), closeAfter, tripReason);
    }

    /// <summary>
    /// 停止监听, 关闭所有桥接连接并移除临时套接字文件
    /// </summary>
    /// <returns>异步清理任务</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        try
        {
            await circuitBreakerCts.CancelAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            // 已释放时忽略
        }

        try
        {
            listener.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // 已释放时忽略
        }

        CloseAllActiveSockets();
        await Task.WhenAll(
            acceptTask.ContinueWith(_ => { }, TaskScheduler.Default),
            watchTask.ContinueWith(_ => { }, TaskScheduler.Default)).ConfigureAwait(false);

        try
        {
            if (File.Exists(socketPath))
            {
                File.Delete(socketPath);
            }
        }
        catch (IOException)
        {
            // 清理临时目录时会兜底移除
        }

        circuitBreakerCts.Dispose();
    }
}
