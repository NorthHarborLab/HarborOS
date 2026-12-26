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
/// <param name="Code">稳定渠道代码</param>
/// <param name="SettingsJson">结构化渠道设置 JSON</param>
public sealed record NotificationChannelDto(
    string Id,
    string Name,
    string Kind,
    string EndpointOrTarget,
    string? SecretKeyRef,
    string MinSeverity,
    bool Enabled,
    long UpdatedAtMs,
    string? Code = null,
    string? SettingsJson = null);

/// <summary>
/// 渠道配置
/// </summary>
/// <param name="Name">名称</param>
/// <param name="Kind">类型</param>
/// <param name="EndpointOrTarget">目的地址</param>
/// <param name="SecretKeyRef">密钥引用</param>
/// <param name="MinSeverity">最低级别</param>
/// <param name="Enabled">是否启用</param>
/// <param name="Code">可选稳定渠道代码</param>
/// <param name="SettingsJson">可选结构化渠道设置 JSON</param>
public sealed record ChannelInput(
    string Name,
    string Kind,
    string EndpointOrTarget,
    string? SecretKeyRef,
    string MinSeverity,
    bool Enabled,
    string? Code = null,
    string? SettingsJson = null);

/// <summary>
/// 单渠道连通性测试输入
/// </summary>
/// <param name="Target">测试目标地址或 Chat ID</param>
/// <param name="DryRun">是否仅执行干跑校验</param>
public sealed record NotificationChannelTestInput(
    string Target,
    bool DryRun);

/// <summary>
/// 单渠道连通性测试结果
/// </summary>
/// <param name="Code">渠道代码</param>
/// <param name="AdapterCode">适配器代码</param>
/// <param name="DryRun">是否仅干跑校验</param>
/// <param name="Succeeded">测试是否成功</param>
/// <param name="ErrorCode">失败错误码</param>
/// <param name="ErrorMessage">失败说明</param>
public sealed record NotificationChannelTestResultDto(
    string Code,
    string AdapterCode,
    bool DryRun,
    bool Succeeded,
    string? ErrorCode = null,
    string? ErrorMessage = null);

/// <summary>
/// 系统级通知级别投递策略
/// </summary>
/// <param name="Level">级别标识</param>
/// <param name="Name">显示名称</param>
/// <param name="IsEnabled">是否启用外发</param>
/// <param name="TargetAccountIds">目标账号 ID 列表</param>
/// <param name="UpdatedAtMs">更新时间戳</param>
public sealed record NotificationLevelPolicyDto(
    string Level,
    string Name,
    bool IsEnabled,
    string[] TargetAccountIds,
    long UpdatedAtMs);

/// <summary>
/// 更新通知级别投递策略请求
/// </summary>
/// <param name="IsEnabled">是否启用外发</param>
/// <param name="TargetAccountIds">目标账号 ID 列表</param>
public sealed record NotificationLevelPolicyInput(
    bool IsEnabled,
    string[] TargetAccountIds);

/// <summary>
/// 通知接收人可选项摘要
/// </summary>
/// <param name="AccountId">账号雪花标识</param>
/// <param name="Username">登录名</param>
/// <param name="DisplayName">显示名</param>
/// <param name="HasEmail">是否填写邮箱</param>
/// <param name="HasTelegram">是否已绑定 Telegram</param>
/// <param name="TelegramLabel">Telegram 展示标签</param>
/// <param name="HasPhoneNumber">是否填写手机号</param>
public sealed record NotificationRecipientOptionDto(
    string AccountId,
    string Username,
    string DisplayName,
    bool HasEmail,
    bool HasTelegram,
    string? TelegramLabel,
    bool HasPhoneNumber);

