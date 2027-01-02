using System.Net.WebSockets;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace MistyBerry.AppSdk;

/// <summary>
/// 定义 .mbpkg 后端调用 MistyBerry.Kernel 系统能力网关的零反射统一客户端契约与显式身份绑定接口
/// </summary>
public interface IMistyBerryKernelSdkClient
{
    /// <summary>
    /// 创建显式绑定后台委托任务令牌的轻量级客户端视图, 使脱离请求上下文的异步任务持续携带指定委托身份
    /// </summary>
    /// <param name="delegatedTaskToken">经内核登记签发的后台委托任务令牌</param>
    /// <returns>在所有出站 HTTP 与 WebSocket 请求上显式注入 X-MistyBerry-Task-Token 的客户端视图</returns>
    IMistyBerryKernelSdkClient WithDelegatedTask(string delegatedTaskToken);

    /// <summary>
    /// 创建显式绑定前台在途链路追踪标识的轻量级客户端视图, 避免异步队列切换导致请求上下文丢失
    /// </summary>
    /// <param name="traceId">内核网关注入的在途请求链路追踪标识</param>
    /// <returns>在所有出站 HTTP 与 WebSocket 请求上显式注入 X-MistyBerry-Trace-Id 的客户端视图</returns>
    IMistyBerryKernelSdkClient WithCallerTrace(string traceId);

    /// <summary>
    /// 查询当前软件实例身份, 私有数据目录与已获批的系统能力集合
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>软件运行时上下文快照</returns>
    Task<MistyBerrySdkContextResponse> GetContextAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 按引用键借用读取单条已授权给当前软件的密钥明文 (需 secrets.read 能力)
    /// </summary>
    /// <param name="secretKey">密钥引用键名</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>单次解密结果</returns>
    Task<MistyBerrySdkSecretResponse> GetSecretAsync(string secretKey, CancellationToken cancellationToken = default);

    /// <summary>
    /// 列出当前应用获准访问的密钥脱敏元数据列表
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>密钥元数据响应</returns>
    Task<MistyBerrySdkSecretListResponse> ListSecretsAsync(CancellationToken ct = default);

    /// <summary>
    /// 写入或更新归属当前应用的加密密钥记录
    /// </summary>
    /// <param name="secretKey">密钥唯一键名</param>
    /// <param name="request">写入载荷</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>脱敏密钥元数据</returns>
    Task<MistyBerrySdkSecretMetadata> PutSecretAsync(string secretKey, MistyBerrySdkSecretPutRequest request, CancellationToken ct = default);

