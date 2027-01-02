using System.Text.Json.Serialization;

namespace MistyBerry.AppSdk;

/// <summary>
/// 描述 .hpkg 全栈安装包内默认与最小窗口像素尺寸约束
/// </summary>
/// <param name="Width">窗口宽度像素值</param>
/// <param name="Height">窗口高度像素值</param>
public sealed record HarborWindowSize(
    int Width,
    int Height);

/// <summary>
/// 描述 .hpkg 全栈软件后端可执行入口与按需休眠运行参数
/// </summary>
/// <param name="Entrypoint">server/&lt;rid&gt;/ 目录下的相对可执行文件名</param>
/// <param name="IdleTimeoutSeconds">无活跃请求与流连接后的自动休眠秒数, 默认 300 秒</param>
/// <param name="Lifecycle">运行模式 (on-demand 或 daemon)</param>
/// <param name="MaxMemoryMb">可选内存上限 (MB)</param>
/// <param name="CpuQuotaPercent">可选 CPU 配额百分比</param>
/// <param name="Hooks">可选生命周期回调配置</param>
/// <param name="Headless">是否为无界面纯后台运行模式</param>
/// <param name="MaxTasks">可选整个应用进程树的最大线程与子进程数硬上限</param>
/// <param name="LowPriorityCpuWeight">可选低优先级 cgroup CPU 与 I/O 调度权重 (1 到 10000)</param>
public sealed record HarborAppBackendSpec(
    string Entrypoint,
    int IdleTimeoutSeconds = 300,
    string Lifecycle = "on-demand",
    int? MaxMemoryMb = null,
    int? CpuQuotaPercent = null,
    HarborAppLifecycleHooks? Hooks = null,
    bool Headless = false,
    int? MaxTasks = null,
    int? LowPriorityCpuWeight = null);

/// <summary>
/// 描述软件生命周期各阶段的可选回调路径
/// </summary>
/// <param name="OnInstallPath">首次安装路径</param>
/// <param name="OnUpgradePath">版本升级路径</param>
/// <param name="OnUninstallPath">卸载路径</param>
/// <param name="OnShutdownPath">进程关闭路径</param>
public sealed record HarborAppLifecycleHooks(
    string? OnInstallPath = null,
    string? OnUpgradePath = null,
    string? OnUninstallPath = null,
    string? OnShutdownPath = null);

/// <summary>
/// 描述软件可接收的桌面意图
/// </summary>
/// <param name="Id">意图标识</param>
/// <param name="Name">默认名称</param>
/// <param name="Description">用途说明</param>
/// <param name="Locales">可选本地化名称与说明</param>
public sealed record HarborAppIntentDefinition(
    string Id,
    string Name,
    string Description,
    IReadOnlyDictionary<string, HarborPackageLocalizedText>? Locales = null);

/// <summary>
/// 描述软件向桌面命令面板注册的命令
/// </summary>
/// <param name="Id">命令标识</param>
/// <param name="Title">默认标题</param>
/// <param name="Keywords">检索关键词</param>
/// <param name="Locales">可选本地化名称与说明</param>
public sealed record HarborAppCommandDefinition(
    string Id,
    string Title,
    IReadOnlyList<string>? Keywords = null,
    IReadOnlyDictionary<string, HarborPackageLocalizedText>? Locales = null);

/// <summary>
/// 描述 .hpkg 安装包在特定语言区域下的本地化显示名称与简介
/// </summary>
/// <param name="Name">对应语言下的桌面与应用中心显示名称</param>
/// <param name="Description">对应语言下的功能简介</param>
public sealed record HarborPackageLocalizedText(
    string Name,
    string Description);

/// <summary>
/// 描述 .hpkg 软件包依赖的宿主机 Debian/Ubuntu APT 系统包及可选最低版本约束
/// </summary>
/// <param name="Package">Debian 系统软件包名称 (如 git, curl, docker.io, postgresql-client)</param>
/// <param name="MinVersion">可选最低 Debian 版本号约束 (采用 dpkg --compare-versions ge 语义, 为空则仅要求已安装)</param>
public sealed record HarborAptDependency(
    string Package,
    string? MinVersion = null);

