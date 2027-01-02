using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http;

namespace MistyBerry.AppSdk.Testing;

/// <summary>
/// 记录内存测试桩收到的单次 SDK 调用操作名称, 目标标识及生效的显式调用上下文
/// </summary>
/// <param name="Operation">被调用的 SDK 方法名</param>
/// <param name="Target">可选目标资源键, 工具名或路径</param>
/// <param name="DelegatedTaskToken">调用时显式绑定的后台委托任务令牌</param>
/// <param name="TraceId">调用时显式绑定的前台链路追踪标识</param>
/// <param name="TimestampUtc">记录产生的 UTC 时间戳</param>
public sealed record MistyBerryRecordedSdkCall(
    string Operation,
    string? Target,
    string? DelegatedTaskToken,
    string? TraceId,
    DateTimeOffset TimestampUtc);

/// <summary>
/// 提供面向 .mbpkg 后端纯内存单元测试的内核网关调用方请求头注入辅助工具
/// </summary>
public static class MistyBerryTestCallerHeaders
{
    /// <summary>
    /// 构造标准普通用户测试身份快照
    /// </summary>
    /// <param name="accountId">模拟账号雪花 ID (必须为正数)</param>
    /// <param name="username">模拟登录用户名</param>
    /// <param name="linuxUid">可选关联 Linux UID</param>
    /// <param name="isAdmin">是否为管理员</param>
    /// <param name="sudoActive">是否处于短时 Sudo 提权期</param>
    /// <param name="traceId">链路追踪标识</param>
    /// <returns>可用于请求头注入的调用方身份快照</returns>
    public static MistyBerryCallerIdentity CreateCaller(
        long accountId = 1001,
        string username = "mistyberry-user",
        uint? linuxUid = 1000,
        bool isAdmin = false,
        bool sudoActive = false,
        string traceId = "trace-test-user")
    {
        if (accountId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(accountId), "测试调用方账号 ID 必须大于零");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        ArgumentException.ThrowIfNullOrWhiteSpace(traceId);
        return new MistyBerryCallerIdentity(accountId, username, linuxUid, isAdmin, sudoActive, traceId);
    }

    /// <summary>
    /// 构造标准管理员测试身份快照并支持按需开启短时 Sudo 提权标记
    /// </summary>
    /// <param name="accountId">管理员账号雪花 ID</param>
    /// <param name="username">管理员用户名</param>
    /// <param name="sudoActive">是否开启短时 Sudo 提权</param>
    /// <param name="traceId">链路追踪标识</param>
    /// <returns>管理员测试身份快照</returns>
    public static MistyBerryCallerIdentity CreateAdminCaller(
        long accountId = 1,
        string username = "admin",
        bool sudoActive = false,
        string traceId = "trace-test-admin") =>
        CreateCaller(accountId, username, linuxUid: 0, isAdmin: true, sudoActive: sudoActive, traceId: traceId);

    /// <summary>
    /// 向出站 HttpRequestMessage 注入与 MistyBerry.Kernel 网关一致的已认证调用方请求头
    /// </summary>
    /// <param name="request">目标测试 HTTP 请求消息</param>
    /// <param name="caller">待注入的调用方身份快照</param>
    /// <returns>已写入网关身份头的同一请求消息</returns>
    public static HttpRequestMessage ApplyCallerHeaders(HttpRequestMessage request, MistyBerryCallerIdentity caller)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(caller);
        ApplyToHeaders(request.Headers, caller);
        return request;
    }

    /// <summary>
    /// 向测试 HttpClient 的默认请求头写入指定调用方身份以便连续发起已认证请求
    /// </summary>
    /// <param name="client">目标测试 HttpClient</param>
    /// <param name="caller">待注入的调用方身份快照</param>
    /// <returns>已配置默认身份头的同一客户端实例</returns>
    public static HttpClient ApplyCallerHeaders(HttpClient client, MistyBerryCallerIdentity caller)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(caller);
        ApplyToHeaders(client.DefaultRequestHeaders, caller);
        return client;
    }

    /// <summary>
    /// 向直接构造的 HttpContext 请求头集合写入指定调用方身份快照
    /// </summary>
    /// <param name="context">目标 HTTP 上下文</param>
    /// <param name="caller">待注入的调用方身份快照</param>
    /// <returns>已写入网关身份头的同一 HTTP 上下文</returns>
    public static HttpContext ApplyCallerHeaders(HttpContext context, MistyBerryCallerIdentity caller)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(caller);
        var headers = context.Request.Headers;
        headers[MistyBerryAppHost.HeaderAccountId] = caller.AccountId.ToString(CultureInfo.InvariantCulture);
        headers[MistyBerryAppHost.HeaderUsername] = caller.Username;
        headers[MistyBerryAppHost.HeaderIsAdmin] = caller.IsAdmin ? "1" : "0";
        headers[MistyBerryAppHost.HeaderSudoActive] = caller.SudoActive ? "1" : "0";
        headers[MistyBerryAppHost.HeaderTraceId] = caller.TraceId;
        if (caller.LinuxUid is { } uid)
        {
            headers[MistyBerryAppHost.HeaderLinuxUid] = uid.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            headers.Remove(MistyBerryAppHost.HeaderLinuxUid);
        }

        return context;
    }

    /// <summary>
    /// 将调用方身份字段覆盖写入 HttpHeaders 容器
    /// </summary>
    /// <param name="headers">目标请求头容器</param>
    /// <param name="caller">调用方身份快照</param>
    private static void ApplyToHeaders(HttpHeaders headers, MistyBerryCallerIdentity caller)
    {
        headers.Remove(MistyBerryAppHost.HeaderAccountId);
        headers.Remove(MistyBerryAppHost.HeaderUsername);
        headers.Remove(MistyBerryAppHost.HeaderLinuxUid);
        headers.Remove(MistyBerryAppHost.HeaderIsAdmin);
        headers.Remove(MistyBerryAppHost.HeaderSudoActive);
        headers.Remove(MistyBerryAppHost.HeaderTraceId);

        headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderAccountId, caller.AccountId.ToString(CultureInfo.InvariantCulture));
        headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderUsername, caller.Username);
        headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderIsAdmin, caller.IsAdmin ? "1" : "0");
        headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderSudoActive, caller.SudoActive ? "1" : "0");
        headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderTraceId, caller.TraceId);
        if (caller.LinuxUid is { } uid)
        {
            headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderLinuxUid, uid.ToString(CultureInfo.InvariantCulture));
        }
    }
}

/// <summary>
/// 提供零反射纯内存实现的 IMistyBerryKernelSdkClient 测试桩, 支持模拟 Context, Secrets, Notifications, Workspace, Events, Tasks, McpTools 与自定义处理委托
/// </summary>
public sealed class FakeMistyBerryKernelSdkClient : IMistyBerryKernelSdkClient
{
    /// <summary>
    /// 保存内存测试桩全部共享可变状态, 使显式身份视图与根实例共享同一份桩数据
    /// </summary>
    private sealed class SharedState
    {
        /// <summary>
        /// 保护多步复合集合读写的一致性锁
        /// </summary>
        public readonly object SyncRoot = new();

        /// <summary>
        /// 按调用顺序追加的调用审计记录列表
        /// </summary>
        public readonly List<MistyBerryRecordedSdkCall> Calls = [];

        /// <summary>
        /// 内存模拟的密钥字典 (键为 secretKey)
        /// </summary>
        public readonly ConcurrentDictionary<string, (MistyBerrySdkSecretMetadata Metadata, string Plaintext)> Secrets = new(StringComparer.Ordinal);

        /// <summary>
        /// 内存捕获的已发送桌面通知列表
        /// </summary>
        public readonly List<MistyBerrySdkNotificationRequest> Notifications = [];

        /// <summary>
        /// 内存模拟的私有工作区 UTF-8 文本文件字典 (键为规范化相对路径)
        /// </summary>
        public readonly ConcurrentDictionary<string, string> WorkspaceFiles = new(StringComparer.Ordinal);

        /// <summary>
        /// 内存模拟的授权文件原始字节字典 (键为 grantToken 或 grantToken:relativePath)
        /// </summary>
        public readonly ConcurrentDictionary<string, byte[]> FileGrantBytes = new(StringComparer.Ordinal);

        /// <summary>
        /// 内存模拟的授权文件元数据字典
        /// </summary>
        public readonly ConcurrentDictionary<string, MistyBerrySdkFileGrantInfo> FileGrantInfos = new(StringComparer.Ordinal);

        /// <summary>
        /// 内存模拟的共享项目工作区字典
        /// </summary>
        public readonly ConcurrentDictionary<string, MistyBerrySdkSharedWorkspace> SharedWorkspaces = new(StringComparer.Ordinal);

        /// <summary>
        /// 内存模拟的共享工作区文件内容字典 (键为 workspaceId:relativePath)
        /// </summary>
        public readonly ConcurrentDictionary<string, string> SharedWorkspaceFiles = new(StringComparer.Ordinal);

        /// <summary>
        /// 内存模拟的持久事件总线日志
        /// </summary>
        public readonly List<MistyBerrySdkEvent> Events = [];

        /// <summary>
        /// 内存模拟的应用后台任务字典
        /// </summary>
        public readonly ConcurrentDictionary<string, MistyBerrySdkTaskItem> Tasks = new(StringComparer.Ordinal);

        /// <summary>
        /// 内存模拟的定时任务字典
        /// </summary>
        public readonly ConcurrentDictionary<string, MistyBerrySdkCronJob> CronJobs = new(StringComparer.Ordinal);

        /// <summary>
        /// 内存捕获的安全审计记录列表
        /// </summary>
        public readonly List<MistyBerrySdkAuditWriteRequest> Audits = [];

        /// <summary>
        /// 已注册的内存静态 MCP 工具描述与执行委托字典
        /// </summary>
        public readonly ConcurrentDictionary<string, (MistyBerrySdkMcpToolDescriptor Descriptor, Func<JsonObject, CancellationToken, Task<MistyBerrySdkMcpToolCallResult>> Handler)> McpTools =
            new(StringComparer.Ordinal);

        /// <summary>
        /// 已签发的内存 MCP 票据状态字典 (键为 signedToken)
        /// </summary>
        public readonly ConcurrentDictionary<string, FakeMcpTicketEntry> McpTicketsByToken = new(StringComparer.Ordinal);

        /// <summary>
        /// 已签发的内存 MCP 票据标识映射字典 (键为 ticketId)
        /// </summary>
        public readonly ConcurrentDictionary<string, FakeMcpTicketEntry> McpTicketsById = new(StringComparer.Ordinal);

        /// <summary>
        /// 内存模拟的伴生提议卡片字典
        /// </summary>
        public readonly ConcurrentDictionary<string, MistyBerrySdkCompanionProposalDto> CompanionProposals = new(StringComparer.Ordinal);

        /// <summary>
        /// 当前模拟的应用运行时上下文快照
        /// </summary>
        public MistyBerrySdkContextResponse Context = new("fake-app", "0.3.0", [], Path.GetTempPath());