/// <summary>
/// Telegram sendMessage 请求体
/// </summary>
/// <param name="ChatId">目标私聊会话 ID</param>
/// <param name="Text">消息正文</param>
public sealed record TelegramSendMessagePayload(
    [property: System.Text.Json.Serialization.JsonPropertyName("chat_id")] string ChatId,
    [property: System.Text.Json.Serialization.JsonPropertyName("text")] string Text);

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
/// <param name="MetadataJson">可选扩展元数据 JSON</param>
public sealed record AiProviderDto(
    string Id,
    string Name,
    string Protocol,
    string BaseUrl,
    string? SecretKeyRef,
    bool Enabled,
    long UpdatedAtMs,
    string? MetadataJson = null);

/// <summary>
/// 供应商配置
/// </summary>
/// <param name="Name">名称</param>
/// <param name="Protocol">协议</param>
/// <param name="BaseUrl">服务地址</param>
/// <param name="SecretKeyRef">密钥引用</param>
/// <param name="Enabled">是否启用</param>
/// <param name="MetadataJson">可选扩展元数据 JSON</param>
public sealed record ProviderInput(
    string Name,
    string Protocol,
    string BaseUrl,
    string? SecretKeyRef,
    bool Enabled,
    string? MetadataJson = null);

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
/// <param name="MetadataJson">可选扩展元数据 JSON</param>
public sealed record AiModelDto(
    string Id,
    string ProviderId,
    string ProviderName,
    string LogicalName,
    string UpstreamModel,
    string InputPricePer1M,
    string OutputPricePer1M,
    bool IsDefault,
    bool Enabled,
    string? MetadataJson = null);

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
/// <param name="MetadataJson">可选扩展元数据 JSON</param>
public sealed record ModelInput(
    string ProviderId,
    string LogicalName,
    string UpstreamModel,
    string InputPricePer1M,
    string OutputPricePer1M,
    bool IsDefault,
    bool Enabled,
    string? MetadataJson = null);

/// <summary>
/// 路由配置
/// </summary>
/// <param name="Providers">供应商集合</param>
/// <param name="Models">模型集合</param>
/// <param name="CliEngines">本机 CLI 引擎配置集合</param>
public sealed record AiConfig(
    AiProviderDto[] Providers,
    AiModelDto[] Models,
    AiCliEngineConfigItem[]? CliEngines = null);

/// <summary>
/// 本机 CLI 引擎配置项
/// </summary>
/// <param name="Code">引擎代码 (agy 或 codex)</param>
/// <param name="DisplayName">展示名称</param>
/// <param name="Enabled">是否启用</param>
/// <param name="ExecutablePath">可选可执行文件绝对路径覆写</param>
/// <param name="UpdatedAtMs">最后更新毫秒时间戳</param>
public sealed record AiCliEngineConfigItem(
    string Code,
    string? DisplayName,
    bool Enabled,
    string? ExecutablePath,
    long UpdatedAtMs = 0);

/// <summary>
/// 更新本机 CLI 引擎配置请求
/// </summary>
/// <param name="CliEngines">目标 CLI 引擎配置列表</param>
public sealed record AiCliEnginesConfigUpdateRequest(
    AiCliEngineConfigItem[] CliEngines);

/// <summary>
/// 本机 CLI 引擎探测状态条目
/// </summary>
/// <param name="Engine">引擎代码</param>
/// <param name="DisplayName">展示名称</param>
/// <param name="Enabled">是否启用</param>
/// <param name="Available">宿主机是否可执行</param>
/// <param name="ExecutablePath">实际探测到的可执行文件路径</param>
/// <param name="ConfiguredExecutablePath">配置覆写的可执行文件路径</param>
/// <param name="Version">探测到的版本文本</param>
/// <param name="SupportedModes">支持的执行模式</param>
/// <param name="SupportedEfforts">支持的推理强度</param>
public sealed record AiCliEngineProbeItemDto(
    string Engine,
    string DisplayName,
    bool Enabled,
    bool Available,
    string? ExecutablePath,
    string? ConfiguredExecutablePath,
    string? Version,
    string[] SupportedModes,
    string[] SupportedEfforts);

