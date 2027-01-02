using MistyBerry.AppSdk;
using MistyBerry.HostBridge;

namespace MistyBerry.Kernel.Contracts;

/// <summary>
/// 描述已安装 .mbpkg 软件包及其按需唤醒后端运行时状态, 系统能力授权与 APT 依赖快照 DTO
/// </summary>
/// <param name="AppId">应用稳定标识</param>
/// <param name="Name">当前语言下的应用名称</param>
/// <param name="Description">当前语言下的应用简介</param>
/// <param name="ActiveVersion">当前激活版本号</param>
/// <param name="InstalledVersions">本地保留的历史与当前版本列表</param>
/// <param name="Icon">应用图标标识</param>
/// <param name="Enabled">是否启用</param>
/// <param name="HasBackend">是否包含按需唤醒后端服务</param>
/// <param name="RuntimeState">运行状态 (static, stopped, running)</param>
/// <param name="Pid">运行中后端进程 PID (休眠时为 null)</param>
/// <param name="ActiveRequests">当前正在处理的并发请求数</param>
/// <param name="IdleTimeoutSeconds">配置的无请求自动休眠秒数</param>
/// <param name="LastActiveAtMs">最近一次请求活跃时间戳</param>
/// <param name="PublisherKeyId">发布者公钥 16 位指纹</param>
/// <param name="PublisherName">受信任发布者名称</param>
/// <param name="RequestedCapabilities">manifest.json 声明申请的能力列表</param>
/// <param name="GrantedCapabilities">管理员当前批准的能力列表</param>
/// <param name="AptDependencies">声明的系统 APT 软件包及当前满足状态列表</param>
/// <param name="InstalledAtMs">首次安装时间戳</param>
/// <param name="UpdatedAtMs">最近更新时间戳</param>
/// <param name="Widgets">小组件列表</param>
/// <param name="FileHandlers">文件处理器列表</param>
/// <param name="AptInstallLog">安装日志</param>
/// <param name="IsSystemPackage">是否为系统内置 T0 基础软件包</param>
/// <param name="CanUninstall">是否允许卸载</param>
/// <param name="FactoryVersion">系统基础软件包的出厂基线版本</param>
public sealed record InstalledAppDto(
    string AppId,
    string Name,
    string Description,
    string ActiveVersion,
    string[] InstalledVersions,
    string Icon,
    bool Enabled,
    bool HasBackend,
    string RuntimeState,
    int? Pid,
    int ActiveRequests,
    int IdleTimeoutSeconds,
    long? LastActiveAtMs,
    string PublisherKeyId,
    string PublisherName,
    string[] RequestedCapabilities,
    string[] GrantedCapabilities,
    HostAptDependencyStatus[] AptDependencies,
    long InstalledAtMs,
    long UpdatedAtMs,
    MistyBerryWidgetDefinition[] Widgets,
    MistyBerryFileHandlerDefinition[] FileHandlers,
    string? AptInstallLog = null,
    bool IsSystemPackage = false,
    bool CanUninstall = true,
    string? FactoryVersion = null);

