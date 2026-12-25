using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Harbor.AppSdk;

/// <summary>
/// 表示软件包调用内核系统能力网关失败时抛出的带状态码异常
/// </summary>
public sealed class HarborSdkException : Exception
{
    /// <summary>
    /// 初始化内核 SDK 调用异常
    /// </summary>
    /// <param name="statusCode">HTTP 状态码</param>
    /// <param name="errorCode">稳定机器错误码</param>
    /// <param name="message">可读错误说明</param>
    public HarborSdkException(int statusCode, string errorCode, string message)
        : base(message)
    {
        StatusCode = statusCode;
        ErrorCode = errorCode;
    }

    /// <summary>
    /// 获取网关返回的 HTTP 状态码
    /// </summary>
    public int StatusCode { get; }

    /// <summary>
    /// 获取网关返回的稳定机器错误码
    /// </summary>
    public string ErrorCode { get; }
}

/// <summary>
/// 供 .hpkg 后端进程通过 HARBOR_KERNEL_SDK_SOCKET Unix 域套接字零反射调用 OS 集成能力的客户端
/// </summary>
public sealed class HarborKernelSdkClient : IDisposable
{
    /// <summary>
    /// 绑定至内核 SDK Unix 域套接字的内部 HTTP 客户端
    /// </summary>
    private readonly HttpClient _http;

    /// <summary>
    /// 使用指定套接字路径与实例令牌初始化内核能力客户端
    /// </summary>
    /// <param name="kernelSdkSocketPath">内核 SDK Unix 域套接字路径</param>
    /// <param name="instanceToken">内核启动当前软件实例时签发的认证令牌</param>
    public HarborKernelSdkClient(string kernelSdkSocketPath, string instanceToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kernelSdkSocketPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceToken);

