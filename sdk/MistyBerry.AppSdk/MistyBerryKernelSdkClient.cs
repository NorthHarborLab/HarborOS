using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http;

namespace MistyBerry.AppSdk;

/// <summary>
/// 表示软件包调用内核系统能力网关失败时抛出的带状态码异常
/// </summary>
public sealed class MistyBerrySdkException : Exception
{
    /// <summary>
    /// 初始化内核 SDK 调用异常
    /// </summary>
    /// <param name="statusCode">HTTP 状态码</param>
    /// <param name="errorCode">稳定机器错误码</param>
    /// <param name="message">可读错误说明</param>
    public MistyBerrySdkException(int statusCode, string errorCode, string message)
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
/// 供 .mbpkg 后端进程通过 MISTYBERRY_KERNEL_SDK_SOCKET Unix 域套接字零反射调用 OS 集成能力的客户端
/// </summary>
public sealed class MistyBerryKernelSdkClient : IMistyBerryKernelSdkClient, IDisposable
{
    /// <summary>
    /// 幂等 GET 请求在目标套接字首次唤醒瞬态连接阶段失败时的短退避等待毫秒序列
    /// </summary>
    private static readonly int[] IdempotentGetRetryDelaysMs = [20, 50];

    /// <summary>
    /// 绑定至内核 SDK Unix 域套接字的内部 HTTP 客户端
    /// </summary>
    private readonly HttpClient _http;

    /// <summary>
    /// 仅在发送当前请求时读取入站链路, 不向共享客户端缓存任何用户凭据
    /// </summary>
    private static readonly HttpContextAccessor RequestContext = new();

    /// <summary>
    /// 当前作用域视图显式绑定的委托任务令牌或在途追踪头
    /// </summary>
    private readonly (string Name, string Value)? _explicitIdentity;

    /// <summary>
    /// 标记当前实例是否拥有并负责释放底层套接字 HTTP 传输资源
    /// </summary>
    private readonly bool _ownsTransport;

    /// <summary>
    /// 从内核注入的单值请求头选择任务或在途标识, 不传播账号与提权标记
    /// </summary>
    /// <returns>受内核二次核验的请求头, 后台应用自身调用返回空值</returns>
    private static (string Name, string Value)? AmbientRequestIdentity()
    {
        var headers = RequestContext.HttpContext?.Request.Headers;
        if (headers is null)
        {
            return null;
        }

        var task = headers[MistyBerryAppHost.HeaderDelegatedTaskToken];
        var trace = headers[MistyBerryAppHost.HeaderTraceId];
        if (task.Count == 1 && !string.IsNullOrWhiteSpace(task[0]))
        {
            return (MistyBerryAppHost.HeaderDelegatedTaskToken, task[0]!);
        }

        return trace.Count == 1 && !string.IsNullOrWhiteSpace(trace[0])
            ? (MistyBerryAppHost.HeaderTraceId, trace[0]!)
            : null;
    }

    /// <summary>
    /// 优先返回显式身份作用域绑定的请求头, 未绑定时回退读取当前入站 HTTP 上下文
    /// </summary>
    /// <returns>生效的单值身份关联请求头, 无上下文时返回空值</returns>
    private (string Name, string Value)? ResolveEffectiveIdentity() =>
        _explicitIdentity ?? AmbientRequestIdentity();

    /// <summary>
    /// 校验显式绑定的请求头令牌不包含空白或换行控制字符
    /// </summary>
    /// <param name="token">待绑定的令牌文本</param>
    /// <param name="paramName">调用方参数名称</param>
    /// <returns>去除首尾空白后的安全令牌文本</returns>
    private static string ValidateIdentityToken(string token, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token, paramName);
        var trimmed = token.Trim();
        foreach (var ch in trimmed)
        {
            if (char.IsControl(ch))
            {
                throw new ArgumentException("身份关联令牌不得包含控制字符", paramName);
            }
        }

        return trimmed;
    }

    /// <summary>
    /// 供流式 WebSocket 连接复用的无默认鉴权头套接字调用器
    /// </summary>
    private readonly HttpMessageInvoker _wsInvoker;

    /// <summary>
    /// 当前软件实例认证令牌
    /// </summary>
    private readonly string _instanceToken;

    /// <summary>
    /// 初始化共享底层套接字连接并固定注入显式身份头的轻量级非拥有视图
    /// </summary>
    /// <param name="http">共享 HTTP 客户端</param>
    /// <param name="wsInvoker">共享 WebSocket 消息调用器</param>
    /// <param name="instanceToken">软件实例认证令牌</param>
    /// <param name="explicitIdentity">显式绑定的请求头键值</param>
    private MistyBerryKernelSdkClient(
        HttpClient http,
        HttpMessageInvoker wsInvoker,
        string instanceToken,
        (string Name, string Value) explicitIdentity)
    {
        _http = http;
        _wsInvoker = wsInvoker;
        _instanceToken = instanceToken;
        _explicitIdentity = explicitIdentity;
        _ownsTransport = false;
    }

    /// <summary>
    /// 使用指定套接字路径与实例令牌初始化内核能力客户端
    /// </summary>
    /// <param name="kernelSdkSocketPath">内核 SDK Unix 域套接字路径</param>
    /// <param name="instanceToken">内核启动当前软件实例时签发的认证令牌</param>
    public MistyBerryKernelSdkClient(string kernelSdkSocketPath, string instanceToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kernelSdkSocketPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceToken);

        _instanceToken = instanceToken;
        _explicitIdentity = null;
        _ownsTransport = true;
        var fullPath = Path.GetFullPath(kernelSdkSocketPath);
        SocketsHttpHandler CreateHandler() => new()
        {
            ResponseDrainTimeout = TimeSpan.Zero,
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

        _http = new HttpClient(CreateHandler())
        {
            BaseAddress = new Uri("http://mistyberry-kernel-sdk.local"),
            Timeout = Timeout.InfiniteTimeSpan,
        };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", instanceToken);
        _wsInvoker = new HttpMessageInvoker(CreateHandler());
    }

