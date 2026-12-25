using System.Text.Json.Serialization;

namespace Harbor.Kernel.Contracts;

/// <summary>
/// 授权应用借用密钥请求
/// </summary>
/// <param name="AppId">目标应用标识</param>
public sealed record SecretGrantAppInput(
    string AppId);

/// <summary>
/// 密钥元数据
/// </summary>
/// <param name="Id">标识</param>
/// <param name="SecretKey">密钥名</param>
/// <param name="Name">名称</param>
/// <param name="Category">分类</param>
/// <param name="Description">描述</param>
/// <param name="AllowedAppIds">授权软件</param>
/// <param name="CreatedAtMs">创建时间戳</param>
/// <param name="UpdatedAtMs">更新时间戳</param>
public sealed record SecretRecordDto(
    string Id,
    string SecretKey,
    string Name,
    string Category,
    string Description,
    string[] AllowedAppIds,
    long CreatedAtMs,
    long UpdatedAtMs);

/// <summary>
/// 单次解密结果
/// </summary>
/// <param name="Id">标识</param>
/// <param name="SecretKey">密钥名</param>
/// <param name="Plaintext">明文</param>
public sealed record SecretRevealDto(
    string Id,
    string SecretKey,
    string Plaintext);

/// <summary>
/// 密钥写入参数
/// </summary>
/// <param name="SecretKey">密钥名</param>
/// <param name="Name">名称</param>
/// <param name="Category">分类</param>
/// <param name="Description">描述</param>
/// <param name="Plaintext">明文</param>
/// <param name="AllowedAppIds">授权软件</param>
public sealed record SecretInput(
    string? SecretKey,
    string Name,
    string Category,
    string Description,
    string? Plaintext,
    string[] AllowedAppIds);

/// <summary>
/// 审计事件
/// </summary>
/// <param name="Id">标识</param>
/// <param name="Category">分类</param>
/// <param name="Action">事件动作</param>
/// <param name="ActorUsername">操作人</param>
/// <param name="Target">目标</param>
/// <param name="Outcome">结果</param>
/// <param name="Detail">详情</param>
/// <param name="ClientIp">来源地址</param>
/// <param name="CreatedAtMs">创建时间戳</param>
public sealed record AuditEventDto(
    string Id,
    string Category,
    string Action,
    string ActorUsername,
    string Target,
    string Outcome,
    string Detail,
    string ClientIp,
    long CreatedAtMs);

/// <summary>
/// 月份索引
/// </summary>
/// <param name="Months">月份列表</param>
public sealed record AuditMonths(
    string[] Months);

/// <summary>
/// 月度事件
/// </summary>
/// <param name="Items">记录</param>
/// <param name="ActiveMonth">查询月份</param>
public sealed record AuditPage(
    AuditEventDto[] Items,
    string ActiveMonth);

/// <summary>
/// 定时任务
/// </summary>
/// <param name="Id">标识</param>
/// <param name="OwnerAppId">所属软件</param>
/// <param name="Name">名称</param>
/// <param name="CronExpression">调度表达式</param>
/// <param name="TargetEndpoint">执行目标</param>
/// <param name="PayloadJson">请求载荷</param>
/// <param name="Enabled">是否启用</param>
/// <param name="NextRunMs">下次执行时间戳</param>
/// <param name="LastStatus">最近状态</param>
/// <param name="UpdatedAtMs">更新时间戳</param>
public sealed record CronJobDto(
    string Id,
    string OwnerAppId,
    string Name,
    string CronExpression,
    string TargetEndpoint,
    string? PayloadJson,
    bool Enabled,
    long? NextRunMs,
    string? LastStatus,
    long UpdatedAtMs);

/// <summary>
/// 执行历史
/// </summary>
/// <param name="Id">标识</param>
/// <param name="JobId">任务标识</param>
/// <param name="TriggerKind">触发方式</param>
/// <param name="Status">状态</param>
/// <param name="OutputSummary">输出摘要</param>
/// <param name="StartedAtMs">开始时间戳</param>
/// <param name="DurationMs">毫秒耗时</param>
public sealed record CronRunDto(
    string Id,
    string JobId,
    string TriggerKind,
    string Status,
    string OutputSummary,
    long StartedAtMs,
    long DurationMs);

/// <summary>
/// 任务配置
/// </summary>
/// <param name="Name">名称</param>
/// <param name="CronExpression">调度表达式</param>
/// <param name="TargetEndpoint">执行目标</param>
/// <param name="PayloadJson">请求载荷</param>
/// <param name="Enabled">是否启用</param>
public sealed record JobInput(
    string Name,
    string CronExpression,
    string TargetEndpoint,
    string? PayloadJson,
    bool Enabled);

