using Harbor.AppSdk;

namespace Harbor.Kernel.Contracts;

/// <summary>
/// 初始化状态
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
/// 登录凭据
/// </summary>
/// <param name="Username">登录名</param>
/// <param name="Password">账号密码</param>
/// <param name="TotpCode">动态验证码</param>
public sealed record LoginRequest(
    string Username,
    string Password,
    string? TotpCode = null);

/// <summary>
/// 个人偏好
/// </summary>
/// <param name="DisplayName">显示名称</param>
/// <param name="PreferredLocale">首选语言</param>
/// <param name="TimeZoneId">时区标识</param>
public sealed record PreferencesRequest(
    string DisplayName,
    string PreferredLocale,
    string TimeZoneId);

/// <summary>
/// 密码变更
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
    IReadOnlyList<string> AllowedAppIds);

/// <summary>
/// 桌面入口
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
public sealed record DesktopCatalogItemDto(
    string Id,
    string Name,
    string Kind,
    string Category,
    string Icon,
    HarborWindowSize DefaultSize,
    HarborWindowSize MinSize,
    bool AlwaysAllowed,
    string? EntryUrl,
    string Description);

/// <summary>
/// 可见应用目录
/// </summary>
/// <param name="Items">应用列表</param>
public sealed record DesktopCatalogResponse(
    DesktopCatalogItemDto[] Items);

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
public sealed record DesktopMutationRequest(
    DesktopMutationDto[] Mutations);

/// <summary>
/// 存储变更结果
/// </summary>
/// <param name="Applied">处理条数</param>
/// <param name="UpdatedAtMs">更新毫秒时间戳</param>
public sealed record DesktopMutationResponse(
    int Applied,
    long UpdatedAtMs);

/// <summary>
/// 可授权软件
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
    string TimeZoneId);

/// <summary>
/// 系统账号和可授权软件
/// </summary>
/// <param name="Users">账号列表</param>
/// <param name="AssignableApps">可授权软件列表</param>
public sealed record AdminUsersResponse(
    AdminUserItemDto[] Users,
    AssignableAppOptionDto[] AssignableApps);

/// <summary>
/// 新建账号
/// </summary>
/// <param name="Username">登录名</param>
/// <param name="DisplayName">显示名称</param>
/// <param name="Password">账号密码</param>
/// <param name="LinuxUid">宿主用户编号</param>
/// <param name="IsAdmin">是否为管理员</param>
/// <param name="AllowSudo">是否允许提权</param>
/// <param name="GrantedAppIds">显式授权软件标识</param>
public sealed record CreateUserRequest(
    string Username,
    string DisplayName,
    string Password,
    uint? LinuxUid,
    bool IsAdmin,
    bool AllowSudo,
    string[] GrantedAppIds);

/// <summary>
/// 更新账号
/// </summary>
/// <param name="DisplayName">显示名称</param>
/// <param name="LinuxUid">宿主用户编号</param>
/// <param name="IsAdmin">是否为管理员</param>
/// <param name="AllowSudo">是否允许提权</param>
/// <param name="Status">账号状态</param>
/// <param name="GrantedAppIds">显式授权软件标识</param>
public sealed record UpdateUserRequest(
    string DisplayName,
    uint? LinuxUid,
    bool IsAdmin,
    bool AllowSudo,
    string Status,
    string[] GrantedAppIds);

/// <summary>
/// 管理员重置密码
/// </summary>
/// <param name="NewPassword">新密码</param>
public sealed record ResetPasswordRequest(
    string NewPassword);
