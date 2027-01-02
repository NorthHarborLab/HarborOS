using MistyBerry.AppSdk;

namespace MistyBerry.Kernel.Contracts;

/// <summary>
/// 指示桌面首次启动是否仍需创建管理员
/// </summary>
/// <param name="Initialized">是否已初始化</param>
public sealed record BootstrapStatusResponse(
    bool Initialized);

/// <summary>
/// 首位管理员初始化
/// </summary>
/// <param name="Username">登录名</param>
/// <param name="DisplayName">显示名称</param>
/// <param name="Password">账号密码</param>
/// <param name="PreferredLocale">首选语言</param>
/// <param name="TimeZoneId">时区标识</param>
public sealed record BootstrapRequest(
    string Username,
    string DisplayName,
    string Password,
    string? PreferredLocale = null,
    string? TimeZoneId = null);

/// <summary>
/// 提交给内核用于建立登录会话的身份凭据
/// </summary>
/// <param name="Username">登录名</param>
/// <param name="Password">账号密码</param>
/// <param name="TotpCode">动态验证码</param>
public sealed record LoginRequest(
    string Username,
    string Password,
    string? TotpCode = null);

/// <summary>
/// 更新当前账号的桌面语言与时区等偏好
/// </summary>
/// <param name="DisplayName">显示名称</param>
/// <param name="PreferredLocale">首选语言</param>
/// <param name="TimeZoneId">时区标识</param>
public sealed record PreferencesRequest(
    string DisplayName,
    string PreferredLocale,
    string TimeZoneId);

/// <summary>
/// 提交当前账号的密码修改请求
/// </summary>
/// <param name="CurrentPassword">原密码</param>
/// <param name="NewPassword">新密码</param>
public sealed record PasswordRequest(
    string CurrentPassword,
    string NewPassword);

/// <summary>
/// 临时提权凭据
/// </summary>
/// <param name="Password">账号密码</param>
/// <param name="TotpCode">动态验证码</param>
public sealed record SudoRequest(
    string Password,
    string? TotpCode = null);

/// <summary>
/// 动态口令绑定信息
/// </summary>
/// <param name="SecretBase32">绑定密钥</param>
/// <param name="OtpauthUri">认证器导入地址</param>
public sealed record TotpSetupResponse(
    string SecretBase32,
    string OtpauthUri);

/// <summary>
/// 动态口令确认
/// </summary>
/// <param name="Code">动态验证码</param>
public sealed record TotpEnableRequest(
    string Code);

/// <summary>
/// 动态口令停用凭据
/// </summary>
/// <param name="Password">账号密码</param>
public sealed record TotpDisableRequest(
    string Password);

/// <summary>
/// 当前账号与会话
/// </summary>
/// <param name="Id">唯一标识</param>
/// <param name="Username">登录名</param>
/// <param name="DisplayName">显示名称</param>
/// <param name="LinuxUid">宿主用户编号</param>
/// <param name="IsAdmin">是否为管理员</param>
/// <param name="AllowSudo">是否允许提权</param>
/// <param name="SudoActive">提权是否有效</param>
/// <param name="SudoExpiresAtMs">提权到期毫秒时间戳</param>
/// <param name="TotpEnabled">是否启用动态口令</param>
/// <param name="PreferredLocale">首选语言</param>
/// <param name="TimeZoneId">时区标识</param>
/// <param name="AllowedAppIds">可用软件标识</param>
/// <param name="LinuxGid">宿主机主用户组编号</param>
/// <param name="HomeDirectory">宿主机用户主目录路径</param>
/// <param name="LoginShell">宿主机用户登录 Shell 路径</param>
/// <param name="LinuxGroups">宿主机所属用户组列表</param>
/// <param name="HostAgentConnected">特权守护进程是否在线</param>
/// <param name="MaxSessions">配置的最大会话数</param>
public sealed record AuthMeResponse(
    string Id,
    string Username,
    string DisplayName,
    uint? LinuxUid,
    bool IsAdmin,
    bool AllowSudo,
    bool SudoActive,
    long? SudoExpiresAtMs,
    bool TotpEnabled,
    string PreferredLocale,
    string TimeZoneId,
    IReadOnlyList<string> AllowedAppIds,
    uint? LinuxGid = null,
    string? HomeDirectory = null,
    string? LoginShell = null,
    IReadOnlyList<string>? LinuxGroups = null,
    bool HostAgentConnected = true,
    int MaxSessions = 10);