/// <summary>
/// 描述离线软件源目录中可供一键安装的预置或已放入 .mbpkg 包条目
/// </summary>
/// <param name="PackageFileName">.mbpkg 文件名</param>
/// <param name="AppId">应用唯一标识</param>
/// <param name="Name">当前语言名称</param>
/// <param name="Description">当前语言描述</param>
/// <param name="Version">软件包版本</param>
/// <param name="Icon">图标标识</param>
/// <param name="HasBackend">是否含后端进程</param>
/// <param name="PublisherKeyId">签名公钥指纹</param>
/// <param name="SignatureTrusted">当前签名公钥是否受信任</param>
/// <param name="Capabilities">申请的系统 SDK 能力列表</param>
/// <param name="AptDependencies">宿主机 APT 依赖及当前版本满足状态列表</param>
/// <param name="InstalledVersion">若已安装则为当前激活版本号</param>
/// <param name="SourceId">软件源标识</param>
/// <param name="SourceName">软件源名称</param>
/// <param name="DownloadUrl">下载地址</param>
/// <param name="SizeBytes">软件包字节数</param>
/// <param name="Sha256">文件摘要</param>
/// <param name="Widgets">小组件列表</param>
/// <param name="FileHandlers">文件处理器列表</param>
/// <param name="IsSystemPackage">是否为系统基础软件包更新包</param>
/// <param name="IconUrl">同源仓库图标地址, 缺失时使用清单图标</param>
/// <param name="SignatureVerified">该版本归档是否已由本机验签, 仅信任发布者不代表已经验签</param>
public sealed record StoreCatalogPackageDto(
    string PackageFileName,
    string AppId,
    string Name,
    string Description,
    string Version,
    string Icon,
    bool HasBackend,
    string PublisherKeyId,
    bool SignatureTrusted,
    string[] Capabilities,
    HostAptDependencyStatus[] AptDependencies,
    string? InstalledVersion,
    string SourceId,
    string SourceName,
    string? DownloadUrl,
    long SizeBytes,
    string? Sha256,
    MistyBerryWidgetDefinition[] Widgets,
    MistyBerryFileHandlerDefinition[] FileHandlers,
    bool IsSystemPackage = false,
    string? IconUrl = null,
    bool SignatureVerified = false);

/// <summary>
/// 描述受信任的 .mbpkg 发布者 ECDSA P-256 公钥记录 DTO
/// </summary>
/// <param name="KeyId">16 位十六进制公钥指纹</param>
/// <param name="Name">发布者显示名称</param>
/// <param name="PublicKeyPem">ECDSA P-256 公钥 PEM 文本</param>
/// <param name="IsBuiltin">是否为本机内置开发者密钥</param>
/// <param name="CreatedAtMs">添加时间戳</param>
public sealed record TrustedPublisherDto(
    string KeyId,
    string Name,
    string PublicKeyPem,
    bool IsBuiltin,
    long CreatedAtMs);

/// <summary>
/// 描述软件中心首页聚合快照响应
/// </summary>
/// <param name="Installed">已安装软件包列表</param>
/// <param name="Catalog">本地软件源目录可用安装包列表</param>
/// <param name="Publishers">受信任发布者公钥列表</param>
/// <param name="Sources">软件源列表</param>
public sealed record AppStoreOverviewResponse(
    InstalledAppDto[] Installed,
    StoreCatalogPackageDto[] Catalog,
    TrustedPublisherDto[] Publishers,
    PackageSourceDto[] Sources);

/// <summary>
/// 描述安装前对本地上传 .mbpkg 执行签名与宿主机 APT 依赖预检请求
/// </summary>
/// <param name="ContentBase64">.mbpkg 归档 Base64 编码</param>
public sealed record MbpkgPreflightInput(
    string ContentBase64);

/// <summary>
/// 描述 .mbpkg 安装前签名, 能力清单与宿主机 APT 依赖版本预检结果
/// </summary>
/// <param name="AppId">应用唯一标识</param>
/// <param name="Name">本地化应用名称</param>
/// <param name="Description">本地化应用说明</param>
/// <param name="Version">版本号</param>
/// <param name="PublisherKeyId">签名公钥指纹</param>
/// <param name="SignatureTrusted">签名是否通过受信任发布者校验</param>
/// <param name="Capabilities">申请的系统能力列表</param>
/// <param name="AptDependencies">宿主机 APT 依赖满足详情列表</param>
/// <param name="AllAptSatisfied">全部 APT 依赖是否已在宿主机满足</param>
/// <param name="IsSystemPackage">是否为系统基础软件包更新包</param>
/// <param name="InstalledVersion">当前已安装或出厂基线版本</param>
public sealed record MbpkgPreflightResponse(
    string AppId,
    string Name,
    string Description,
    string Version,
    string PublisherKeyId,
    bool SignatureTrusted,
    string[] Capabilities,
    HostAptDependencyStatus[] AptDependencies,
    bool AllAptSatisfied,
    bool IsSystemPackage = false,
    string? InstalledVersion = null);