/// <summary>
/// 通知渠道
/// </summary>
/// <param name="Id">标识</param>
/// <param name="Name">名称</param>
/// <param name="Kind">类型</param>
/// <param name="EndpointOrTarget">目的地址</param>
/// <param name="SecretKeyRef">密钥引用</param>
/// <param name="MinSeverity">最低级别</param>
/// <param name="Enabled">是否启用</param>
/// <param name="UpdatedAtMs">更新时间戳</param>
public sealed record NotificationChannelDto(
    string Id,
    string Name,
    string Kind,
    string EndpointOrTarget,
    string? SecretKeyRef,
    string MinSeverity,
    bool Enabled,
    long UpdatedAtMs);

/// <summary>
/// 渠道配置
/// </summary>
/// <param name="Name">名称</param>
/// <param name="Kind">类型</param>
/// <param name="EndpointOrTarget">目的地址</param>
/// <param name="SecretKeyRef">密钥引用</param>
/// <param name="MinSeverity">最低级别</param>
/// <param name="Enabled">是否启用</param>
public sealed record ChannelInput(
    string Name,
    string Kind,
    string EndpointOrTarget,
    string? SecretKeyRef,
    string MinSeverity,
    bool Enabled);

/// <summary>
/// 测试通知
/// </summary>
/// <param name="Title">标题</param>
/// <param name="Body">正文</param>
/// <param name="Severity">级别</param>
public sealed record NotificationInput(
    string Title,
    string Body,
    string Severity);

/// <summary>
/// 收件箱消息
/// </summary>
/// <param name="Id">标识</param>
/// <param name="Severity">级别</param>
/// <param name="Source">消息来源</param>
/// <param name="Title">标题</param>
/// <param name="Body">正文</param>
/// <param name="IsRead">已读标记</param>
/// <param name="CreatedAtMs">创建时间戳</param>
public sealed record InboxMessageDto(
    string Id,
    string Severity,
    string Source,
    string Title,
    string Body,
    bool IsRead,
    long CreatedAtMs);

/// <summary>
/// 收件箱快照
/// </summary>
/// <param name="Items">记录</param>
/// <param name="UnreadCount">未读数量</param>
public sealed record InboxPage(
    InboxMessageDto[] Items,
    int UnreadCount);

/// <summary>
/// 模型供应商
/// </summary>
/// <param name="Id">标识</param>
/// <param name="Name">名称</param>
/// <param name="Protocol">协议</param>
/// <param name="BaseUrl">服务地址</param>
/// <param name="SecretKeyRef">密钥引用</param>
/// <param name="Enabled">是否启用</param>
/// <param name="UpdatedAtMs">更新时间戳</param>
public sealed record AiProviderDto(
    string Id,
    string Name,
    string Protocol,
    string BaseUrl,
    string? SecretKeyRef,
    bool Enabled,
    long UpdatedAtMs);

/// <summary>
/// 供应商配置
/// </summary>
/// <param name="Name">名称</param>
/// <param name="Protocol">协议</param>
/// <param name="BaseUrl">服务地址</param>
/// <param name="SecretKeyRef">密钥引用</param>
/// <param name="Enabled">是否启用</param>
public sealed record ProviderInput(
    string Name,
    string Protocol,
    string BaseUrl,
    string? SecretKeyRef,
    bool Enabled);

/// <summary>
/// 模型路由
/// </summary>
/// <param name="Id">标识</param>
/// <param name="ProviderId">供应商标识</param>
/// <param name="ProviderName">供应商名称</param>
/// <param name="LogicalName">逻辑名称</param>
/// <param name="UpstreamModel">上游模型</param>
/// <param name="InputPricePer1M">每百万输入单价</param>
/// <param name="OutputPricePer1M">每百万输出单价</param>
/// <param name="IsDefault">是否默认</param>
/// <param name="Enabled">是否启用</param>
public sealed record AiModelDto(
    string Id,
    string ProviderId,
    string ProviderName,
    string LogicalName,
    string UpstreamModel,
    string InputPricePer1M,
    string OutputPricePer1M,
    bool IsDefault,
    bool Enabled);

/// <summary>
/// 模型配置
/// </summary>
/// <param name="ProviderId">供应商标识</param>
/// <param name="LogicalName">逻辑名称</param>
/// <param name="UpstreamModel">上游模型</param>
/// <param name="InputPricePer1M">每百万输入单价</param>
/// <param name="OutputPricePer1M">每百万输出单价</param>
/// <param name="IsDefault">是否默认</param>
/// <param name="Enabled">是否启用</param>
public sealed record ModelInput(
    string ProviderId,
    string LogicalName,
    string UpstreamModel,
    string InputPricePer1M,
    string OutputPricePer1M,
    bool IsDefault,
    bool Enabled);