/// <summary>
/// 桌面开始菜单导航分类节点
/// </summary>
/// <param name="Key">分类唯一键</param>
/// <param name="Name">本地化显示名</param>
/// <param name="Icon">分类图标</param>
/// <param name="Sort">升序排序值</param>
public sealed record AppNavigationCategoryDto(
    string Key,
    string Name,
    string Icon,
    int Sort);

/// <summary>
/// 桌面开始菜单应用导航信息
/// </summary>
/// <param name="Visible">是否在开始菜单展示</param>
/// <param name="Sort">菜单内升序排序值</param>
/// <param name="Categories">一二级分类路径</param>
public sealed record AppNavigationDto(
    bool Visible,
    int Sort,
    AppNavigationCategoryDto[] Categories);

/// <summary>
/// 描述当前账号可在桌面启动的应用入口
/// </summary>
/// <param name="Id">唯一标识</param>
/// <param name="Name">本地化名称</param>
/// <param name="Kind">入口类型</param>
/// <param name="Category">软件分类</param>
/// <param name="Icon">图标</param>
/// <param name="DefaultSize">默认窗口尺寸</param>
/// <param name="MinSize">最小窗口尺寸</param>
/// <param name="AlwaysAllowed">是否无需授权</param>
/// <param name="EntryUrl">沙箱入口地址</param>
/// <param name="Description">本地化说明</param>
/// <param name="Widgets">小组件列表</param>
/// <param name="FileHandlers">文件处理器列表</param>
/// <param name="ShowOnDesktopByDefault">默认显示桌面图标</param>
/// <param name="Version">应用版本</param>
/// <param name="ProtocolVersion">桌面通信协议版本</param>
/// <param name="Permissions">启动权限声明</param>
/// <param name="OptionalPermissions">可选权限声明</param>
/// <param name="PermissionMode">权限匹配模式</param>
/// <param name="Navigation">开始菜单分类导航</param>
/// <param name="NotificationScope">通知中心作用域</param>
/// <param name="SelfService">是否具备个人自助能力</param>
/// <param name="SystemStatus">是否具备系统状态读取能力</param>
/// <param name="PersonalProfile">个人资料能力模式</param>
/// <param name="UserManagement">是否具备用户管理能力</param>
/// <param name="SecretManagement">是否具备密钥管理能力</param>
/// <param name="ScheduledTaskManagement">是否具备任务调度能力</param>
/// <param name="AuditManagement">审计管理能力模式</param>
/// <param name="IdentityAdministration">身份安全策略模式</param>
/// <param name="NotificationManagement">通知渠道管理模式</param>
/// <param name="AiManagement">AI 管理能力模式</param>
/// <param name="StorageManagement">存储管理能力模式</param>
/// <param name="BucketStorage">对象存储桶能力模式</param>
/// <param name="HostServices">是否具备服务管理能力</param>
/// <param name="HostPackages">是否具备软件包管理能力</param>
/// <param name="HostFirewall">是否具备防火墙管理能力</param>
/// <param name="HostTerminal">是否具备终端能力</param>
/// <param name="HostSftp">是否具备 SFTP 文件传输能力</param>
/// <param name="HostMonitor">是否具备系统监控能力</param>
/// <param name="HostPorts">是否具备端口与开发预览能力</param>
/// <param name="HostGateway">是否具备网关代理能力</param>
/// <param name="HostLogs">是否具备系统日志能力</param>
/// <param name="HostBackup">是否具备备份能力</param>
/// <param name="HostDisks">是否具备磁盘管理能力</param>
/// <param name="MbpkgBackend">是否为包含按需唤醒后端的 .mbpkg 软件包</param>
/// <param name="Intents">注册的跨应用意图列表</param>
/// <param name="Commands">软件声明的静态桌面命令列表</param>
/// <param name="Services">软件向内核注册的跨应用服务列表</param>
public sealed record DesktopCatalogItemDto(
    string Id,
    string Name,
    string Kind,
    string Category,
    string Icon,
    MistyBerryWindowSize DefaultSize,
    MistyBerryWindowSize MinSize,
    bool AlwaysAllowed,
    string? EntryUrl,
    string Description,
    MistyBerryWidgetDefinition[] Widgets,
    MistyBerryFileHandlerDefinition[] FileHandlers,
    bool ShowOnDesktopByDefault,
    string Version = "1.0.0",
    int ProtocolVersion = 1,
    string[]? Permissions = null,
    string[]? OptionalPermissions = null,
    string? PermissionMode = null,
    AppNavigationDto? Navigation = null,
    string? NotificationScope = null,
    bool? SelfService = null,
    bool? SystemStatus = null,
    string? PersonalProfile = null,
    bool? UserManagement = null,
    bool? SecretManagement = null,
    bool? ScheduledTaskManagement = null,
    string? AuditManagement = null,
    string? IdentityAdministration = null,
    string? NotificationManagement = null,
    string? AiManagement = null,
    string? StorageManagement = null,
    string? BucketStorage = null,
    bool? HostServices = null,
    bool? HostPackages = null,
    bool? HostFirewall = null,
    bool? HostTerminal = null,
    bool? HostSftp = null,
    bool? HostMonitor = null,
    bool? HostPorts = null,
    bool? HostGateway = null,
    bool? HostLogs = null,
    bool? HostBackup = null,
    bool? HostDisks = null,
    bool? MbpkgBackend = null,
    MistyBerryAppIntentDefinition[]? Intents = null,
    MistyBerryAppCommandDefinition[]? Commands = null,
    MistyBerryAppServiceDefinition[]? Services = null);

