using System.Text.Json.Serialization;

namespace Harbor.Kernel.Contracts;

/// <summary>
/// 授权应用借用密钥请求
/// </summary>
/// <param name="AppId">目标应用标识</param>
public sealed record SecretGrantAppInput(
    string AppId);

/// <summary>
/// 供密钥管理界面展示的密钥描述信息
/// </summary>
/// <param name="Id">标识</param>
/// <param name="SecretKey">密钥名</param>
/// <param name="Name">名称</param>
/// <param name="Category">分类</param>
/// <param name="Description">描述</param>
/// <param name="AllowedAppIds">授权软件</param>
/// <param name="CreatedAtMs">创建时间戳</param>
/// <param name="UpdatedAtMs">更新时间戳</param>
/// <param name="Scope">分区范围 service 或 personal</param>
/// <param name="Version">版本号</param>
/// <param name="ExpiresAtMs">可选到期时间戳</param>
public sealed record SecretRecordDto(
    string Id,
    string SecretKey,
    string Name,
    string Category,
    string Description,
    string[] AllowedAppIds,
    long CreatedAtMs,
    long UpdatedAtMs,
    string Scope = "service",
    int Version = 1,
    long? ExpiresAtMs = null);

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
/// <param name="Scope">可选分区范围 service 或 personal</param>
/// <param name="Generate">是否由服务端生成密钥材料</param>
/// <param name="Hosts">自签证书域名或 IP 列表</param>
/// <param name="Days">自签证书有效天数</param>
/// <param name="ExpiresAtMs">可选到期时间戳</param>
/// <param name="ExpectedVersion">可选并发控制版本号</param>
public sealed record SecretInput(
    string? SecretKey,
    string Name,
    string Category,
    string Description,
    string? Plaintext,
    string[] AllowedAppIds,
    string? Scope = null,
    bool Generate = false,
    string? Hosts = null,
    int? Days = null,
    long? ExpiresAtMs = null,
    int? ExpectedVersion = null);

/// <summary>
/// 新建密钥文件夹请求
/// </summary>
/// <param name="Path">文件夹相对路径</param>
/// <param name="Scope">可选分区范围 service 或 personal</param>
public sealed record SecretFolderCreateInput(
    string Path,
    string? Scope = null);

/// <summary>
/// 重命名密钥文件夹请求
/// </summary>
/// <param name="Path">原文件夹相对路径</param>
/// <param name="Name">新文件夹名称</param>
/// <param name="Scope">可选分区范围 service 或 personal</param>
public sealed record SecretFolderRenameInput(
    string Path,
    string Name,
    string? Scope = null);

/// <summary>
/// 密钥文件夹变更结果
/// </summary>
/// <param name="AffectedCount">受影响的目录与密钥数量</param>
public sealed record SecretFolderMutationResult(
    int AffectedCount);

/// <summary>
/// 供管理端检索与核对的单条审计记录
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
/// 列出存在审计分片的可查询月份
/// </summary>
/// <param name="Months">月份列表</param>
public sealed record AuditMonths(
    string[] Months);

/// <summary>
/// 返回指定月份内符合筛选条件的一页审计记录
/// </summary>
/// <param name="Items">记录</param>
/// <param name="ActiveMonth">查询月份</param>
public sealed record AuditPage(
    AuditEventDto[] Items,
    string ActiveMonth);

/// <summary>
/// 描述内核调度任务的配置与运行状态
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
/// 表示一次定时任务运行的结果记录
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
/// 创建或更新内核定时任务时提交的配置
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
/// 描述通知的投递渠道及启用状态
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
/// 新建或修改通知渠道时提交的参数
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
/// 向选定渠道发送测试消息的请求
/// </summary>
/// <param name="Title">标题</param>
/// <param name="Body">正文</param>
/// <param name="Severity">级别</param>
public sealed record NotificationInput(
    string Title,
    string Body,
    string Severity);

/// <summary>
/// 当前账号收件箱中的单条通知记录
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
/// 返回当前账号可见的一页收件箱通知
/// </summary>
/// <param name="Items">记录</param>
/// <param name="UnreadCount">未读数量</param>
public sealed record InboxPage(
    InboxMessageDto[] Items,
    int UnreadCount);