/// <summary>
/// 本机 CLI 引擎探测汇总响应
/// </summary>
/// <param name="Engines">探测状态列表</param>
/// <param name="CapturedAt">采样 UTC ISO-8601 时间</param>
/// <param name="FromCache">是否命中当日缓存</param>
public sealed record AiCliEnginesResultDto(
    AiCliEngineProbeItemDto[] Engines,
    string CapturedAt,
    bool FromCache);

/// <summary>
/// CLI 引擎发现的模型选项
/// </summary>
/// <param name="Id">模型标识</param>
/// <param name="DisplayName">模型展示名</param>
/// <param name="Description">可选说明</param>
/// <param name="IsDefault">是否为默认模型</param>
/// <param name="Efforts">支持的推理强度集合</param>
/// <param name="DefaultEffort">默认推理强度</param>
/// <param name="InputModalities">支持的输入模态</param>
/// <param name="ServiceTiers">支持的服务档位</param>
public sealed record AiCliModelOptionDto(
    string Id,
    string DisplayName,
    string? Description,
    bool IsDefault,
    string[] Efforts,
    string? DefaultEffort,
    string[] InputModalities,
    string[] ServiceTiers);

/// <summary>
/// CLI 引擎发现的斜杠命令或技能条目
/// </summary>
/// <param name="Name">命令或技能名称</param>
/// <param name="Description">描述文本</param>
/// <param name="InputHint">可选输入提示</param>
/// <param name="Scope">作用域 (user 或 workspace)</param>
public sealed record AiCliCommandDto(
    string Name,
    string Description,
    string? InputHint,
    string Scope);

/// <summary>
/// CLI 订阅配额窗口
/// </summary>
/// <param name="Label">配额窗口标签</param>
/// <param name="RemainingPercent">剩余百分比 (0 到 100)</param>
/// <param name="ResetsAt">可选重置 UTC ISO-8601 时间</param>
public sealed record AiCliQuotaWindowDto(
    string Label,
    int RemainingPercent,
    string? ResetsAt);

/// <summary>
/// 单个 CLI 引擎的完整发现目录
/// </summary>
/// <param name="Engine">引擎代码</param>
/// <param name="Protocol">交互协议标识</param>
/// <param name="AccountType">账号或订阅类型</param>
/// <param name="LoginRequired">是否需要宿主机登录</param>
/// <param name="Models">可用模型列表</param>
/// <param name="Modes">可用执行模式列表</param>
/// <param name="Commands">可用命令或技能列表</param>
/// <param name="Quotas">订阅额度窗口列表</param>
/// <param name="CapturedAt">采样时间</param>
/// <param name="FromCache">是否命中缓存</param>
/// <param name="Warnings">非致命警告列表</param>
public sealed record AiCliCatalogDto(
    string Engine,
    string Protocol,
    string? AccountType,
    bool LoginRequired,
    AiCliModelOptionDto[] Models,
    string[] Modes,
    AiCliCommandDto[] Commands,
    AiCliQuotaWindowDto[] Quotas,
    string CapturedAt,
    bool FromCache,
    string[] Warnings);

/// <summary>
/// 单个 CLI 引擎的订阅余量状态摘要
/// </summary>
/// <param name="Engine">引擎代码</param>
/// <param name="DisplayName">展示名称</param>
/// <param name="Enabled">是否启用</param>
/// <param name="Available">宿主机是否可用</param>
/// <param name="Version">版本号</param>
/// <param name="AccountType">账号订阅类型</param>
/// <param name="LoginRequired">是否需要登录</param>
/// <param name="Quotas">配额窗口列表</param>
/// <param name="CapturedAt">采样时间</param>
/// <param name="FromCache">是否来自缓存</param>
/// <param name="Warnings">警告信息列表</param>
public sealed record AiCliEngineQuotaStatusDto(
    string Engine,
    string DisplayName,
    bool Enabled,
    bool Available,
    string? Version,
    string? AccountType,
    bool LoginRequired,
    AiCliQuotaWindowDto[] Quotas,
    string CapturedAt,
    bool FromCache,
    string[] Warnings);