/// <summary>
/// 描述桌面小组件在网格系统中的行列尺寸约束
/// </summary>
/// <param name="Columns">占用网格列数 (1 到 12)</param>
/// <param name="Rows">占用网格行数 (1 到 12)</param>
public sealed record HarborWidgetSize(
    int Columns,
    int Rows);

/// <summary>
/// 描述桌面小组件展开详情浮层的像素尺寸
/// </summary>
/// <param name="Width">浮层宽度像素值</param>
/// <param name="Height">浮层高度像素值</param>
public sealed record HarborWidgetPopoverSize(
    int Width,
    int Height);

/// <summary>
/// 描述软件向 MistyBerry 桌面注册的小组件清单条目
/// </summary>
/// <param name="Id">软件内唯一小组件标识 (小写字母, 数字与连字符)</param>
/// <param name="Name">默认语言下的小组件标题</param>
/// <param name="Icon">图标标识 (lucide:&lt;name&gt; 等)</param>
/// <param name="DefaultSize">默认网格尺寸</param>
/// <param name="MinSize">最小允许缩放网格尺寸</param>
/// <param name="MaxSize">最大允许缩放网格尺寸</param>
/// <param name="ContentOnly">是否隐藏标题栏仅渲染内容区</param>
/// <param name="SnapToGrid">是否吸附至桌面网格单元</param>
/// <param name="Popover">可选详情展开浮层像素尺寸</param>
/// <param name="Entry">可选小组件专属前端入口相对路径 (默认复用应用入口并附加 ?widget=&lt;id&gt;)</param>
/// <param name="Locales">可选多语言名称与说明字典</param>
public sealed record HarborWidgetDefinition(
    string Id,
    string Name,
    string Icon,
    HarborWidgetSize DefaultSize,
    HarborWidgetSize? MinSize = null,
    HarborWidgetSize? MaxSize = null,
    bool ContentOnly = false,
    bool SnapToGrid = true,
    HarborWidgetPopoverSize? Popover = null,
    string? Entry = null,
    IReadOnlyDictionary<string, HarborPackageLocalizedText>? Locales = null);

/// <summary>
/// 描述软件向 MistyBerry File 注册的文件后缀或文件夹右键打开方式处理器
/// </summary>
/// <param name="Id">软件内唯一处理器动作标识 (小写字母, 数字与连字符)</param>
/// <param name="Name">默认语言下的右键菜单动作名称</param>
/// <param name="Icon">可选菜单图标标识</param>
/// <param name="Extensions">支持的文件扩展名列表 (如 .md, .json 或 *)</param>
/// <param name="SupportsDirectories">是否支持在文件夹上显示该右键动作</param>
/// <param name="Locales">可选多语言动作标题映射</param>
public sealed record HarborFileHandlerDefinition(
    string Id,
    string Name,
    string? Icon = null,
    IReadOnlyList<string>? Extensions = null,
    bool SupportsDirectories = false,
    IReadOnlyDictionary<string, HarborPackageLocalizedText>? Locales = null);

/// <summary>
/// 描述软件向内核注册的可供跨应用受控调用的服务端点声明
/// </summary>
/// <param name="Id">软件内唯一服务标识 (小写字母, 数字与连字符)</param>
/// <param name="Name">默认语言下的服务显示名称</param>
/// <param name="PathPrefix">软件后端路由前缀 (如 /index 或 /state)</param>
/// <param name="RequiredCapability">调用该服务所需的能力名 (为空时默认为 service.&lt;appId&gt;.&lt;serviceId&gt;)</param>
/// <param name="Description">可选服务用途说明</param>
/// <param name="Locales">可选多语言名称与说明映射字典</param>
public sealed record HarborAppServiceDefinition(
    string Id,
    string Name,
    string PathPrefix,
    string? RequiredCapability = null,
    string? Description = null,
    IReadOnlyDictionary<string, HarborPackageLocalizedText>? Locales = null);