/// <summary>
/// 描述内核可调用的 AI 服务供应商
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
/// 注册或更新上游模型服务的配置参数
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
/// 描述模型请求与上游服务之间的映射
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
/// 注册或修改可用模型时提交的参数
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
/// 配置模型请求的上游选择规则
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
/// <param name="SessionOperations">原生协议声明的会话操作</param>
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
    string[] Warnings, string[]? SessionOperations = null);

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
/// 记录本次模型推理消耗的资源用量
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
    long CreatedAtMs)
{
    /// <summary>
    /// 调用详情仅展示内核分类码, 排除历史账本中的自由文本
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? ErrorCode => ErrorMessage is { Length: > 0 and <= 64 } code &&
        (code.StartsWith("ai_", StringComparison.Ordinal) || code is "cli_failed" or "timeout" or "cancelled") &&
        code.All(ch => char.IsAsciiLetterLower(ch) || char.IsAsciiDigit(ch) || ch == '_') ? code : null;
}

/// <summary>
/// 用于核算模型调用成本的使用记录
/// </summary>
/// <param name="Items">记录</param>
/// <param name="TotalCostDecimal">总费用</param>
public sealed record AiLedger(
    AiInvocationDto[] Items,
    string TotalCostDecimal);

/// <summary>
/// 表示发送给对话模型的一条上下文消息
/// </summary>
/// <param name="Role">角色</param>
/// <param name="Content">内容</param>
public sealed record AiChatMessageInput(
    string Role,
    string Content);

/// <summary>
/// 通过内核调试模型调用时提交的参数
/// </summary>
/// <param name="ModelLogicalName">逻辑模型</param>
/// <param name="Messages">消息序列</param>
/// <param name="Temperature">采样温度</param>
public sealed record ChatInput(
    string ModelLogicalName,
    AiChatMessageInput[] Messages,
    double? Temperature);

/// <summary>
/// 返回模型调试调用的响应信息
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
/// 可用于处理当前模型请求的上游目标
/// </summary>
/// <param name="Message">候选消息</param>
public sealed record UpstreamChoice(
    AiChatMessageInput Message);

/// <summary>
/// 上游服务返回的令牌消耗统计
/// </summary>
/// <param name="PromptTokens">输入令牌数</param>
/// <param name="CompletionTokens">输出令牌数</param>
public sealed record UpstreamUsage(
    [property: JsonPropertyName("prompt_tokens")] int PromptTokens,
    [property: JsonPropertyName("completion_tokens")] int CompletionTokens);

/// <summary>
/// 返回当前查询可见的密钥元数据集合
/// </summary>
/// <param name="Items">记录</param>
/// <param name="Folders">可选文件夹相对路径列表</param>
public sealed record SecretList(
    SecretRecordDto[] Items,
    string[]? Folders = null);

/// <summary>
/// 返回已配置的内核定时任务集合
/// </summary>
/// <param name="Items">记录</param>
public sealed record JobList(
    CronJobDto[] Items);

/// <summary>
/// 返回定时任务的历史运行记录集合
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

/// <summary>
/// 表示宿主机 iptables 防火墙链中的单条结构化规则与中文白话语义 DTO
/// </summary>
/// <param name="Id">链内规则标识如 INPUT-1</param>
/// <param name="Chain">所属链名称如 INPUT 或 OUTPUT</param>
/// <param name="Index">从 1 开始的匹配顺序号</param>
/// <param name="Target">动作目标如 ACCEPT, DROP 或 REJECT</param>
/// <param name="Protocol">传输协议如 tcp, udp, icmp 或 all</param>
/// <param name="Source">源 IP 或 CIDR 网段, 取反时带前导感叹号</param>
/// <param name="Destination">目的 IP 或 CIDR 网段, 取反时带前导感叹号</param>
/// <param name="InInterface">入站网卡名称</param>
/// <param name="OutInterface">出站网卡名称</param>
/// <param name="SourcePorts">源端口或端口区间</param>
/// <param name="DestinationPorts">目的端口或端口区间</param>
/// <param name="ConnectionStates">连接跟踪状态数组</param>
/// <param name="Comment">规则备注文本</param>
/// <param name="RawSpec">无损保留的原始 -A 规则表达式</param>
/// <param name="Packets">内核已匹配的数据包计数</param>
/// <param name="Bytes">内核已匹配的字节总数</param>
/// <param name="Editable">是否允许在可视化面板中编辑</param>
/// <param name="Protected">是否属于防自锁死或容器保护规则</param>
/// <param name="HumanSummary">面向普通管理员生成的中文白话语义摘要</param>
public sealed record DesktopHostFirewallRuleDto(
    string Id,
    string Chain,
    int Index,
    string Target,
    string Protocol,
    string? Source,
    string? Destination,
    string? InInterface,
    string? OutInterface,
    string? SourcePorts,
    string? DestinationPorts,
    string[] ConnectionStates,
    string? Comment,
    string RawSpec,
    long Packets,
    long Bytes,
    bool Editable,
    bool Protected,
    string HumanSummary);

