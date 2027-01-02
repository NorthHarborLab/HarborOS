using System.Text.Json.Serialization;

namespace MistyBerry.Storage.Server;

/// <summary>
/// 供应商配置与版本快照
/// </summary>
/// <param name="Name">显示名</param>
/// <param name="Kind">存储类型</param>
/// <param name="Key">供应商代码</param>
/// <param name="Endpoint">服务端点</param>
/// <param name="Region">签名区域</param>
/// <param name="Bucket">物理桶</param>
/// <param name="RootPath">本地根目录或远端前缀</param>
/// <param name="ForcePathStyle">路径式寻址</param>
/// <param name="AccessMode">访问模式</param>
/// <param name="SecretReference">凭据引用</param>
/// <param name="Enabled">启用状态</param>
/// <param name="Version">版本</param>
/// <param name="Id">标识</param>
/// <param name="CreatedAtMs">创建时间戳</param>
/// <param name="UpdatedAtMs">更新时间戳</param>
/// <param name="Owner">管理账号</param>
internal sealed record Provider(
    string Name,
    string Kind,
    string Key = "",
    string? Endpoint = null,
    string? Region = null,
    string? Bucket = null,
    string? RootPath = null,
    bool ForcePathStyle = true,
    string AccessMode = "private",
    string? SecretReference = null,
    bool Enabled = true,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    long Version = 0,
    string Id = "",
    long CreatedAtMs = 0,
    long UpdatedAtMs = 0,
    [property: JsonIgnore] long Owner = 0)
{
    /// <summary>
    /// 凭据引用是否就绪
    /// </summary>
    public bool CredentialsConfigured => !string.IsNullOrEmpty(SecretReference);

    /// <summary>
    /// 当前记录首次持久化的时间
    /// </summary>
    public DateTimeOffset CreatedAt => DateTimeOffset.FromUnixTimeMilliseconds(CreatedAtMs);

    /// <summary>
    /// 当前记录最近一次变更的时间
    /// </summary>
    public DateTimeOffset UpdatedAt => DateTimeOffset.FromUnixTimeMilliseconds(UpdatedAtMs);
}

/// <summary>
/// 可绑定的供应商
/// </summary>
/// <param name="Name">档案名</param>
/// <param name="Provider">供应商类型</param>
/// <param name="ProviderId">供应商标识</param>
internal sealed record Profile(
    string Name,
    string Provider,
    string ProviderId);

/// <summary>
/// 调用账号的有效对象权限
/// </summary>
/// <param name="AccessLevel">访问级别</param>
/// <param name="CanDelete">允许删除</param>
internal sealed record Access(
    string AccessLevel,
    bool CanDelete)
{
    /// <summary>
    /// 指示当前授权规则是否允许读取对象内容
    /// </summary>
    public bool CanRead => AccessLevel is "read" or "read-write";

    /// <summary>
    /// 指示当前授权规则是否允许写入对象内容
    /// </summary>
    public bool CanWrite => AccessLevel is "write" or "read-write";

    /// <summary>
    /// 是否只允许投递
    /// </summary>
    public bool WriteOnlyDropBox => AccessLevel == "write";
}