/// <summary>
/// 描述 .hpkg 全栈软件包根目录 manifest.json 的权威安装清单契约
/// </summary>
/// <param name="SchemaVersion">清单协议版本号 (当前固定为 1)</param>
/// <param name="Id">全局唯一应用稳定标识 (小写字母, 数字与连字符)</param>
/// <param name="Name">默认语言下的桌面与开始菜单展示名称</param>
/// <param name="Description">默认语言下的应用用途简要说明</param>
/// <param name="Version">语义化版本号 (如 1.0.0)</param>
/// <param name="Icon">图标标识 (lucide:&lt;name&gt;, harbor:&lt;id&gt; 或 web/ 内相对图标路径)</param>
/// <param name="WebEntry">web/ 目录下的前端入口相对路径 (通常为 index.html)</param>
/// <param name="DefaultSize">首次打开窗口的默认尺寸</param>
/// <param name="MinSize">允许缩放的最小窗口尺寸</param>
/// <param name="Capabilities">软件向 OS 申请的系统 SDK 能力列表 (如 secrets.read, ai.invoke, workspace.rw)</param>
/// <param name="Backend">可选后端服务配置, 纯前端沙箱应用可为空</param>
/// <param name="Locales">可选多语言名称与描述映射字典 (键为 zh-CN, en-US 等 BCP-47 语言标签)</param>
/// <param name="AptDependencies">可选宿主机系统级 APT 软件包及最低版本依赖列表</param>
/// <param name="Widgets">可选向桌面注册的小组件声明列表</param>
/// <param name="FileHandlers">可选向 MistyBerry File 注册的文件扩展名与文件夹右键打开方式列表</param>
/// <param name="Intents">可选桌面意图声明列表</param>
/// <param name="Commands">可选桌面命令声明列表</param>
/// <param name="Backup">可选备份路径与钩子声明</param>
/// <param name="Services">可选向内核注册的跨应用服务声明列表</param>
/// <param name="Headless">是否为无桌面窗口的后台服务型软件包</param>
public sealed record HarborPackageManifest(
    int SchemaVersion,
    string Id,
    string Name,
    string Description,
    string Version,
    string Icon,
    string WebEntry,
    HarborWindowSize DefaultSize,
    HarborWindowSize MinSize,
    IReadOnlyList<string> Capabilities,
    HarborAppBackendSpec? Backend = null,
    IReadOnlyDictionary<string, HarborPackageLocalizedText>? Locales = null,
    IReadOnlyList<HarborAptDependency>? AptDependencies = null,
    IReadOnlyList<HarborWidgetDefinition>? Widgets = null,
    IReadOnlyList<HarborFileHandlerDefinition>? FileHandlers = null,
    IReadOnlyList<HarborAppIntentDefinition>? Intents = null,
    IReadOnlyList<HarborAppCommandDefinition>? Commands = null,
    HarborAppBackupSpec? Backup = null,
    IReadOnlyList<HarborAppServiceDefinition>? Services = null,
    bool Headless = false);

/// <summary>
/// 描述 .hpkg 安装包内单个已归档成员文件的摘要条目
/// </summary>
/// <param name="Path">归档内规范化正斜杠相对路径</param>
/// <param name="SizeBytes">解压后精确字节长度</param>
/// <param name="Sha256">小写十六进制 SHA-256 内容摘要</param>
public sealed record HarborPackageFileDigest(
    string Path,
    long SizeBytes,
    string Sha256);