/// <summary>
/// 表示宿主机防火墙 filter 表中的单条链状态与规则集合 DTO
/// </summary>
/// <param name="Name">链名称如 INPUT, FORWARD, OUTPUT 或 DOCKER</param>
/// <param name="Table">所属表名称如 filter</param>
/// <param name="Policy">内置链默认策略 ACCEPT 或 DROP, 自定义链为 null</param>
/// <param name="Packets">默认策略命中的数据包计数</param>
/// <param name="Bytes">默认策略命中的字节计数</param>
/// <param name="Editable">是否允许工作台修改该链</param>
/// <param name="Rules">链内按匹配顺序排列的规则数组</param>
public sealed record DesktopHostFirewallChainDto(
    string Name,
    string Table,
    string? Policy,
    long Packets,
    long Bytes,
    bool Editable,
    DesktopHostFirewallRuleDto[] Rules);

/// <summary>
/// 表示当前正在倒计时的 30 秒死人开关待确认自动回滚状态 DTO
/// </summary>
/// <param name="Active">当前是否存在待确认的防火墙变更</param>
/// <param name="RollbackToken">可选待确认令牌</param>
/// <param name="ExpiresAt">超时自动回滚截止时间 ISO 字符串</param>
/// <param name="RemainingSeconds">距离自动回滚剩余秒数</param>
public sealed record DesktopHostFirewallPendingRollbackDto(
    bool Active,
    string? RollbackToken,
    string? ExpiresAt,
    int RemainingSeconds);

/// <summary>
/// 表示宿主机 iptables 防火墙完整状态, 保护端口与无损保留表链视图响应
/// </summary>
/// <param name="HostAgentConnected">特权守护进程当前是否在线</param>
/// <param name="Available">宿主机是否安装了可用的 iptables 工具链</param>
/// <param name="Backend">防火墙后端标识固定为 iptables</param>
/// <param name="CanManage">当前操作者是否具备防火墙管理资格</param>
/// <param name="ProtectedPorts">防自锁死强制保护的 SSH 与 HarborOS 管理端口数组</param>
/// <param name="ManagementClientIp">当前管理连接命中的客户端或本机管理 IP</param>
/// <param name="PreservedTables">应用变更时 100% 原样保留的防火墙表名列表</param>
/// <param name="PreservedChains">应用变更时 100% 原样保留的 DOCKER 等系统自定义链名列表</param>
/// <param name="PendingRollback">30 秒死人开关待确认回滚倒计时状态</param>
/// <param name="Chains">filter 表内置链与自定义链详情数组</param>
public sealed record DesktopHostFirewallStateDto(
    bool HostAgentConnected,
    bool Available,
    string Backend,
    bool CanManage,
    int[] ProtectedPorts,
    string? ManagementClientIp,
    string[] PreservedTables,
    string[] PreservedChains,
    DesktopHostFirewallPendingRollbackDto PendingRollback,
    DesktopHostFirewallChainDto[] Chains);

/// <summary>
/// 表示前端提交的单条防火墙规则编辑或新增输入项
/// </summary>
/// <param name="Id">可选既有规则标识</param>
/// <param name="Chain">可选所属链名称</param>
/// <param name="Target">匹配动作 ACCEPT, DROP 或 REJECT</param>
/// <param name="Protocol">可选协议 all, tcp, udp 或 icmp</param>
/// <param name="Source">可选源 IP 或 CIDR 网段</param>
/// <param name="Destination">可选目的 IP 或 CIDR 网段</param>
/// <param name="InInterface">可选入站网卡名称</param>
/// <param name="OutInterface">可选出站网卡名称</param>
/// <param name="SourcePorts">可选源端口或范围</param>
/// <param name="DestinationPorts">可选目的端口或范围</param>
/// <param name="ConnectionStates">可选连接跟踪状态数组</param>
/// <param name="Comment">可选单行备注文本</param>
/// <param name="RawSpec">可选无损保留的原始 -A 规则行</param>
public sealed record HostFirewallRuleMutationDto(
    string? Id = null,
    string? Chain = null,
    string Target = "ACCEPT",
    string? Protocol = null,
    string? Source = null,
    string? Destination = null,
    string? InInterface = null,
    string? OutInterface = null,
    string? SourcePorts = null,
    string? DestinationPorts = null,
    string[]? ConnectionStates = null,
    string? Comment = null,
    string? RawSpec = null);