/// <summary>
/// 面向桌面前端的只读跨应用服务发现条目
/// </summary>
/// <param name="AppId">提供该服务的软件标识</param>
/// <param name="ServiceId">软件内唯一服务标识</param>
/// <param name="Name">当前语言下的服务显示名称</param>
/// <param name="Description">可选本地化服务说明</param>
/// <param name="RequiredCapability">调用该服务所需的能力名称</param>
/// <param name="HasBackend">目标软件是否包含后端进程</param>
public sealed record DesktopAppServiceDto(
    string AppId,
    string ServiceId,
    string Name,
    string? Description,
    string RequiredCapability,
    bool HasBackend);

/// <summary>
/// 面向桌面前端的已注册跨应用服务列表响应
/// </summary>
/// <param name="Items">当前用户可见的已注册服务集合</param>
public sealed record DesktopAppServicesResponse(
    DesktopAppServiceDto[] Items);

/// <summary>
/// 可见应用目录
/// </summary>
/// <param name="Items">应用列表</param>
/// <param name="Apps">兼容 Vue 桌面 parseCatalog 的应用列表别名</param>
public sealed record DesktopCatalogResponse(
    DesktopCatalogItemDto[] Items,
    DesktopCatalogItemDto[]? Apps = null);

/// <summary>
/// 个人存储条目
/// </summary>
/// <param name="AppId">软件标识</param>
/// <param name="Key">存储键</param>
/// <param name="ValueJson">序列化值或删除标记</param>
/// <param name="Revision">修订号</param>
/// <param name="UpdatedAtMs">更新毫秒时间戳</param>
public sealed record DesktopStorageEntryDto(
    string AppId,
    string Key,
    string ValueJson,
    long Revision,
    long UpdatedAtMs);

/// <summary>
/// 个人存储快照
/// </summary>
/// <param name="Entries">存储条目</param>
public sealed record DesktopStorageResponse(
    DesktopStorageEntryDto[] Entries);