/// <summary>
/// 全部本机 CLI 引擎余量汇总响应
/// </summary>
/// <param name="Engines">各引擎余量状态</param>
/// <param name="CapturedAt">汇总采样时间</param>
public sealed record AiCliQuotasResultDto(
    AiCliEngineQuotaStatusDto[] Engines,
    string CapturedAt);

/// <summary>
/// CLI 生命周期钩子脱敏元数据
/// </summary>
/// <param name="EventName">触发事件名</param>
/// <param name="HandlerType">处理器类型</param>
/// <param name="Source">来源层级</param>
/// <param name="TrustStatus">信任状态</param>
/// <param name="Managed">是否允许受控启停</param>
/// <param name="DisplayOrder">显示序号</param>
public sealed record AiCliHookInfoDto(
    string EventName,
    string HandlerType,
    string Source,
    string TrustStatus,
    bool Managed,
    int DisplayOrder);

/// <summary>
/// CLI 扩展条目 (MCP, 插件或钩子)
/// </summary>
/// <param name="Name">扩展名称</param>
/// <param name="Transport">传输或类别标识</param>
/// <param name="Enabled">是否启用</param>
/// <param name="Manageable">是否允许切换启停</param>
/// <param name="Lifecycle">可选生命周期动作标识</param>
/// <param name="Hook">可选钩子元数据</param>
public sealed record AiCliExtensionItemDto(
    string Name,
    string Transport,
    bool Enabled,
    bool? Manageable = null,
    string? Lifecycle = null,
    AiCliHookInfoDto? Hook = null);

/// <summary>
/// CLI 扩展列表响应
/// </summary>
/// <param name="Engine">引擎代码</param>
/// <param name="Kind">扩展类别 (mcp, plugin 或 hook)</param>
/// <param name="Items">扩展条目集合</param>
public sealed record AiCliExtensionsResultDto(
    string Engine,
    string Kind,
    AiCliExtensionItemDto[] Items);

/// <summary>
/// CLI 扩展启停变更请求
/// </summary>
/// <param name="Name">扩展名称</param>
/// <param name="Enabled">目标启用状态</param>
/// <param name="ReviewId">可选二次确认码</param>
public sealed record AiCliExtensionChangeRequest(
    string Name,
    bool Enabled,
    string? ReviewId = null);

/// <summary>
/// CLI 扩展启停变更响应
/// </summary>
/// <param name="Engine">引擎代码</param>
/// <param name="Kind">扩展类别</param>
/// <param name="Name">扩展名称</param>
/// <param name="Enabled">目标启用状态</param>
/// <param name="ReviewId">预览阶段确认码, 完成时为空</param>
public sealed record AiCliExtensionChangeResultDto(
    string Engine,
    string Kind,
    string Name,
    bool Enabled,
    string? ReviewId);

/// <summary>
/// CLI 扩展安装或移除请求
/// </summary>
/// <param name="Name">扩展名称</param>
/// <param name="Operation">操作 (install 或 remove)</param>
/// <param name="ReviewId">可选二次确认码</param>
public sealed record AiCliExtensionLifecycleRequest(
    string Name,
    string Operation,
    string? ReviewId = null);

/// <summary>
/// CLI 扩展安装或移除响应
/// </summary>
/// <param name="Engine">引擎代码</param>
/// <param name="Kind">扩展类别</param>
/// <param name="Name">扩展名称</param>
/// <param name="Operation">操作名</param>
/// <param name="ReviewId">预览阶段确认码, 完成时为空</param>
public sealed record AiCliExtensionLifecycleResultDto(
    string Engine,
    string Kind,
    string Name,
    string Operation,
    string? ReviewId);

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