/// <summary>
/// 描述 .hpkg 安装包根目录 signature.json 的完整性清单与发布者签名契约
/// </summary>
/// <param name="KeyId">发布者公钥 16 位十六进制指纹</param>
/// <param name="Algorithm">签名算法标识 (固定为 ecdsa-p256-sha256)</param>
/// <param name="Files">除 signature.json 外全部归档成员的排序哈希列表</param>
/// <param name="Signature">对规范化文件摘要清单 UTF-8 字节的 Base64Url 分离签名</param>
public sealed record HarborPackageSignature(
    string KeyId,
    string Algorithm,
    IReadOnlyList<HarborPackageFileDigest> Files,
    string Signature);

/// <summary>
/// 为 MistyBerry.AppSdk 提供零反射 Native AOT JSON 源生成序列化上下文
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true)]
[JsonSerializable(typeof(HarborWindowSize))]
[JsonSerializable(typeof(HarborAppBackendSpec))]
[JsonSerializable(typeof(HarborPackageLocalizedText))]
[JsonSerializable(typeof(HarborAptDependency))]
[JsonSerializable(typeof(HarborAptDependency[]))]
[JsonSerializable(typeof(IReadOnlyList<HarborAptDependency>))]
[JsonSerializable(typeof(HarborWidgetSize))]
[JsonSerializable(typeof(HarborWidgetPopoverSize))]
[JsonSerializable(typeof(HarborWidgetDefinition))]
[JsonSerializable(typeof(HarborWidgetDefinition[]))]
[JsonSerializable(typeof(IReadOnlyList<HarborWidgetDefinition>))]
[JsonSerializable(typeof(HarborFileHandlerDefinition))]
[JsonSerializable(typeof(HarborFileHandlerDefinition[]))]
[JsonSerializable(typeof(IReadOnlyList<HarborFileHandlerDefinition>))]
[JsonSerializable(typeof(HarborAppLifecycleHooks))]
[JsonSerializable(typeof(HarborAppIntentDefinition))]
[JsonSerializable(typeof(HarborAppCommandDefinition))]
[JsonSerializable(typeof(IReadOnlyList<HarborAppIntentDefinition>))]
[JsonSerializable(typeof(IReadOnlyList<HarborAppCommandDefinition>))]
[JsonSerializable(typeof(HarborAppIntentDefinition[]))]
[JsonSerializable(typeof(HarborAppCommandDefinition[]))]
[JsonSerializable(typeof(HarborAppServiceDefinition))]
[JsonSerializable(typeof(HarborAppServiceDefinition[]))]
[JsonSerializable(typeof(IReadOnlyList<HarborAppServiceDefinition>))]
[JsonSerializable(typeof(HarborPackageManifest))]
[JsonSerializable(typeof(HarborPackageFileDigest))]
[JsonSerializable(typeof(HarborPackageSignature))]
[JsonSerializable(typeof(HarborCallerIdentity))]
[JsonSerializable(typeof(HarborSdkContextResponse))]
[JsonSerializable(typeof(HarborSdkSecretResponse))]
[JsonSerializable(typeof(HarborSdkNotificationRequest))]
[JsonSerializable(typeof(HarborSdkNotificationResponse))]
[JsonSerializable(typeof(HarborAiCandidateRequest))]
[JsonSerializable(typeof(HarborAiCandidateResult))]
[JsonSerializable(typeof(HarborSdkAiChatRequest))]
[JsonSerializable(typeof(HarborSdkAiChatResponse))]
[JsonSerializable(typeof(HarborSdkWorkspaceEntry))]
[JsonSerializable(typeof(HarborSdkWorkspaceEntry[]))]
[JsonSerializable(typeof(HarborSdkWorkspaceListResponse))]
[JsonSerializable(typeof(HarborSdkWorkspaceTextPayload))]
[JsonSerializable(typeof(HarborSdkFileGrantInfo))]
[JsonSerializable(typeof(HarborSdkFileGrantListResponse))]
[JsonSerializable(typeof(HarborSdkCronJobRequest))]
[JsonSerializable(typeof(HarborSdkCronJob))]
[JsonSerializable(typeof(HarborSdkCronListResponse))]
[JsonSerializable(typeof(HarborSdkEventPublishRequest))]
[JsonSerializable(typeof(HarborSdkEventPublishResponse))]
[JsonSerializable(typeof(HarborSdkEvent))]
[JsonSerializable(typeof(HarborSdkEventPollResponse))]
[JsonSerializable(typeof(HarborSdkHostExecRequest))]
[JsonSerializable(typeof(HarborSdkHostExecResponse))]
[JsonSerializable(typeof(HarborSdkHostPtyOpenRequest))]
[JsonSerializable(typeof(HarborSdkHostPtyOpenResponse))]
[JsonSerializable(typeof(HarborSdkHostPtyInputRequest))]
[JsonSerializable(typeof(HarborSdkHostPtyResizeRequest))]
[JsonSerializable(typeof(HarborSdkHostPtyOutputResponse))]
[JsonSerializable(typeof(HarborSdkDockerProxyRequest))]
[JsonSerializable(typeof(HarborSdkDockerProxyResponse))]
[JsonSerializable(typeof(HarborSdkDatabaseProvisionRequest))]
[JsonSerializable(typeof(HarborSdkDatabaseProvisionResponse))]
[JsonSerializable(typeof(HarborSdkCacheProvisionRequest))]
[JsonSerializable(typeof(HarborSdkCacheProvisionResponse))]
[JsonSerializable(typeof(HarborSdkAiMessage))]
[JsonSerializable(typeof(HarborSdkAiToolDefinition))]
[JsonSerializable(typeof(HarborSdkAiToolCall))]
[JsonSerializable(typeof(HarborSdkAiStreamChunk))]
[JsonSerializable(typeof(HarborSdkAiEmbeddingRequest))]
[JsonSerializable(typeof(HarborSdkAiEmbeddingResponse))]
[JsonSerializable(typeof(HarborDevSessionRequest))]
[JsonSerializable(typeof(HarborDevSessionResponse))]
[JsonSerializable(typeof(HarborSdkErrorResponse))]
[JsonSerializable(typeof(HarborAppBackupSpec))]
[JsonSerializable(typeof(HarborSdkSecretMetadata))]
[JsonSerializable(typeof(HarborSdkSecretMetadata[]))]
[JsonSerializable(typeof(HarborSdkSecretListResponse))]
[JsonSerializable(typeof(HarborSdkSecretPutRequest))]
[JsonSerializable(typeof(HarborSdkFileGrantMkdirRequest))]
[JsonSerializable(typeof(HarborSdkFileGrantRenameRequest))]
[JsonSerializable(typeof(HarborSdkFileGrantResolvedPath))]
[JsonSerializable(typeof(HarborSdkAuditWriteRequest))]
[JsonSerializable(typeof(HarborSdkTaskUpsertRequest))]
[JsonSerializable(typeof(HarborSdkTaskItem))]
[JsonSerializable(typeof(HarborSdkTaskItem[]))]
[JsonSerializable(typeof(HarborSdkTaskListResponse))]
[JsonSerializable(typeof(HarborSdkPreviewTicketRequest))]
[JsonSerializable(typeof(HarborSdkPreviewTicketResponse))]
[JsonSerializable(typeof(HarborSdkAiModelInfo))]
[JsonSerializable(typeof(HarborSdkAiModelInfo[]))]
[JsonSerializable(typeof(HarborSdkAiModelListResponse))]
[JsonSerializable(typeof(HarborSdkAiCliEngineInfo))]
[JsonSerializable(typeof(HarborSdkAiCliEngineInfo[]))]
[JsonSerializable(typeof(HarborSdkAiCliEngineListResponse))]
[JsonSerializable(typeof(HarborSdkAiCliDiscoverRequest))]
[JsonSerializable(typeof(HarborSdkAiCliModelOption))]
[JsonSerializable(typeof(HarborSdkAiCliModelOption[]))]
[JsonSerializable(typeof(HarborSdkAiCliCommand))]
[JsonSerializable(typeof(HarborSdkAiCliCommand[]))]
[JsonSerializable(typeof(HarborSdkAiCliQuotaWindow))]
[JsonSerializable(typeof(HarborSdkAiCliQuotaWindow[]))]
[JsonSerializable(typeof(HarborSdkAiCliCatalogResponse))]
[JsonSerializable(typeof(HarborSdkAiCliCompleteRequest))]
[JsonSerializable(typeof(HarborSdkAiCliCompleteResponse))]
[JsonSerializable(typeof(HarborSdkCodexRequest))]
[JsonSerializable(typeof(HarborSdkCodexResponse))]
[JsonSerializable(typeof(HarborSdkAiCliTurnRequest))]
[JsonSerializable(typeof(HarborSdkAiCliTurnEvent))]
[JsonSerializable(typeof(HarborSdkAiCliExtensionsRequest))]
[JsonSerializable(typeof(HarborSdkAiCliHookInfo))]
[JsonSerializable(typeof(HarborSdkAiCliExtensionItem))]
[JsonSerializable(typeof(HarborSdkAiCliExtensionItem[]))]
[JsonSerializable(typeof(HarborSdkAiCliExtensionsResponse))]
[JsonSerializable(typeof(HarborSdkAiCliExtensionChangeRequest))]
[JsonSerializable(typeof(HarborSdkAiCliExtensionChangeResponse))]
[JsonSerializable(typeof(HarborSdkAiCliInvocationRecordRequest))]
[JsonSerializable(typeof(HarborSdkProcessStreamFrame))]
[JsonSerializable(typeof(HarborSdkDockerStreamRequest))]
[JsonSerializable(typeof(HarborSdkHostPtySignalRequest))]
[JsonSerializable(typeof(HarborSdkNetworkInterfaceInfo))]
[JsonSerializable(typeof(HarborSdkNetworkInterfaceInfo[]))]
[JsonSerializable(typeof(HarborSdkListeningPortInfo))]
[JsonSerializable(typeof(HarborSdkListeningPortInfo[]))]
[JsonSerializable(typeof(HarborSdkNetworkSnapshotResponse))]
[JsonSerializable(typeof(HarborSdkAppServiceInfo))]
[JsonSerializable(typeof(HarborSdkAppServiceInfo[]))]
[JsonSerializable(typeof(IReadOnlyList<HarborSdkAppServiceInfo>))]
[JsonSerializable(typeof(HarborSdkAppServiceListResponse))]
[JsonSerializable(typeof(HarborSdkSharedWorkspace))]
[JsonSerializable(typeof(HarborSdkSharedWorkspace[]))]
[JsonSerializable(typeof(HarborSdkSharedWorkspaceListResponse))]
[JsonSerializable(typeof(HarborSdkSharedWorkspaceRegisterRequest))]
[JsonSerializable(typeof(HarborSdkSharedWorkspaceEntry))]
[JsonSerializable(typeof(HarborSdkSharedWorkspaceEntry[]))]
[JsonSerializable(typeof(HarborSdkSharedWorkspaceTreeResponse))]
[JsonSerializable(typeof(HarborSdkWorkspaceFileLockInfo))]
[JsonSerializable(typeof(HarborSdkSharedWorkspaceFileResponse))]
[JsonSerializable(typeof(HarborSdkSharedWorkspaceWriteRequest))]
[JsonSerializable(typeof(HarborSdkSharedWorkspaceWriteResponse))]
[JsonSerializable(typeof(HarborSdkSharedWorkspaceEntryRequest))]
[JsonSerializable(typeof(HarborSdkSharedWorkspaceSearchRequest))]
[JsonSerializable(typeof(HarborSdkSharedWorkspaceSearchMatch))]
[JsonSerializable(typeof(HarborSdkSharedWorkspaceSearchMatch[]))]
[JsonSerializable(typeof(HarborSdkSharedWorkspaceSearchResponse))]
[JsonSerializable(typeof(HarborSdkWorkspaceLockRequest))]
[JsonSerializable(typeof(HarborSdkWorkspaceWatchEvent))]
[JsonSerializable(typeof(HarborSdkHostPulseThermal))]
[JsonSerializable(typeof(HarborSdkHostPulseThermal[]))]
[JsonSerializable(typeof(HarborSdkHostPulseDisk))]
[JsonSerializable(typeof(HarborSdkHostPulseDisk[]))]
[JsonSerializable(typeof(HarborSdkBatchPermit))]
[JsonSerializable(typeof(HarborSdkHostPulseResponse))]
[JsonSerializable(typeof(HarborSdkMcpTicketIssueRequest))]
[JsonSerializable(typeof(HarborSdkMcpTicketIssueResponse))]
[JsonSerializable(typeof(HarborSdkMcpTicketRevokeBatchRequest))]
[JsonSerializable(typeof(HarborSdkMcpTicketRevokeBatchResponse))]
[JsonSerializable(typeof(HarborSdkMcpTicketStatusResponse))]
[JsonSerializable(typeof(HarborSdkMcpRpcRequest))]
[JsonSerializable(typeof(HarborSdkMcpRpcError))]
[JsonSerializable(typeof(HarborSdkMcpRpcResponse))]
[JsonSerializable(typeof(HarborSdkMcpToolDescriptor))]
[JsonSerializable(typeof(HarborSdkMcpToolDescriptor[]))]
[JsonSerializable(typeof(HarborSdkMcpToolsListResult))]
[JsonSerializable(typeof(HarborSdkMcpToolContent))]
[JsonSerializable(typeof(HarborSdkMcpToolContent[]))]
[JsonSerializable(typeof(HarborSdkMcpToolCallResult))]
[JsonSerializable(typeof(HarborSdkSecretProxyRequest))]
[JsonSerializable(typeof(HarborSdkSecretProxyResponse))]
[JsonSerializable(typeof(HarborSdkCompanionStateRequest))]
[JsonSerializable(typeof(HarborSdkCompanionStateResponse))]
[JsonSerializable(typeof(HarborSdkCompanionProposalRequest))]
[JsonSerializable(typeof(HarborSdkCompanionProposalDto))]
[JsonSerializable(typeof(HarborSdkCompanionProposalDto[]))]
[JsonSerializable(typeof(IReadOnlyList<HarborSdkCompanionProposalDto>))]
[JsonSerializable(typeof(HarborSdkCompanionProposalListResponse))]
[JsonSerializable(typeof(HarborSdkPresenceSnapshot))]
[JsonSerializable(typeof(HarborSdkBackgroundDelegationLeaseRequest))]
[JsonSerializable(typeof(HarborSdkBackgroundDelegationLeaseResponse))]
[JsonSerializable(typeof(HarborSdkMcpSubdelegateRequest))]
[JsonSerializable(typeof(HarborSdkAiBudgetScopeSummary))]
[JsonSerializable(typeof(HarborSdkAiBudgetScopeSummary[]))]
[JsonSerializable(typeof(IReadOnlyList<HarborSdkAiBudgetScopeSummary>))]
[JsonSerializable(typeof(HarborSdkAiCliQuotaEntry))]
[JsonSerializable(typeof(HarborSdkAiCliQuotaEntry[]))]
[JsonSerializable(typeof(IReadOnlyList<HarborSdkAiCliQuotaEntry>))]
[JsonSerializable(typeof(HarborSdkAiBudgetSummaryResponse))]
[JsonSerializable(typeof(HarborFileLibraryRoot))]
[JsonSerializable(typeof(HarborFileLibraryRoot[]))]
[JsonSerializable(typeof(IReadOnlyList<HarborFileLibraryRoot>))]
[JsonSerializable(typeof(HarborAppRuntime))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, string>))]
[JsonSerializable(typeof(System.Text.Json.Nodes.JsonObject))]
[JsonSerializable(typeof(System.Text.Json.Nodes.JsonNode))]
public sealed partial class HarborAppSdkJsonContext : JsonSerializerContext
{
}