        /// <summary>
        /// 当前模拟的桌面伴生胶囊状态
        /// </summary>
        public MistyBerrySdkCompanionStateResponse CompanionState = new("fake-app", "idle", null, null, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        /// <summary>
        /// 当前模拟的桌面活跃度快照
        /// </summary>
        public MistyBerrySdkPresenceSnapshot Presence = new("active", 0, true, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        /// <summary>
        /// 当前模拟的 AI 预算汇总快照
        /// </summary>
        public MistyBerrySdkAiBudgetSummaryResponse AiBudgetSummary = new(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), "0.000", 0, [], []);

        /// <summary>
        /// 当前模拟的宿主机脉冲快照
        /// </summary>
        public MistyBerrySdkHostPulseResponse HostPulse = new(4, 5.0, 0.2, 0.2, 0.1, 3600, 8L * 1024 * 1024 * 1024, 2L * 1024 * 1024 * 1024, 6L * 1024 * 1024 * 1024, 25.0, 42.0, [], 1, 1, 0, 0, 35, [], DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        /// <summary>
        /// 递增序号计数器
        /// </summary>
        public long Sequence;

        /// <summary>
        /// 为当前测试客户端和派生的在途客户端提供同一批可用模型
        /// </summary>
        public MistyBerrySdkAiModelListResponse AiModels = new([]);

        /// <summary>
        /// 由带追踪身份的客户端共享的模拟引擎帧生成器
        /// </summary>
        public Func<MistyBerrySdkAiCliTurnRequest, MistyBerrySdkAiCliTurnEvent[]>? CliFrames;

        /// <summary>
        /// 可选自定义 GetContextAsync 处理委托
        /// </summary>
        public Func<CancellationToken, Task<MistyBerrySdkContextResponse>>? OnGetContextAsync;

            /// <summary>
        /// 在绑定不同身份的测试客户端之间共享候选回执替身
        /// </summary>
        public Func<MistyBerryAiCandidateRequest, CancellationToken, Task<MistyBerryAiCandidateResult>>? OnRouteCandidates;

    /// <summary>
        /// 可选自定义 ChatCompletionAsync 处理委托
        /// </summary>
        public Func<MistyBerrySdkAiChatRequest, CancellationToken, Task<MistyBerrySdkAiChatResponse>>? OnChatCompletionAsync;

        /// <summary>
        /// 可选自定义 CreateEmbeddingsAsync 处理委托
        /// </summary>
        public Func<MistyBerrySdkAiEmbeddingRequest, CancellationToken, Task<MistyBerrySdkAiEmbeddingResponse>>? OnCreateEmbeddingsAsync;

        /// <summary>
        /// 可选自定义 ProxySecretRequestAsync 处理委托
        /// </summary>
        public Func<MistyBerrySdkSecretProxyRequest, CancellationToken, Task<MistyBerrySdkSecretProxyResponse>>? OnProxySecretRequestAsync;

        /// <summary>
        /// 可选自定义 ExecHostCommandAsync 处理委托
        /// </summary>
        public Func<MistyBerrySdkHostExecRequest, CancellationToken, Task<MistyBerrySdkHostExecResponse>>? OnExecHostCommandAsync;

        /// <summary>
        /// 可选自定义跨应用服务调用处理委托
        /// </summary>
        public Func<string, string, HttpMethod, string?, HttpContent?, CancellationToken, Task<HttpResponseMessage>>? OnInvokeAppServiceAsync;
    }

    /// <summary>
    /// 表示内存测试桩中单张 MCP 票据的可变使用计数与吊销状态
    /// </summary>
    private sealed class FakeMcpTicketEntry
    {
        /// <summary>
        /// 票据唯一标识
        /// </summary>
        public required string TicketId { get; init; }

        /// <summary>
        /// 所属任务批次标识
        /// </summary>
        public required string BatchId { get; init; }

        /// <summary>
        /// 模拟签名票据令牌
        /// </summary>
        public required string SignedToken { get; init; }

        /// <summary>
        /// 允许调用的工具名称白名单
        /// </summary>
        public required IReadOnlyList<string> AllowedTools { get; init; }

        /// <summary>
        /// 参数范围约束 JSON
        /// </summary>
        public required string ScopeJson { get; init; }

        /// <summary>
        /// 最大允许调用次数
        /// </summary>
        public required int MaxCalls { get; init; }

        /// <summary>
        /// 创建时间戳毫秒值
        /// </summary>
        public required long CreatedAtMs { get; init; }

        /// <summary>
        /// 过期时间戳毫秒值
        /// </summary>
        public required long ExpiresAtMs { get; init; }

        /// <summary>
        /// 已消耗调用次数
        /// </summary>
        public int UsedCalls;

        /// <summary>
        /// 是否已被吊销
        /// </summary>
        public bool Revoked;
    }

    /// <summary>
    /// 共享内存状态容器
    /// </summary>
    private readonly SharedState _state;

    /// <summary>
    /// 当前视图显式绑定的后台委托任务令牌
    /// </summary>
    private readonly string? _boundDelegatedTaskToken;

    /// <summary>
    /// 当前视图显式绑定的前台链路追踪标识
    /// </summary>
    private readonly string? _boundTraceId;

    /// <summary>
    /// 初始化全新的零反射内存内核 SDK 测试桩实例
    /// </summary>
    public FakeMistyBerryKernelSdkClient()
    {
        _state = new SharedState();
    }

    /// <summary>
    /// 初始化共享底层桩状态并绑定显式身份的轻量级作用域视图
    /// </summary>
    /// <param name="state">共享状态容器</param>
    /// <param name="boundDelegatedTaskToken">显式绑定的委托任务令牌</param>
    /// <param name="boundTraceId">显式绑定的链路追踪标识</param>
    private FakeMistyBerryKernelSdkClient(SharedState state, string? boundDelegatedTaskToken, string? boundTraceId)
    {
        _state = state;
        _boundDelegatedTaskToken = boundDelegatedTaskToken;
        _boundTraceId = boundTraceId;
    }

    /// <summary>
    /// 获取或设置模拟的应用运行时身份与授权能力上下文快照
    /// </summary>
    public MistyBerrySdkContextResponse Context
    {
        get => _state.Context;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _state.Context = value;
        }
    }

    /// <summary>
    /// 获取或设置模拟的桌面活跃度快照
    /// </summary>
    public MistyBerrySdkPresenceSnapshot Presence
    {
        get => _state.Presence;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _state.Presence = value;
        }
    }