/// <summary>
/// 表示前端提交的单个可编辑防火墙链策略与规则集合输入项
/// </summary>
/// <param name="Name">目标链名称 INPUT 或 OUTPUT</param>
/// <param name="Policy">目标内置链默认策略 ACCEPT 或 DROP</param>
/// <param name="Rules">按匹配优先级排列的规则列表</param>
public sealed record HostFirewallChainMutationDto(
    string Name,
    string? Policy = null,
    HostFirewallRuleMutationDto[]? Rules = null);

/// <summary>
/// 表示预览或原子应用宿主机防火墙变更的请求体契约
/// </summary>
/// <param name="Chains">按链组织的防火墙变更集合</param>
/// <param name="TimeoutSeconds">未确认自动回滚倒计时秒数, 默认 30 秒</param>
/// <param name="EnsureAntiLockout">是否在编译前自动补齐防自锁死保护规则</param>
/// <param name="InputPolicy">可选直接指定的 INPUT 链默认策略</param>
/// <param name="InputRules">可选直接指定的 INPUT 链规则数组</param>
public sealed record HostFirewallMutationRequest(
    HostFirewallChainMutationDto[]? Chains = null,
    int? TimeoutSeconds = null,
    bool? EnsureAntiLockout = null,
    string? InputPolicy = null,
    HostFirewallRuleMutationDto[]? InputRules = null);

/// <summary>
/// 表示宿主机防火墙规则编译与防自锁死模拟校验的预览响应
/// </summary>
/// <param name="Valid">语法预检与防自锁死校验是否全部通过</param>
/// <param name="AntiLockoutPassed">防自锁死包路径校验是否通过</param>
/// <param name="Warnings">非阻断风险提示数组</param>
/// <param name="BlockingReasons">阻断应用的防自锁死违规原因数组</param>
/// <param name="HumanSummaries">编译后 INPUT 链规则的中文白话摘要数组</param>
/// <param name="CompiledRestoreText">即将喂入 iptables-restore 的无损完整快照文本</param>
/// <param name="Chains">编译后的预览链结构数组</param>
public sealed record DesktopHostFirewallPreviewResultDto(
    bool Valid,
    bool AntiLockoutPassed,
    string[] Warnings,
    string[] BlockingReasons,
    string[] HumanSummaries,
    string CompiledRestoreText,
    DesktopHostFirewallChainDto[] Chains);

/// <summary>
/// 表示原子应用新防火墙规则并启动 30 秒死人开关后的响应
/// </summary>
/// <param name="Applied">新规则是否已原子加载生效</param>
/// <param name="RollbackToken">用于确认保留或立即回滚的一次性随机令牌</param>
/// <param name="ExpiresAt">超时自动回滚截止时间 ISO 字符串</param>
/// <param name="TimeoutSeconds">回滚倒计时窗口总秒数</param>
/// <param name="Warnings">应用过程中的风险提示数组</param>
/// <param name="State">应用后的最新防火墙状态快照</param>
public sealed record DesktopHostFirewallApplyResultDto(
    bool Applied,
    string RollbackToken,
    string ExpiresAt,
    int TimeoutSeconds,
    string[] Warnings,
    DesktopHostFirewallStateDto State);

/// <summary>
/// 表示在自动回滚超时前确认保留新防火墙规则的请求体
/// </summary>
/// <param name="RollbackToken">apply 接口返回的一次性确认令牌</param>
public sealed record ConfirmHostFirewallRequest(
    string RollbackToken);

/// <summary>
/// 表示确认保留新防火墙规则后的响应
/// </summary>
/// <param name="Confirmed">是否确认成功</param>
/// <param name="RollbackToken">已消费的确认令牌</param>
/// <param name="State">确认后的最新防火墙状态快照</param>
public sealed record DesktopHostFirewallConfirmResultDto(
    bool Confirmed,
    string RollbackToken,
    DesktopHostFirewallStateDto State);

/// <summary>
/// 表示手动立即回滚挂起防火墙变更的可选请求体
/// </summary>
/// <param name="RollbackToken">可选校验令牌</param>
public sealed record RollbackHostFirewallRequest(
    string? RollbackToken = null);

/// <summary>
/// 表示执行手动防火墙回滚后的响应
/// </summary>
/// <param name="RolledBack">是否回滚成功</param>
/// <param name="State">回滚后的最新防火墙状态快照</param>
public sealed record DesktopHostFirewallRollbackResultDto(
    bool RolledBack,
    DesktopHostFirewallStateDto State);
