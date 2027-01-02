namespace MistyBerry.AppSdk;

/// <summary>
/// 描述用户通过文件选择器授予的文件或目录访问权
/// </summary>
/// <param name="Name">授权条目名称</param>
/// <param name="IsDirectory">是否为目录</param>
/// <param name="CanWrite">是否允许写入</param>
/// <param name="SizeBytes">文件大小字节数</param>
/// <param name="ExpiresAtMs">授权到期时间戳毫秒值</param>
public sealed record MistyBerrySdkFileGrantInfo(
    string Name,
    bool IsDirectory,
    bool CanWrite,
    long? SizeBytes = null,
    long? ExpiresAtMs = null);

/// <summary>
/// 描述授权目录的子项列表
/// </summary>
/// <param name="CurrentPath">当前相对路径</param>
/// <param name="Items">授权范围内的文件与目录</param>
public sealed record MistyBerrySdkFileGrantListResponse(
    string CurrentPath,
    IReadOnlyList<MistyBerrySdkWorkspaceEntry> Items);

/// <summary>
/// 定义当前软件的定时任务配置
/// </summary>
/// <param name="JobKey">软件内唯一任务键</param>
/// <param name="CronExpression">调度表达式</param>
/// <param name="TargetEndpoint">软件后端回调路径</param>
/// <param name="PayloadJson">可选回调载荷</param>
/// <param name="Enabled">是否启用任务</param>
/// <param name="Name">任务显示名称</param>
public sealed record MistyBerrySdkCronJobRequest(
    string JobKey,
    string CronExpression,
    string TargetEndpoint,
    string? PayloadJson = null,
    bool Enabled = true,
    string? Name = null);

/// <summary>
/// 描述系统保存的定时任务与运行状态
/// </summary>
/// <param name="JobKey">软件内唯一任务键</param>
/// <param name="CronExpression">调度表达式</param>
/// <param name="TargetEndpoint">软件后端回调路径</param>
/// <param name="PayloadJson">回调载荷</param>
/// <param name="Enabled">是否已启用</param>
/// <param name="Name">任务显示名称</param>
/// <param name="NextRunMs">下次触发时间戳毫秒值</param>
/// <param name="LastStatus">最近执行状态</param>
public sealed record MistyBerrySdkCronJob(
    string JobKey,
    string CronExpression,
    string TargetEndpoint,
    string? PayloadJson,
    bool Enabled,
    string? Name,
    long? NextRunMs,
    string? LastStatus);

/// <summary>
/// 描述当前软件的定时任务列表
/// </summary>
/// <param name="Items">任务集合</param>
public sealed record MistyBerrySdkCronListResponse(
    IReadOnlyList<MistyBerrySdkCronJob> Items);

/// <summary>
/// 描述向系统事件总线投递的消息
/// </summary>
/// <param name="Topic">事件主题</param>
/// <param name="PayloadJson">事件的 JSON 载荷</param>
public sealed record MistyBerrySdkEventPublishRequest(
    string Topic,
    string PayloadJson);

/// <summary>
/// 描述事件总线的投递回执
/// </summary>
/// <param name="Id">系统分配的事件序号</param>
public sealed record MistyBerrySdkEventPublishResponse(
    long Id);

/// <summary>
/// 描述系统事件总线中的单条消息
/// </summary>
/// <param name="Id">事件序号</param>
/// <param name="Topic">事件主题</param>
/// <param name="PayloadJson">事件的 JSON 载荷</param>
/// <param name="SourceAppId">来源软件标识</param>
/// <param name="CreatedAtMs">发布时间戳毫秒值</param>
public sealed record MistyBerrySdkEvent(
    long Id,
    string Topic,
    string PayloadJson,
    string SourceAppId,
    long CreatedAtMs);

/// <summary>
/// 描述按游标拉取的系统事件
/// </summary>
/// <param name="Items">按事件序号排列的消息</param>
public sealed record MistyBerrySdkEventPollResponse(
    IReadOnlyList<MistyBerrySdkEvent> Items);

/// <summary>
/// 描述受控宿主机命令执行请求
/// </summary>
/// <param name="Executable">可执行文件名</param>
/// <param name="Arguments">独立参数列表</param>
/// <param name="WorkingDirectory">工作目录</param>
/// <param name="TimeoutSeconds">执行超时秒数</param>
/// <param name="RunAsCallerUid">是否以调用方 Linux 用户身份执行</param>
public sealed record MistyBerrySdkHostExecRequest(
    string Executable,
    IReadOnlyList<string> Arguments,
    string? WorkingDirectory = null,
    int? TimeoutSeconds = null,
    bool? RunAsCallerUid = null);