/// <summary>
/// 路由配置
/// </summary>
/// <param name="Providers">供应商集合</param>
/// <param name="Models">模型集合</param>
public sealed record AiConfig(
    AiProviderDto[] Providers,
    AiModelDto[] Models);

/// <summary>
/// 推理开销
/// </summary>
/// <param name="Id">标识</param>
/// <param name="CallerSource">调用方</param>
/// <param name="ModelLogicalName">逻辑模型</param>
/// <param name="UpstreamModel">上游模型</param>
/// <param name="PromptTokens">输入令牌数</param>
/// <param name="CompletionTokens">输出令牌数</param>
/// <param name="CostDecimal">费用</param>
/// <param name="DurationMs">毫秒耗时</param>
/// <param name="Status">状态</param>
/// <param name="ErrorMessage">失败原因</param>
/// <param name="CreatedAtMs">创建时间戳</param>
public sealed record AiInvocationDto(
    string Id,
    string CallerSource,
    string ModelLogicalName,
    string UpstreamModel,
    int PromptTokens,
    int CompletionTokens,
    string CostDecimal,
    long DurationMs,
    string Status,
    string? ErrorMessage,
    long CreatedAtMs);

/// <summary>
/// 调用账本
/// </summary>
/// <param name="Items">记录</param>
/// <param name="TotalCostDecimal">总费用</param>
public sealed record AiLedger(
    AiInvocationDto[] Items,
    string TotalCostDecimal);

/// <summary>
/// 对话消息
/// </summary>
/// <param name="Role">角色</param>
/// <param name="Content">内容</param>
public sealed record AiChatMessageInput(
    string Role,
    string Content);

/// <summary>
/// 调试请求
/// </summary>
/// <param name="ModelLogicalName">逻辑模型</param>
/// <param name="Messages">消息序列</param>
/// <param name="Temperature">采样温度</param>
public sealed record ChatInput(
    string ModelLogicalName,
    AiChatMessageInput[] Messages,
    double? Temperature);

/// <summary>
/// 调试结果
/// </summary>
/// <param name="ModelLogicalName">逻辑模型</param>
/// <param name="Reply">回复</param>
/// <param name="PromptTokens">输入令牌数</param>
/// <param name="CompletionTokens">输出令牌数</param>
/// <param name="CostDecimal">费用</param>
/// <param name="DurationMs">毫秒耗时</param>
public sealed record AiChatCompletionDto(
    string ModelLogicalName,
    string Reply,
    int PromptTokens,
    int CompletionTokens,
    string CostDecimal,
    long DurationMs);

/// <summary>
/// 上游对话请求
/// </summary>
/// <param name="Model">模型</param>
/// <param name="Messages">消息序列</param>
/// <param name="Temperature">采样温度</param>
public sealed record UpstreamRequest(
    string Model,
    AiChatMessageInput[] Messages,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Temperature);

/// <summary>
/// 上游对话结果
/// </summary>
/// <param name="Choices">候选集合</param>
/// <param name="Usage">令牌统计</param>
public sealed record UpstreamResponse(
    UpstreamChoice[] Choices,
    UpstreamUsage Usage);

/// <summary>
/// 上游候选
/// </summary>
/// <param name="Message">候选消息</param>
public sealed record UpstreamChoice(
    AiChatMessageInput Message);

/// <summary>
/// 上游用量
/// </summary>
/// <param name="PromptTokens">输入令牌数</param>
/// <param name="CompletionTokens">输出令牌数</param>
public sealed record UpstreamUsage(
    [property: JsonPropertyName("prompt_tokens")] int PromptTokens,
    [property: JsonPropertyName("completion_tokens")] int CompletionTokens);

/// <summary>
/// 密钥列表
/// </summary>
/// <param name="Items">记录</param>
public sealed record SecretList(
    SecretRecordDto[] Items);

/// <summary>
/// 任务列表
/// </summary>
/// <param name="Items">记录</param>
public sealed record JobList(
    CronJobDto[] Items);

/// <summary>
/// 执行列表
/// </summary>
/// <param name="Items">记录</param>
public sealed record RunList(
    CronRunDto[] Items);

/// <summary>
/// 通知渠道列表
/// </summary>
/// <param name="Items">记录</param>
public sealed record ChannelList(
    NotificationChannelDto[] Items);