        var fullPath = Path.GetFullPath(kernelSdkSocketPath);
        var handler = new SocketsHttpHandler
        {
            ConnectCallback = async (_, ct) =>
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(fullPath), ct).ConfigureAwait(false);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        };

        _http = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://harbor-kernel-sdk.local"),
            Timeout = TimeSpan.FromSeconds(30),
        };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", instanceToken);
    }

    /// <summary>
    /// 从当前进程环境变量 HARBOR_KERNEL_SDK_SOCKET 与 HARBOR_APP_INSTANCE_TOKEN 创建客户端
    /// </summary>
    /// <returns>就绪的内核 SDK 客户端实例</returns>
    public static HarborKernelSdkClient CreateFromEnvironment()
    {
        var sock = Environment.GetEnvironmentVariable(HarborAppHost.EnvKernelSdkSocket)
                   ?? throw new InvalidOperationException($"缺少环境变量 {HarborAppHost.EnvKernelSdkSocket}");
        var token = Environment.GetEnvironmentVariable(HarborAppHost.EnvInstanceToken)
                    ?? throw new InvalidOperationException($"缺少环境变量 {HarborAppHost.EnvInstanceToken}");
        return new HarborKernelSdkClient(sock, token);
    }

    /// <summary>
    /// 查询当前软件实例身份, 私有数据目录与已获批的系统能力集合
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>软件运行时上下文快照</returns>
    public Task<HarborSdkContextResponse> GetContextAsync(CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Get,
            "/sdk/v1/context",
            bodyJson: null,
            HarborAppSdkJsonContext.Default.HarborSdkContextResponse,
            cancellationToken);

    /// <summary>
    /// 按引用键借用读取单条已授权给当前软件的密钥明文 (需 secrets.read 能力)
    /// </summary>
    /// <param name="secretKey">密钥引用键名</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>单次解密结果</returns>
    public Task<HarborSdkSecretResponse> GetSecretAsync(string secretKey, CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Get,
            $"/sdk/v1/secrets/{Uri.EscapeDataString(secretKey)}",
            bodyJson: null,
            HarborAppSdkJsonContext.Default.HarborSdkSecretResponse,
            cancellationToken);

    /// <summary>
    /// 向 OS 桌面统一收件箱投递系统通知 (需 notifications.send 能力)
    /// </summary>
    /// <param name="request">通知标题与正文</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>生成的通知消息标识</returns>
    public Task<HarborSdkNotificationResponse> SendNotificationAsync(
        HarborSdkNotificationRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/notifications/send",
            JsonSerializer.Serialize(request, HarborAppSdkJsonContext.Default.HarborSdkNotificationRequest),
            HarborAppSdkJsonContext.Default.HarborSdkNotificationResponse,
            cancellationToken);

    /// <summary>
    /// 调用 OS AI 底座进行模型推理并自动计入软件归属成本账本 (需 ai.invoke 能力)
    /// </summary>
    /// <param name="request">对话提示词请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>模型回复与 Token 成本</returns>
    public Task<HarborSdkAiChatResponse> ChatCompletionAsync(
        HarborSdkAiChatRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/ai/chat",
            JsonSerializer.Serialize(request, HarborAppSdkJsonContext.Default.HarborSdkAiChatRequest),
            HarborAppSdkJsonContext.Default.HarborSdkAiChatResponse,
            cancellationToken);

    /// <summary>
    /// 列举受控工作区指定相对路径下的文件条目 (需 workspace.read 或 workspace.rw 能力)
    /// </summary>
    /// <param name="relativePath">工作区相对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工作区目录列表</returns>
    public Task<HarborSdkWorkspaceListResponse> ListWorkspaceAsync(
        string relativePath = "",
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Get,
            $"/sdk/v1/workspace/list?path={Uri.EscapeDataString(relativePath)}",
            bodyJson: null,
            HarborAppSdkJsonContext.Default.HarborSdkWorkspaceListResponse,
            cancellationToken);

    /// <summary>
    /// 读取受控工作区内的 UTF-8 文本文件 (需 workspace.read 或 workspace.rw 能力)
    /// </summary>
    /// <param name="relativePath">工作区相对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>文件内容载荷</returns>
    public Task<HarborSdkWorkspaceTextPayload> ReadWorkspaceTextAsync(
        string relativePath,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Get,
            $"/sdk/v1/workspace/text?path={Uri.EscapeDataString(relativePath)}",
            bodyJson: null,
            HarborAppSdkJsonContext.Default.HarborSdkWorkspaceTextPayload,
            cancellationToken);

    /// <summary>
    /// 向受控工作区写入 UTF-8 文本文件 (需 workspace.rw 能力)
    /// </summary>
    /// <param name="payload">路径与文本内容</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已保存文件载荷</returns>
    public Task<HarborSdkWorkspaceTextPayload> WriteWorkspaceTextAsync(
        HarborSdkWorkspaceTextPayload payload,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Put,
            "/sdk/v1/workspace/text",
            JsonSerializer.Serialize(payload, HarborAppSdkJsonContext.Default.HarborSdkWorkspaceTextPayload),
            HarborAppSdkJsonContext.Default.HarborSdkWorkspaceTextPayload,
            cancellationToken);

    /// <summary>
    /// 释放内部套接字 HTTP 客户端资源
    /// </summary>
    public void Dispose() => _http.Dispose();

    /// <summary>
    /// 执行零反射 HTTP 请求并解析响应或错误信封
    /// </summary>
    /// <typeparam name="TResult">响应契约类型</typeparam>
    /// <param name="method">HTTP 方法</param>
    /// <param name="path">请求路径</param>
    /// <param name="bodyJson">可选序列化请求体</param>
    /// <param name="typeInfo">源生成响应类型元数据</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>反序列化后的强类型结果</returns>
    private async Task<TResult> SendAsync<TResult>(
        HttpMethod method,
        string path,
        string? bodyJson,
        JsonTypeInfo<TResult> typeInfo,
        CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, path);
        if (bodyJson is not null)
        {
            req.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
        }

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        var raw = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            HarborSdkErrorResponse? err = null;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                try
                {
                    err = JsonSerializer.Deserialize(raw, HarborAppSdkJsonContext.Default.HarborSdkErrorResponse);
                }
                catch (JsonException)
                {
                }
            }

            throw new HarborSdkException(
                (int)resp.StatusCode,
                err?.Code ?? $"http_{(int)resp.StatusCode}",
                err?.Message ?? $"Kernel SDK returned HTTP {(int)resp.StatusCode}");
        }

        return JsonSerializer.Deserialize(raw, typeInfo)
               ?? throw new HarborSdkException(502, "sdk_empty_response", "Kernel SDK returned null payload");
    }
}