/// <summary>
/// 单项存储变更
/// </summary>
/// <param name="AppId">软件标识</param>
/// <param name="Key">存储键</param>
/// <param name="ValueJson">序列化值或删除标记</param>
public sealed record DesktopMutationDto(
    string AppId,
    string Key,
    string? ValueJson);

/// <summary>
/// 批量存储变更
/// </summary>
/// <param name="Mutations">变更列表</param>
/// <param name="ClearAppIds">需要按应用清空的数据命名空间</param>
/// <param name="ClearAccount">是否清空当前账号全部桌面数据</param>
public sealed record DesktopMutationRequest(
    DesktopMutationDto[]? Mutations = null,
    string[]? ClearAppIds = null,
    bool ClearAccount = false);

/// <summary>
/// 清理个人站内信请求
/// </summary>
/// <param name="Scope">清理范围 (read 或 all)</param>
public sealed record ClearInboxRequest(
    string Scope);

/// <summary>
/// 存储变更结果
/// </summary>
/// <param name="Applied">处理条数</param>
/// <param name="UpdatedAtMs">更新毫秒时间戳</param>
public sealed record DesktopMutationResponse(
    int Applied,
    long UpdatedAtMs);

/// <summary>
/// 供管理员配置用户软件访问权的候选项
/// </summary>
/// <param name="Id">唯一标识</param>
/// <param name="Name">本地化名称</param>
/// <param name="Category">软件分类</param>
/// <param name="Icon">图标</param>
public sealed record AssignableAppOptionDto(
    string Id,
    string Name,
    string Category,
    string Icon);

/// <summary>
/// 账号管理信息
/// </summary>
/// <param name="Id">唯一标识</param>
/// <param name="Username">登录名</param>
/// <param name="DisplayName">显示名称</param>
/// <param name="LinuxUid">宿主用户编号</param>
/// <param name="IsAdmin">是否为管理员</param>
/// <param name="AllowSudo">是否允许提权</param>
/// <param name="Status">账号状态</param>
/// <param name="TotpEnabled">是否启用动态口令</param>
/// <param name="GrantedAppIds">显式授权软件标识</param>
/// <param name="PreferredLocale">首选语言</param>
/// <param name="TimeZoneId">时区标识</param>
/// <param name="LinuxGid">宿主机主用户组编号</param>
/// <param name="HomeDirectory">宿主机用户主目录路径</param>
/// <param name="LoginShell">宿主机用户登录 Shell 路径</param>
/// <param name="LinuxGroups">宿主机所属用户组列表</param>
public sealed record AdminUserItemDto(
    string Id,
    string Username,
    string DisplayName,
    uint? LinuxUid,
    bool IsAdmin,
    bool AllowSudo,
    string Status,
    bool TotpEnabled,
    string[] GrantedAppIds,
    string PreferredLocale,
    string TimeZoneId,
    uint? LinuxGid = null,
    string? HomeDirectory = null,
    string? LoginShell = null,
    string[]? LinuxGroups = null);

/// <summary>
/// 系统账号和可授权软件
/// </summary>
/// <param name="Users">账号列表</param>
/// <param name="AssignableApps">可授权软件列表</param>
public sealed record AdminUsersResponse(
    AdminUserItemDto[] Users,
    AssignableAppOptionDto[] AssignableApps);

/// <summary>
/// 描述管理员创建用户账号时提交的初始配置
/// </summary>
/// <param name="Username">登录名</param>
/// <param name="DisplayName">显示名称</param>
/// <param name="Password">账号密码</param>
/// <param name="LinuxUid">宿主用户编号</param>
/// <param name="IsAdmin">是否为管理员</param>
/// <param name="AllowSudo">是否允许提权</param>
/// <param name="GrantedAppIds">显式授权软件标识</param>
/// <param name="HomeDirectory">可选宿主机主目录路径</param>
/// <param name="LoginShell">可选宿主机登录 Shell 路径</param>
public sealed record CreateUserRequest(
    string Username,
    string DisplayName,
    string Password,
    uint? LinuxUid,
    bool IsAdmin,
    bool AllowSudo,
    string[] GrantedAppIds,
    string? HomeDirectory = null,
    string? LoginShell = null);