    /// <summary>
    /// 从当前进程环境变量 MISTYBERRY_KERNEL_SDK_SOCKET 与 MISTYBERRY_APP_INSTANCE_TOKEN 创建客户端
    /// </summary>
    /// <returns>就绪的内核 SDK 客户端实例</returns>
    public static MistyBerryKernelSdkClient CreateFromEnvironment()
    {
        var sock = Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvKernelSdkSocket)
                   ?? throw new InvalidOperationException($"缺少环境变量 {MistyBerryAppHost.EnvKernelSdkSocket}");
        var token = Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvInstanceToken)
                    ?? throw new InvalidOperationException($"缺少环境变量 {MistyBerryAppHost.EnvInstanceToken}");
        return new MistyBerryKernelSdkClient(sock, token);
    }

    /// <summary>
    /// 创建显式绑定后台委托任务令牌的轻量级客户端视图, 使脱离请求上下文的异步队列持续携带指定委托身份
    /// </summary>
    /// <param name="delegatedTaskToken">经内核登记签发的后台委托任务令牌</param>
    /// <returns>在所有出站 HTTP 与 WebSocket 请求上显式注入 X-MistyBerry-Task-Token 的客户端视图</returns>
    public IMistyBerryKernelSdkClient WithDelegatedTask(string delegatedTaskToken)
    {
        var validated = ValidateIdentityToken(delegatedTaskToken, nameof(delegatedTaskToken));
        return new MistyBerryKernelSdkClient(
            _http,
            _wsInvoker,
            _instanceToken,
            (MistyBerryAppHost.HeaderDelegatedTaskToken, validated));
    }

    /// <summary>
    /// 创建显式绑定前台在途链路追踪标识的轻量级客户端视图, 避免异步通道切换丢失请求追踪头
    /// </summary>
    /// <param name="traceId">内核网关注入的在途请求链路追踪标识</param>
    /// <returns>在所有出站 HTTP 与 WebSocket 请求上显式注入 X-MistyBerry-Trace-Id 的客户端视图</returns>
    public IMistyBerryKernelSdkClient WithCallerTrace(string traceId)
    {
        var validated = ValidateIdentityToken(traceId, nameof(traceId));
        return new MistyBerryKernelSdkClient(
            _http,
            _wsInvoker,
            _instanceToken,
            (MistyBerryAppHost.HeaderTraceId, validated));
    }

    /// <summary>
    /// 查询当前软件实例身份, 私有数据目录与已获批的系统能力集合
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>软件运行时上下文快照</returns>
    public Task<MistyBerrySdkContextResponse> GetContextAsync(CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Get,
            "/sdk/v1/context",
            content: null,
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkContextResponse,
            cancellationToken);

    /// <summary>
    /// 按引用键借用读取单条已授权给当前软件的密钥明文 (需 secrets.read 能力)
    /// </summary>
    /// <param name="secretKey">密钥引用键名</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>单次解密结果</returns>
    public Task<MistyBerrySdkSecretResponse> GetSecretAsync(string secretKey, CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Get,
            $"/sdk/v1/secrets/{Uri.EscapeDataString(secretKey)}",
            content: null,
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSecretResponse,
            cancellationToken);

    /// <summary>
    /// 向 OS 桌面统一收件箱投递系统通知 (需 notifications.send 能力)
    /// </summary>
    /// <param name="request">通知标题与正文</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>生成的通知消息标识</returns>
    public Task<MistyBerrySdkNotificationResponse> SendNotificationAsync(
        MistyBerrySdkNotificationRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/notifications/send",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkNotificationRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkNotificationResponse,
            cancellationToken);

    /// <summary>
    /// 在获准候选中决策或重排, 不支持时保留调用方的本地规则
    /// </summary>
    /// <param name="request">用途与有界候选</param>
    /// <param name="cancellationToken">取消本次调用的令牌</param>
    /// <returns>候选编号或失败原因</returns>
    public async Task<MistyBerryAiCandidateResult> RouteCandidatesAsync(MistyBerryAiCandidateRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            return await SendAsync(HttpMethod.Post, "/sdk/v1/ai/candidates",
                JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerryAiCandidateRequest),
                MistyBerryAppSdkJsonContext.Default.MistyBerryAiCandidateResult, cancellationToken).ConfigureAwait(false);
        }
        catch (MistyBerrySdkException ex) when (ex.StatusCode == 404)
        {
            return new("unsupported", []);
        }
    }

    /// <summary>
    /// 调用 OS AI 底座进行模型推理并自动计入软件归属成本账本 (需 ai.invoke 能力)
    /// </summary>
    /// <param name="request">对话提示词请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>模型回复与 Token 成本</returns>
    public Task<MistyBerrySdkAiChatResponse> ChatCompletionAsync(
        MistyBerrySdkAiChatRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/ai/chat",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiChatRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiChatResponse,
            cancellationToken);

    /// <summary>
    /// 列举受控工作区指定相对路径下的文件条目 (需 workspace.read 或 workspace.rw 能力)
    /// </summary>
    /// <param name="relativePath">工作区相对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工作区目录列表</returns>
    public Task<MistyBerrySdkWorkspaceListResponse> ListWorkspaceAsync(
        string relativePath = "",
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Get,
            $"/sdk/v1/workspace/list?path={Uri.EscapeDataString(relativePath)}",
            content: null,
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkWorkspaceListResponse,
            cancellationToken);

    /// <summary>
    /// 读取受控工作区内的 UTF-8 文本文件 (需 workspace.read 或 workspace.rw 能力)
    /// </summary>
    /// <param name="relativePath">工作区相对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>文件内容载荷</returns>
    public Task<MistyBerrySdkWorkspaceTextPayload> ReadWorkspaceTextAsync(
        string relativePath,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Get,
            $"/sdk/v1/workspace/text?path={Uri.EscapeDataString(relativePath)}",
            content: null,
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkWorkspaceTextPayload,
            cancellationToken);

    /// <summary>
    /// 向受控工作区写入 UTF-8 文本文件 (需 workspace.rw 能力)
    /// </summary>
    /// <param name="payload">路径与文本内容</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已保存文件载荷</returns>
    public Task<MistyBerrySdkWorkspaceTextPayload> WriteWorkspaceTextAsync(
        MistyBerrySdkWorkspaceTextPayload payload,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Put,
            "/sdk/v1/workspace/text",
            JsonBody(payload, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkWorkspaceTextPayload),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkWorkspaceTextPayload,
            cancellationToken);

    /// <summary>
    /// 查询用户所选文件或目录的授权信息
    /// </summary>
    /// <param name="grantToken">文件授权令牌</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>授权信息</returns>
    public Task<MistyBerrySdkFileGrantInfo> GetFileGrantInfoAsync(
        string grantToken,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Get,
            GrantPath(grantToken, "info"),
            null,
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkFileGrantInfo,
            cancellationToken);

    /// <summary>
    /// 列举用户授权目录中的条目
    /// </summary>
    /// <param name="grantToken">文件授权令牌</param>
    /// <param name="relativePath">授权目录内的可选相对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>目录条目列表</returns>
    public Task<MistyBerrySdkFileGrantListResponse> ListFileGrantAsync(
        string grantToken,
        string? relativePath = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Get,
            GrantPath(grantToken, "list", relativePath),
            null,
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkFileGrantListResponse,
            cancellationToken);

    /// <summary>
    /// 读取授权文件的原始字节
    /// </summary>
    /// <param name="grantToken">文件授权令牌</param>
    /// <param name="relativePath">授权目录内的可选相对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>文件字节数组</returns>
    public async Task<byte[]> ReadFileGrantBytesAsync(
        string grantToken,
        string? relativePath = null,
        CancellationToken cancellationToken = default)
    {
        using (var request = new HttpRequestMessage(HttpMethod.Get, GrantPath(grantToken, "read", relativePath)))
        {
            using (var response = await SendCheckedAsync(request, cancellationToken).ConfigureAwait(false))
            {
                return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 按 UTF-8 解码授权文件
    /// </summary>
    /// <param name="grantToken">文件授权令牌</param>
    /// <param name="relativePath">授权目录内的可选相对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>文件文本</returns>
    public async Task<string> ReadFileGrantTextAsync(
        string grantToken,
        string? relativePath = null,
        CancellationToken cancellationToken = default) =>
        Encoding.UTF8.GetString(await ReadFileGrantBytesAsync(grantToken, relativePath, cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// 向授权文件写入原始字节
    /// </summary>
    /// <param name="grantToken">文件授权令牌</param>
    /// <param name="content">文件字节数组</param>
    /// <param name="relativePath">授权目录内的可选相对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>写入任务</returns>
    public Task WriteFileGrantBytesAsync(
        string grantToken,
        byte[] content,
        string? relativePath = null,
        CancellationToken cancellationToken = default) =>
        SendCommandAsync(
            HttpMethod.Put,
            GrantPath(grantToken, "write", relativePath),
            new ByteArrayContent(content) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } },
            cancellationToken);

    /// <summary>
    /// 列举当前软件的定时任务 (需 cron.schedule 能力)
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>定时任务列表</returns>
    public Task<MistyBerrySdkCronListResponse> ListCronJobsAsync(
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Get,
            "/sdk/v1/cron",
            null,
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkCronListResponse,
            cancellationToken);

    /// <summary>
    /// 创建或更新定时任务 (需 cron.schedule 能力)
    /// </summary>
    /// <param name="request">任务配置</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已保存的定时任务</returns>
    public Task<MistyBerrySdkCronJob> UpsertCronJobAsync(
        MistyBerrySdkCronJobRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/cron",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkCronJobRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkCronJob,
            cancellationToken);

    /// <summary>
    /// 删除定时任务 (需 cron.schedule 能力)
    /// </summary>
    /// <param name="jobKey">软件内任务键</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>删除任务</returns>
    public Task DeleteCronJobAsync(
        string jobKey,
        CancellationToken cancellationToken = default) =>
        SendCommandAsync(
            HttpMethod.Delete,
            $"/sdk/v1/cron/{Segment(jobKey)}",
            null,
            cancellationToken);

    /// <summary>
    /// 投递系统事件 (需 events.bus 能力)
    /// </summary>
    /// <param name="request">事件主题与载荷</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>事件回执</returns>
    public Task<MistyBerrySdkEventPublishResponse> PublishEventAsync(
        MistyBerrySdkEventPublishRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/events/publish",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkEventPublishRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkEventPublishResponse,
            cancellationToken);

    /// <summary>
    /// 从游标之后拉取系统事件 (需 events.bus 能力)
    /// </summary>
    /// <param name="topic">事件主题</param>
    /// <param name="afterId">上次读取的事件序号</param>
    /// <param name="limit">单次读取上限</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>新事件列表</returns>
    public Task<MistyBerrySdkEventPollResponse> PollEventsAsync(
        string topic,
        long afterId = 0,
        int limit = 100,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Get,
            FormattableString.Invariant($"/sdk/v1/events/poll?topic={Uri.EscapeDataString(topic)}&afterId={afterId}&limit={limit}"),
            null,
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkEventPollResponse,
            cancellationToken);

    /// <summary>
    /// 通过内核执行受控宿主机命令
    /// </summary>
    /// <param name="request">命令参数与执行约束</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>命令执行结果</returns>
    public Task<MistyBerrySdkHostExecResponse> ExecHostCommandAsync(
        MistyBerrySdkHostExecRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/host/exec",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkHostExecRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkHostExecResponse,
            cancellationToken,
            request.TimeoutSeconds);

    /// <summary>
    /// 创建受控宿主机伪终端
    /// </summary>
    /// <param name="request">伪终端启动配置</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>新会话信息</returns>
    public Task<MistyBerrySdkHostPtyOpenResponse> OpenHostPtyAsync(
        MistyBerrySdkHostPtyOpenRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/host/pty",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkHostPtyOpenRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkHostPtyOpenResponse,
            cancellationToken);

    /// <summary>
    /// 向伪终端写入输入文本
    /// </summary>
    /// <param name="sessionId">伪终端会话标识</param>
    /// <param name="data">输入文本</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>写入任务</returns>
    public Task WriteHostPtyInputAsync(
        string sessionId,
        string data,
        CancellationToken cancellationToken = default) =>
        SendCommandAsync(
            HttpMethod.Post,
            $"/sdk/v1/host/pty/{Segment(sessionId)}/input",
            JsonBody(new MistyBerrySdkHostPtyInputRequest(data), MistyBerryAppSdkJsonContext.Default.MistyBerrySdkHostPtyInputRequest),
            cancellationToken);

    /// <summary>
    /// 调整伪终端的行列数
    /// </summary>
    /// <param name="sessionId">伪终端会话标识</param>
    /// <param name="cols">终端列数</param>
    /// <param name="rows">终端行数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>调整任务</returns>
    public Task ResizeHostPtyAsync(
        string sessionId,
        int cols,
        int rows,
        CancellationToken cancellationToken = default) =>
        SendCommandAsync(
            HttpMethod.Post,
            $"/sdk/v1/host/pty/{Segment(sessionId)}/resize",
            JsonBody(new MistyBerrySdkHostPtyResizeRequest(cols, rows), MistyBerryAppSdkJsonContext.Default.MistyBerrySdkHostPtyResizeRequest),
            cancellationToken);

    /// <summary>
    /// 读取伪终端增量输出
    /// </summary>
    /// <param name="sessionId">伪终端会话标识</param>
    /// <param name="afterOffset">上次读取的偏移量</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>输出文本与下一偏移量</returns>
    public Task<MistyBerrySdkHostPtyOutputResponse> ReadHostPtyOutputAsync(
        string sessionId,
        long? afterOffset = null,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Get,
            $"/sdk/v1/host/pty/{Segment(sessionId)}/read" +
            (afterOffset is null ? "" : FormattableString.Invariant($"?afterOffset={afterOffset}")),
            null,
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkHostPtyOutputResponse,
            cancellationToken);

    /// <summary>
    /// 关闭伪终端会话
    /// </summary>
    /// <param name="sessionId">伪终端会话标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>关闭任务</returns>
    public Task CloseHostPtyAsync(
        string sessionId,
        CancellationToken cancellationToken = default) =>
        SendCommandAsync(
            HttpMethod.Delete,
            $"/sdk/v1/host/pty/{Segment(sessionId)}",
            null,
            cancellationToken);

    /// <summary>
    /// 通过内核转发受控 Docker 请求
    /// </summary>
    /// <param name="request">Docker 请求参数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>代理响应</returns>
    public Task<MistyBerrySdkDockerProxyResponse> ProxyDockerAsync(
        MistyBerrySdkDockerProxyRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/host/docker",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkDockerProxyRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkDockerProxyResponse,
            cancellationToken);

    /// <summary>
    /// 申请软件专属托管数据库
    /// </summary>
    /// <param name="request">数据库配置请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>数据库配置</returns>
    public Task<MistyBerrySdkDatabaseProvisionResponse> ProvisionDatabaseAsync(
        MistyBerrySdkDatabaseProvisionRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/databases/provision",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkDatabaseProvisionRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkDatabaseProvisionResponse,
            cancellationToken);

    /// <summary>
    /// 申请软件专属托管缓存
    /// </summary>
    /// <param name="request">缓存配置请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>缓存配置</returns>
    public Task<MistyBerrySdkCacheProvisionResponse> ProvisionCacheAsync(
        MistyBerrySdkCacheProvisionRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/cache/provision",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkCacheProvisionRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkCacheProvisionResponse,
            cancellationToken);

    /// <summary>
    /// 调用系统 AI 生成文本向量 (需 ai.invoke 能力)
    /// </summary>
    /// <param name="request">文本向量请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>文本向量与用量</returns>
    public Task<MistyBerrySdkAiEmbeddingResponse> CreateEmbeddingsAsync(
        MistyBerrySdkAiEmbeddingRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/ai/embeddings",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiEmbeddingRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiEmbeddingResponse,
            cancellationToken);

    /// <summary>
    /// 逐行读取系统 AI 推送的 SSE 对话增量 (需 ai.invoke 能力)
    /// </summary>
    /// <param name="request">对话请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按到达顺序返回的增量序列</returns>
    public async IAsyncEnumerable<MistyBerrySdkAiStreamChunk> StreamChatCompletionAsync(
        MistyBerrySdkAiChatRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using (var message = new HttpRequestMessage(HttpMethod.Post, "/sdk/v1/ai/chat/stream"))
        {
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
            message.Content = JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiChatRequest);
            using (var response = await SendCheckedAsync(message, cancellationToken, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!line.StartsWith("data:", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        var data = line[5..].Trim();
                        if (data == "[DONE]")
                        {
                            yield break;
                        }

                        if (data.Length == 0)
                        {
                            continue;
                        }

                        var chunk = JsonSerializer.Deserialize(data, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiStreamChunk)
                                    ?? throw new MistyBerrySdkException(502, "sdk_empty_response", "Kernel SDK returned null chunk");
                        yield return chunk;
                        if (chunk.Done)
                        {
                            yield break;
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// 校验并编码单个路由段, 避免标识被解释为相对路径
    /// </summary>
    /// <param name="value">未经编码的标识</param>
    /// <returns>可嵌入路径的标识</returns>
    private static string Segment(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (value is "." or "..")
        {
            throw new ArgumentException("路由标识不能为相对目录", nameof(value));
        }

        return Uri.EscapeDataString(value);
    }

    /// <summary>
    /// 生成授权文件操作的请求路径
    /// </summary>
    /// <param name="token">授权令牌</param>
    /// <param name="operation">操作名称</param>
    /// <param name="relativePath">可选相对路径</param>
    /// <returns>包含可选路径参数的请求地址</returns>
    private static string GrantPath(string token, string operation, string? relativePath = null) =>
        $"/sdk/v1/file-grants/{Segment(token)}/{operation}" +
        (relativePath is null ? "" : $"?path={Uri.EscapeDataString(relativePath)}");

    /// <summary>
    /// 使用源生成元数据构造具有明确字节长度的 JSON 请求体
    /// </summary>
    /// <typeparam name="T">请求契约类型</typeparam>
    /// <param name="value">请求数据</param>
    /// <param name="typeInfo">源生成请求元数据</param>
    /// <returns>UTF-8 编码的 JSON 请求内容</returns>
    private static HttpContent JsonBody<T>(T value, JsonTypeInfo<T> typeInfo) =>
        new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(value, typeInfo))
        {
            Headers = { ContentType = new MediaTypeHeaderValue("application/json") },
        };

    /// <summary>
    /// 执行无需解析成功响应体的命令
    /// </summary>
    /// <param name="method">请求方法</param>
    /// <param name="path">请求路径</param>
    /// <param name="content">可选请求内容</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>请求完成任务</returns>
    private async Task SendCommandAsync(HttpMethod method, string path, HttpContent? content, CancellationToken ct)
    {
        using (var request = new HttpRequestMessage(method, path) { Content = content })
        {
            var response = await SendCheckedAsync(request, ct).ConfigureAwait(false);
            response.Dispose();
        }
    }

    /// <summary>
    /// 发送认证请求并将网关错误统一转换为 SDK 异常
    /// </summary>
    /// <param name="request">请求消息</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="completion">响应缓冲策略</param>
    /// <param name="executionSeconds">可选命令执行时限, 为长命令额外预留传输时间</param>
    /// <returns>交由调用方释放的成功响应</returns>
    private async Task<HttpResponseMessage> SendCheckedAsync(
        HttpRequestMessage request,
        CancellationToken ct,
        HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead,
        int? executionSeconds = null)
    {
        HttpResponseMessage response;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            var seconds = Math.Max(30L, executionSeconds.GetValueOrDefault() + 5L);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(Math.Min(seconds * 1000, uint.MaxValue - 1)));
            if (!request.Headers.Contains(MistyBerryAppHost.HeaderDelegatedTaskToken) &&
                !request.Headers.Contains(MistyBerryAppHost.HeaderTraceId) &&
                ResolveEffectiveIdentity() is { } identity)
            {
                request.Headers.TryAddWithoutValidation(identity.Name, identity.Value);
            }

            response = await SendWithIdempotentGetRetryAsync(request, completion, timeout.Token).ConfigureAwait(false);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            MistyBerrySdkErrorResponse? error = null;
            try
            {
                error = await response.Content.ReadFromJsonAsync(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse, ct).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                // 非 JSON 错误页保留原始状态码
            }

            var status = (int)response.StatusCode;
            throw new MistyBerrySdkException(status, error?.Code ?? $"http_{status}", error?.Message ?? $"Kernel SDK returned HTTP {status}");
        }
    }

    /// <summary>
    /// 发送 HTTP 请求并为无请求体的幂等 GET 请求在套接字首次唤醒连接阶段瞬态失败时执行安全短退避重试
    /// </summary>
    /// <param name="request">原始 HTTP 请求消息</param>
    /// <param name="completion">响应缓冲完成选项</param>
    /// <param name="token">合并超时后的取消令牌</param>
    /// <returns>底层传输层返回的 HTTP 响应消息</returns>
    private async Task<HttpResponseMessage> SendWithIdempotentGetRetryAsync(
        HttpRequestMessage request,
        HttpCompletionOption completion,
        CancellationToken token)
    {
        var canRetryConnect = request.Method == HttpMethod.Get && request.Content is null;
        try
        {
            return await _http.SendAsync(request, completion, token).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (canRetryConnect && IsTransientConnectException(ex) && !token.IsCancellationRequested)
        {
            for (var attempt = 0; attempt < IdempotentGetRetryDelaysMs.Length; attempt++)
            {
                await Task.Delay(IdempotentGetRetryDelaysMs[attempt], token).ConfigureAwait(false);
                var cloned = CloneIdempotentGetRequest(request);
                try
                {
                    return await _http.SendAsync(cloned, completion, token).ConfigureAwait(false);
                }
                catch (HttpRequestException retryEx) when (
                    attempt + 1 < IdempotentGetRetryDelaysMs.Length &&
                    IsTransientConnectException(retryEx) &&
                    !token.IsCancellationRequested)
                {
                    cloned.Dispose();
                }
                catch
                {
                    cloned.Dispose();
                    throw;
                }
            }

            throw;
        }
    }

    /// <summary>
    /// 判断 HTTP 传输异常是否属于尚未发出任何请求字节的连接建立阶段瞬态故障
    /// </summary>
    /// <param name="exception">捕获的 HTTP 请求异常</param>
    /// <returns>确认为连接阶段瞬态异常时返回 true</returns>
    private static bool IsTransientConnectException(HttpRequestException exception)
    {
        if (exception.HttpRequestError == HttpRequestError.ConnectionError)
        {
            return true;
        }

        if (exception.InnerException is SocketException socketEx)
        {
            return socketEx.SocketErrorCode is SocketError.ConnectionRefused
                or SocketError.AddressNotAvailable
                or SocketError.TryAgain
                or SocketError.NetworkUnreachable
                or SocketError.HostUnreachable;
        }

        return exception.InnerException is FileNotFoundException or DirectoryNotFoundException;
    }

    /// <summary>
    /// 克隆无请求体的幂等 GET 请求头与目标地址以供瞬态重连重新发送
    /// </summary>
    /// <param name="source">原始 GET 请求</param>
    /// <returns>复制了全部请求头的全新请求实例</returns>
    private static HttpRequestMessage CloneIdempotentGetRequest(HttpRequestMessage source)
    {
        var clone = new HttpRequestMessage(source.Method, source.RequestUri)
        {
            Version = source.Version,
            VersionPolicy = source.VersionPolicy,
        };
        foreach (var header in source.Headers)
        {
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        return clone;
    }

    /// <summary>
    /// 列出当前应用获准访问的密钥脱敏元数据列表
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>密钥元数据响应</returns>
    public Task<MistyBerrySdkSecretListResponse> ListSecretsAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "/sdk/v1/secrets", null, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSecretListResponse, ct);

    /// <summary>
    /// 写入或更新归属当前应用的加密密钥记录
    /// </summary>
    /// <param name="secretKey">密钥唯一键名</param>
    /// <param name="request">写入载荷</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>脱敏密钥元数据</returns>
    public Task<MistyBerrySdkSecretMetadata> PutSecretAsync(string secretKey, MistyBerrySdkSecretPutRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Put, $"/sdk/v1/secrets/{Uri.EscapeDataString(secretKey)}",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSecretPutRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSecretMetadata, ct);

    /// <summary>
    /// 在授权目录内创建子目录
    /// </summary>
    /// <param name="token">授权令牌</param>
    /// <param name="relativePath">相对路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task FileGrantMkdirAsync(string token, string relativePath, CancellationToken ct = default) =>
        SendCommandAsync(HttpMethod.Post, $"/sdk/v1/file-grants/{Uri.EscapeDataString(token)}/mkdir",
            JsonBody(new MistyBerrySdkFileGrantMkdirRequest(relativePath), MistyBerryAppSdkJsonContext.Default.MistyBerrySdkFileGrantMkdirRequest), ct);

    /// <summary>
    /// 在授权目录内重命名条目
    /// </summary>
    /// <param name="token">授权令牌</param>
    /// <param name="relativePath">源相对路径</param>
    /// <param name="newName">新名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task FileGrantRenameAsync(string token, string relativePath, string newName, CancellationToken ct = default) =>
        SendCommandAsync(HttpMethod.Post, $"/sdk/v1/file-grants/{Uri.EscapeDataString(token)}/rename",
            JsonBody(new MistyBerrySdkFileGrantRenameRequest(relativePath, newName), MistyBerryAppSdkJsonContext.Default.MistyBerrySdkFileGrantRenameRequest), ct);

    /// <summary>
    /// 删除授权目录内的条目
    /// </summary>
    /// <param name="token">授权令牌</param>
    /// <param name="relativePath">相对路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task FileGrantDeleteAsync(string token, string relativePath, CancellationToken ct = default) =>
        SendCommandAsync(HttpMethod.Delete, $"/sdk/v1/file-grants/{Uri.EscapeDataString(token)}/delete?path={Uri.EscapeDataString(relativePath)}", null, ct);

    /// <summary>
    /// 解析授权文件的受控本地真实路径 (需 file-grants.realpath 能力)
    /// </summary>
    /// <param name="token">授权令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>真实路径解析结果</returns>
    public Task<MistyBerrySdkFileGrantResolvedPath> ResolveFileGrantPathAsync(string token, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"/sdk/v1/file-grants/{Uri.EscapeDataString(token)}/resolve-path", null,
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkFileGrantResolvedPath, ct);

    /// <summary>
    /// 写入结构化安全审计事件 (需 audit.write 能力)
    /// </summary>
    /// <param name="request">审计请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task WriteAuditAsync(MistyBerrySdkAuditWriteRequest request, CancellationToken ct = default) =>
        SendCommandAsync(HttpMethod.Post, "/sdk/v1/audit",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAuditWriteRequest), ct);

    /// <summary>
    /// 查询当前应用上报的全部后台任务
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>任务列表</returns>
    public Task<MistyBerrySdkTaskListResponse> ListTasksAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "/sdk/v1/tasks", null, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkTaskListResponse, ct);

    /// <summary>
    /// 创建或更新后台任务进度 (需 tasks.write 能力)
    /// </summary>
    /// <param name="request">任务快照</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>保存后的任务条目</returns>
    public Task<MistyBerrySdkTaskItem> UpsertTaskAsync(MistyBerrySdkTaskUpsertRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/sdk/v1/tasks",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkTaskUpsertRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkTaskItem, ct);

    /// <summary>
    /// 删除已上报的后台任务记录
    /// </summary>
    /// <param name="taskId">任务标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task DeleteTaskAsync(string taskId, CancellationToken ct = default) =>
        SendCommandAsync(HttpMethod.Delete, $"/sdk/v1/tasks/{Uri.EscapeDataString(taskId)}", null, ct);

    /// <summary>
    /// 签发 :83 端口本地开发服务预览票据 (需 preview.ticket 能力)
    /// </summary>
    /// <param name="request">预览票据请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>预览票据响应</returns>
    public Task<MistyBerrySdkPreviewTicketResponse> IssuePreviewTicketAsync(MistyBerrySdkPreviewTicketRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/sdk/v1/preview/tickets",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkPreviewTicketRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkPreviewTicketResponse, ct);

    /// <summary>
    /// 获取系统 AI 底座已启用的逻辑模型清单
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>逻辑模型清单</returns>
    public Task<MistyBerrySdkAiModelListResponse> ListAiModelsAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "/sdk/v1/ai/models", null, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiModelListResponse, ct);

    /// <summary>
    /// 探测本机可用 CLI 引擎列表
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>CLI 引擎目录</returns>
    public Task<MistyBerrySdkAiCliEngineListResponse> ListAiCliEnginesAsync(CancellationToken ct = default) =>
        ListAiCliEnginesAsync(refresh: false, ct);

    /// <summary>
    /// 探测本机可用 CLI 引擎列表并支持强制刷新缓存
    /// </summary>
    /// <param name="refresh">是否忽略当日缓存</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>CLI 引擎目录</returns>
    public Task<MistyBerrySdkAiCliEngineListResponse> ListAiCliEnginesAsync(bool refresh, CancellationToken ct = default) =>
        SendAsync(
            HttpMethod.Get,
            refresh ? "/sdk/v1/ai/cli-engines?refresh=true" : "/sdk/v1/ai/cli-engines",
            null,
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiCliEngineListResponse,
            ct);

    /// <summary>
    /// 发现指定本机 CLI 引擎的模型, 执行模式, 技能命令与订阅额度
    /// </summary>
    /// <param name="request">发现请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完整引擎目录</returns>
    public Task<MistyBerrySdkAiCliCatalogResponse> DiscoverAiCliEngineAsync(
        MistyBerrySdkAiCliDiscoverRequest request,
        CancellationToken ct = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/ai/cli/discover",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiCliDiscoverRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiCliCatalogResponse,
            ct,
            executionSeconds: 60);

    /// <summary>
    /// 经本机 CLI 执行无状态只读纯文本生成
    /// </summary>
    /// <param name="request">生成请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>回复结果</returns>
    public Task<MistyBerrySdkAiCliCompleteResponse> CompleteAiCliTextAsync(
        MistyBerrySdkAiCliCompleteRequest request,
        CancellationToken ct = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/ai/cli/complete",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiCliCompleteRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiCliCompleteResponse,
            ct,
            executionSeconds: 100);

    /// <summary>
    /// 在当前前台身份下操作已授权工作区内的 Codex 会话
    /// </summary>
    /// <param name="request">受限操作和目标标识</param>
    /// <param name="ct">调用取消信号</param>
    /// <returns>已过滤的操作结果</returns>
    public Task<MistyBerrySdkCodexResponse> ControlCodexAsync(MistyBerrySdkCodexRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/sdk/v1/ai/cli/codex",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkCodexRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkCodexResponse, ct, executionSeconds: 60);

    /// <summary>
    /// 在当前调用身份上下文内与内核建立流式 CLI 会话 SSE 连接并返回可后台消费的流对象
    /// </summary>
    /// <param name="request">流式 CLI 轮次请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已完成认证与响应头握手的流式会话句柄</returns>
    public async Task<MistyBerrySdkAiCliTurnStream> OpenAiCliTurnStreamAsync(
        MistyBerrySdkAiCliTurnRequest request,
        CancellationToken cancellationToken = default)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, "/sdk/v1/ai/cli/turns/stream");
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        message.Content = JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiCliTurnRequest);
        try
        {
            var response = await SendCheckedAsync(
                message,
                cancellationToken,
                HttpCompletionOption.ResponseHeadersRead,
                executionSeconds: 1800).ConfigureAwait(false);
            return new MistyBerrySdkAiCliTurnStream(message, response);
        }
        catch
        {
            message.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 经内核统一托管通道流式执行一轮本机 CLI 会话并逐帧读取归一化 SSE 事件
    /// </summary>
    /// <param name="request">流式 CLI 轮次请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按到达顺序返回的归一化事件序列</returns>
    public async IAsyncEnumerable<MistyBerrySdkAiCliTurnEvent> StreamAiCliTurnAsync(
        MistyBerrySdkAiCliTurnRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await using (var turnStream = await OpenAiCliTurnStreamAsync(request, cancellationToken).ConfigureAwait(false))
        {
            await foreach (var evt in turnStream.ReadEventsAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return evt;
            }
        }
    }

    /// <summary>
    /// 查询账号级 CLI 扩展清单
    /// </summary>
    /// <param name="request">扩展查询请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>扩展列表</returns>
    public Task<MistyBerrySdkAiCliExtensionsResponse> ListAiCliExtensionsAsync(
        MistyBerrySdkAiCliExtensionsRequest request,
        CancellationToken ct = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/ai/cli/extensions/list",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiCliExtensionsRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiCliExtensionsResponse,
            ct,
            executionSeconds: 40);

    /// <summary>
    /// 通过两阶段确认切换账号级 CLI 扩展启停状态
    /// </summary>
    /// <param name="request">变更请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>预览确认码或完成状态</returns>
    public Task<MistyBerrySdkAiCliExtensionChangeResponse> ChangeAiCliExtensionAsync(
        MistyBerrySdkAiCliExtensionChangeRequest request,
        CancellationToken ct = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/ai/cli/extensions/change",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiCliExtensionChangeRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiCliExtensionChangeResponse,
            ct,
            executionSeconds: 45);

    /// <summary>
    /// 向系统 AI 账本上报一次 CLI 引擎调用记录
    /// </summary>
    /// <param name="request">调用记录载荷</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步完成任务</returns>
    public Task RecordAiCliInvocationAsync(
        MistyBerrySdkAiCliInvocationRecordRequest request,
        CancellationToken ct = default) =>
        SendCommandAsync(
            HttpMethod.Post,
            "/sdk/v1/ai/cli/invocations",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiCliInvocationRecordRequest),
            ct);

    /// <summary>
    /// 通过内核 Unix 域套接字 WebSocket 启动无 PTY 双向流式子进程
    /// </summary>
    /// <param name="startRequest">启动参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已完成启动握手的 ClientWebSocket 连接</returns>
    public async Task<ClientWebSocket> OpenProcessStreamWebSocketAsync(
        MistyBerrySdkHostExecRequest startRequest,
        CancellationToken ct = default)
    {
        var ws = new ClientWebSocket();
        if (ResolveEffectiveIdentity() is { } identity)
        {
            ws.Options.SetRequestHeader(identity.Name, identity.Value);
        }

        ws.Options.SetRequestHeader("Authorization", $"Bearer {_instanceToken}");
        try
        {
            await ws.ConnectAsync(new Uri("ws://mistyberry-kernel-sdk.local/sdk/v1/host/process/ws"), _wsInvoker, ct).ConfigureAwait(false);
            var startBytes = JsonSerializer.SerializeToUtf8Bytes(startRequest, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkHostExecRequest);
            await ws.SendAsync(startBytes, WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
            return ws;
        }
        catch
        {
            ws.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 发起流式 Docker 代理请求并返回需由调用方释放的原始 HTTP 响应
    /// </summary>
    /// <param name="request">流式容器请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>流式 HTTP 响应</returns>
    public Task<HttpResponseMessage> OpenDockerStreamAsync(MistyBerrySdkDockerStreamRequest request, CancellationToken ct = default)
    {
        var msg = new HttpRequestMessage(HttpMethod.Post, "/sdk/v1/host/docker/stream")
        {
            Content = JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkDockerStreamRequest),
        };
        return SendCheckedAsync(msg, ct, HttpCompletionOption.ResponseHeadersRead, request.TimeoutSeconds ?? 3600);
    }

    /// <summary>
    /// 向伪终端会话投递控制信号
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="signal">目标信号 (SIGINT, SIGTERM 或 SIGKILL)</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task SignalPtyAsync(string sessionId, string signal, CancellationToken ct = default) =>
        SendCommandAsync(HttpMethod.Post, $"/sdk/v1/host/pty/{Uri.EscapeDataString(sessionId)}/signal",
            JsonBody(new MistyBerrySdkHostPtySignalRequest(signal), MistyBerryAppSdkJsonContext.Default.MistyBerrySdkHostPtySignalRequest), ct);

    /// <summary>
    /// 查询宿主机网卡与活动监听端口快照 (需 host.network 能力)
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>网络快照</returns>
    public Task<MistyBerrySdkNetworkSnapshotResponse> GetNetworkSnapshotAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "/sdk/v1/host/network/snapshot", null,
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkNetworkSnapshotResponse, ct);

    /// <summary>
    /// 发现全部已启用软件包向内核注册的跨应用服务列表
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>已注册跨应用服务列表</returns>
    public Task<MistyBerrySdkAppServiceListResponse> ListAppServicesAsync(CancellationToken ct = default) =>
        SendAsync(
            HttpMethod.Get,
            "/sdk/v1/services",
            null,
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAppServiceListResponse,
            ct);

    /// <summary>
    /// 按能力授权向目标软件已注册服务发起透明 HTTP/JSON/SSE 调用并返回由调用方释放的原始响应
    /// </summary>
    /// <param name="targetAppId">目标软件标识</param>
    /// <param name="serviceId">目标服务标识</param>
    /// <param name="method">HTTP 请求方法</param>
    /// <param name="subPath">可选相对子路径与查询串</param>
    /// <param name="content">可选请求正文内容</param>
    /// <param name="completionOption">响应缓冲策略</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>目标服务返回的成功 HTTP 响应</returns>
    public Task<HttpResponseMessage> InvokeAppServiceAsync(
        string targetAppId,
        string serviceId,
        HttpMethod method,
        string? subPath = null,
        HttpContent? content = null,
        HttpCompletionOption completionOption = HttpCompletionOption.ResponseContentRead,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(method);
        var path = BuildAppServicePath(targetAppId, serviceId, subPath);
        var message = new HttpRequestMessage(method, path) { Content = content };
        return SendCheckedAsync(message, ct, completionOption);
    }

    /// <summary>
    /// 按能力授权调用目标软件已注册服务并按零反射源生成类型反序列化 JSON 响应
    /// </summary>
    /// <typeparam name="TResponse">响应契约类型</typeparam>
    /// <param name="targetAppId">目标软件标识</param>
    /// <param name="serviceId">目标服务标识</param>
    /// <param name="method">HTTP 请求方法</param>
    /// <param name="subPath">可选相对子路径与查询串</param>
    /// <param name="content">可选请求正文内容</param>
    /// <param name="responseTypeInfo">源生成响应类型元数据</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>反序列化后的强类型服务响应</returns>
    public Task<TResponse> InvokeAppServiceAsync<TResponse>(
        string targetAppId,
        string serviceId,
        HttpMethod method,
        string? subPath,
        HttpContent? content,
        JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(responseTypeInfo);
        var path = BuildAppServicePath(targetAppId, serviceId, subPath);
        return SendAsync(method, path, content, responseTypeInfo, ct);
    }

    /// <summary>
    /// 构造跨应用服务代理调用路径
    /// </summary>
    /// <param name="targetAppId">目标软件标识</param>
    /// <param name="serviceId">目标服务标识</param>
    /// <param name="subPath">可选子路径与查询参数</param>
    /// <returns>规范化 SDK 服务调用路径</returns>
    private static string BuildAppServicePath(string targetAppId, string serviceId, string? subPath)
    {
        var basePath = $"/sdk/v1/services/{Segment(targetAppId)}/{Segment(serviceId)}";
        if (string.IsNullOrEmpty(subPath))
        {
            return basePath;
        }

        if (subPath.StartsWith('?'))
        {
            return basePath + subPath;
        }

        var trimmed = subPath.TrimStart('/');
        return trimmed.Length == 0 ? basePath : $"{basePath}/{trimmed}";
    }

    /// <summary>
    /// 列出共享项目工作区列表
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>工作区列表</returns>
    public Task<MistyBerrySdkSharedWorkspaceListResponse> ListSharedWorkspacesAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "/sdk/v1/workspaces", null,
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSharedWorkspaceListResponse, ct);

    /// <summary>
    /// 注册或更新共享项目工作区
    /// </summary>
    /// <param name="request">注册载荷</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>注册后的工作区元数据</returns>
    public Task<MistyBerrySdkSharedWorkspace> RegisterSharedWorkspaceAsync(MistyBerrySdkSharedWorkspaceRegisterRequest request, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "/sdk/v1/workspaces",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSharedWorkspaceRegisterRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSharedWorkspace, ct);

    /// <summary>
    /// 注销共享项目工作区
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task DeleteSharedWorkspaceAsync(string workspaceId, CancellationToken ct = default) =>
        SendCommandAsync(HttpMethod.Delete, $"/sdk/v1/workspaces/{Uri.EscapeDataString(workspaceId)}", null, ct);

    /// <summary>
    /// 列出共享工作区指定子目录内容
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="relativePath">相对子目录</param>
    /// <param name="showHidden">是否显示隐藏文件</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>目录树响应</returns>
    public Task<MistyBerrySdkSharedWorkspaceTreeResponse> GetSharedWorkspaceTreeAsync(
        string workspaceId,
        string relativePath = "",
        bool showHidden = false,
        CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get,
            $"/sdk/v1/workspaces/{Uri.EscapeDataString(workspaceId)}/tree?path={Uri.EscapeDataString(relativePath)}&showHidden={(showHidden ? "true" : "false")}",
            null, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSharedWorkspaceTreeResponse, ct);

    /// <summary>
    /// 读取共享工作区文件内容与协作锁状态
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="relativePath">相对文件路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>文件内容响应</returns>
    public Task<MistyBerrySdkSharedWorkspaceFileResponse> ReadSharedWorkspaceFileAsync(
        string workspaceId,
        string relativePath,
        CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get,
            $"/sdk/v1/workspaces/{Uri.EscapeDataString(workspaceId)}/file?path={Uri.EscapeDataString(relativePath)}",
            null, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSharedWorkspaceFileResponse, ct);

    /// <summary>
    /// 写入共享工作区文件 (支持乐观并发 ETag 与协作锁校验)
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="request">写入请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>写入结果</returns>
    public Task<MistyBerrySdkSharedWorkspaceWriteResponse> WriteSharedWorkspaceFileAsync(
        string workspaceId,
        MistyBerrySdkSharedWorkspaceWriteRequest request,
        CancellationToken ct = default) =>
        SendAsync(HttpMethod.Put,
            $"/sdk/v1/workspaces/{Uri.EscapeDataString(workspaceId)}/file",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSharedWorkspaceWriteRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSharedWorkspaceWriteResponse, ct);

    /// <summary>
    /// 变更共享工作区条目 (mkdir, rename 或 delete)
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="request">条目变更请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task MutateSharedWorkspaceEntryAsync(
        string workspaceId,
        MistyBerrySdkSharedWorkspaceEntryRequest request,
        CancellationToken ct = default) =>
        SendCommandAsync(HttpMethod.Post,
            $"/sdk/v1/workspaces/{Uri.EscapeDataString(workspaceId)}/entries",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSharedWorkspaceEntryRequest), ct);

    /// <summary>
    /// 在共享工作区内执行全文或正则搜索
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="request">搜索请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>搜索命中列表</returns>
    public Task<MistyBerrySdkSharedWorkspaceSearchResponse> SearchSharedWorkspaceAsync(
        string workspaceId,
        MistyBerrySdkSharedWorkspaceSearchRequest request,
        CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post,
            $"/sdk/v1/workspaces/{Uri.EscapeDataString(workspaceId)}/search",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSharedWorkspaceSearchRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSharedWorkspaceSearchResponse, ct);

    /// <summary>
    /// 申请或续租共享工作区协作文件写锁
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="request">锁请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>锁信息</returns>
    public Task<MistyBerrySdkWorkspaceFileLockInfo> LockSharedWorkspaceFileAsync(
        string workspaceId,
        MistyBerrySdkWorkspaceLockRequest request,
        CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post,
            $"/sdk/v1/workspaces/{Uri.EscapeDataString(workspaceId)}/locks",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkWorkspaceLockRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkWorkspaceFileLockInfo, ct);

    /// <summary>
    /// 释放共享工作区协作文件写锁
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="relativePath">相对文件路径</param>
    /// <param name="lockToken">持锁令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task ReleaseSharedWorkspaceFileLockAsync(
        string workspaceId,
        string relativePath,
        string? lockToken = null,
        CancellationToken ct = default) =>
        SendCommandAsync(HttpMethod.Post,
            $"/sdk/v1/workspaces/{Uri.EscapeDataString(workspaceId)}/locks",
            JsonBody(new MistyBerrySdkWorkspaceLockRequest("release", relativePath, LockToken: lockToken),
                MistyBerryAppSdkJsonContext.Default.MistyBerrySdkWorkspaceLockRequest), ct);

    /// <summary>
    /// 打开共享工作区变更监听 SSE 响应流
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>SSE 响应消息</returns>
    public Task<HttpResponseMessage> OpenSharedWorkspaceWatchAsync(string workspaceId, CancellationToken ct = default)
    {
        var msg = new HttpRequestMessage(HttpMethod.Get, $"/sdk/v1/workspaces/{Uri.EscapeDataString(workspaceId)}/watch");
        return SendCheckedAsync(msg, ct, HttpCompletionOption.ResponseHeadersRead, 86400);
    }

    /// <summary>
    /// 以 SSE 实时流方式订阅持久化内核事件总线 (支持通配主题与断线游标回放)
    /// </summary>
    /// <param name="topic">订阅的主题名或通配前缀 (如 os.*)</param>
    /// <param name="afterId">起始事件序号游标</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按序号到达的异步事件流</returns>
    public async IAsyncEnumerable<MistyBerrySdkEvent> StreamEventsAsync(
        string topic = "*",
        long afterId = 0,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var path = FormattableString.Invariant($"/sdk/v1/events/stream?topic={Uri.EscapeDataString(topic)}&afterId={afterId}");
        using (var message = new HttpRequestMessage(HttpMethod.Get, path))
        {
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
            using (var response = await SendCheckedAsync(message, cancellationToken, HttpCompletionOption.ResponseHeadersRead, 86400).ConfigureAwait(false))
            {
                var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                {
                    var dataBuffer = new StringBuilder();
                    while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (line.Length == 0)
                        {
                            if (dataBuffer.Length == 0)
                            {
                                continue;
                            }

                            var payload = dataBuffer.ToString();
                            dataBuffer.Clear();
                            var evt = JsonSerializer.Deserialize(payload, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkEvent)
                                      ?? throw new MistyBerrySdkException(502, "sdk_empty_response", "Kernel SDK returned null event");
                            yield return evt;
                            continue;
                        }

                        if (!line.StartsWith("data:", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        if (dataBuffer.Length > 0)
                        {
                            dataBuffer.Append('\n');
                        }

                        dataBuffer.Append(line[5..].TrimStart());
                    }
                }
            }
        }
    }

    /// <summary>
    /// 逐批向内核申请低优先级算力许可, 许可过期取消当前批次, 失联不派发
    /// </summary>
    /// <param name="batch">收到取消时须停止并保留检查点的单个微批</param>
    /// <param name="ct">调用方取消信号</param>
    /// <returns>是否在许可内完成</returns>
    public async Task<bool> RunLowPriorityBatchAsync(Func<CancellationToken, Task> batch, CancellationToken ct = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(900);
        try
        {
            var permit = await SendAsync(HttpMethod.Get, "/sdk/v1/host/batch-permit", null,
                MistyBerryAppSdkJsonContext.Default.MistyBerrySdkBatchPermit, deadline.Token);
            var remaining = permit.ExpiresAtMs - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (!permit.Allowed || remaining <= 0 || deadline.IsCancellationRequested)
            {
                return false;
            }
            deadline.CancelAfter((int)Math.Min(remaining, 800));
            await batch(deadline.Token);
            return !deadline.IsCancellationRequested;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>
    /// 读取宿主机轻量 CPU, 内存, 温度, 负载与 SMART 脉冲快照 (需 host.pulse 能力)
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>宿主机脉冲快照</returns>
    public Task<MistyBerrySdkHostPulseResponse> GetHostPulseAsync(CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Get,
            "/sdk/v1/host/pulse",
            null,
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkHostPulseResponse,
            cancellationToken);

    /// <summary>
    /// 签发任务级签名 MCP 能力票据 (需 mcp.tickets 能力)
    /// </summary>
    /// <param name="request">票据签发请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已签名票据响应</returns>
    public Task<MistyBerrySdkMcpTicketIssueResponse> IssueMcpTicketAsync(
        MistyBerrySdkMcpTicketIssueRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/tickets/issue",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkMcpTicketIssueRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkMcpTicketIssueResponse,
            cancellationToken);

    /// <summary>
    /// 按任务批次即时吊销全部关联的 MCP 能力票据 (需 mcp.tickets 能力)
    /// </summary>
    /// <param name="batchId">任务批次标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>批次吊销结果</returns>
    public Task<MistyBerrySdkMcpTicketRevokeBatchResponse> RevokeMcpTicketBatchAsync(
        string batchId,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/tickets/revoke-batch",
            JsonBody(new MistyBerrySdkMcpTicketRevokeBatchRequest(batchId), MistyBerryAppSdkJsonContext.Default.MistyBerrySdkMcpTicketRevokeBatchRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkMcpTicketRevokeBatchResponse,
            cancellationToken);

    /// <summary>
    /// 查询单张 MCP 能力票据状态 (需 mcp.tickets 能力)
    /// </summary>
    /// <param name="ticketId">票据标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>票据状态快照</returns>
    public Task<MistyBerrySdkMcpTicketStatusResponse> GetMcpTicketStatusAsync(
        string ticketId,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Get,
            $"/sdk/v1/tickets/{Segment(ticketId)}",
            null,
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkMcpTicketStatusResponse,
            cancellationToken);

    /// <summary>
    /// 即时吊销单张 MCP 能力票据 (需 mcp.tickets 能力)
    /// </summary>
    /// <param name="ticketId">票据标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task RevokeMcpTicketAsync(string ticketId, CancellationToken cancellationToken = default) =>
        SendCommandAsync(
            HttpMethod.Delete,
            $"/sdk/v1/tickets/{Segment(ticketId)}",
            null,
            cancellationToken);

    /// <summary>
    /// 向内核静态 MCP JSON-RPC 2.0 网关发起受票据约束的调用 (需 mcp.invoke 能力)
    /// </summary>
    /// <param name="request">JSON-RPC 2.0 请求信封</param>
    /// <param name="ticketToken">可选通过请求头传递的签名能力票据</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>JSON-RPC 2.0 响应信封</returns>
    public async Task<MistyBerrySdkMcpRpcResponse> InvokeMcpRpcAsync(
        MistyBerrySdkMcpRpcRequest request,
        string? ticketToken = null,
        CancellationToken cancellationToken = default)
    {
        using (var message = new HttpRequestMessage(HttpMethod.Post, "/sdk/v1/mcp/rpc")
        {
            Content = JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkMcpRpcRequest),
        })
        {
            if (!string.IsNullOrWhiteSpace(ticketToken))
            {
                message.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderMcpTicket, ticketToken);
            }

            using (var response = await SendCheckedAsync(message, cancellationToken).ConfigureAwait(false))
            {
                return await response.Content.ReadFromJsonAsync(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkMcpRpcResponse, cancellationToken).ConfigureAwait(false)
                       ?? throw new MistyBerrySdkException(502, "sdk_empty_response", "Kernel SDK returned null MCP response");
            }
        }
    }

    /// <summary>
    /// 通过静态 MCP 网关查询当前票据可见的工具列表 (需 mcp.invoke 能力)
    /// </summary>
    /// <param name="ticketToken">签名能力票据</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工具清单响应</returns>
    public async Task<MistyBerrySdkMcpToolsListResult> ListMcpToolsAsync(
        string ticketToken,
        CancellationToken cancellationToken = default)
    {
        var rpc = await InvokeMcpRpcAsync(
            new MistyBerrySdkMcpRpcRequest("2.0", Guid.NewGuid().ToString("N"), "tools/list"),
            ticketToken,
            cancellationToken).ConfigureAwait(false);
        if (rpc.Error is not null)
        {
            throw new MistyBerrySdkException(403, rpc.Error.ErrorCode ?? "mcp_error", rpc.Error.Message);
        }

        return rpc.Result?.Deserialize(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkMcpToolsListResult)
               ?? new MistyBerrySdkMcpToolsListResult([]);
    }

    /// <summary>
    /// 通过静态 MCP 网关执行单个受票据约束的工具调用 (需 mcp.invoke 能力)
    /// </summary>
    /// <param name="ticketToken">签名能力票据</param>
    /// <param name="toolName">目标工具名称</param>
    /// <param name="arguments">工具输入参数 JSON 对象</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工具执行结果</returns>
    public async Task<MistyBerrySdkMcpToolCallResult> CallMcpToolAsync(
        string ticketToken,
        string toolName,
        JsonObject? arguments = null,
        CancellationToken cancellationToken = default)
    {
        var paramNode = new JsonObject
        {
            ["name"] = toolName,
            ["arguments"] = arguments?.DeepClone() ?? new JsonObject(),
        };
        var rpc = await InvokeMcpRpcAsync(
            new MistyBerrySdkMcpRpcRequest("2.0", Guid.NewGuid().ToString("N"), "tools/call", paramNode),
            ticketToken,
            cancellationToken).ConfigureAwait(false);
        if (rpc.Error is not null)
        {
            throw new MistyBerrySdkException(403, rpc.Error.ErrorCode ?? "mcp_error", rpc.Error.Message);
        }

        return rpc.Result?.Deserialize(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkMcpToolCallResult)
               ?? new MistyBerrySdkMcpToolCallResult([], IsError: true);
    }

    /// <summary>
    /// 自动计算规范参数摘要, 签发绑定单工具的一次性 MCP 票据并立即执行工具调用 (需 mcp.tickets 与 mcp.invoke 能力)
    /// </summary>
    /// <param name="batchId">任务批次标识</param>
    /// <param name="toolName">目标静态 MCP 工具全名</param>
    /// <param name="arguments">工具输入参数 JSON 对象, 为空时按空对象计算</param>
    /// <param name="ttlSeconds">单次票据有效秒数 (5 到 120 秒)</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>工具执行结果</returns>
    public async Task<MistyBerrySdkMcpToolCallResult> CallSingleTicketMcpToolAsync(
        string batchId,
        string toolName,
        JsonObject? arguments = null,
        int ttlSeconds = 60,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(batchId);
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        if (ttlSeconds is < 5 or > 120)
        {
            throw new ArgumentOutOfRangeException(nameof(ttlSeconds), "单次 MCP 票据有效秒数必须介于 5 到 120 之间");
        }

        var scopeJson = MistyBerryMcpCanonicalizer.BuildSingleToolScopeJson(toolName, arguments);
        var ticket = await IssueMcpTicketAsync(
            new MistyBerrySdkMcpTicketIssueRequest(batchId, [toolName], scopeJson, MaxCalls: 1, TtlSeconds: ttlSeconds),
            ct).ConfigureAwait(false);
        return await CallMcpToolAsync(ticket.SignedToken, toolName, arguments, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 通过不透明出站密钥代理发起外部 HTTP 请求并获取强制脱敏后的响应 (需 secrets.proxy 能力)
    /// </summary>
    /// <param name="request">代理请求载荷</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已脱敏的外部响应</returns>
    public Task<MistyBerrySdkSecretProxyResponse> ProxySecretRequestAsync(
        MistyBerrySdkSecretProxyRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/secrets/proxy",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSecretProxyRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSecretProxyResponse,
            cancellationToken,
            request.TimeoutSeconds);

    /// <summary>
    /// 释放当前客户端实例直接拥有的底层套接字传输资源, 非拥有身份作用域视图调用时不做释放
    /// </summary>
    public void Dispose()
    {
        if (_ownsTransport)
        {
            _http.Dispose();
            _wsInvoker.Dispose();
        }
    }

    /// <summary>
    /// 按账号级持久只读授权申请短时后台委托任务令牌
    /// </summary>
    /// <param name="request">委托令牌申请参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>绑定账号且剥离 Sudo 的短时委托令牌</returns>
    public Task<MistyBerrySdkBackgroundDelegationLeaseResponse> LeaseBackgroundDelegationAsync(
        MistyBerrySdkBackgroundDelegationLeaseRequest request,
        CancellationToken ct = default) =>
        SendAsync(
            HttpMethod.Post,
            "/sdk/v1/delegations/lease",
            JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkBackgroundDelegationLeaseRequest),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkBackgroundDelegationLeaseResponse,
            ct);

    /// <summary>
    /// 将当前应用持有的父级 MCP 票据单层受限子委托给目标工兵应用
    /// </summary>
    /// <param name="request">子委托请求参数</param>
    /// <param name="delegatedTaskToken">可选已登记后台委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>签发的子票据响应</returns>
    public async Task<MistyBerrySdkMcpTicketIssueResponse> SubdelegateMcpTicketAsync(
        MistyBerrySdkMcpSubdelegateRequest request,
        string? delegatedTaskToken = null,
        CancellationToken ct = default)
    {
        using (var message = new HttpRequestMessage(HttpMethod.Post, "/sdk/v1/tickets/subdelegate")
        {
            Content = JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkMcpSubdelegateRequest),
        })
        {
            if (!string.IsNullOrWhiteSpace(delegatedTaskToken))
            {
                message.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderDelegatedTaskToken, delegatedTaskToken.Trim());
            }

            using (var response = await SendCheckedAsync(message, ct).ConfigureAwait(false))
            {
                return await response.Content.ReadFromJsonAsync(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkMcpTicketIssueResponse, ct).ConfigureAwait(false)
                       ?? throw new MistyBerrySdkException(502, "sdk_empty_response", "Kernel SDK returned null subdelegated ticket");
            }
        }
    }

    /// <summary>
    /// 更新当前账号在桌面任务栏的常驻伴生胶囊状态
    /// </summary>
    /// <param name="request">伴生状态请求</param>
    /// <param name="delegatedTaskToken">可选后台委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已持久化的伴生状态快照</returns>
    public async Task<MistyBerrySdkCompanionStateResponse> SetCompanionStateAsync(
        MistyBerrySdkCompanionStateRequest request,
        string? delegatedTaskToken = null,
        CancellationToken ct = default)
    {
        using (var message = new HttpRequestMessage(HttpMethod.Put, "/sdk/v1/companion/state")
        {
            Content = JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkCompanionStateRequest),
        })
        {
            if (!string.IsNullOrWhiteSpace(delegatedTaskToken))
            {
                message.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderDelegatedTaskToken, delegatedTaskToken.Trim());
            }

            using (var response = await SendCheckedAsync(message, ct).ConfigureAwait(false))
            {
                return await response.Content.ReadFromJsonAsync(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkCompanionStateResponse, ct).ConfigureAwait(false)
                       ?? throw new MistyBerrySdkException(502, "sdk_empty_response", "Kernel SDK returned null companion state");
            }
        }
    }

    /// <summary>
    /// 向当前账号桌面浮层投递低打扰伴生提议卡片
    /// </summary>
    /// <param name="request">提议卡片请求</param>
    /// <param name="delegatedTaskToken">可选后台委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>新建或按去重键返回的既有提议回执</returns>
    public async Task<MistyBerrySdkCompanionProposalDto> SubmitCompanionProposalAsync(
        MistyBerrySdkCompanionProposalRequest request,
        string? delegatedTaskToken = null,
        CancellationToken ct = default)
    {
        using (var message = new HttpRequestMessage(HttpMethod.Post, "/sdk/v1/companion/proposals")
        {
            Content = JsonBody(request, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkCompanionProposalRequest),
        })
        {
            if (!string.IsNullOrWhiteSpace(delegatedTaskToken))
            {
                message.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderDelegatedTaskToken, delegatedTaskToken.Trim());
            }

            using (var response = await SendCheckedAsync(message, ct).ConfigureAwait(false))
            {
                return await response.Content.ReadFromJsonAsync(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkCompanionProposalDto, ct).ConfigureAwait(false)
                       ?? throw new MistyBerrySdkException(502, "sdk_empty_response", "Kernel SDK returned null companion proposal");
            }
        }
    }

    /// <summary>
    /// 查询当前账号的桌面伴生提议列表与决策状态
    /// </summary>
    /// <param name="delegatedTaskToken">可选后台委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>提议列表响应</returns>
    public async Task<MistyBerrySdkCompanionProposalListResponse> ListCompanionProposalsAsync(
        string? delegatedTaskToken = null,
        CancellationToken ct = default)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, "/sdk/v1/companion/proposals");
        if (!string.IsNullOrWhiteSpace(delegatedTaskToken))
        {
            message.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderDelegatedTaskToken, delegatedTaskToken.Trim());
        }

        using var response = await SendCheckedAsync(message, ct).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkCompanionProposalListResponse, ct).ConfigureAwait(false)
               ?? throw new MistyBerrySdkException(502, "sdk_empty_response", "Kernel SDK returned null proposals response");
    }

    /// <summary>
    /// 读取当前账号脱敏后的桌面在场活跃度聚合快照
    /// </summary>
    /// <param name="delegatedTaskToken">可选后台委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>脱敏活跃度快照</returns>
    public async Task<MistyBerrySdkPresenceSnapshot> GetDesktopPresenceAsync(
        string? delegatedTaskToken = null,
        CancellationToken ct = default)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, "/sdk/v1/desktop/presence");
        if (!string.IsNullOrWhiteSpace(delegatedTaskToken))
        {
            message.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderDelegatedTaskToken, delegatedTaskToken.Trim());
        }

        using var response = await SendCheckedAsync(message, ct).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkPresenceSnapshot, ct).ConfigureAwait(false)
               ?? throw new MistyBerrySdkException(502, "sdk_empty_response", "Kernel SDK returned null presence snapshot");
    }

    /// <summary>
    /// 读取当前应用和账号的 AI 预算使用量与本机 CLI 配额只读汇总
    /// </summary>
    /// <param name="delegatedTaskToken">可选后台只读委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>AI 预算与 CLI 配额只读汇总响应</returns>
    public async Task<MistyBerrySdkAiBudgetSummaryResponse> GetAiBudgetSummaryAsync(
        string? delegatedTaskToken = null,
        CancellationToken ct = default)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, "/sdk/v1/ai/budget-summary");
        if (!string.IsNullOrWhiteSpace(delegatedTaskToken))
        {
            message.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderDelegatedTaskToken, delegatedTaskToken.Trim());
        }

        using var response = await SendCheckedAsync(message, ct).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiBudgetSummaryResponse, ct).ConfigureAwait(false)
               ?? throw new MistyBerrySdkException(502, "sdk_empty_response", "Kernel SDK returned null AI budget summary");
    }

    /// <summary>
    /// 发送强类型 JSON 请求并读取响应正文
    /// </summary>
    /// <typeparam name="TResult">响应类型</typeparam>
    /// <param name="method">HTTP 方法</param>
    /// <param name="path">请求路径</param>
    /// <param name="content">可选序列化请求体</param>
    /// <param name="typeInfo">源生成响应类型元数据</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="executionSeconds">可选命令执行时限秒数</param>
    /// <returns>反序列化后的强类型结果</returns>
    private async Task<TResult> SendAsync<TResult>(
        HttpMethod method,
        string path,
        HttpContent? content,
        JsonTypeInfo<TResult> typeInfo,
        CancellationToken ct,
        int? executionSeconds = null)
    {
        using (var request = new HttpRequestMessage(method, path) { Content = content })
        {
            using (var response = await SendCheckedAsync(request, ct, executionSeconds: executionSeconds).ConfigureAwait(false))
            {
                return await response.Content.ReadFromJsonAsync(typeInfo, ct).ConfigureAwait(false)
                       ?? throw new MistyBerrySdkException(502, "sdk_empty_response", "Kernel SDK returned null payload");
            }
        }
    }
}