    /// <summary>
    /// 获取或设置模拟的 AI 预算汇总快照
    /// </summary>
    public MistyBerrySdkAiBudgetSummaryResponse AiBudgetSummary
    {
        get => _state.AiBudgetSummary;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _state.AiBudgetSummary = value;
        }
    }

    /// <summary>
    /// 获取或设置模拟的宿主机脉冲快照
    /// </summary>
    public MistyBerrySdkHostPulseResponse HostPulse
    {
        get => _state.HostPulse;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _state.HostPulse = value;
        }
    }

    /// <summary>
    /// 获取或设置可选的自定义 GetContextAsync 拦截委托
    /// </summary>
    public Func<CancellationToken, Task<MistyBerrySdkContextResponse>>? OnGetContextAsync
    {
        get => _state.OnGetContextAsync;
        set => _state.OnGetContextAsync = value;
    }

    /// <summary>
    /// 获取或设置可选的自定义 ChatCompletionAsync 拦截委托
    /// </summary>
    public Func<MistyBerrySdkAiChatRequest, CancellationToken, Task<MistyBerrySdkAiChatResponse>>? OnChatCompletionAsync
    {
        get => _state.OnChatCompletionAsync;
        set => _state.OnChatCompletionAsync = value;
    }

    /// <summary>
    /// 获取或设置可选的自定义 CreateEmbeddingsAsync 拦截委托
    /// </summary>
    public Func<MistyBerrySdkAiEmbeddingRequest, CancellationToken, Task<MistyBerrySdkAiEmbeddingResponse>>? OnCreateEmbeddingsAsync
    {
        get => _state.OnCreateEmbeddingsAsync;
        set => _state.OnCreateEmbeddingsAsync = value;
    }

    /// <summary>
    /// 为当前测试客户端和派生的在途客户端提供同一批可用模型
    /// </summary>
    public MistyBerrySdkAiModelListResponse AiModels
    {
        get => _state.AiModels;
        set => _state.AiModels = value;
    }

    /// <summary>
    /// 为隔离测试提供完整的一轮引擎事件, 可模拟异常与缺失终帧
    /// </summary>
    public Func<MistyBerrySdkAiCliTurnRequest, MistyBerrySdkAiCliTurnEvent[]>? CliFrames
    {
        get => _state.CliFrames;
        set => _state.CliFrames = value;
    }

    /// <summary>
    /// 获取或设置可选的自定义不透明密钥代理请求拦截委托
    /// </summary>
    public Func<MistyBerrySdkSecretProxyRequest, CancellationToken, Task<MistyBerrySdkSecretProxyResponse>>? OnProxySecretRequestAsync
    {
        get => _state.OnProxySecretRequestAsync;
        set => _state.OnProxySecretRequestAsync = value;
    }

    /// <summary>
    /// 获取或设置可选的自定义宿主机命令执行拦截委托
    /// </summary>
    public Func<MistyBerrySdkHostExecRequest, CancellationToken, Task<MistyBerrySdkHostExecResponse>>? OnExecHostCommandAsync
    {
        get => _state.OnExecHostCommandAsync;
        set => _state.OnExecHostCommandAsync = value;
    }

    /// <summary>
    /// 获取或设置可选的自定义跨应用服务调用拦截委托
    /// </summary>
    public Func<string, string, HttpMethod, string?, HttpContent?, CancellationToken, Task<HttpResponseMessage>>? OnInvokeAppServiceAsync
    {
        get => _state.OnInvokeAppServiceAsync;
        set => _state.OnInvokeAppServiceAsync = value;
    }

    /// <summary>
    /// 获取按时间顺序记录的全部 SDK 调用快照列表
    /// </summary>
    public IReadOnlyList<MistyBerryRecordedSdkCall> RecordedCalls
    {
        get
        {
            lock (_state.SyncRoot)
            {
                return [.. _state.Calls];
            }
        }
    }

    /// <summary>
    /// 获取测试期间通过 SendNotificationAsync 投递的全部通知请求快照
    /// </summary>
    public IReadOnlyList<MistyBerrySdkNotificationRequest> SentNotifications
    {
        get
        {
            lock (_state.SyncRoot)
            {
                return [.. _state.Notifications];
            }
        }
    }

    /// <summary>
    /// 获取测试期间通过 WriteAuditAsync 写入的全部安全审计请求快照
    /// </summary>
    public IReadOnlyList<MistyBerrySdkAuditWriteRequest> AuditEntries
    {
        get
        {
            lock (_state.SyncRoot)
            {
                return [.. _state.Audits];
            }
        }
    }

    /// <summary>
    /// 获取测试期间发布至内存事件总线的全部事件快照
    /// </summary>
    public IReadOnlyList<MistyBerrySdkEvent> PublishedEvents
    {
        get
        {
            lock (_state.SyncRoot)
            {
                return [.. _state.Events];
            }
        }
    }

    /// <summary>
    /// 预置单条模拟密钥明文与元数据供 GetSecretAsync 和 ListSecretsAsync 读取
    /// </summary>
    /// <param name="secretKey">密钥引用键名</param>
    /// <param name="plaintext">模拟明文值</param>
    /// <param name="name">可选显示名称</param>
    /// <param name="category">密钥分类</param>
    /// <param name="description">用途描述</param>
    public void SetSecret(string secretKey, string plaintext, string? name = null, string category = "app", string description = "")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secretKey);
        ArgumentNullException.ThrowIfNull(plaintext);
        var metadata = new MistyBerrySdkSecretMetadata(
            secretKey,
            string.IsNullOrWhiteSpace(name) ? secretKey : name,
            category,
            description,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _state.Secrets[secretKey] = (metadata, plaintext);
    }

    /// <summary>
    /// 预置私有工作区文本文件内容供 ListWorkspaceAsync 与 ReadWorkspaceTextAsync 读取
    /// </summary>
    /// <param name="relativePath">相对于工作区根的路径</param>
    /// <param name="content">UTF-8 文本内容</param>
    public void SetWorkspaceText(string relativePath, string content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        ArgumentNullException.ThrowIfNull(content);
        _state.WorkspaceFiles[NormalizeRelativePath(relativePath)] = content;
    }

    /// <summary>
    /// 预置文件选择器授权令牌关联的文件字节与读写权限
    /// </summary>
    /// <param name="grantToken">模拟授权令牌</param>
    /// <param name="name">文件名</param>
    /// <param name="content">初始字节内容</param>
    /// <param name="canWrite">是否允许写入</param>
    public void SetFileGrant(string grantToken, string name, byte[] content, bool canWrite = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(grantToken);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(content);
        _state.FileGrantBytes[grantToken] = [.. content];
        _state.FileGrantInfos[grantToken] = new MistyBerrySdkFileGrantInfo(
            name,
            IsDirectory: false,
            CanWrite: canWrite,
            SizeBytes: content.Length,
            ExpiresAtMs: DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeMilliseconds());
    }

    /// <summary>
    /// 注册内存静态 MCP 工具异步处理委托, 自动支持票据权限与规范参数摘要核验
    /// </summary>
    /// <param name="toolName">静态 MCP 工具全名</param>
    /// <param name="handler">接收参数对象并返回调用结果的异步委托</param>
    /// <param name="description">工具描述</param>
    /// <param name="inputSchemaJson">输入 JSON Schema 字符串</param>
    public void RegisterMcpTool(
        string toolName,
        Func<JsonObject, CancellationToken, Task<MistyBerrySdkMcpToolCallResult>> handler,
        string description = "Fake MCP tool",
        string inputSchemaJson = "{}")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        ArgumentNullException.ThrowIfNull(handler);
        var descriptor = new MistyBerrySdkMcpToolDescriptor(toolName, description, inputSchemaJson);
        _state.McpTools[toolName] = (descriptor, handler);
    }

    /// <summary>
    /// 注册返回纯文本内容块的内存静态 MCP 工具同步快捷委托
    /// </summary>
    /// <param name="toolName">静态 MCP 工具全名</param>
    /// <param name="textHandler">接收参数对象并返回文本响应的同步委托</param>
    /// <param name="description">工具描述</param>
    public void RegisterMcpTool(
        string toolName,
        Func<JsonObject, string> textHandler,
        string description = "Fake MCP tool")
    {
        ArgumentNullException.ThrowIfNull(textHandler);
        RegisterMcpTool(
            toolName,
            (args, _) => Task.FromResult(new MistyBerrySdkMcpToolCallResult([new MistyBerrySdkMcpToolContent("text", textHandler(args))])),
            description);
    }

    /// <summary>
    /// 创建显式绑定后台委托任务令牌的测试桩视图并共享同一内存状态
    /// </summary>
    /// <param name="delegatedTaskToken">后台委托任务令牌</param>
    /// <returns>携带指定委托任务标识记录调用的测试桩视图</returns>
    public IMistyBerryKernelSdkClient WithDelegatedTask(string delegatedTaskToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(delegatedTaskToken);
        return new FakeMistyBerryKernelSdkClient(_state, delegatedTaskToken.Trim(), boundTraceId: null);
    }

    /// <summary>
    /// 创建显式绑定前台链路追踪标识的测试桩视图并共享同一内存状态
    /// </summary>
    /// <param name="traceId">前台请求链路追踪标识</param>
    /// <returns>携带指定追踪标识记录调用的测试桩视图</returns>
    public IMistyBerryKernelSdkClient WithCallerTrace(string traceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(traceId);
        return new FakeMistyBerryKernelSdkClient(_state, boundDelegatedTaskToken: null, traceId.Trim());
    }

    /// <summary>
    /// 查询模拟的软件实例运行时上下文快照
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>应用运行时上下文快照</returns>
    public Task<MistyBerrySdkContextResponse> GetContextAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(GetContextAsync));
        if (_state.OnGetContextAsync is { } custom)
        {
            return custom(cancellationToken);
        }

        return Task.FromResult(_state.Context);
    }

    /// <summary>
    /// 按键读取预置的内存密钥明文, 未找到时抛出 404 MistyBerrySdkException
    /// </summary>
    /// <param name="secretKey">密钥引用键名</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>单条密钥解密响应</returns>
    public Task<MistyBerrySdkSecretResponse> GetSecretAsync(string secretKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secretKey);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(GetSecretAsync), secretKey);
        if (!_state.Secrets.TryGetValue(secretKey, out var entry))
        {
            throw new MistyBerrySdkException(404, "secret_not_found", $"Secret '{secretKey}' was not found");
        }

        return Task.FromResult(new MistyBerrySdkSecretResponse(secretKey, entry.Plaintext));
    }

    /// <summary>
    /// 列出内存测试桩中全部密钥的脱敏元数据
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>密钥脱敏元数据列表响应</returns>
    public Task<MistyBerrySdkSecretListResponse> ListSecretsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(ListSecretsAsync));
        var items = _state.Secrets.Values
            .Select(v => v.Metadata)
            .OrderBy(m => m.SecretKey, StringComparer.Ordinal)
            .ToArray();
        return Task.FromResult(new MistyBerrySdkSecretListResponse(items));
    }

    /// <summary>
    /// 在内存测试桩中写入或更新单条密钥记录
    /// </summary>
    /// <param name="secretKey">密钥唯一键名</param>
    /// <param name="request">密钥写入请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>更新后的脱敏密钥元数据</returns>
    public Task<MistyBerrySdkSecretMetadata> PutSecretAsync(string secretKey, MistyBerrySdkSecretPutRequest request, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secretKey);
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(PutSecretAsync), secretKey);
        SetSecret(secretKey, request.Plaintext, request.Name, request.Category, request.Description);
        return Task.FromResult(_state.Secrets[secretKey].Metadata);
    }

    /// <summary>
    /// 模拟通过不透明密钥代理发送出站请求并返回自定义或默认 200 脱敏响应
    /// </summary>
    /// <param name="request">代理请求载荷</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>模拟的脱敏外部响应</returns>
    public Task<MistyBerrySdkSecretProxyResponse> ProxySecretRequestAsync(
        MistyBerrySdkSecretProxyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(ProxySecretRequestAsync), request.Url);
        if (_state.OnProxySecretRequestAsync is { } custom)
        {
            return custom(request, cancellationToken);
        }

        return Task.FromResult(new MistyBerrySdkSecretProxyResponse(200, new Dictionary<string, string>(), "{}", "application/json", 0));
    }

    /// <summary>
    /// 将系统通知记录到内存收件箱并返回递增消息标识
    /// </summary>
    /// <param name="request">通知请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>生成的模拟消息标识响应</returns>
    public Task<MistyBerrySdkNotificationResponse> SendNotificationAsync(
        MistyBerrySdkNotificationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(SendNotificationAsync), request.Title);
        long id;
        lock (_state.SyncRoot)
        {
            _state.Notifications.Add(request);
            id = ++_state.Sequence;
        }

        return Task.FromResult(new MistyBerrySdkNotificationResponse($"fake-msg-{id}"));
    }

    /// <summary>
    /// 可选的候选路由测试回调, 默认模拟无渠道
    /// </summary>
    public Func<MistyBerryAiCandidateRequest, CancellationToken, Task<MistyBerryAiCandidateResult>>? OnRouteCandidates
    {
        get => _state.OnRouteCandidates;
        set => _state.OnRouteCandidates = value;
    }

    /// <summary>
    /// 在获准候选中决策或重排, 不支持时保留调用方的本地规则
    /// </summary>
    /// <param name="request">用途与有界候选</param>
    /// <param name="cancellationToken">取消本次调用的令牌</param>
    /// <returns>候选编号或失败原因</returns>
    public Task<MistyBerryAiCandidateResult> RouteCandidatesAsync(MistyBerryAiCandidateRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(RouteCandidatesAsync), request.Capability);
        return _state.OnRouteCandidates?.Invoke(request, cancellationToken) ??
            Task.FromResult(new MistyBerryAiCandidateResult("no_route", []));
    }

    /// <summary>
    /// 模拟执行 AI 对话补全并返回自定义委托结果或确定性回显回复
    /// </summary>
    /// <param name="request">对话请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>模拟的 AI 对话响应</returns>
    public Task<MistyBerrySdkAiChatResponse> ChatCompletionAsync(
        MistyBerrySdkAiChatRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(ChatCompletionAsync), request.ModelLogicalName);
        if (_state.OnChatCompletionAsync is { } custom)
        {
            return custom(request, cancellationToken);
        }

        var model = string.IsNullOrWhiteSpace(request.ModelLogicalName) ? "fake-default" : request.ModelLogicalName;
        return Task.FromResult(new MistyBerrySdkAiChatResponse(model, $"echo:{request.Prompt}", 8, 8, "0.000"));
    }

    /// <summary>
    /// 模拟生成文本向量并返回自定义委托结果或确定性归一化向量
    /// </summary>
    /// <param name="request">文本向量请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>模拟的文本向量响应</returns>
    public Task<MistyBerrySdkAiEmbeddingResponse> CreateEmbeddingsAsync(
        MistyBerrySdkAiEmbeddingRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(CreateEmbeddingsAsync), request.ModelLogicalName);
        if (_state.OnCreateEmbeddingsAsync is { } custom)
        {
            return custom(request, cancellationToken);
        }

        var vectors = request.Input.Select(_ => new float[] { 1f, 0f, 0f, 0f }).ToArray();
        return Task.FromResult(new MistyBerrySdkAiEmbeddingResponse(request.ModelLogicalName ?? "fake-embed", vectors, request.Input.Count));
    }

    /// <summary>
    /// 模拟流式返回单帧 AI 对话增量与完成帧
    /// </summary>
    /// <param name="request">对话请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>模拟的异步增量块序列</returns>
    public async IAsyncEnumerable<MistyBerrySdkAiStreamChunk> StreamChatCompletionAsync(
        MistyBerrySdkAiChatRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var completion = await ChatCompletionAsync(request, cancellationToken).ConfigureAwait(false);
        yield return new MistyBerrySdkAiStreamChunk(Delta: completion.Reply, Done: true, FinishReason: "stop",
            PromptTokens: completion.PromptTokens, CompletionTokens: completion.CompletionTokens, CostDecimal: completion.CostDecimal);
    }

    /// <summary>
    /// 返回模拟的逻辑 AI 模型列表
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>模拟逻辑模型清单</returns>
    public Task<MistyBerrySdkAiModelListResponse> ListAiModelsAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(ListAiModelsAsync));
        return Task.FromResult(AiModels);
    }

    /// <summary>
    /// 返回模拟的本机 AI CLI 引擎列表
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>模拟 CLI 引擎列表</returns>
    public Task<MistyBerrySdkAiCliEngineListResponse> ListAiCliEnginesAsync(CancellationToken ct = default) =>
        ListAiCliEnginesAsync(refresh: false, ct);

    /// <summary>
    /// 返回模拟的本机 AI CLI 引擎列表并记录刷新标志
    /// </summary>
    /// <param name="refresh">是否刷新缓存</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>模拟 CLI 引擎列表</returns>
    public Task<MistyBerrySdkAiCliEngineListResponse> ListAiCliEnginesAsync(bool refresh, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(ListAiCliEnginesAsync), refresh ? "refresh" : "cached");
        return Task.FromResult(new MistyBerrySdkAiCliEngineListResponse([]));
    }

    /// <summary>
    /// 返回模拟的指定 CLI 引擎模型与命令目录
    /// </summary>
    /// <param name="request">发现请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>模拟引擎目录响应</returns>
    public Task<MistyBerrySdkAiCliCatalogResponse> DiscoverAiCliEngineAsync(MistyBerrySdkAiCliDiscoverRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(DiscoverAiCliEngineAsync), request.Engine);
        return Task.FromResult(new MistyBerrySdkAiCliCatalogResponse(
            request.Engine,
            "fake",
            null,
            false,
            [],
            ["plan"],
            [],
            [],
            DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            true,
            []));
    }

    /// <summary>
    /// 模拟执行 CLI 单轮无状态纯文本补全
    /// </summary>
    /// <param name="request">生成请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>模拟生成文本响应</returns>
    public Task<MistyBerrySdkAiCliCompleteResponse> CompleteAiCliTextAsync(MistyBerrySdkAiCliCompleteRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(CompleteAiCliTextAsync), request.Engine);
        return Task.FromResult(new MistyBerrySdkAiCliCompleteResponse(
            request.Engine,
            request.Model,
            $"echo:{request.Prompt}",
            DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// 在当前前台身份下操作已授权工作区内的 Codex 会话
    /// </summary>
    /// <param name="request">受限操作和目标标识</param>
    /// <param name="ct">调用取消信号</param>
    /// <returns>已过滤的操作结果</returns>
    public Task<MistyBerrySdkCodexResponse> ControlCodexAsync(MistyBerrySdkCodexRequest request, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(ControlCodexAsync), request.Action);
        return Task.FromResult(new MistyBerrySdkCodexResponse(new JsonObject()));
    }

    /// <summary>
    /// 在内存桩中构造包含单轮完成 SSE 事件的流式 CLI 句柄
    /// </summary>
    /// <param name="request">流式 CLI 轮次请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>可读取归一化事件的内存流式 CLI 句柄</returns>
    public Task<MistyBerrySdkAiCliTurnStream> OpenAiCliTurnStreamAsync(
        MistyBerrySdkAiCliTurnRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(OpenAiCliTurnStreamAsync), request.Engine);

        var evt = new MistyBerrySdkAiCliTurnEvent("done", Content: $"echo:{request.Prompt}", Done: true);
        var frames = CliFrames?.Invoke(request) ?? [evt];
        var ssePayload = string.Concat(frames.Select(frame =>
            "data: " + JsonSerializer.SerializeToNode(frame, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiCliTurnEvent)!.ToJsonString() + "\n\n")) + "data: [DONE]\n\n";
        var httpReq = new HttpRequestMessage(HttpMethod.Post, "http://mistyberry-fake.local/sdk/v1/ai/cli/turns/stream");
        var httpResp = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(ssePayload, Encoding.UTF8, "text/event-stream"),
        };
        return Task.FromResult(new MistyBerrySdkAiCliTurnStream(httpReq, httpResp));
    }

    /// <summary>
    /// 流式枚举内存模拟的 CLI 会话事件序列
    /// </summary>
    /// <param name="request">流式 CLI 轮次请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>归一化 CLI 会话事件流</returns>
    public async IAsyncEnumerable<MistyBerrySdkAiCliTurnEvent> StreamAiCliTurnAsync(
        MistyBerrySdkAiCliTurnRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await using (var stream = await OpenAiCliTurnStreamAsync(request, cancellationToken).ConfigureAwait(false))
        {
            await foreach (var evt in stream.ReadEventsAsync(cancellationToken).ConfigureAwait(false))
            {
                yield return evt;
            }
        }
    }

    /// <summary>
    /// 返回模拟的账号级 CLI 扩展清单
    /// </summary>
    /// <param name="request">扩展清单查询请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>空扩展清单响应</returns>
    public Task<MistyBerrySdkAiCliExtensionsResponse> ListAiCliExtensionsAsync(
        MistyBerrySdkAiCliExtensionsRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(ListAiCliExtensionsAsync), $"{request.Engine}:{request.Kind}");
        return Task.FromResult(new MistyBerrySdkAiCliExtensionsResponse(request.Engine, request.Kind, []));
    }

    /// <summary>
    /// 模拟切换账号级 CLI 扩展启停状态
    /// </summary>
    /// <param name="request">扩展变更请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>扩展变更响应</returns>
    public Task<MistyBerrySdkAiCliExtensionChangeResponse> ChangeAiCliExtensionAsync(
        MistyBerrySdkAiCliExtensionChangeRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(ChangeAiCliExtensionAsync), request.Name);
        return Task.FromResult(new MistyBerrySdkAiCliExtensionChangeResponse(request.Engine, request.Kind, request.Name, request.Enabled, request.ReviewId ?? "fake-review"));
    }

    /// <summary>
    /// 记录模拟的 CLI 调用账本上报事件
    /// </summary>
    /// <param name="request">调用记录请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已完成任务</returns>
    public Task RecordAiCliInvocationAsync(MistyBerrySdkAiCliInvocationRecordRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(RecordAiCliInvocationAsync), request.Engine);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 返回预设的 AI 预算使用量与 CLI 配额汇总快照
    /// </summary>
    /// <param name="delegatedTaskToken">可选单次覆盖的后台委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>AI 预算汇总响应</returns>
    public Task<MistyBerrySdkAiBudgetSummaryResponse> GetAiBudgetSummaryAsync(string? delegatedTaskToken = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(GetAiBudgetSummaryAsync), overrideTaskToken: delegatedTaskToken);
        return Task.FromResult(_state.AiBudgetSummary);
    }

    /// <summary>
    /// 列举内存私有工作区指定相对目录下的直接子文件与子目录条目
    /// </summary>
    /// <param name="relativePath">工作区相对目录路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>目录条目列表响应</returns>
    public Task<MistyBerrySdkWorkspaceListResponse> ListWorkspaceAsync(
        string relativePath = "",
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dir = NormalizeRelativePath(relativePath);
        RecordCall(nameof(ListWorkspaceAsync), dir);
        var prefix = dir.Length == 0 ? string.Empty : dir + "/";
        var entries = new Dictionary<string, MistyBerrySdkWorkspaceEntry>(StringComparer.Ordinal);

        foreach (var (filePath, content) in _state.WorkspaceFiles)
        {
            if (prefix.Length > 0 && !filePath.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var remainder = prefix.Length > 0 ? filePath[prefix.Length..] : filePath;
            if (remainder.Length == 0)
            {
                continue;
            }

            var slash = remainder.IndexOf('/');
            if (slash < 0)
            {
                entries[remainder] = new MistyBerrySdkWorkspaceEntry(
                    remainder,
                    filePath,
                    IsDirectory: false,
                    SizeBytes: Encoding.UTF8.GetByteCount(content));
            }
            else
            {
                var subDir = remainder[..slash];
                var subRel = prefix + subDir;
                entries.TryAdd(subDir, new MistyBerrySdkWorkspaceEntry(subDir, subRel, IsDirectory: true, SizeBytes: 0));
            }
        }

        var ordered = entries.Values.OrderBy(e => e.Name, StringComparer.Ordinal).ToArray();
        return Task.FromResult(new MistyBerrySdkWorkspaceListResponse(dir, ordered));
    }

    /// <summary>
    /// 读取内存私有工作区中的 UTF-8 文本文件, 不存在时抛出 404 MistyBerrySdkException
    /// </summary>
    /// <param name="relativePath">工作区相对文件路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工作区文本载荷</returns>
    public Task<MistyBerrySdkWorkspaceTextPayload> ReadWorkspaceTextAsync(
        string relativePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        cancellationToken.ThrowIfCancellationRequested();
        var normalized = NormalizeRelativePath(relativePath);
        RecordCall(nameof(ReadWorkspaceTextAsync), normalized);
        if (!_state.WorkspaceFiles.TryGetValue(normalized, out var content))
        {
            throw new MistyBerrySdkException(404, "workspace_file_not_found", $"Workspace file '{normalized}' was not found");
        }

        return Task.FromResult(new MistyBerrySdkWorkspaceTextPayload(normalized, content));
    }

    /// <summary>
    /// 向内存私有工作区保存 UTF-8 文本文件并返回保存后的载荷
    /// </summary>
    /// <param name="payload">路径与文本内容载荷</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已保存的工作区文本载荷</returns>
    public Task<MistyBerrySdkWorkspaceTextPayload> WriteWorkspaceTextAsync(
        MistyBerrySdkWorkspaceTextPayload payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        cancellationToken.ThrowIfCancellationRequested();
        var normalized = NormalizeRelativePath(payload.RelativePath);
        RecordCall(nameof(WriteWorkspaceTextAsync), normalized);
        _state.WorkspaceFiles[normalized] = payload.Content;
        return Task.FromResult(new MistyBerrySdkWorkspaceTextPayload(normalized, payload.Content));
    }

    /// <summary>
    /// 查询预置的文件授权元数据
    /// </summary>
    /// <param name="grantToken">文件授权令牌</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>授权信息快照</returns>
    public Task<MistyBerrySdkFileGrantInfo> GetFileGrantInfoAsync(string grantToken, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(grantToken);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(GetFileGrantInfoAsync), grantToken);
        if (!_state.FileGrantInfos.TryGetValue(grantToken, out var info))
        {
            throw new MistyBerrySdkException(404, "file_grant_not_found", $"File grant '{grantToken}' was not found");
        }

        return Task.FromResult(info);
    }

    /// <summary>
    /// 列举模拟文件授权目录下的条目
    /// </summary>
    /// <param name="grantToken">文件授权令牌</param>
    /// <param name="relativePath">可选子路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>授权目录条目列表</returns>
    public Task<MistyBerrySdkFileGrantListResponse> ListFileGrantAsync(
        string grantToken,
        string? relativePath = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(grantToken);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(ListFileGrantAsync), grantToken);
        return Task.FromResult(new MistyBerrySdkFileGrantListResponse(relativePath ?? string.Empty, []));
    }

    /// <summary>
    /// 读取模拟授权文件的原始字节数组
    /// </summary>
    /// <param name="grantToken">文件授权令牌</param>
    /// <param name="relativePath">可选相对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>文件字节副本</returns>
    public Task<byte[]> ReadFileGrantBytesAsync(
        string grantToken,
        string? relativePath = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(grantToken);
        cancellationToken.ThrowIfCancellationRequested();
        var key = BuildFileGrantKey(grantToken, relativePath);
        RecordCall(nameof(ReadFileGrantBytesAsync), key);
        if (!_state.FileGrantBytes.TryGetValue(key, out var bytes))
        {
            throw new MistyBerrySdkException(404, "file_grant_not_found", $"File grant content '{key}' was not found");
        }

        return Task.FromResult<byte[]>([.. bytes]);
    }

    /// <summary>
    /// 按 UTF-8 编码读取模拟授权文件文本
    /// </summary>
    /// <param name="grantToken">文件授权令牌</param>
    /// <param name="relativePath">可选相对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>解码后的 UTF-8 文本</returns>
    public async Task<string> ReadFileGrantTextAsync(
        string grantToken,
        string? relativePath = null,
        CancellationToken cancellationToken = default)
    {
        var bytes = await ReadFileGrantBytesAsync(grantToken, relativePath, cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(bytes);
    }

    /// <summary>
    /// 向模拟授权文件写入原始字节数组
    /// </summary>
    /// <param name="grantToken">文件授权令牌</param>
    /// <param name="content">字节数组内容</param>
    /// <param name="relativePath">可选相对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>写入完成任务</returns>
    public Task WriteFileGrantBytesAsync(
        string grantToken,
        byte[] content,
        string? relativePath = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(grantToken);
        ArgumentNullException.ThrowIfNull(content);
        cancellationToken.ThrowIfCancellationRequested();
        var key = BuildFileGrantKey(grantToken, relativePath);
        RecordCall(nameof(WriteFileGrantBytesAsync), key);
        _state.FileGrantBytes[key] = [.. content];
        return Task.CompletedTask;
    }

    /// <summary>
    /// 记录模拟授权目录内创建子目录请求
    /// </summary>
    /// <param name="token">文件授权令牌</param>
    /// <param name="relativePath">子目录相对路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task FileGrantMkdirAsync(string token, string relativePath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(FileGrantMkdirAsync), BuildFileGrantKey(token, relativePath));
        return Task.CompletedTask;
    }

    /// <summary>
    /// 记录模拟授权目录内条目重命名请求
    /// </summary>
    /// <param name="token">文件授权令牌</param>
    /// <param name="relativePath">源相对路径</param>
    /// <param name="newName">新名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task FileGrantRenameAsync(string token, string relativePath, string newName, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(FileGrantRenameAsync), $"{BuildFileGrantKey(token, relativePath)}->{newName}");
        return Task.CompletedTask;
    }

    /// <summary>
    /// 删除模拟授权文件或子路径字节记录
    /// </summary>
    /// <param name="token">文件授权令牌</param>
    /// <param name="relativePath">相对路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task FileGrantDeleteAsync(string token, string relativePath, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var key = BuildFileGrantKey(token, relativePath);
        RecordCall(nameof(FileGrantDeleteAsync), key);
        _state.FileGrantBytes.TryRemove(key, out _);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 解析模拟授权令牌的受控本地路径快照
    /// </summary>
    /// <param name="token">文件授权令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>模拟真实路径解析结果</returns>
    public Task<MistyBerrySdkFileGrantResolvedPath> ResolveFileGrantPathAsync(string token, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(ResolveFileGrantPathAsync), token);
        if (!_state.FileGrantInfos.TryGetValue(token, out var info))
        {
            throw new MistyBerrySdkException(404, "file_grant_not_found", $"File grant '{token}' was not found");
        }

        return Task.FromResult(new MistyBerrySdkFileGrantResolvedPath(Path.Combine(Path.GetTempPath(), info.Name), info.IsDirectory, info.CanWrite));
    }

    /// <summary>
    /// 列出内存测试桩中登记的全部定时任务
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>定时任务列表响应</returns>
    public Task<MistyBerrySdkCronListResponse> ListCronJobsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(ListCronJobsAsync));
        var jobs = _state.CronJobs.Values.OrderBy(j => j.JobKey, StringComparer.Ordinal).ToArray();
        return Task.FromResult(new MistyBerrySdkCronListResponse(jobs));
    }

    /// <summary>
    /// 在内存测试桩中创建或更新定时任务定义
    /// </summary>
    /// <param name="request">定时任务配置请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>保存后的定时任务快照</returns>
    public Task<MistyBerrySdkCronJob> UpsertCronJobAsync(MistyBerrySdkCronJobRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(UpsertCronJobAsync), request.JobKey);
        var job = new MistyBerrySdkCronJob(
            request.JobKey,
            request.CronExpression,
            request.TargetEndpoint,
            request.PayloadJson,
            request.Enabled,
            request.Name,
            DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds(),
            "scheduled");
        _state.CronJobs[request.JobKey] = job;
        return Task.FromResult(job);
    }

    /// <summary>
    /// 从内存测试桩删除指定键名的定时任务
    /// </summary>
    /// <param name="jobKey">定时任务键</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>删除完成任务</returns>
    public Task DeleteCronJobAsync(string jobKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobKey);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(DeleteCronJobAsync), jobKey);
        _state.CronJobs.TryRemove(jobKey, out _);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 向内存持久事件总线发布事件并返回递增序号回执
    /// </summary>
    /// <param name="request">事件发布请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>事件发布序号回执</returns>
    public Task<MistyBerrySdkEventPublishResponse> PublishEventAsync(
        MistyBerrySdkEventPublishRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(PublishEventAsync), request.Topic);
        if (request.Topic.StartsWith("os.", StringComparison.Ordinal))
        {
            throw new MistyBerrySdkException(403, "event_topic_reserved", "os.* topics are reserved by kernel");
        }

        long id;
        lock (_state.SyncRoot)
        {
            id = ++_state.Sequence;
            _state.Events.Add(new MistyBerrySdkEvent(
                id,
                request.Topic,
                request.PayloadJson,
                _state.Context.AppId,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        }

        return Task.FromResult(new MistyBerrySdkEventPublishResponse(id));
    }

    /// <summary>
    /// 按主题或通配前缀从内存事件总线拉取晚于指定游标的事件集合
    /// </summary>
    /// <param name="topic">精确主题名或以 * 结尾的通配前缀</param>
    /// <param name="afterId">起始事件序号游标</param>
    /// <param name="limit">返回条数上限</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>匹配的事件列表响应</returns>
    public Task<MistyBerrySdkEventPollResponse> PollEventsAsync(
        string topic,
        long afterId = 0,
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(topic);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(PollEventsAsync), topic);
        MistyBerrySdkEvent[] items;
        lock (_state.SyncRoot)
        {
            items = _state.Events
                .Where(e => e.Id > afterId && MatchesTopic(e.Topic, topic))
                .Take(Math.Max(1, limit))
                .ToArray();
        }

        return Task.FromResult(new MistyBerrySdkEventPollResponse(items));
    }

    /// <summary>
    /// 异步枚举内存事件总线中匹配主题的已有事件序列
    /// </summary>
    /// <param name="topic">精确主题或通配前缀</param>
    /// <param name="afterId">起始序号游标</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>匹配事件的异步序列</returns>
    public async IAsyncEnumerable<MistyBerrySdkEvent> StreamEventsAsync(
        string topic = "*",
        long afterId = 0,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var polled = await PollEventsAsync(topic, afterId, limit: 1000, cancellationToken).ConfigureAwait(false);
        foreach (var item in polled.Items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return item;
        }
    }

    /// <summary>
    /// 模拟执行受控宿主机命令并返回自定义委托结果或零退出码空输出
    /// </summary>
    /// <param name="request">命令执行请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>模拟命令执行结果</returns>
    public Task<MistyBerrySdkHostExecResponse> ExecHostCommandAsync(
        MistyBerrySdkHostExecRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(ExecHostCommandAsync), request.Executable);
        if (_state.OnExecHostCommandAsync is { } custom)
        {
            return custom(request, cancellationToken);
        }

        return Task.FromResult(new MistyBerrySdkHostExecResponse(0, string.Empty, string.Empty, false));
    }

    /// <summary>
    /// 模拟打开宿主机伪终端会话
    /// </summary>
    /// <param name="request">伪终端启动参数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>模拟伪终端会话标识</returns>
    public Task<MistyBerrySdkHostPtyOpenResponse> OpenHostPtyAsync(
        MistyBerrySdkHostPtyOpenRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(OpenHostPtyAsync), request.Executable);
        return Task.FromResult(new MistyBerrySdkHostPtyOpenResponse("fake-pty-1"));
    }

    /// <summary>
    /// 记录模拟伪终端输入写入调用
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="data">输入文本</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task WriteHostPtyInputAsync(string sessionId, string data, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(WriteHostPtyInputAsync), sessionId);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 记录模拟伪终端尺寸调整调用
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="cols">列数</param>
    /// <param name="rows">行数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task ResizeHostPtyAsync(string sessionId, int cols, int rows, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(ResizeHostPtyAsync), $"{sessionId}:{cols}x{rows}");
        return Task.CompletedTask;
    }

    /// <summary>
    /// 返回模拟伪终端增量输出快照
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="afterOffset">偏移量</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>空输出且已退出的快照</returns>
    public Task<MistyBerrySdkHostPtyOutputResponse> ReadHostPtyOutputAsync(
        string sessionId,
        long? afterOffset = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(ReadHostPtyOutputAsync), sessionId);
        return Task.FromResult(new MistyBerrySdkHostPtyOutputResponse(string.Empty, afterOffset ?? 0, Exited: true, ExitCode: 0));
    }

    /// <summary>
    /// 记录模拟伪终端关闭调用
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task CloseHostPtyAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(CloseHostPtyAsync), sessionId);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 记录向模拟伪终端发送信号调用
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="signal">信号名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task SignalPtyAsync(string sessionId, string signal, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(SignalPtyAsync), $"{sessionId}:{signal}");
        return Task.CompletedTask;
    }

    /// <summary>
    /// 内存测试桩不支持建立真实内核进程流 WebSocket, 调用时抛出 501 MistyBerrySdkException
    /// </summary>
    /// <param name="startRequest">子进程启动参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>不会返回连接实例</returns>
    public Task<ClientWebSocket> OpenProcessStreamWebSocketAsync(MistyBerrySdkHostExecRequest startRequest, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(OpenProcessStreamWebSocketAsync), startRequest.Executable);
        throw new MistyBerrySdkException(501, "fake_websocket_unsupported", "ClientWebSocket requires a real UDS transport in tests");
    }

    /// <summary>
    /// 返回模拟的 Docker 代理 JSON 响应
    /// </summary>
    /// <param name="request">Docker 代理请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>200 空对象响应</returns>
    public Task<MistyBerrySdkDockerProxyResponse> ProxyDockerAsync(
        MistyBerrySdkDockerProxyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(ProxyDockerAsync), request.Path);
        return Task.FromResult(new MistyBerrySdkDockerProxyResponse(200, "{}", "application/json"));
    }

    /// <summary>
    /// 返回模拟的流式 Docker 代理 HTTP 响应
    /// </summary>
    /// <param name="request">流式 Docker 请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>空流式响应消息</returns>
    public Task<HttpResponseMessage> OpenDockerStreamAsync(MistyBerrySdkDockerStreamRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(OpenDockerStreamAsync), request.Path);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(string.Empty, Encoding.UTF8, "application/octet-stream"),
        });
    }

    /// <summary>
    /// 返回模拟的宿主机网络网卡与端口快照
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>空网络快照响应</returns>
    public Task<MistyBerrySdkNetworkSnapshotResponse> GetNetworkSnapshotAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(GetNetworkSnapshotAsync));
        return Task.FromResult(new MistyBerrySdkNetworkSnapshotResponse([], [], DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
    }

    /// <summary>
    /// 在内存测试桩中立即授予低优先级批处理许可并执行微批回调
    /// </summary>
    /// <param name="batch">微批处理异步委托</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>微批正常完成返回 true</returns>
    public async Task<bool> RunLowPriorityBatchAsync(Func<CancellationToken, Task> batch, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(RunLowPriorityBatchAsync));
        await batch(ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// 返回预设的宿主机轻量脉冲快照
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>宿主机脉冲快照响应</returns>
    public Task<MistyBerrySdkHostPulseResponse> GetHostPulseAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(GetHostPulseAsync));
        return Task.FromResult(_state.HostPulse);
    }

    /// <summary>
    /// 模拟分配应用专属数据库配置
    /// </summary>
    /// <param name="request">数据库申请参数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>模拟数据库连接配置</returns>
    public Task<MistyBerrySdkDatabaseProvisionResponse> ProvisionDatabaseAsync(
        MistyBerrySdkDatabaseProvisionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var dbName = request.Name ?? "app";
        RecordCall(nameof(ProvisionDatabaseAsync), $"{request.Engine}:{dbName}");
        return Task.FromResult(new MistyBerrySdkDatabaseProvisionResponse(request.Engine, dbName, $"Data Source={Path.Combine(_state.Context.DataDirectory, dbName + ".db")}"));
    }

    /// <summary>
    /// 模拟分配应用专属缓存前缀配置
    /// </summary>
    /// <param name="request">缓存申请参数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>模拟缓存连接配置</returns>
    public Task<MistyBerrySdkCacheProvisionResponse> ProvisionCacheAsync(
        MistyBerrySdkCacheProvisionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var prefix = request.KeyPrefix ?? $"{_state.Context.AppId}:";
        RecordCall(nameof(ProvisionCacheAsync), prefix);
        return Task.FromResult(new MistyBerrySdkCacheProvisionResponse(request.Engine, prefix, "127.0.0.1:6379"));
    }

    /// <summary>
    /// 将安全审计事件追加记录到内存审计列表
    /// </summary>
    /// <param name="request">审计写入请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task WriteAuditAsync(MistyBerrySdkAuditWriteRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(WriteAuditAsync), $"{request.Category}:{request.Action}");
        lock (_state.SyncRoot)
        {
            _state.Audits.Add(request);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 查询内存测试桩中登记的全部后台任务条目
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>后台任务列表响应</returns>
    public Task<MistyBerrySdkTaskListResponse> ListTasksAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(ListTasksAsync));
        var items = _state.Tasks.Values.OrderBy(t => t.TaskId, StringComparer.Ordinal).ToArray();
        return Task.FromResult(new MistyBerrySdkTaskListResponse(items));
    }

    /// <summary>
    /// 在内存测试桩中创建或更新应用后台任务进度快照
    /// </summary>
    /// <param name="request">任务状态上报请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>更新后的任务条目</returns>
    public Task<MistyBerrySdkTaskItem> UpsertTaskAsync(MistyBerrySdkTaskUpsertRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(UpsertTaskAsync), request.TaskId);
        var existingCancel = _state.Tasks.TryGetValue(request.TaskId, out var prev) && prev.CancelRequested;
        var item = new MistyBerrySdkTaskItem(
            request.TaskId,
            _state.Context.AppId,
            request.Title,
            request.Status,
            request.Progress,
            request.Message,
            request.Cancellable,
            existingCancel,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _state.Tasks[request.TaskId] = item;
        return Task.FromResult(item);
    }

    /// <summary>
    /// 从内存测试桩删除指定后台任务记录
    /// </summary>
    /// <param name="taskId">任务标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>删除完成任务</returns>
    public Task DeleteTaskAsync(string taskId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(taskId);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(DeleteTaskAsync), taskId);
        _state.Tasks.TryRemove(taskId, out _);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 模拟签发 :83 端口本地开发服务一次性预览票据
    /// </summary>
    /// <param name="request">预览票据请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>模拟预览票据响应</returns>
    public Task<MistyBerrySdkPreviewTicketResponse> IssuePreviewTicketAsync(MistyBerrySdkPreviewTicketRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(IssuePreviewTicketAsync), request.Port.ToString(CultureInfo.InvariantCulture));
        return Task.FromResult(new MistyBerrySdkPreviewTicketResponse(
            request.Port,
            "fake-preview-ticket",
            "http://127.0.0.1:83",
            $"http://127.0.0.1:83/_mistyberry_preview?ticket=fake-preview-ticket",
            60));
    }

    /// <summary>
    /// 返回模拟的跨应用已注册服务列表
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>跨应用服务列表响应</returns>
    public Task<MistyBerrySdkAppServiceListResponse> ListAppServicesAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(ListAppServicesAsync));
        return Task.FromResult(new MistyBerrySdkAppServiceListResponse([]));
    }

    /// <summary>
    /// 模拟跨应用服务调用并交由 OnInvokeAppServiceAsync 委托处理
    /// </summary>
    /// <param name="targetAppId">目标应用标识</param>
    /// <param name="serviceId">目标服务标识</param>
    /// <param name="method">HTTP 方法</param>
    /// <param name="subPath">可选子路径</param>
    /// <param name="content">可选请求体</param>
    /// <param name="completionOption">响应缓冲策略</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>模拟跨应用服务 HTTP 响应</returns>
    public Task<HttpResponseMessage> InvokeAppServiceAsync(
        string targetAppId,
        string serviceId,
        HttpMethod method,
        string? subPath = null,
        HttpContent? content = null,
        HttpCompletionOption completionOption = HttpCompletionOption.ResponseContentRead,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetAppId);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceId);
        ArgumentNullException.ThrowIfNull(method);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(InvokeAppServiceAsync), $"{targetAppId}/{serviceId}/{subPath}");
        if (_state.OnInvokeAppServiceAsync is { } custom)
        {
            return custom(targetAppId, serviceId, method, subPath, content, ct);
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        });
    }

    /// <summary>
    /// 模拟跨应用服务调用并使用源生成类型信息反序列化 JSON 响应
    /// </summary>
    /// <typeparam name="TResponse">响应契约类型</typeparam>
    /// <param name="targetAppId">目标应用标识</param>
    /// <param name="serviceId">目标服务标识</param>
    /// <param name="method">HTTP 方法</param>
    /// <param name="subPath">可选子路径</param>
    /// <param name="content">可选请求体</param>
    /// <param name="responseTypeInfo">源生成响应类型元数据</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>反序列化后的强类型服务响应</returns>
    public async Task<TResponse> InvokeAppServiceAsync<TResponse>(
        string targetAppId,
        string serviceId,
        HttpMethod method,
        string? subPath,
        HttpContent? content,
        JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(responseTypeInfo);
        using (var response = await InvokeAppServiceAsync(targetAppId, serviceId, method, subPath, content, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false))
        {
            var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize(bytes, responseTypeInfo)
                   ?? throw new MistyBerrySdkException(502, "sdk_empty_response", "Fake app service returned null JSON payload");
        }
    }

    /// <summary>
    /// 列出内存测试桩中注册的全部共享项目工作区
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>共享工作区列表响应</returns>
    public Task<MistyBerrySdkSharedWorkspaceListResponse> ListSharedWorkspacesAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(ListSharedWorkspacesAsync));
        var items = _state.SharedWorkspaces.Values.OrderBy(w => w.Id, StringComparer.Ordinal).ToArray();
        return Task.FromResult(new MistyBerrySdkSharedWorkspaceListResponse(items));
    }

    /// <summary>
    /// 在内存测试桩中注册共享项目工作区
    /// </summary>
    /// <param name="request">注册请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>新建或更新后的共享工作区元数据</returns>
    public Task<MistyBerrySdkSharedWorkspace> RegisterSharedWorkspaceAsync(
        MistyBerrySdkSharedWorkspaceRegisterRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(RegisterSharedWorkspaceAsync), request.RootPath);
        long seq;
        lock (_state.SyncRoot)
        {
            seq = ++_state.Sequence;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var ws = new MistyBerrySdkSharedWorkspace(
            $"ws-{seq}",
            string.IsNullOrWhiteSpace(request.Name) ? Path.GetFileName(request.RootPath.TrimEnd('/')) : request.Name,
            request.RootPath,
            "1001",
            1000,
            now,
            now);
        _state.SharedWorkspaces[ws.Id] = ws;
        return Task.FromResult(ws);
    }

    /// <summary>
    /// 从内存测试桩移除指定共享项目工作区
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>删除完成任务</returns>
    public Task DeleteSharedWorkspaceAsync(string workspaceId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(DeleteSharedWorkspaceAsync), workspaceId);
        _state.SharedWorkspaces.TryRemove(workspaceId, out _);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 查询模拟共享工作区的目录树条目
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="relativePath">相对子目录</param>
    /// <param name="showHidden">是否显示隐藏项</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>共享工作区目录树响应</returns>
    public Task<MistyBerrySdkSharedWorkspaceTreeResponse> GetSharedWorkspaceTreeAsync(
        string workspaceId,
        string relativePath = "",
        bool showHidden = false,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(GetSharedWorkspaceTreeAsync), $"{workspaceId}:{relativePath}");
        return Task.FromResult(new MistyBerrySdkSharedWorkspaceTreeResponse(workspaceId, relativePath, [], false));
    }

    /// <summary>
    /// 读取内存共享工作区中的模拟文件内容
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="relativePath">相对文件路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>共享工作区文件响应</returns>
    public Task<MistyBerrySdkSharedWorkspaceFileResponse> ReadSharedWorkspaceFileAsync(
        string workspaceId,
        string relativePath,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        ct.ThrowIfCancellationRequested();
        var key = $"{workspaceId}:{NormalizeRelativePath(relativePath)}";
        RecordCall(nameof(ReadSharedWorkspaceFileAsync), key);
        if (!_state.SharedWorkspaceFiles.TryGetValue(key, out var text))
        {
            throw new MistyBerrySdkException(404, "workspace_file_not_found", $"Shared workspace file '{key}' was not found");
        }

        return Task.FromResult(new MistyBerrySdkSharedWorkspaceFileResponse(
            workspaceId,
            NormalizeRelativePath(relativePath),
            text,
            "fake-etag",
            Encoding.UTF8.GetByteCount(text),
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
    }

    /// <summary>
    /// 向内存共享工作区写入模拟文件内容
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="request">写入请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>共享工作区文件写入结果</returns>
    public Task<MistyBerrySdkSharedWorkspaceWriteResponse> WriteSharedWorkspaceFileAsync(
        string workspaceId,
        MistyBerrySdkSharedWorkspaceWriteRequest request,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        var norm = NormalizeRelativePath(request.RelativePath);
        var key = $"{workspaceId}:{norm}";
        RecordCall(nameof(WriteSharedWorkspaceFileAsync), key);
        _state.SharedWorkspaceFiles[key] = request.Content;
        return Task.FromResult(new MistyBerrySdkSharedWorkspaceWriteResponse(
            norm,
            "fake-etag",
            Encoding.UTF8.GetByteCount(request.Content),
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
    }

    /// <summary>
    /// 记录模拟共享工作区目录条目变更操作
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="request">条目变更请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task MutateSharedWorkspaceEntryAsync(
        string workspaceId,
        MistyBerrySdkSharedWorkspaceEntryRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(MutateSharedWorkspaceEntryAsync), $"{workspaceId}:{request.Action}:{request.RelativePath}");
        return Task.CompletedTask;
    }

    /// <summary>
    /// 在内存共享工作区模拟文件中执行子串匹配搜索
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="request">搜索请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>搜索命中列表响应</returns>
    public Task<MistyBerrySdkSharedWorkspaceSearchResponse> SearchSharedWorkspaceAsync(
        string workspaceId,
        MistyBerrySdkSharedWorkspaceSearchRequest request,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceId);
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(SearchSharedWorkspaceAsync), $"{workspaceId}:{request.Query}");
        var prefix = workspaceId + ":";
        var matches = new List<MistyBerrySdkSharedWorkspaceSearchMatch>();
        var comparison = request.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        foreach (var (key, content) in _state.SharedWorkspaceFiles)
        {
            if (!key.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var rel = key[prefix.Length..];
            var lines = content.Split('\n');
            for (var i = 0; i < lines.Length && matches.Count < request.MaxMatches; i++)
            {
                var idx = lines[i].IndexOf(request.Query, comparison);
                if (idx >= 0)
                {
                    matches.Add(new MistyBerrySdkSharedWorkspaceSearchMatch(rel, i + 1, idx + 1, lines[i].TrimEnd('\r')));
                }
            }
        }

        return Task.FromResult(new MistyBerrySdkSharedWorkspaceSearchResponse(matches, false));
    }

    /// <summary>
    /// 模拟申请或续租共享工作区协作文件锁
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="request">锁请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>模拟持锁信息</returns>
    public Task<MistyBerrySdkWorkspaceFileLockInfo> LockSharedWorkspaceFileAsync(
        string workspaceId,
        MistyBerrySdkWorkspaceLockRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(LockSharedWorkspaceFileAsync), $"{workspaceId}:{request.RelativePath}");
        return Task.FromResult(new MistyBerrySdkWorkspaceFileLockInfo(
            request.RelativePath,
            _state.Context.AppId,
            request.OwnerTag ?? "fake-owner",
            DateTimeOffset.UtcNow.AddSeconds(request.TtlSeconds).ToUnixTimeMilliseconds(),
            request.LockToken ?? "fake-lock-token"));
    }

    /// <summary>
    /// 记录模拟释放共享工作区协作文件锁调用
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
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(ReleaseSharedWorkspaceFileLockAsync), $"{workspaceId}:{relativePath}");
        return Task.CompletedTask;
    }

    /// <summary>
    /// 返回模拟的共享工作区文件监听空 SSE 响应流
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>空 SSE HTTP 响应消息</returns>
    public Task<HttpResponseMessage> OpenSharedWorkspaceWatchAsync(string workspaceId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(OpenSharedWorkspaceWatchAsync), workspaceId);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(string.Empty, Encoding.UTF8, "text/event-stream"),
        });
    }

    /// <summary>
    /// 在内存测试桩中签发带工具白名单, 次数上限与范围摘要的模拟 MCP 能力票据
    /// </summary>
    /// <param name="request">票据签发请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已签发的模拟 MCP 票据响应</returns>
    public Task<MistyBerrySdkMcpTicketIssueResponse> IssueMcpTicketAsync(
        MistyBerrySdkMcpTicketIssueRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(IssueMcpTicketAsync), request.BatchId);
        long seq;
        lock (_state.SyncRoot)
        {
            seq = ++_state.Sequence;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var expires = now + (Math.Max(1, request.TtlSeconds) * 1000L);
        var ticketId = $"fake-ticket-{seq}";
        var signedToken = $"fake-signed-{seq}-{Guid.NewGuid():N}";
        var entry = new FakeMcpTicketEntry
        {
            TicketId = ticketId,
            BatchId = request.BatchId,
            SignedToken = signedToken,
            AllowedTools = [.. request.AllowedTools],
            ScopeJson = string.IsNullOrWhiteSpace(request.ScopeJson) ? "{}" : request.ScopeJson,
            MaxCalls = request.MaxCalls,
            CreatedAtMs = now,
            ExpiresAtMs = expires,
        };
        _state.McpTicketsByToken[signedToken] = entry;
        _state.McpTicketsById[ticketId] = entry;

        return Task.FromResult(new MistyBerrySdkMcpTicketIssueResponse(
            ticketId,
            request.BatchId,
            signedToken,
            entry.AllowedTools,
            entry.ScopeJson,
            request.MaxCalls,
            expires));
    }

    /// <summary>
    /// 按批次吊销内存测试桩中的关联 MCP 票据
    /// </summary>
    /// <param name="batchId">任务批次标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>实际吊销的票据数量响应</returns>
    public Task<MistyBerrySdkMcpTicketRevokeBatchResponse> RevokeMcpTicketBatchAsync(
        string batchId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(batchId);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(RevokeMcpTicketBatchAsync), batchId);
        var count = 0;
        lock (_state.SyncRoot)
        {
            foreach (var entry in _state.McpTicketsById.Values)
            {
                if (string.Equals(entry.BatchId, batchId, StringComparison.Ordinal) && !entry.Revoked)
                {
                    entry.Revoked = true;
                    count++;
                }
            }
        }

        return Task.FromResult(new MistyBerrySdkMcpTicketRevokeBatchResponse(batchId, count));
    }

    /// <summary>
    /// 查询内存测试桩中单张 MCP 票据的使用计数与吊销状态
    /// </summary>
    /// <param name="ticketId">票据唯一标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>票据状态快照</returns>
    public Task<MistyBerrySdkMcpTicketStatusResponse> GetMcpTicketStatusAsync(
        string ticketId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ticketId);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(GetMcpTicketStatusAsync), ticketId);
        if (!_state.McpTicketsById.TryGetValue(ticketId, out var entry))
        {
            throw new MistyBerrySdkException(404, "ticket_not_found", $"MCP ticket '{ticketId}' was not found");
        }

        return Task.FromResult(new MistyBerrySdkMcpTicketStatusResponse(
            entry.TicketId,
            entry.BatchId,
            _state.Context.AppId,
            1001,
            entry.AllowedTools,
            entry.ScopeJson,
            entry.MaxCalls,
            entry.UsedCalls,
            entry.ExpiresAtMs,
            entry.Revoked,
            entry.CreatedAtMs));
    }

    /// <summary>
    /// 立即吊销内存测试桩中的指定 MCP 票据
    /// </summary>
    /// <param name="ticketId">票据唯一标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>吊销完成任务</returns>
    public Task RevokeMcpTicketAsync(string ticketId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ticketId);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(RevokeMcpTicketAsync), ticketId);
        if (_state.McpTicketsById.TryGetValue(ticketId, out var entry))
        {
            lock (_state.SyncRoot)
            {
                entry.Revoked = true;
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 在内存中执行零反射静态 MCP JSON-RPC 2.0 网关分发与票据核验
    /// </summary>
    /// <param name="request">JSON-RPC 2.0 请求信封</param>
    /// <param name="ticketToken">签名能力票据令牌</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>JSON-RPC 2.0 响应信封</returns>
    public async Task<MistyBerrySdkMcpRpcResponse> InvokeMcpRpcAsync(
        MistyBerrySdkMcpRpcRequest request,
        string? ticketToken = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        RecordCall(nameof(InvokeMcpRpcAsync), request.Method);

        if (string.IsNullOrWhiteSpace(ticketToken) || !_state.McpTicketsByToken.TryGetValue(ticketToken, out var ticket))
        {
            return new MistyBerrySdkMcpRpcResponse("2.0", request.Id, Error: new MistyBerrySdkMcpRpcError(-32001, "Invalid MCP ticket", "mcp_ticket_invalid"));
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (ticket.Revoked || ticket.ExpiresAtMs <= now)
        {
            return new MistyBerrySdkMcpRpcResponse("2.0", request.Id, Error: new MistyBerrySdkMcpRpcError(-32001, "MCP ticket expired or revoked", "mcp_ticket_revoked"));
        }

        if (string.Equals(request.Method, "tools/list", StringComparison.Ordinal))
        {
            var visible = _state.McpTools.Values
                .Select(v => v.Descriptor)
                .Where(d => ticket.AllowedTools.Contains(d.Name, StringComparer.Ordinal))
                .OrderBy(d => d.Name, StringComparer.Ordinal)
                .ToArray();
            var listNode = JsonSerializer.SerializeToNode(
                new MistyBerrySdkMcpToolsListResult(visible),
                MistyBerryAppSdkJsonContext.Default.MistyBerrySdkMcpToolsListResult);
            return new MistyBerrySdkMcpRpcResponse("2.0", request.Id, Result: listNode);
        }

        if (string.Equals(request.Method, "tools/call", StringComparison.Ordinal))
        {
            var toolName = request.Params?["name"]?.GetValue<string>() ?? string.Empty;
            var args = request.Params?["arguments"] as JsonObject ?? new JsonObject();
            if (!ticket.AllowedTools.Contains(toolName, StringComparer.Ordinal))
            {
                return new MistyBerrySdkMcpRpcResponse("2.0", request.Id, Error: new MistyBerrySdkMcpRpcError(-32002, $"Tool '{toolName}' is not permitted by ticket", "mcp_tool_forbidden"));
            }

            if (!VerifyTicketScopeDigest(ticket.ScopeJson, toolName, args))
            {
                return new MistyBerrySdkMcpRpcResponse("2.0", request.Id, Error: new MistyBerrySdkMcpRpcError(-32003, "MCP scope purpose or argumentDigest mismatch", "mcp_scope_mismatch"));
            }

            lock (_state.SyncRoot)
            {
                if (ticket.UsedCalls >= ticket.MaxCalls)
                {
                    return new MistyBerrySdkMcpRpcResponse("2.0", request.Id, Error: new MistyBerrySdkMcpRpcError(-32004, "MCP ticket call budget exhausted", "mcp_ticket_exhausted"));
                }

                ticket.UsedCalls++;
            }

            if (!_state.McpTools.TryGetValue(toolName, out var registered))
            {
                return new MistyBerrySdkMcpRpcResponse("2.0", request.Id, Error: new MistyBerrySdkMcpRpcError(-32601, $"Tool '{toolName}' is not registered in fake client", "mcp_tool_not_found"));
            }

            var callResult = await registered.Handler((JsonObject)args.DeepClone(), cancellationToken).ConfigureAwait(false);
            var resultNode = JsonSerializer.SerializeToNode(callResult, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkMcpToolCallResult);
            return new MistyBerrySdkMcpRpcResponse("2.0", request.Id, Result: resultNode);
        }

        return new MistyBerrySdkMcpRpcResponse("2.0", request.Id, Error: new MistyBerrySdkMcpRpcError(-32601, $"Unsupported MCP method '{request.Method}'", "mcp_method_not_found"));
    }

    /// <summary>
    /// 查询指定模拟票据可见的内存 MCP 工具清单
    /// </summary>
    /// <param name="ticketToken">签名能力票据</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>可见工具清单结果</returns>
    public async Task<MistyBerrySdkMcpToolsListResult> ListMcpToolsAsync(
        string ticketToken,
        CancellationToken cancellationToken = default)
    {
        var rpc = await InvokeMcpRpcAsync(new MistyBerrySdkMcpRpcRequest("2.0", Guid.NewGuid().ToString("N"), "tools/list"), ticketToken, cancellationToken).ConfigureAwait(false);
        if (rpc.Error is not null)
        {
            throw new MistyBerrySdkException(403, rpc.Error.ErrorCode ?? "mcp_error", rpc.Error.Message);
        }

        return rpc.Result?.Deserialize(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkMcpToolsListResult)
               ?? new MistyBerrySdkMcpToolsListResult([]);
    }

    /// <summary>
    /// 使用指定模拟票据调用已注册的内存静态 MCP 工具
    /// </summary>
    /// <param name="ticketToken">签名能力票据</param>
    /// <param name="toolName">目标工具名</param>
    /// <param name="arguments">工具输入参数对象</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工具调用结果</returns>
    public async Task<MistyBerrySdkMcpToolCallResult> CallMcpToolAsync(
        string ticketToken,
        string toolName,
        JsonObject? arguments = null,
        CancellationToken cancellationToken = default)
    {
        var rpcParams = new JsonObject
        {
            ["name"] = toolName,
            ["arguments"] = arguments?.DeepClone() ?? new JsonObject(),
        };
        var rpc = await InvokeMcpRpcAsync(
            new MistyBerrySdkMcpRpcRequest("2.0", Guid.NewGuid().ToString("N"), "tools/call", rpcParams),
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
    /// 自动计算规范参数摘要, 签发绑定单工具的一次性模拟票据并调用内存 MCP 工具
    /// </summary>
    /// <param name="batchId">任务批次标识</param>
    /// <param name="toolName">目标静态 MCP 工具名</param>
    /// <param name="arguments">工具输入参数对象</param>
    /// <param name="ttlSeconds">票据有效秒数 (5 到 120 秒)</param>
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
    /// 模拟申请账号级持久只读授权的短时后台委托令牌
    /// </summary>
    /// <param name="request">委托租约请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>模拟后台委托令牌响应</returns>
    public Task<MistyBerrySdkBackgroundDelegationLeaseResponse> LeaseBackgroundDelegationAsync(
        MistyBerrySdkBackgroundDelegationLeaseRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(LeaseBackgroundDelegationAsync), $"{request.AccountId}:{request.TaskId}");
        var token = $"fake-delegated-{request.AccountId}-{request.TaskId}";
        var expires = DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(request.TtlSeconds, 5, 300)).ToUnixTimeMilliseconds();
        return Task.FromResult(new MistyBerrySdkBackgroundDelegationLeaseResponse(token, request.AccountId, 1, expires));
    }

    /// <summary>
    /// 在内存中执行父级 MCP 票据的单层受限子委托校验与子票据签发
    /// </summary>
    /// <param name="request">子委托请求</param>
    /// <param name="delegatedTaskToken">可选单次覆盖的后台委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>签发的子票据响应</returns>
    public Task<MistyBerrySdkMcpTicketIssueResponse> SubdelegateMcpTicketAsync(
        MistyBerrySdkMcpSubdelegateRequest request,
        string? delegatedTaskToken = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(SubdelegateMcpTicketAsync), request.TargetAppId, overrideTaskToken: delegatedTaskToken);
        if (!_state.McpTicketsByToken.TryGetValue(request.ParentSignedToken, out var parent) || parent.Revoked)
        {
            throw new MistyBerrySdkException(403, "parent_ticket_invalid", "Parent MCP ticket is invalid or revoked");
        }

        foreach (var tool in request.AllowedTools)
        {
            if (!parent.AllowedTools.Contains(tool, StringComparer.Ordinal))
            {
                throw new MistyBerrySdkException(403, "subdelegate_scope_exceeded", $"Tool '{tool}' is not permitted by parent ticket");
            }
        }

        return IssueMcpTicketAsync(
            new MistyBerrySdkMcpTicketIssueRequest(parent.BatchId, request.AllowedTools, request.ScopeJson, Math.Min(parent.MaxCalls, request.MaxCalls), request.TtlSeconds),
            ct);
    }

    /// <summary>
    /// 更新内存测试桩中的桌面伴生胶囊状态快照
    /// </summary>
    /// <param name="request">伴生状态请求</param>
    /// <param name="delegatedTaskToken">可选单次覆盖的后台委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>更新后的伴生状态响应</returns>
    public Task<MistyBerrySdkCompanionStateResponse> SetCompanionStateAsync(
        MistyBerrySdkCompanionStateRequest request,
        string? delegatedTaskToken = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(SetCompanionStateAsync), request.Status, overrideTaskToken: delegatedTaskToken);
        var next = new MistyBerrySdkCompanionStateResponse(
            _state.Context.AppId,
            request.Status,
            request.Summary,
            request.BadgeText,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _state.CompanionState = next;
        return Task.FromResult(next);
    }

    /// <summary>
    /// 在内存测试桩中按去重键提交或复用桌面伴生提议卡片
    /// </summary>
    /// <param name="request">伴生提议请求</param>
    /// <param name="delegatedTaskToken">可选单次覆盖的后台委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>伴生提议卡片快照</returns>
    public Task<MistyBerrySdkCompanionProposalDto> SubmitCompanionProposalAsync(
        MistyBerrySdkCompanionProposalRequest request,
        string? delegatedTaskToken = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(SubmitCompanionProposalAsync), request.DedupeKey, overrideTaskToken: delegatedTaskToken);
        var existing = _state.CompanionProposals.Values.FirstOrDefault(p => string.Equals(p.DedupeKey, request.DedupeKey, StringComparison.Ordinal));
        if (existing is not null)
        {
            return Task.FromResult(existing);
        }

        long seq;
        lock (_state.SyncRoot)
        {
            seq = ++_state.Sequence;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var proposal = new MistyBerrySdkCompanionProposalDto(
            $"proposal-{seq}",
            _state.Context.AppId,
            request.DedupeKey,
            request.Kind,
            request.Title,
            request.Summary,
            request.ChoreographyJson,
            request.ActionPayloadJson,
            "pending",
            null,
            now,
            now + (request.TtlSeconds * 1000L),
            null);
        _state.CompanionProposals[proposal.ProposalId] = proposal;
        return Task.FromResult(proposal);
    }

    /// <summary>
    /// 列出内存测试桩中全部伴生提议卡片
    /// </summary>
    /// <param name="delegatedTaskToken">可选单次覆盖的后台委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>伴生提议列表响应</returns>
    public Task<MistyBerrySdkCompanionProposalListResponse> ListCompanionProposalsAsync(
        string? delegatedTaskToken = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(ListCompanionProposalsAsync), overrideTaskToken: delegatedTaskToken);
        var items = _state.CompanionProposals.Values.OrderBy(p => p.CreatedAtMs).ToArray();
        return Task.FromResult(new MistyBerrySdkCompanionProposalListResponse(items));
    }

    /// <summary>
    /// 返回预设的桌面在场活跃度脱敏快照
    /// </summary>
    /// <param name="delegatedTaskToken">可选单次覆盖的后台委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>桌面活跃度快照</returns>
    public Task<MistyBerrySdkPresenceSnapshot> GetDesktopPresenceAsync(
        string? delegatedTaskToken = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RecordCall(nameof(GetDesktopPresenceAsync), overrideTaskToken: delegatedTaskToken);
        return Task.FromResult(_state.Presence);
    }

    /// <summary>
    /// 向调用审计列表线程安全地追加单条调用记录
    /// </summary>
    /// <param name="operation">SDK 方法名称</param>
    /// <param name="target">可选目标键</param>
    /// <param name="overrideTaskToken">单次方法参数显式传入的委托令牌</param>
    private void RecordCall(string operation, string? target = null, string? overrideTaskToken = null)
    {
        var effectiveTask = !string.IsNullOrWhiteSpace(overrideTaskToken)
            ? overrideTaskToken.Trim()
            : _boundDelegatedTaskToken;
        var entry = new MistyBerryRecordedSdkCall(
            operation,
            target,
            effectiveTask,
            effectiveTask is not null ? null : _boundTraceId,
            DateTimeOffset.UtcNow);
        lock (_state.SyncRoot)
        {
            _state.Calls.Add(entry);
        }
    }

    /// <summary>
    /// 规范化工作区相对路径, 消除首尾斜杠与反斜杠
    /// </summary>
    /// <param name="relativePath">原始相对路径</param>
    /// <returns>规范化后的正斜杠相对路径</returns>
    private static string NormalizeRelativePath(string? relativePath) =>
        string.IsNullOrWhiteSpace(relativePath)
            ? string.Empty
            : relativePath.Replace('\\', '/').Trim().Trim('/');

    /// <summary>
    /// 组合文件授权令牌与可选相对子路径作为内存字典键
    /// </summary>
    /// <param name="token">授权令牌</param>
    /// <param name="relativePath">可选相对子路径</param>
    /// <returns>组合存储键</returns>
    private static string BuildFileGrantKey(string token, string? relativePath)
    {
        var norm = NormalizeRelativePath(relativePath);
        return norm.Length == 0 ? token : $"{token}:{norm}";
    }

    /// <summary>
    /// 判断事件主题是否匹配订阅的精确名称或通配前缀
    /// </summary>
    /// <param name="eventTopic">事件实际主题</param>
    /// <param name="filter">过滤表达式 (支持 * 或 prefix*)</param>
    /// <returns>匹配时返回 true</returns>
    private static bool MatchesTopic(string eventTopic, string filter)
    {
        if (filter == "*")
        {
            return true;
        }

        if (filter.EndsWith('*'))
        {
            return eventTopic.StartsWith(filter[..^1], StringComparison.Ordinal);
        }

        return string.Equals(eventTopic, filter, StringComparison.Ordinal);
    }

    /// <summary>
    /// 校验 MCP 票据 ScopeJson 中声明的 purpose 与 argumentDigest 是否同本次工具参数精确一致
    /// </summary>
    /// <param name="scopeJson">票据范围约束 JSON 文本</param>
    /// <param name="toolName">实际调用的工具名</param>
    /// <param name="arguments">实际传入的参数对象</param>
    /// <returns>未声明摘要约束或摘要完全一致时返回 true</returns>
    private static bool VerifyTicketScopeDigest(string scopeJson, string toolName, JsonObject arguments)
    {
        if (string.IsNullOrWhiteSpace(scopeJson) || scopeJson.Trim() == "{}")
        {
            return true;
        }

        if (JsonNode.Parse(scopeJson) is not JsonObject scopeObj)
        {
            return false;
        }

        if (scopeObj["purpose"] is JsonValue purposeNode &&
            purposeNode.TryGetValue<string>(out var purpose) &&
            !string.Equals(purpose, toolName, StringComparison.Ordinal))
        {
            return false;
        }

        if (scopeObj["argumentDigest"] is JsonValue digestNode &&
            digestNode.TryGetValue<string>(out var expectedDigest))
        {
            var actualDigest = MistyBerryMcpCanonicalizer.ComputeArgumentDigest(arguments);
            if (!string.Equals(expectedDigest, actualDigest, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