/// <summary>
/// 描述管理员修改已有用户账号时提交的配置
/// </summary>
/// <param name="DisplayName">显示名称</param>
/// <param name="LinuxUid">宿主用户编号</param>
/// <param name="IsAdmin">是否为管理员</param>
/// <param name="AllowSudo">是否允许提权</param>
/// <param name="Status">账号状态</param>
/// <param name="GrantedAppIds">显式授权软件标识</param>
/// <param name="HomeDirectory">可选宿主机主目录路径</param>
/// <param name="LoginShell">可选宿主机登录 Shell 路径</param>
public sealed record UpdateUserRequest(
    string DisplayName,
    uint? LinuxUid,
    bool IsAdmin,
    bool AllowSudo,
    string Status,
    string[] GrantedAppIds,
    string? HomeDirectory = null,
    string? LoginShell = null);

/// <summary>
/// 宿主机 Linux 用户同步结果
/// </summary>
/// <param name="SyncedCount">本次扫描的可登录用户数</param>
/// <param name="CreatedCount">新建入库数量</param>
/// <param name="UpdatedCount">更新数量</param>
/// <param name="SuperAdminUsername">本次自动选举的管理员用户名</param>
public sealed record LinuxUserSyncResponse(
    int SyncedCount,
    int CreatedCount,
    int UpdatedCount,
    string? SuperAdminUsername = null);

/// <summary>
/// 管理员重置密码
/// </summary>
/// <param name="NewPassword">新密码</param>
public sealed record ResetPasswordRequest(
    string NewPassword);

/// <summary>
/// 更新个人资料请求
/// </summary>
/// <param name="DisplayName">显示名称</param>
/// <param name="Email">邮箱</param>
/// <param name="Phone">电话</param>
/// <param name="Birthday">生日</param>
/// <param name="NotificationPolicyJson">通知策略</param>
public sealed record UpdateProfileRequest(
    string DisplayName,
    string? Email,
    string? Phone,
    string? Birthday,
    string? NotificationPolicyJson);

/// <summary>
/// 当前账号和个人资料
/// </summary>
/// <param name="Account">账号信息</param>
/// <param name="DisplayName">显示名称</param>
/// <param name="Email">邮箱</param>
/// <param name="Phone">电话</param>
/// <param name="Birthday">生日</param>
/// <param name="NotificationPolicyJson">通知策略</param>
/// <param name="HasAvatar">是否有头像</param>
/// <param name="AvatarMime">头像类型</param>
/// <param name="UpdatedAtMs">更新时间</param>
/// <param name="TelegramBound">是否已绑定 Telegram 私聊</param>
/// <param name="TelegramUsername">已绑定的 Telegram 用户名</param>
/// <param name="TelegramDisplayName">已绑定的 Telegram 昵称</param>
/// <param name="TelegramBoundAtMs">绑定成功时间戳</param>
public sealed record ProfileResponse(
    AdminUserItemDto Account,
    string DisplayName,
    string? Email,
    string? Phone,
    string? Birthday,
    string? NotificationPolicyJson,
    bool HasAvatar,
    string? AvatarMime,
    long? UpdatedAtMs,
    bool TelegramBound = false,
    string? TelegramUsername = null,
    string? TelegramDisplayName = null,
    long? TelegramBoundAtMs = null);

/// <summary>
/// 发起 Telegram 账号绑定时返回的一次性挑战信息
/// </summary>
/// <param name="BotUsername">机器人不含 @ 前缀的用户名</param>
/// <param name="BotDisplayName">机器人显示名称</param>
/// <param name="BindingCode">一次性绑定口令</param>
/// <param name="StartCommand">私聊启动命令</param>
/// <param name="DeepLinkUrl">Telegram 深链地址</param>
/// <param name="ExpiresAt">过期时间 ISO8601 字符串</param>
public sealed record TelegramBindingChallengeDto(
    string BotUsername,
    string BotDisplayName,
    string BindingCode,
    string StartCommand,
    string DeepLinkUrl,
    string ExpiresAt);