/// <summary>
/// 逻辑桶配置与调用方权限
/// </summary>
/// <param name="Name">显示名</param>
/// <param name="Key">逻辑桶代码</param>
/// <param name="Description">用途</param>
/// <param name="ProfileName">档案名</param>
/// <param name="ProviderId">供应商标识</param>
/// <param name="Provider">供应商类型</param>
/// <param name="MaxFileBytes">单文件上限</param>
/// <param name="DefaultGrantSeconds">默认授权秒数</param>
/// <param name="MaximumGrantSeconds">最大授权秒数</param>
/// <param name="DefaultAccess">默认访问级别</param>
/// <param name="AllowBackupTarget">备份开关</param>
/// <param name="Enabled">启用状态</param>
/// <param name="Version">版本</param>
/// <param name="Id">标识</param>
/// <param name="CreatedAtMs">创建时间戳</param>
/// <param name="UpdatedAtMs">更新时间戳</param>
/// <param name="PermissionCount">授权数量</param>
/// <param name="Owner">管理账号</param>
/// <param name="Rights">实际授权</param>
internal sealed record Bucket(
    string Name,
    string Key = "",
    string? Description = null,
    string ProfileName = "",
    string ProviderId = "",
    string Provider = "",
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    long MaxFileBytes = 268435456,
    int DefaultGrantSeconds = 300,
    int MaximumGrantSeconds = 3600,
    string DefaultAccess = "private",
    bool AllowBackupTarget = false,
    bool Enabled = true,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    long Version = 0,
    string Id = "",
    long CreatedAtMs = 0,
    long UpdatedAtMs = 0,
    int PermissionCount = 0,
    [property: JsonIgnore] long Owner = 0,
    [property: JsonIgnore] Access? Rights = null)
{
    /// <summary>
    /// 服务发现使用的存储类型
    /// </summary>
    public string ProviderKind => Provider;

    /// <summary>
    /// 当前记录首次持久化的时间
    /// </summary>
    public DateTimeOffset CreatedAt => DateTimeOffset.FromUnixTimeMilliseconds(CreatedAtMs);

    /// <summary>
    /// 当前记录最近一次变更的时间
    /// </summary>
    public DateTimeOffset UpdatedAt => DateTimeOffset.FromUnixTimeMilliseconds(UpdatedAtMs);

    /// <summary>
    /// 账号权限级别
    /// </summary>
    public string AccessLevel => Rights?.AccessLevel ?? "none";

    /// <summary>
    /// 指示当前授权规则是否允许读取对象内容
    /// </summary>
    public bool CanRead => Rights?.CanRead == true;

    /// <summary>
    /// 指示当前授权规则是否允许写入对象内容
    /// </summary>
    public bool CanWrite => Rights?.CanWrite == true;

    /// <summary>
    /// 指示当前授权规则是否允许删除对象
    /// </summary>
    public bool CanDelete => Rights?.CanDelete == true;

    /// <summary>
    /// 是否仅允许投递
    /// </summary>
    public bool WriteOnlyDropBox => Rights?.WriteOnlyDropBox == true;
}

/// <summary>
/// 单个账号的显式授权
/// </summary>
/// <param name="AccountId">账号标识</param>
/// <param name="AccessLevel">访问级别</param>
/// <param name="AllowDelete">允许删除</param>
/// <param name="Username">用户名</param>
/// <param name="DisplayName">显示名</param>
/// <param name="UpdatedAt">更新时间</param>
internal sealed record Rule(
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    long AccountId,
    string AccessLevel,
    bool AllowDelete = false,
    string? Username = null,
    string? DisplayName = null,
    DateTimeOffset UpdatedAt = default);

/// <summary>
/// 供对象存储授权规则引用的账号信息
/// </summary>
/// <param name="AccountId">账号标识</param>
/// <param name="Username">用户名</param>
/// <param name="DisplayName">显示名</param>
internal sealed record Account(
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    long AccountId,
    string Username,
    string DisplayName);

/// <summary>
/// 逻辑桶授权清单
/// </summary>
/// <param name="DefaultAccess">默认访问级别</param>
/// <param name="Rules">账号规则</param>
/// <param name="Version">版本</param>
/// <param name="BucketId">桶标识</param>
/// <param name="BucketKey">桶代码</param>
/// <param name="BucketName">桶名</param>
internal sealed record Permissions(
    string DefaultAccess,
    Rule[] Rules,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    long Version,
    string? BucketId = null,
    string? BucketKey = null,
    string? BucketName = null)
{
    /// <summary>
    /// 当前存储桶直接配置的授权规则数量
    /// </summary>
    public int RuleCount => Rules.Length;
}

/// <summary>
/// 后台清理策略
/// </summary>
/// <param name="SessionCleanupEnabled">清理开关</param>
/// <param name="ScheduleKind">调度类型</param>
/// <param name="IntervalSeconds">间隔秒数</param>
/// <param name="CronExpression">定时表达式</param>
/// <param name="TimeZoneId">时区</param>
/// <param name="Revision">修订号</param>
/// <param name="UpdatedAtUtc">更新时间</param>
internal sealed record Policy(
    bool SessionCleanupEnabled,
    string ScheduleKind,
    int IntervalSeconds,
    string? CronExpression,
    string TimeZoneId,
    string? Revision = null,
    DateTimeOffset UpdatedAtUtc = default);