/// <summary>
/// 描述通过 Base64 上传并安装 .mbpkg 归档请求
/// </summary>
/// <param name="FileName">原始 .mbpkg 文件名</param>
/// <param name="ContentBase64">归档字节 Base64 文本</param>
/// <param name="GrantedCapabilities">安装时批准授予的系统 SDK 能力列表</param>
/// <param name="AutoInstallAptDependencies">当宿主机缺少所需 APT 依赖或版本偏低时是否自动执行 APT 安装升级</param>
/// <param name="AllowDowngrade">用户已确认按此归档回退版本</param>
/// <param name="ExpectedUpdatedAtMs">审阅时软件更新时间, 零表示预期未安装</param>
public sealed record InstallMbpkgUploadInput(
    string FileName,
    string ContentBase64,
    string[] GrantedCapabilities,
    bool AutoInstallAptDependencies = true,
    bool AllowDowngrade = false,
    long? ExpectedUpdatedAtMs = null);

/// <summary>
/// 描述从软件源目录一键安装指定 .mbpkg 文件请求
/// </summary>
/// <param name="PackageFileName">软件源目录中的 .mbpkg 文件名</param>
/// <param name="GrantedCapabilities">安装时批准授予的系统 SDK 能力列表</param>
/// <param name="AutoInstallAptDependencies">当宿主机缺少所需 APT 依赖或版本偏低时是否自动执行 APT 安装升级</param>
/// <param name="AllowDowngrade">用户已确认按此归档回退版本</param>
/// <param name="ExpectedUpdatedAtMs">审阅时软件更新时间, 零表示预期未安装</param>
public sealed record InstallCatalogMbpkgInput(
    string PackageFileName,
    string[] GrantedCapabilities,
    bool AutoInstallAptDependencies = true,
    bool AllowDowngrade = false,
    long? ExpectedUpdatedAtMs = null);

/// <summary>
/// 描述更新已安装软件的启用状态与系统 SDK 能力开关请求
/// </summary>
/// <param name="Enabled">是否启用该软件</param>
/// <param name="GrantedCapabilities">最新批准的能力列表</param>
public sealed record UpdateInstalledAppInput(
    bool Enabled,
    string[] GrantedCapabilities);

/// <summary>
/// 描述控制已安装软件后端进程运行状态请求
/// </summary>
/// <param name="Action">控制动作 (wake, stop, restart)</param>
public sealed record AppRuntimeActionInput(
    string Action);

/// <summary>
/// 描述新增受信任发布者公钥请求
/// </summary>
/// <param name="Name">发布者名称</param>
/// <param name="PublicKeyPem">ECDSA P-256 公钥 PEM</param>
public sealed record TrustPublisherInput(
    string Name,
    string PublicKeyPem);

/// <summary>
/// 软件源配置和同步状态
/// </summary>
/// <param name="Id">软件源标识</param>
/// <param name="Name">软件源名称</param>
/// <param name="Kind">软件源类型</param>
/// <param name="Url">软件源地址</param>
/// <param name="Enabled">是否启用</param>
/// <param name="IsBuiltin">是否内置</param>
/// <param name="LastSyncedAtMs">最近同步时间</param>
/// <param name="LastError">最近错误码</param>
/// <param name="PackageCount">软件包数量</param>
/// <param name="CreatedAtMs">创建时间</param>
/// <param name="UpdatedAtMs">更新时间</param>
/// <param name="IndexKeyId">管理员指定的索引签名密钥</param>
/// <param name="IndexVerified">缓存的索引签名当前是否有效</param>
/// <param name="IndexExpiresAtMs">索引过期时间</param>
public sealed record PackageSourceDto(
    string Id,
    string Name,
    string Kind,
    string Url,
    bool Enabled,
    bool IsBuiltin,
    long? LastSyncedAtMs,
    string? LastError,
    int PackageCount,
    long CreatedAtMs,
    long UpdatedAtMs,
    string? IndexKeyId = null,
    bool IndexVerified = false,
    long? IndexExpiresAtMs = null);

/// <summary>
/// 新增或更新软件源的请求
/// </summary>
/// <param name="Name">软件源名称</param>
/// <param name="Kind">软件源类型</param>
/// <param name="Url">软件源地址</param>
/// <param name="Enabled">是否启用</param>
/// <param name="IndexKeyId">管理员指定的索引签名密钥</param>
public sealed record UpsertPackageSourceInput(
    string Name,
    string Kind,
    string Url,
    bool Enabled,
    string? IndexKeyId = null);