/// <summary>
/// 描述受控宿主机命令执行结果
/// </summary>
/// <param name="ExitCode">退出码</param>
/// <param name="Stdout">标准输出</param>
/// <param name="Stderr">标准错误输出</param>
/// <param name="TimedOut">是否超时</param>
public sealed record MistyBerrySdkHostExecResponse(
    int ExitCode,
    string Stdout,
    string Stderr,
    bool TimedOut = false);

/// <summary>
/// 描述宿主机伪终端启动参数
/// </summary>
/// <param name="Executable">可执行文件名</param>
/// <param name="Arguments">独立参数列表</param>
/// <param name="WorkingDirectory">工作目录</param>
/// <param name="Cols">终端列数</param>
/// <param name="Rows">终端行数</param>
/// <param name="RunAsCallerUid">是否以调用方 Linux 用户身份执行</param>
public sealed record MistyBerrySdkHostPtyOpenRequest(
    string Executable,
    IReadOnlyList<string>? Arguments = null,
    string? WorkingDirectory = null,
    int Cols = 80,
    int Rows = 24,
    bool? RunAsCallerUid = null);

/// <summary>
/// 描述新建的伪终端会话
/// </summary>
/// <param name="SessionId">会话标识</param>
public sealed record MistyBerrySdkHostPtyOpenResponse(
    string SessionId);

/// <summary>
/// 描述写入伪终端的输入
/// </summary>
/// <param name="Data">终端输入文本</param>
public sealed record MistyBerrySdkHostPtyInputRequest(
    string Data);

/// <summary>
/// 描述调整后的伪终端尺寸
/// </summary>
/// <param name="Cols">终端列数</param>
/// <param name="Rows">终端行数</param>
public sealed record MistyBerrySdkHostPtyResizeRequest(
    int Cols,
    int Rows);

/// <summary>
/// 描述从指定偏移量读取的伪终端输出
/// </summary>
/// <param name="Data">本次输出文本</param>
/// <param name="NextOffset">下次读取偏移量</param>
/// <param name="Exited">进程是否结束</param>
/// <param name="ExitCode">进程退出码</param>
public sealed record MistyBerrySdkHostPtyOutputResponse(
    string Data,
    long NextOffset,
    bool Exited,
    int? ExitCode = null);

/// <summary>
/// 描述通过受控代理发送的 Docker API 请求
/// </summary>
/// <param name="Method">请求方法</param>
/// <param name="Path">相对接口路径及查询参数</param>
/// <param name="BodyJson">可选 JSON 请求体</param>
public sealed record MistyBerrySdkDockerProxyRequest(
    string Method,
    string Path,
    string? BodyJson = null);

/// <summary>
/// 描述 Docker 代理返回的响应
/// </summary>
/// <param name="StatusCode">上游 HTTP 状态码</param>
/// <param name="Body">上游响应正文</param>
/// <param name="ContentType">响应媒体类型</param>
public sealed record MistyBerrySdkDockerProxyResponse(
    int StatusCode,
    string Body,
    string? ContentType = null);

/// <summary>
/// 描述申请托管数据库的请求
/// </summary>
/// <param name="Engine">数据库引擎 (sqlite 或 postgres)</param>
/// <param name="Name">软件内数据库名称</param>
public sealed record MistyBerrySdkDatabaseProvisionRequest(
    string Engine,
    string? Name = null);

/// <summary>
/// 描述已分配的托管数据库
/// </summary>
/// <param name="Engine">数据库引擎</param>
/// <param name="Name">数据库名称</param>
/// <param name="ConnectionString">数据库连接字符串</param>
/// <param name="SecretKeyRef">可选的数据库口令密钥库引用</param>
/// <param name="PostgresVersion">可选探测到的 PostgreSQL 主版本号</param>
/// <param name="PgVectorAvailable">可选标记是否检测到 pgvector 扩展</param>
public sealed record MistyBerrySdkDatabaseProvisionResponse(
    string Engine,
    string Name,
    string ConnectionString,
    string? SecretKeyRef = null,
    int? PostgresVersion = null,
    bool? PgVectorAvailable = null);