    /// <summary>
    /// 通过不透明出站密钥代理发起外部 HTTP 请求并获取强制脱敏后的响应 (需 secrets.proxy 能力)
    /// </summary>
    /// <param name="request">代理请求载荷</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已脱敏的外部响应</returns>
    Task<MistyBerrySdkSecretProxyResponse> ProxySecretRequestAsync(
        MistyBerrySdkSecretProxyRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 向 OS 桌面统一收件箱投递系统通知 (需 notifications.send 能力)
    /// </summary>
    /// <param name="request">通知标题与正文</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>生成的通知消息标识</returns>
    Task<MistyBerrySdkNotificationResponse> SendNotificationAsync(
        MistyBerrySdkNotificationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 在获准候选中决策或重排, 不支持时保留调用方的本地规则
    /// </summary>
    /// <param name="request">用途与有界候选</param>
    /// <param name="cancellationToken">取消本次调用的令牌</param>
    /// <returns>候选编号或失败原因</returns>
    public Task<MistyBerryAiCandidateResult> RouteCandidatesAsync(MistyBerryAiCandidateRequest request, CancellationToken cancellationToken = default)
        => Task.FromResult(new MistyBerryAiCandidateResult("unsupported", []));

    /// <summary>
    /// 调用 OS AI 底座进行模型推理并自动计入软件归属成本账本 (需 ai.invoke 能力)
    /// </summary>
    /// <param name="request">对话提示词请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>模型回复与 Token 成本</returns>
    Task<MistyBerrySdkAiChatResponse> ChatCompletionAsync(
        MistyBerrySdkAiChatRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 调用系统 AI 生成文本向量 (需 ai.invoke 能力)
    /// </summary>
    /// <param name="request">文本向量请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>文本向量与用量</returns>
    Task<MistyBerrySdkAiEmbeddingResponse> CreateEmbeddingsAsync(
        MistyBerrySdkAiEmbeddingRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 逐行读取系统 AI 推送的 SSE 对话增量 (需 ai.invoke 能力)
    /// </summary>
    /// <param name="request">对话请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按到达顺序返回的增量序列</returns>
    IAsyncEnumerable<MistyBerrySdkAiStreamChunk> StreamChatCompletionAsync(
        MistyBerrySdkAiChatRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 获取系统 AI 底座已启用的逻辑模型清单
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>逻辑模型清单</returns>
    Task<MistyBerrySdkAiModelListResponse> ListAiModelsAsync(CancellationToken ct = default);

    /// <summary>
    /// 探测本机可用 CLI 引擎列表
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>CLI 引擎目录</returns>
    Task<MistyBerrySdkAiCliEngineListResponse> ListAiCliEnginesAsync(CancellationToken ct = default);

    /// <summary>
    /// 探测本机可用 CLI 引擎列表并支持强制刷新缓存
    /// </summary>
    /// <param name="refresh">是否忽略当日缓存</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>CLI 引擎目录</returns>
    Task<MistyBerrySdkAiCliEngineListResponse> ListAiCliEnginesAsync(bool refresh, CancellationToken ct = default);

    /// <summary>
    /// 发现指定本机 CLI 引擎的模型, 执行模式, 技能命令与订阅额度
    /// </summary>
    /// <param name="request">发现请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完整引擎目录</returns>
    Task<MistyBerrySdkAiCliCatalogResponse> DiscoverAiCliEngineAsync(
        MistyBerrySdkAiCliDiscoverRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// 经本机 CLI 执行无状态只读纯文本生成
    /// </summary>
    /// <param name="request">生成请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>回复结果</returns>
    Task<MistyBerrySdkAiCliCompleteResponse> CompleteAiCliTextAsync(
        MistyBerrySdkAiCliCompleteRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// 在当前前台身份下操作已授权工作区内的 Codex 会话
    /// </summary>
    /// <param name="request">受限操作和目标标识</param>
    /// <param name="ct">调用取消信号</param>
    /// <returns>已过滤的操作结果</returns>
    Task<MistyBerrySdkCodexResponse> ControlCodexAsync(MistyBerrySdkCodexRequest request, CancellationToken ct = default);

    /// <summary>
    /// 在当前调用身份上下文内与内核建立流式 CLI 会话 SSE 连接并返回可后台消费的流对象
    /// </summary>
    /// <param name="request">流式 CLI 轮次请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已完成认证与响应头握手的流式会话句柄</returns>
    Task<MistyBerrySdkAiCliTurnStream> OpenAiCliTurnStreamAsync(
        MistyBerrySdkAiCliTurnRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 经内核统一托管通道流式执行一轮本机 CLI 会话并逐帧读取归一化 SSE 事件
    /// </summary>
    /// <param name="request">流式 CLI 轮次请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按到达顺序返回的归一化事件序列</returns>
    IAsyncEnumerable<MistyBerrySdkAiCliTurnEvent> StreamAiCliTurnAsync(
        MistyBerrySdkAiCliTurnRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 查询账号级 CLI 扩展清单
    /// </summary>
    /// <param name="request">扩展查询请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>扩展列表</returns>
    Task<MistyBerrySdkAiCliExtensionsResponse> ListAiCliExtensionsAsync(
        MistyBerrySdkAiCliExtensionsRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// 通过两阶段确认切换账号级 CLI 扩展启停状态
    /// </summary>
    /// <param name="request">变更请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>预览确认码或完成状态</returns>
    Task<MistyBerrySdkAiCliExtensionChangeResponse> ChangeAiCliExtensionAsync(
        MistyBerrySdkAiCliExtensionChangeRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// 向系统 AI 账本上报一次 CLI 引擎调用记录
    /// </summary>
    /// <param name="request">调用记录载荷</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步完成任务</returns>
    Task RecordAiCliInvocationAsync(
        MistyBerrySdkAiCliInvocationRecordRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// 读取当前应用和账号的 AI 预算使用量与本机 CLI 配额只读汇总
    /// </summary>
    /// <param name="delegatedTaskToken">可选后台只读委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>AI 预算与 CLI 配额只读汇总响应</returns>
    Task<MistyBerrySdkAiBudgetSummaryResponse> GetAiBudgetSummaryAsync(
        string? delegatedTaskToken = null,
        CancellationToken ct = default);

    /// <summary>
    /// 列举受控工作区指定相对路径下的文件条目 (需 workspace.read 或 workspace.rw 能力)
    /// </summary>
    /// <param name="relativePath">工作区相对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工作区目录列表</returns>
    Task<MistyBerrySdkWorkspaceListResponse> ListWorkspaceAsync(
        string relativePath = "",
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 读取受控工作区内的 UTF-8 文本文件 (需 workspace.read 或 workspace.rw 能力)
    /// </summary>
    /// <param name="relativePath">工作区相对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>文件内容载荷</returns>
    Task<MistyBerrySdkWorkspaceTextPayload> ReadWorkspaceTextAsync(
        string relativePath,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 向受控工作区写入 UTF-8 文本文件 (需 workspace.rw 能力)
    /// </summary>
    /// <param name="payload">路径与文本内容</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已保存文件载荷</returns>
    Task<MistyBerrySdkWorkspaceTextPayload> WriteWorkspaceTextAsync(
        MistyBerrySdkWorkspaceTextPayload payload,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 查询用户所选文件或目录的授权信息
    /// </summary>
    /// <param name="grantToken">文件授权令牌</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>授权信息</returns>
    Task<MistyBerrySdkFileGrantInfo> GetFileGrantInfoAsync(
        string grantToken,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 列举用户授权目录中的条目
    /// </summary>
    /// <param name="grantToken">文件授权令牌</param>
    /// <param name="relativePath">授权目录内的可选相对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>目录条目列表</returns>
    Task<MistyBerrySdkFileGrantListResponse> ListFileGrantAsync(
        string grantToken,
        string? relativePath = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 读取授权文件的原始字节
    /// </summary>
    /// <param name="grantToken">文件授权令牌</param>
    /// <param name="relativePath">授权目录内的可选相对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>文件字节数组</returns>
    Task<byte[]> ReadFileGrantBytesAsync(
        string grantToken,
        string? relativePath = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 按 UTF-8 解码授权文件
    /// </summary>
    /// <param name="grantToken">文件授权令牌</param>
    /// <param name="relativePath">授权目录内的可选相对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>文件文本</returns>
    Task<string> ReadFileGrantTextAsync(
        string grantToken,
        string? relativePath = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 向授权文件写入原始字节
    /// </summary>
    /// <param name="grantToken">文件授权令牌</param>
    /// <param name="content">文件字节数组</param>
    /// <param name="relativePath">授权目录内的可选相对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>写入任务</returns>
    Task WriteFileGrantBytesAsync(
        string grantToken,
        byte[] content,
        string? relativePath = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 在授权目录内创建子目录
    /// </summary>
    /// <param name="token">授权令牌</param>
    /// <param name="relativePath">相对路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    Task FileGrantMkdirAsync(string token, string relativePath, CancellationToken ct = default);

    /// <summary>
    /// 在授权目录内重命名条目
    /// </summary>
    /// <param name="token">授权令牌</param>
    /// <param name="relativePath">源相对路径</param>
    /// <param name="newName">新名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    Task FileGrantRenameAsync(string token, string relativePath, string newName, CancellationToken ct = default);

    /// <summary>
    /// 删除授权目录内的条目
    /// </summary>
    /// <param name="token">授权令牌</param>
    /// <param name="relativePath">相对路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    Task FileGrantDeleteAsync(string token, string relativePath, CancellationToken ct = default);

    /// <summary>
    /// 解析授权文件的受控本地真实路径 (需 file-grants.realpath 能力)
    /// </summary>
    /// <param name="token">授权令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>真实路径解析结果</returns>
    Task<MistyBerrySdkFileGrantResolvedPath> ResolveFileGrantPathAsync(string token, CancellationToken ct = default);

    /// <summary>
    /// 列举当前软件的定时任务 (需 cron.schedule 能力)
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>定时任务列表</returns>
    Task<MistyBerrySdkCronListResponse> ListCronJobsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 创建或更新定时任务 (需 cron.schedule 能力)
    /// </summary>
    /// <param name="request">任务配置</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已保存的定时任务</returns>
    Task<MistyBerrySdkCronJob> UpsertCronJobAsync(
        MistyBerrySdkCronJobRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 删除定时任务 (需 cron.schedule 能力)
    /// </summary>
    /// <param name="jobKey">软件内任务键</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>删除任务</returns>
    Task DeleteCronJobAsync(string jobKey, CancellationToken cancellationToken = default);

    /// <summary>
    /// 投递系统事件 (需 events.bus 能力)
    /// </summary>
    /// <param name="request">事件主题与载荷</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>事件回执</returns>
    Task<MistyBerrySdkEventPublishResponse> PublishEventAsync(
        MistyBerrySdkEventPublishRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 从游标之后拉取系统事件 (需 events.bus 能力)
    /// </summary>
    /// <param name="topic">事件主题</param>
    /// <param name="afterId">上次读取的事件序号</param>
    /// <param name="limit">单次读取上限</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>新事件列表</returns>
    Task<MistyBerrySdkEventPollResponse> PollEventsAsync(
        string topic,
        long afterId = 0,
        int limit = 100,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 以 SSE 实时流方式订阅持久化内核事件总线 (支持通配主题与断线游标回放)
    /// </summary>
    /// <param name="topic">订阅的主题名或通配前缀 (如 os.*)</param>
    /// <param name="afterId">起始事件序号游标</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>按序号到达的异步事件流</returns>
    IAsyncEnumerable<MistyBerrySdkEvent> StreamEventsAsync(
        string topic = "*",
        long afterId = 0,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 通过内核执行受控宿主机命令
    /// </summary>
    /// <param name="request">命令参数与执行约束</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>命令执行结果</returns>
    Task<MistyBerrySdkHostExecResponse> ExecHostCommandAsync(
        MistyBerrySdkHostExecRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 创建受控宿主机伪终端
    /// </summary>
    /// <param name="request">伪终端启动配置</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>新会话信息</returns>
    Task<MistyBerrySdkHostPtyOpenResponse> OpenHostPtyAsync(
        MistyBerrySdkHostPtyOpenRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 向伪终端写入输入文本
    /// </summary>
    /// <param name="sessionId">伪终端会话标识</param>
    /// <param name="data">输入文本</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>写入任务</returns>
    Task WriteHostPtyInputAsync(
        string sessionId,
        string data,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 调整伪终端的行列数
    /// </summary>
    /// <param name="sessionId">伪终端会话标识</param>
    /// <param name="cols">终端列数</param>
    /// <param name="rows">终端行数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>调整任务</returns>
    Task ResizeHostPtyAsync(
        string sessionId,
        int cols,
        int rows,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 读取伪终端增量输出
    /// </summary>
    /// <param name="sessionId">伪终端会话标识</param>
    /// <param name="afterOffset">上次读取的偏移量</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>输出文本与下一偏移量</returns>
    Task<MistyBerrySdkHostPtyOutputResponse> ReadHostPtyOutputAsync(
        string sessionId,
        long? afterOffset = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 关闭伪终端会话
    /// </summary>
    /// <param name="sessionId">伪终端会话标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>关闭任务</returns>
    Task CloseHostPtyAsync(string sessionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 向伪终端会话投递控制信号
    /// </summary>
    /// <param name="sessionId">会话标识</param>
    /// <param name="signal">目标信号 (SIGINT, SIGTERM 或 SIGKILL)</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    Task SignalPtyAsync(string sessionId, string signal, CancellationToken ct = default);

    /// <summary>
    /// 通过内核 Unix 域套接字 WebSocket 启动无 PTY 双向流式子进程
    /// </summary>
    /// <param name="startRequest">启动参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已完成启动握手的 ClientWebSocket 连接</returns>
    Task<ClientWebSocket> OpenProcessStreamWebSocketAsync(
        MistyBerrySdkHostExecRequest startRequest,
        CancellationToken ct = default);

    /// <summary>
    /// 通过内核转发受控 Docker 请求
    /// </summary>
    /// <param name="request">Docker 请求参数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>代理响应</returns>
    Task<MistyBerrySdkDockerProxyResponse> ProxyDockerAsync(
        MistyBerrySdkDockerProxyRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 发起流式 Docker 代理请求并返回需由调用方释放的原始 HTTP 响应
    /// </summary>
    /// <param name="request">流式容器请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>流式 HTTP 响应</returns>
    Task<HttpResponseMessage> OpenDockerStreamAsync(
        MistyBerrySdkDockerStreamRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// 查询宿主机网卡与活动监听端口快照 (需 host.network 能力)
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>网络快照</returns>
    Task<MistyBerrySdkNetworkSnapshotResponse> GetNetworkSnapshotAsync(CancellationToken ct = default);

    /// <summary>
    /// 逐批向内核申请低优先级算力许可, 许可过期取消当前批次, 失联不派发
    /// </summary>
    /// <param name="batch">收到取消时须停止并保留检查点的单个微批</param>
    /// <param name="ct">调用方取消信号</param>
    /// <returns>是否在许可内完成</returns>
    Task<bool> RunLowPriorityBatchAsync(Func<CancellationToken, Task> batch, CancellationToken ct = default);

    /// <summary>
    /// 读取宿主机轻量 CPU, 内存, 温度, 负载与 SMART 脉冲快照 (需 host.pulse 能力)
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>宿主机脉冲快照</returns>
    Task<MistyBerrySdkHostPulseResponse> GetHostPulseAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 申请软件专属托管数据库
    /// </summary>
    /// <param name="request">数据库配置请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>数据库配置</returns>
    Task<MistyBerrySdkDatabaseProvisionResponse> ProvisionDatabaseAsync(
        MistyBerrySdkDatabaseProvisionRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 申请软件专属托管缓存
    /// </summary>
    /// <param name="request">缓存配置请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>缓存配置</returns>
    Task<MistyBerrySdkCacheProvisionResponse> ProvisionCacheAsync(
        MistyBerrySdkCacheProvisionRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 写入结构化安全审计事件 (需 audit.write 能力)
    /// </summary>
    /// <param name="request">审计请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    Task WriteAuditAsync(MistyBerrySdkAuditWriteRequest request, CancellationToken ct = default);

    /// <summary>
    /// 查询当前应用上报的全部后台任务
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>任务列表</returns>
    Task<MistyBerrySdkTaskListResponse> ListTasksAsync(CancellationToken ct = default);

    /// <summary>
    /// 创建或更新后台任务进度 (需 tasks.write 能力)
    /// </summary>
    /// <param name="request">任务快照</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>保存后的任务条目</returns>
    Task<MistyBerrySdkTaskItem> UpsertTaskAsync(MistyBerrySdkTaskUpsertRequest request, CancellationToken ct = default);

    /// <summary>
    /// 删除已上报的后台任务记录
    /// </summary>
    /// <param name="taskId">任务标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    Task DeleteTaskAsync(string taskId, CancellationToken ct = default);

    /// <summary>
    /// 签发 :83 端口本地开发服务预览票据 (需 preview.ticket 能力)
    /// </summary>
    /// <param name="request">预览票据请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>预览票据响应</returns>
    Task<MistyBerrySdkPreviewTicketResponse> IssuePreviewTicketAsync(
        MistyBerrySdkPreviewTicketRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// 发现全部已启用软件包向内核注册的跨应用服务列表
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>已注册跨应用服务列表</returns>
    Task<MistyBerrySdkAppServiceListResponse> ListAppServicesAsync(CancellationToken ct = default);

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
    Task<HttpResponseMessage> InvokeAppServiceAsync(
        string targetAppId,
        string serviceId,
        HttpMethod method,
        string? subPath = null,
        HttpContent? content = null,
        HttpCompletionOption completionOption = HttpCompletionOption.ResponseContentRead,
        CancellationToken ct = default);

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
    Task<TResponse> InvokeAppServiceAsync<TResponse>(
        string targetAppId,
        string serviceId,
        HttpMethod method,
        string? subPath,
        HttpContent? content,
        JsonTypeInfo<TResponse> responseTypeInfo,
        CancellationToken ct = default);

    /// <summary>
    /// 列出共享项目工作区列表
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>工作区列表</returns>
    Task<MistyBerrySdkSharedWorkspaceListResponse> ListSharedWorkspacesAsync(CancellationToken ct = default);

    /// <summary>
    /// 注册或更新共享项目工作区
    /// </summary>
    /// <param name="request">注册载荷</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>注册后的工作区元数据</returns>
    Task<MistyBerrySdkSharedWorkspace> RegisterSharedWorkspaceAsync(
        MistyBerrySdkSharedWorkspaceRegisterRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// 注销共享项目工作区
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    Task DeleteSharedWorkspaceAsync(string workspaceId, CancellationToken ct = default);

    /// <summary>
    /// 列出共享工作区指定子目录内容
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="relativePath">相对子目录</param>
    /// <param name="showHidden">是否显示隐藏文件</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>目录树响应</returns>
    Task<MistyBerrySdkSharedWorkspaceTreeResponse> GetSharedWorkspaceTreeAsync(
        string workspaceId,
        string relativePath = "",
        bool showHidden = false,
        CancellationToken ct = default);

    /// <summary>
    /// 读取共享工作区文件内容与协作锁状态
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="relativePath">相对文件路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>文件内容响应</returns>
    Task<MistyBerrySdkSharedWorkspaceFileResponse> ReadSharedWorkspaceFileAsync(
        string workspaceId,
        string relativePath,
        CancellationToken ct = default);

    /// <summary>
    /// 写入共享工作区文件 (支持乐观并发 ETag 与协作锁校验)
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="request">写入请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>写入结果</returns>
    Task<MistyBerrySdkSharedWorkspaceWriteResponse> WriteSharedWorkspaceFileAsync(
        string workspaceId,
        MistyBerrySdkSharedWorkspaceWriteRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// 变更共享工作区条目 (mkdir, rename 或 delete)
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="request">条目变更请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    Task MutateSharedWorkspaceEntryAsync(
        string workspaceId,
        MistyBerrySdkSharedWorkspaceEntryRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// 在共享工作区内执行全文或正则搜索
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="request">搜索请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>搜索命中列表</returns>
    Task<MistyBerrySdkSharedWorkspaceSearchResponse> SearchSharedWorkspaceAsync(
        string workspaceId,
        MistyBerrySdkSharedWorkspaceSearchRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// 申请或续租共享工作区协作文件写锁
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="request">锁请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>锁信息</returns>
    Task<MistyBerrySdkWorkspaceFileLockInfo> LockSharedWorkspaceFileAsync(
        string workspaceId,
        MistyBerrySdkWorkspaceLockRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// 释放共享工作区协作文件写锁
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="relativePath">相对文件路径</param>
    /// <param name="lockToken">持锁令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成任务</returns>
    Task ReleaseSharedWorkspaceFileLockAsync(
        string workspaceId,
        string relativePath,
        string? lockToken = null,
        CancellationToken ct = default);

    /// <summary>
    /// 打开共享工作区变更监听 SSE 响应流
    /// </summary>
    /// <param name="workspaceId">工作区标识</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>SSE 响应消息</returns>
    Task<HttpResponseMessage> OpenSharedWorkspaceWatchAsync(string workspaceId, CancellationToken ct = default);

    /// <summary>
    /// 签发任务级签名 MCP 能力票据 (需 mcp.tickets 能力)
    /// </summary>
    /// <param name="request">票据签发请求</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已签名票据响应</returns>
    Task<MistyBerrySdkMcpTicketIssueResponse> IssueMcpTicketAsync(
        MistyBerrySdkMcpTicketIssueRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 按任务批次即时吊销全部关联的 MCP 能力票据 (需 mcp.tickets 能力)
    /// </summary>
    /// <param name="batchId">任务批次标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>批次吊销结果</returns>
    Task<MistyBerrySdkMcpTicketRevokeBatchResponse> RevokeMcpTicketBatchAsync(
        string batchId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 查询单张 MCP 能力票据状态 (需 mcp.tickets 能力)
    /// </summary>
    /// <param name="ticketId">票据标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>票据状态快照</returns>
    Task<MistyBerrySdkMcpTicketStatusResponse> GetMcpTicketStatusAsync(
        string ticketId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 即时吊销单张 MCP 能力票据 (需 mcp.tickets 能力)
    /// </summary>
    /// <param name="ticketId">票据标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完成任务</returns>
    Task RevokeMcpTicketAsync(string ticketId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 向内核静态 MCP JSON-RPC 2.0 网关发起受票据约束的调用 (需 mcp.invoke 能力)
    /// </summary>
    /// <param name="request">JSON-RPC 2.0 请求信封</param>
    /// <param name="ticketToken">可选通过请求头传递的签名能力票据</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>JSON-RPC 2.0 响应信封</returns>
    Task<MistyBerrySdkMcpRpcResponse> InvokeMcpRpcAsync(
        MistyBerrySdkMcpRpcRequest request,
        string? ticketToken = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 通过静态 MCP 网关查询当前票据可见的工具列表 (需 mcp.invoke 能力)
    /// </summary>
    /// <param name="ticketToken">签名能力票据</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工具清单响应</returns>
    Task<MistyBerrySdkMcpToolsListResult> ListMcpToolsAsync(
        string ticketToken,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 通过静态 MCP 网关执行单个受票据约束的工具调用 (需 mcp.invoke 能力)
    /// </summary>
    /// <param name="ticketToken">签名能力票据</param>
    /// <param name="toolName">目标工具名称</param>
    /// <param name="arguments">工具输入参数 JSON 对象</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>工具执行结果</returns>
    Task<MistyBerrySdkMcpToolCallResult> CallMcpToolAsync(
        string ticketToken,
        string toolName,
        JsonObject? arguments = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 自动计算规范参数摘要, 签发绑定工具的单次 MCP 能力票据并立即调用目标工具 (需 mcp.tickets 与 mcp.invoke 能力)
    /// </summary>
    /// <param name="batchId">任务批次标识</param>
    /// <param name="toolName">目标静态 MCP 工具全名</param>
    /// <param name="arguments">工具输入参数 JSON 对象, 为空时按空对象处理</param>
    /// <param name="ttlSeconds">单次票据有效秒数 (5 到 120 秒)</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>静态 MCP 工具执行结果</returns>
    Task<MistyBerrySdkMcpToolCallResult> CallSingleTicketMcpToolAsync(
        string batchId,
        string toolName,
        JsonObject? arguments = null,
        int ttlSeconds = 60,
        CancellationToken ct = default);

    /// <summary>
    /// 按账号级持久只读授权申请短时后台委托任务令牌
    /// </summary>
    /// <param name="request">委托令牌申请参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>绑定账号且剥离 Sudo 的短时委托令牌</returns>
    Task<MistyBerrySdkBackgroundDelegationLeaseResponse> LeaseBackgroundDelegationAsync(
        MistyBerrySdkBackgroundDelegationLeaseRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// 将当前应用持有的父级 MCP 票据单层受限子委托给目标工兵应用
    /// </summary>
    /// <param name="request">子委托请求参数</param>
    /// <param name="delegatedTaskToken">可选已登记后台委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>签发的子票据响应</returns>
    Task<MistyBerrySdkMcpTicketIssueResponse> SubdelegateMcpTicketAsync(
        MistyBerrySdkMcpSubdelegateRequest request,
        string? delegatedTaskToken = null,
        CancellationToken ct = default);

    /// <summary>
    /// 更新当前账号在桌面任务栏的常驻伴生胶囊状态
    /// </summary>
    /// <param name="request">伴生状态请求</param>
    /// <param name="delegatedTaskToken">可选后台委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已持久化的伴生状态快照</returns>
    Task<MistyBerrySdkCompanionStateResponse> SetCompanionStateAsync(
        MistyBerrySdkCompanionStateRequest request,
        string? delegatedTaskToken = null,
        CancellationToken ct = default);

    /// <summary>
    /// 向当前账号桌面浮层投递低打扰伴生提议卡片
    /// </summary>
    /// <param name="request">提议卡片请求</param>
    /// <param name="delegatedTaskToken">可选后台委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>新建或按去重键返回的既有提议回执</returns>
    Task<MistyBerrySdkCompanionProposalDto> SubmitCompanionProposalAsync(
        MistyBerrySdkCompanionProposalRequest request,
        string? delegatedTaskToken = null,
        CancellationToken ct = default);

    /// <summary>
    /// 查询当前账号的桌面伴生提议列表与决策状态
    /// </summary>
    /// <param name="delegatedTaskToken">可选后台委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>提议列表响应</returns>
    Task<MistyBerrySdkCompanionProposalListResponse> ListCompanionProposalsAsync(
        string? delegatedTaskToken = null,
        CancellationToken ct = default);

    /// <summary>
    /// 读取当前账号脱敏后的桌面在场活跃度聚合快照
    /// </summary>
    /// <param name="delegatedTaskToken">可选后台委托令牌</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>脱敏活跃度快照</returns>
    Task<MistyBerrySdkPresenceSnapshot> GetDesktopPresenceAsync(
        string? delegatedTaskToken = null,
        CancellationToken ct = default);
}