/// <summary>
/// 校验 Telegram 账号绑定结果
/// </summary>
/// <param name="Bound">是否已成功绑定</param>
/// <param name="TelegramUsername">已绑定的 Telegram 用户名</param>
/// <param name="TelegramDisplayName">已绑定的 Telegram 昵称</param>
/// <param name="TelegramBoundAt">绑定完成时间 ISO8601 字符串</param>
public sealed record TelegramBindingVerifyDto(
    bool Bound,
    string? TelegramUsername,
    string? TelegramDisplayName,
    string? TelegramBoundAt);

/// <summary>
/// 上传头像请求
/// </summary>
/// <param name="Mime">图片类型</param>
/// <param name="ContentBase64">图片编码</param>
public sealed record UploadAvatarRequest(
    string Mime,
    string ContentBase64);

/// <summary>
/// 账号的有效会话
/// </summary>
/// <param name="Id">会话标识</param>
/// <param name="UserAgent">客户端标识</param>
/// <param name="ClientIp">客户端地址</param>
/// <param name="CreatedAtMs">创建时间</param>
/// <param name="ExpiresAtMs">过期时间</param>
/// <param name="SudoUntilMs">提权截止时间</param>
/// <param name="IsCurrent">是否当前会话</param>
public sealed record SessionDto(
    string Id,
    string UserAgent,
    string ClientIp,
    long CreatedAtMs,
    long ExpiresAtMs,
    long? SudoUntilMs,
    bool IsCurrent);

/// <summary>
/// 系统运行状态
/// </summary>
/// <param name="CoreDb">核心库就绪</param>
/// <param name="SecretsDb">密钥库就绪</param>
/// <param name="OpsDb">运维库就绪</param>
/// <param name="AiDb">智能服务库就绪</param>
/// <param name="AuditStore">审计库就绪</param>
/// <param name="HostAgent">宿主代理就绪</param>
/// <param name="PackageSupervisor">进程监管就绪</param>
/// <param name="CronScheduler">定时调度就绪</param>
/// <param name="OsDescription">操作系统说明</param>
/// <param name="KernelVersion">内核版本</param>
/// <param name="UptimeSeconds">运行秒数</param>
/// <param name="Architecture">系统架构</param>
public sealed record SystemStatusResponse(
    bool CoreDb,
    bool SecretsDb,
    bool OpsDb,
    bool AiDb,
    bool AuditStore,
    bool HostAgent,
    bool PackageSupervisor,
    bool CronScheduler,
    string OsDescription,
    string KernelVersion,
    long UptimeSeconds,
    string Architecture);

/// <summary>
/// 系统全局参数
/// </summary>
/// <param name="SessionDurationHours">会话有效小时数</param>
/// <param name="SudoElevationTtlMinutes">提权有效分钟数</param>
/// <param name="RequireMfaForSudo">提权是否强制多因素验证</param>
/// <param name="LoginFailureLimit">登录失败上限</param>
/// <param name="LoginLockMinutes">登录锁定分钟数</param>
/// <param name="PasswordMinLength">密码最短长度</param>
/// <param name="AuditRetentionDays">审计保留天数</param>
/// <param name="DefaultLocale">默认语言</param>
/// <param name="DefaultTimeZoneId">默认时区</param>
/// <param name="PackageIdleTimeoutSeconds">应用空闲超时秒数</param>
/// <param name="MaxSessions">单个账号的会话上限</param>
public sealed record SystemSettingsDto(
    int SessionDurationHours = 168,
    int SudoElevationTtlMinutes = 15,
    bool RequireMfaForSudo = false,
    int LoginFailureLimit = 5,
    int LoginLockMinutes = 15,
    int PasswordMinLength = 8,
    int AuditRetentionDays = 90,
    string DefaultLocale = "zh-CN",
    string DefaultTimeZoneId = "Asia/Shanghai",
    int PackageIdleTimeoutSeconds = 300,
    int MaxSessions = 10);