/// <summary>
/// 描述申请托管缓存的请求
/// </summary>
/// <param name="Engine">缓存引擎 (redis)</param>
/// <param name="KeyPrefix">可选键前缀</param>
public sealed record MistyBerrySdkCacheProvisionRequest(
    string Engine = "redis",
    string? KeyPrefix = null);

/// <summary>
/// 描述已分配的托管缓存
/// </summary>
/// <param name="Engine">缓存引擎</param>
/// <param name="KeyPrefix">分配的键前缀</param>
/// <param name="ConnectionString">缓存连接字符串</param>
public sealed record MistyBerrySdkCacheProvisionResponse(
    string Engine,
    string KeyPrefix,
    string ConnectionString);

/// <summary>
/// 描述多轮对话中的单条消息
/// </summary>
/// <param name="Role">发言角色</param>
/// <param name="Content">消息内容</param>
/// <param name="ToolCallId">工具结果对应的调用标识</param>
/// <param name="ToolCalls">助手发起的工具调用列表</param>
/// <param name="Images">用户显式选择的内联图片</param>
public sealed record MistyBerrySdkAiMessage(
    string Role,
    string Content,
    string? ToolCallId = null,
    IReadOnlyList<MistyBerrySdkAiToolCall>? ToolCalls = null,
    IReadOnlyList<MistyBerrySdkAiImage>? Images = null);

/// <summary>
/// 描述模型可调用的工具
/// </summary>
/// <param name="Name">工具名</param>
/// <param name="Description">用途说明</param>
/// <param name="ParametersJson">参数的 JSON Schema 文本</param>
public sealed record MistyBerrySdkAiToolDefinition(
    string Name,
    string Description,
    string ParametersJson);

/// <summary>
/// 描述模型发起的工具调用
/// </summary>
/// <param name="Id">调用标识</param>
/// <param name="Name">工具名</param>
/// <param name="ArgumentsJson">参数的 JSON 文本</param>
public sealed record MistyBerrySdkAiToolCall(
    string Id,
    string Name,
    string ArgumentsJson);

/// <summary>
/// 描述模型流式输出的增量数据
/// </summary>
/// <param name="Delta">新增回复文本</param>
/// <param name="Done">是否结束</param>
/// <param name="ToolCalls">工具调用列表</param>
/// <param name="FinishReason">结束原因</param>
/// <param name="PromptTokens">实际报告的输入用量</param>
/// <param name="CompletionTokens">实际报告的输出用量</param>
/// <param name="CostDecimal">仅成功终帧携带的本轮美元费用, 缺失或无法区分累计金额时为空</param>
public sealed record MistyBerrySdkAiStreamChunk(
    string? Delta = null,
    bool Done = false,
    IReadOnlyList<MistyBerrySdkAiToolCall>? ToolCalls = null,
    string? FinishReason = null,
    int? PromptTokens = null,
    int? CompletionTokens = null,
    string? CostDecimal = null);

/// <summary>
/// 描述文本向量化请求
/// </summary>
/// <param name="Input">待处理的文本列表</param>
/// <param name="ModelLogicalName">可选逻辑模型名</param>
public sealed record MistyBerrySdkAiEmbeddingRequest(
    IReadOnlyList<string> Input,
    string? ModelLogicalName = null);

/// <summary>
/// 描述按输入顺序返回的文本向量
/// </summary>
/// <param name="ModelLogicalName">实际使用的逻辑模型名</param>
/// <param name="Embeddings">每条文本对应的向量</param>
/// <param name="PromptTokens">输入 Token 数</param>
public sealed record MistyBerrySdkAiEmbeddingResponse(
    string ModelLogicalName,
    IReadOnlyList<float[]> Embeddings,
    int PromptTokens);

/// <summary>
/// 描述开发预览会话的注册参数
/// </summary>
/// <param name="AppId">软件标识</param>
/// <param name="FrontendPort">本地前端端口</param>
/// <param name="BackendSocket">后端套接字绝对路径</param>
/// <param name="Manifest">本地软件清单</param>
public sealed record MistyBerryDevSessionRequest(
    string AppId,
    int FrontendPort,
    string BackendSocket,
    MistyBerryPackageManifest Manifest);

/// <summary>
/// 描述内核创建的开发预览会话
/// </summary>
/// <param name="SessionId">注销会话所用标识</param>
/// <param name="PreviewUrl">可选预览地址</param>
public sealed record MistyBerryDevSessionResponse(
    string SessionId,
    string? PreviewUrl = null);