/// <summary>
/// 封装已建立的内核流式 CLI SSE 响应句柄, 支持在请求返回后继续后台消费事件并随取消关闭连接
/// </summary>
public sealed class MistyBerrySdkAiCliTurnStream : IAsyncDisposable
{
    /// <summary>
    /// 关联的出站 HTTP 请求对象
    /// </summary>
    private readonly HttpRequestMessage _request;

    /// <summary>
    /// 已完成响应头握手的流式 HTTP 响应对象
    /// </summary>
    private readonly HttpResponseMessage _response;

    /// <summary>
    /// 使用已建立的请求与响应对象初始化流式 CLI 句柄
    /// </summary>
    /// <param name="request">出站 HTTP 请求</param>
    /// <param name="response">已就绪的流式 HTTP 响应</param>
    internal MistyBerrySdkAiCliTurnStream(HttpRequestMessage request, HttpResponseMessage response)
    {
        _request = request;
        _response = response;
    }

    /// <summary>
    /// 逐行读取内核推送的归一化 CLI SSE 事件流
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按到达顺序返回的归一化事件序列</returns>
    public async IAsyncEnumerable<MistyBerrySdkAiCliTurnEvent> ReadEventsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var stream = await _response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using (var reader = new StreamReader(stream, Encoding.UTF8))
        {
            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!line.StartsWith("data:", StringComparison.Ordinal))
                {
                    continue;
                }

                var data = line[5..].Trim();
                if (data == "[DONE]")
                {
                    yield break;
                }

                if (data.Length == 0)
                {
                    continue;
                }

                var evt = JsonSerializer.Deserialize(data, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiCliTurnEvent)
                          ?? throw new MistyBerrySdkException(502, "sdk_empty_response", "Kernel SDK returned null CLI turn event");
                yield return evt;
                if (evt.Done)
                {
                    yield break;
                }
            }
        }
    }

    /// <summary>
    /// 释放底层流式 HTTP 连接并通知内核终止未完成子进程
    /// </summary>
    /// <returns>异步释放值任务</returns>
    public ValueTask DisposeAsync()
    {
        _response.Dispose();
        _request.Dispose();
        return ValueTask.CompletedTask;
    }
}