/// <summary>
/// 远端读取缓存统计
/// </summary>
/// <param name="Enabled">是否启用</param>
/// <param name="BlobCount">对象数</param>
/// <param name="BlobBytes">占用字节</param>
/// <param name="MaxTotalBytes">总容量</param>
/// <param name="MaxSingleFileBytes">单个对象上限</param>
/// <param name="HitCount">命中数</param>
/// <param name="MissCount">未命中数</param>
internal sealed record CacheStatus(
    bool Enabled,
    int BlobCount,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    long BlobBytes,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    long MaxTotalBytes,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    long MaxSingleFileBytes,
    long HitCount,
    long MissCount);

/// <summary>
/// 缓存清理结果
/// </summary>
/// <param name="RemovedCount">移除数量</param>
/// <param name="FreedBytes">释放字节</param>
internal sealed record Cleared(
    int RemovedCount,
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    long FreedBytes);

/// <summary>
/// 向桌面报告对象存储后端的运行状态
/// </summary>
/// <param name="Status">状态</param>
/// <param name="Version">版本</param>
internal sealed record RuntimeStatus(
    string Status,
    string Version);

/// <summary>
/// 供应商连通性
/// </summary>
/// <param name="Succeeded">是否成功</param>
/// <param name="TestedAt">测试时间</param>
internal sealed record TestResult(
    bool Succeeded,
    DateTimeOffset TestedAt);

/// <summary>
/// 向调用方报告目标条目是否已经删除
/// </summary>
/// <param name="DeletedCount">删除数量</param>
internal sealed record Deleted(
    int DeletedCount);

/// <summary>
/// 分页查询结果
/// </summary>
/// <typeparam name="T">记录类型</typeparam>
/// <param name="Items">当前记录</param>
/// <param name="Total">记录总数</param>
/// <param name="PageSize">页容量</param>
/// <param name="Number">当前页</param>
internal sealed record Page<T>(
    T[] Items,
    int Total,
    int PageSize,
    [property: JsonPropertyName("page")] int Number);

/// <summary>
/// 文件操作请求
/// </summary>
/// <param name="Path">对象路径</param>
/// <param name="ParentId">父目录</param>
/// <param name="Name">名称</param>
/// <param name="Content">文本内容</param>
/// <param name="ContentBase64">上传内容</param>
/// <param name="Base64">编码数据</param>
/// <param name="RelativePath">相对路径</param>
/// <param name="FileName">文件名</param>
/// <param name="EntryId">对象标识</param>
/// <param name="SourcePath">来源路径</param>
/// <param name="TargetPath">目标路径</param>
/// <param name="NewName">新名称</param>
/// <param name="TargetName">目标名称</param>
/// <param name="TargetParentId">目标目录</param>
/// <param name="TargetBucketKey">目标桶</param>
/// <param name="Version">预期版本</param>
/// <param name="Paths">路径列表</param>
/// <param name="EntryIds">对象列表</param>
/// <param name="Recursive">递归开关</param>
/// <param name="Id">条目标识</param>
/// <param name="DataBase64">文件数据</param>
internal sealed record ObjectInput(
    string? Path = null,
    string? ParentId = null,
    string? Name = null,
    string? Content = null,
    string? ContentBase64 = null,
    string? Base64 = null,
    string? RelativePath = null,
    string? FileName = null,
    string? EntryId = null,
    string? SourcePath = null,
    string? TargetPath = null,
    string? NewName = null,
    string? TargetName = null,
    string? TargetParentId = null,
    string? TargetBucketKey = null,
    string? Version = null,
    string[]? Paths = null,
    string[]? EntryIds = null,
    bool Recursive = false,
    string? Id = null,
    string? DataBase64 = null);

/// <summary>
/// 桶内条目快照
/// </summary>
/// <param name="Path">对象路径</param>
/// <param name="BucketId">桶标识</param>
/// <param name="BucketKey">桶代码</param>
/// <param name="IsDirectory">是否目录</param>
/// <param name="SizeBytes">内容长度</param>
/// <param name="UpdatedAt">更新时间</param>
/// <param name="Version">对象版本</param>
internal sealed record Entry(
    string Path,
    string BucketId,
    string BucketKey,
    bool IsDirectory,
    long SizeBytes,
    DateTimeOffset UpdatedAt,
    string Version)
{
    /// <summary>
    /// 使用桶内相对路径作为稳定标识
    /// </summary>
    public string Id => Path;

    /// <summary>
    /// 直接父目录标识
    /// </summary>
    public string? ParentId => Path.Contains('/') ? Paths.Parent(Path) : null;

    /// <summary>
    /// 文件或目录名称
    /// </summary>
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>
    /// 区分桶内对象与目录的条目类型
    /// </summary>
    public string Kind => IsDirectory ? "folder" : "file";

    /// <summary>
    /// 文件内容类型
    /// </summary>
    public string? ContentType => IsDirectory ? null : "application/octet-stream";

    /// <summary>
    /// 对象内容占用的字节数
    /// </summary>
    public string? Size => IsDirectory ? null : SizeBytes.ToString();

    /// <summary>
    /// 对象当前的存储与处理状态
    /// </summary>
    public string Status => "ready";

    /// <summary>
    /// 存储提供的时间
    /// </summary>
    public DateTimeOffset CreatedAt => UpdatedAt;

    /// <summary>
    /// 来源提供的对象内容摘要, 缺失时为空
    /// </summary>
    public string? Sha256 => null;

    /// <summary>
    /// 外部管理来源
    /// </summary>
    public string? ManagedSource => null;

    /// <summary>
    /// 记录创建对象的账号, 来源未知时为空
    /// </summary>
    public string? CreatedByAccountId => null;
}