/// <summary>
/// 仓库索引中的软件包元数据
/// </summary>
/// <param name="AppId">应用标识</param>
/// <param name="Name">名称</param>
/// <param name="Description">描述</param>
/// <param name="Version">版本</param>
/// <param name="Icon">图标</param>
/// <param name="HasBackend">是否包含后端</param>
/// <param name="FileName">文件名</param>
/// <param name="DownloadUrl">下载地址</param>
/// <param name="SizeBytes">软件包字节数</param>
/// <param name="Sha256">文件摘要</param>
/// <param name="PublisherKeyId">发布者密钥标识</param>
/// <param name="Capabilities">请求能力</param>
/// <param name="AptDependencies">系统依赖</param>
/// <param name="Widgets">小组件列表</param>
/// <param name="FileHandlers">文件处理器列表</param>
/// <param name="Locales">多语言文本</param>
/// <param name="Category">分类</param>
/// <param name="IconUrl">图标地址, 相对路径以索引所在目录为基准</param>
public sealed record MistyBerryRepositoryPackageItemDto(
    string AppId,
    string Name,
    string Description,
    string Version,
    string Icon,
    bool HasBackend,
    string FileName,
    string? DownloadUrl,
    long SizeBytes,
    string? Sha256,
    string PublisherKeyId,
    string[] Capabilities,
    MistyBerryAptDependency[] AptDependencies,
    MistyBerryWidgetDefinition[] Widgets,
    MistyBerryFileHandlerDefinition[] FileHandlers,
    IReadOnlyDictionary<string, MistyBerryPackageLocalizedText>? Locales,
    string? Category,
    string? IconUrl = null);

/// <summary>
/// 软件仓库索引
/// </summary>
/// <param name="SchemaVersion">格式版本</param>
/// <param name="Name">仓库名称</param>
/// <param name="Description">仓库说明</param>
/// <param name="UpdatedAtMs">更新时间</param>
/// <param name="Packages">软件包列表</param>
/// <param name="ExpiresAtMs">索引有效期截止时间</param>
/// <param name="EntityTag">内核保存的 HTTP 实体标签</param>
/// <param name="IndexDigest">内核计算的原始索引摘要</param>
public sealed record MistyBerryRepositoryIndexDto(
    int SchemaVersion,
    string Name,
    string Description,
    long UpdatedAtMs,
    MistyBerryRepositoryPackageItemDto[] Packages,
    long? ExpiresAtMs = null,
    string? EntityTag = null,
    string? IndexDigest = null);

/// <summary>
/// 按软件源安装指定版本
/// </summary>
/// <param name="SourceId">软件源标识</param>
/// <param name="AppId">应用标识</param>
/// <param name="Version">版本</param>
/// <param name="GrantedCapabilities">批准能力</param>
/// <param name="AutoInstallAptDependencies">是否自动补齐系统依赖</param>
/// <param name="PublisherKeyId">选中版本的发布者, 防止刷新后切换到另一发布者</param>
/// <param name="Sha256">选中归档的摘要, 用于拒绝已变更的版本</param>
/// <param name="AllowDowngrade">用户已确认回退版本</param>
/// <param name="ExpectedUpdatedAtMs">审阅时软件更新时间, 零表示预期未安装</param>
public sealed record InstallSourcePackageInput(
    string SourceId,
    string AppId,
    string Version,
    string[] GrantedCapabilities,
    bool AutoInstallAptDependencies = true,
    string? PublisherKeyId = null,
    string? Sha256 = null,
    bool AllowDowngrade = false,
    long? ExpectedUpdatedAtMs = null);

/// <summary>
/// 单个归档已持久化的传输进度
/// </summary>
/// <param name="DownloadedBytes">已保存字节数</param>
/// <param name="TotalBytes">预期字节数</param>
/// <param name="Complete">已通过摘要校验</param>
public sealed record SourceDownloadDto(long DownloadedBytes, long TotalBytes, bool Complete);