/// <summary>
/// 表示存储桶分层浏览中的单个目录节点
/// </summary>
/// <param name="Id">目录路径</param>
/// <param name="Name">目录名</param>
/// <param name="ParentId">上级路径</param>
/// <param name="HasChildren">可展开标识</param>
internal sealed record TreeNode(
    string Id,
    string Name,
    string? ParentId,
    bool HasChildren);

/// <summary>
/// 用于返回上级目录的路径导航信息
/// </summary>
/// <param name="Id">路径</param>
/// <param name="Name">名称</param>
internal sealed record Breadcrumb(
    string Id,
    string Name);

/// <summary>
/// 返回桶内指定路径下的一页浏览结果
/// </summary>
/// <param name="BucketKey">桶代码</param>
/// <param name="BucketName">显示名</param>
/// <param name="Access">权限</param>
/// <param name="Items">条目</param>
/// <param name="Total">总数</param>
/// <param name="Page">页码</param>
/// <param name="PageSize">页大小</param>
/// <param name="Breadcrumbs">导航路径</param>
internal sealed record EntryPage(
    string BucketKey,
    string BucketName,
    Access Access,
    Entry[] Items,
    int Total,
    int Page,
    int PageSize,
    Breadcrumb[] Breadcrumbs);

/// <summary>
/// 文本读取结果
/// </summary>
/// <param name="Id">路径</param>
/// <param name="Name">文件名</param>
/// <param name="Content">内容</param>
/// <param name="Version">版本</param>
/// <param name="Size">字节数</param>
/// <param name="CacheHit">缓存命中</param>
/// <param name="ContentType">内容类型</param>
internal sealed record TextFile(
    string Id,
    string Name,
    string Content,
    string Version,
    string Size,
    bool CacheHit,
    string ContentType = "text/plain")
{
    /// <summary>
    /// 从存储桶根目录定位目标对象的路径
    /// </summary>
    public string Path => Id;
}

/// <summary>
/// 临时签名凭据
/// </summary>
/// <param name="AccessKeyId">访问键</param>
/// <param name="SecretAccessKey">签名密钥</param>
/// <param name="AccessKey">访问键别名</param>
/// <param name="SecretKey">签名密钥别名</param>
internal sealed record Credentials(
    string? AccessKeyId,
    string? SecretAccessKey,
    string? AccessKey = null,
    string? SecretKey = null);

/// <summary>
/// 存储接口的编译期序列化元数据
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(Provider))]
[JsonSerializable(typeof(Bucket))]
[JsonSerializable(typeof(Page<Provider>))]
[JsonSerializable(typeof(Page<Bucket>))]
[JsonSerializable(typeof(Profile[]))]
[JsonSerializable(typeof(Account[]))]
[JsonSerializable(typeof(Permissions))]
[JsonSerializable(typeof(Policy))]
[JsonSerializable(typeof(CacheStatus))]
[JsonSerializable(typeof(Cleared))]
[JsonSerializable(typeof(RuntimeStatus))]
[JsonSerializable(typeof(TestResult))]
[JsonSerializable(typeof(Deleted))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(ObjectInput))]
[JsonSerializable(typeof(Entry))]
[JsonSerializable(typeof(TreeNode[]))]
[JsonSerializable(typeof(EntryPage))]
[JsonSerializable(typeof(TextFile))]
[JsonSerializable(typeof(Credentials))]
internal sealed partial class StorageJson : JsonSerializerContext;
