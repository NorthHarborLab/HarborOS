using System.Text.Json.Serialization;

namespace MistyBerry.HostBridge;

/// <summary>
/// 定义宿主机本机文件执行器支持的操作种类
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<HostFileOperationKind>))]
public enum HostFileOperationKind
{
    /// <summary>
    /// 表示查询常用位置与挂载分区
    /// </summary>
    Places,

    /// <summary>
    /// 表示分页列出目录直接子项
    /// </summary>
    List,

    /// <summary>
    /// 表示懒加载目录树子目录节点
    /// </summary>
    Tree,

    /// <summary>
    /// 表示读取单个文件或目录属性
    /// </summary>
    Properties,

    /// <summary>
    /// 表示递归统计目录体积与条目数量
    /// </summary>
    CalculateSize,

    /// <summary>
    /// 表示读取文本文件内容与语言识别元数据
    /// </summary>
    ReadContent,

    /// <summary>
    /// 表示带哈希乐观锁校验的原子文本写入
    /// </summary>
    WriteContent,

    /// <summary>
    /// 表示新建子目录
    /// </summary>
    CreateDirectory,

    /// <summary>
    /// 表示批量复制文件或目录
    /// </summary>
    Copy,

    /// <summary>
    /// 表示批量移动文件或目录
    /// </summary>
    Move,

    /// <summary>
    /// 表示同级重命名文件或目录
    /// </summary>
    Rename,

    /// <summary>
    /// 表示批量删除文件或目录
    /// </summary>
    Delete,

    /// <summary>
    /// 表示修改 POSIX 权限位或只读属性
    /// </summary>
    SetPermissions,

    /// <summary>
    /// 表示按受控字节区间分块读取普通文件的二进制内容
    /// </summary>
    ReadRange,

    /// <summary>
    /// 在指定偏移写入可续传的文件块
    /// </summary>
    WriteRange,
}

/// <summary>
/// 表示发送给宿主机文件执行器的统一文件操作请求
/// </summary>
public sealed record HostFileOperationRequest
{
    /// <summary>
    /// 获取或设置文件操作种类
    /// </summary>
    public required HostFileOperationKind Operation { get; init; }

    /// <summary>
    /// 获取或设置是否以已验证的 root Sudo 提权模式执行
    /// </summary>
    public bool Sudo { get; init; }

    /// <summary>
    /// 获取或设置目标路径或当前目录路径
    /// </summary>
    public string? Path { get; init; }

    /// <summary>
    /// 获取或设置父目录路径或目标目录路径
    /// </summary>
    public string? TargetDirectory { get; init; }

    /// <summary>
    /// 获取或设置新建目录名或重命名后的新名称
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// 获取或设置批量操作的源路径或待删除路径数组
    /// </summary>
    public string[]? Paths { get; init; }

    /// <summary>
    /// 获取或设置拷贝或移动时的同名冲突策略
    /// </summary>
    public string? ConflictPolicy { get; init; }

    /// <summary>
    /// 获取或设置是否显示以点开头的隐藏项
    /// </summary>
    public bool ShowHidden { get; init; }

    /// <summary>
    /// 获取或设置目录内名称过滤关键字
    /// </summary>
    public string? Search { get; init; }

    /// <summary>
    /// 获取或设置列表排序字段
    /// </summary>
    public string? SortBy { get; init; }

    /// <summary>
    /// 获取或设置列表排序方向
    /// </summary>
    public string? SortOrder { get; init; }

    /// <summary>
    /// 获取或设置分页页码
    /// </summary>
    public int Page { get; init; } = 1;

    /// <summary>
    /// 获取或设置分页每页条数
    /// </summary>
    public int PageSize { get; init; } = 50;

    /// <summary>
    /// 内核核验的账户主目录绝对路径, 普通模式必填
    /// </summary>
    public string? HomeDirectory { get; init; }

    /// <summary>
    /// 获取或设置单次文本预览最大读取字节数覆盖值
    /// </summary>
    public int? MaxPreviewBytes { get; init; }

    /// <summary>
    /// 获取或设置二进制区间读取的起始字节偏移量
    /// </summary>
    public long? RangeOffset { get; init; }

    /// <summary>
    /// 获取或设置二进制区间读取的单块最大字节数
    /// </summary>
    public int? RangeMaxBytes { get; init; }

    /// <summary>
    /// 获取或设置待写入的文本内容
    /// </summary>
    public string? Content { get; init; }

    /// <summary>
    /// 获取或设置乐观并发校验的期望原文件 SHA256 十六进制摘要
    /// </summary>
    public string? ExpectedSha256 { get; init; }

    /// <summary>
    /// 获取或设置写入文本时是否保留 UTF8 BOM 头
    /// </summary>
    public bool PreserveUtf8Bom { get; init; }

    /// <summary>
    /// 写入文件块的二进制数据
    /// </summary>
    public byte[]? Data { get; init; }

    /// <summary>
    /// 获取或设置待设置的九位 POSIX 权限掩码整数
    /// </summary>
    public int? UnixMode { get; init; }

    /// <summary>
    /// 获取或设置修改权限时是否递归应用到子目录与文件
    /// </summary>
    public bool Recursive { get; init; }
}

/// <summary>
/// 表示宿主机文件执行器返回的统一响应信封
/// </summary>
public sealed record HostFileOperationResponse
{
    /// <summary>
    /// 获取或设置操作种类
    /// </summary>
    public required HostFileOperationKind Operation { get; init; }

    /// <summary>
    /// 获取或设置常用位置与挂载卷结果
    /// </summary>
    public HostFilePlacesResult? Places { get; init; }

    /// <summary>
    /// 获取或设置目录分页列表结果
    /// </summary>
    public HostFileListResult? List { get; init; }

    /// <summary>
    /// 获取或设置目录树子节点数组结果
    /// </summary>
    public HostFileTreeNodeItem[]? Tree { get; init; }

    /// <summary>
    /// 获取或设置单个条目详细属性结果
    /// </summary>
    public HostFilePropertiesResult? Properties { get; init; }

    /// <summary>
    /// 获取或设置目录大小递归统计结果
    /// </summary>
    public HostFileSizeResult? Size { get; init; }

    /// <summary>
    /// 获取或设置文本文件读取与语言检测结果
    /// </summary>
    public HostFileContentResult? Content { get; init; }

    /// <summary>
    /// 获取或设置原子文本写入结果
    /// </summary>
    public HostFileWriteContentResult? WriteContent { get; init; }

    /// <summary>
    /// 获取或设置新建目录或重命名后的单个条目结果
    /// </summary>
    public HostFileEntryItem? Entry { get; init; }

    /// <summary>
    /// 获取或设置批量拷贝或移动结果
    /// </summary>
    public HostFileTransferResult? Transfer { get; init; }

    /// <summary>
    /// 获取或设置批量删除结果
    /// </summary>
    public HostFileDeleteResult? Delete { get; init; }

    /// <summary>
    /// 获取或设置权限修改结果
    /// </summary>
    public HostFileSetPermissionsResult? SetPermissions { get; init; }

    /// <summary>
    /// 获取或设置二进制文件区间读取结果
    /// </summary>
    public HostFileRangeResult? Range { get; init; }

    /// <summary>
    /// 分块写入进度
    /// </summary>
    public HostFileWriteRangeResult? WriteRange { get; init; }
}

/// <summary>
/// 表示宿主机常用位置快捷入口数据
/// </summary>
/// <param name="Id">位置标识</param>
/// <param name="Name">显示名称</param>
/// <param name="Path">绝对路径</param>
/// <param name="Icon">图标名称</param>
public sealed record HostFilePlaceItem(string Id, string Name, string Path, string Icon);

/// <summary>
/// 表示宿主机磁盘挂载分区容量快照
/// </summary>
/// <param name="Name">卷名称</param>
/// <param name="MountPath">挂载路径</param>
/// <param name="FileSystem">文件系统类型</param>
/// <param name="TotalBytes">总容量字节数</param>
/// <param name="FreeBytes">可用容量字节数</param>
/// <param name="UsedBytes">已用容量字节数</param>
public sealed record HostFileMountItem(
    string Name,
    string MountPath,
    string FileSystem,
    long TotalBytes,
    long FreeBytes,
    long UsedBytes);

/// <summary>
/// 表示宿主机常用位置, 挂载磁盘与有效路径拦截规则结果
/// </summary>
/// <param name="HostName">宿主机名称</param>
/// <param name="OperatingSystem">操作系统描述</param>
/// <param name="HomePath">有效主目录路径</param>
/// <param name="SupportsUnixMode">是否支持 POSIX 权限位</param>
/// <param name="BlockedReadPaths">生效的禁止读取前缀列表</param>
/// <param name="BlockedWritePaths">生效的禁止写入前缀列表</param>
/// <param name="Places">常用位置列表</param>
/// <param name="Mounts">挂载分区列表</param>
public sealed record HostFilePlacesResult(
    string HostName,
    string OperatingSystem,
    string HomePath,
    bool SupportsUnixMode,
    string[] BlockedReadPaths,
    string[] BlockedWritePaths,
    HostFilePlaceItem[] Places,
    HostFileMountItem[] Mounts);

/// <summary>
/// 表示目录路径面包屑节点数据
/// </summary>
/// <param name="Name">节点显示名</param>
/// <param name="Path">节点绝对路径</param>
public sealed record HostFileBreadcrumbItem(string Name, string Path);

/// <summary>
/// 表示宿主机单个文件, 目录或符号链接的元数据条目
/// </summary>
/// <param name="Path">规范化绝对路径</param>
/// <param name="ParentPath">父目录路径</param>
/// <param name="Name">条目名称</param>
/// <param name="Extension">小写扩展名</param>
/// <param name="EntryKind">条目类型 file directory 或 symlink</param>
/// <param name="SizeBytes">文件字节大小</param>
/// <param name="UnixMode">九位 POSIX 权限整数</param>
/// <param name="ModeText">十字符 POSIX 权限符号串</param>
/// <param name="ModeOctal">四位八进制权限串如 0644</param>
/// <param name="OwnerUid">所有者数字 UID</param>
/// <param name="GroupGid">所属组数字 GID</param>
/// <param name="OwnerName">所有者用户名</param>
/// <param name="GroupName">所属用户组名</param>
/// <param name="IsHidden">是否为隐藏项</param>
/// <param name="IsReadOnly">是否为只读属性</param>
/// <param name="Writable">当前执行身份与安全守卫下是否可写</param>
/// <param name="SymlinkTarget">符号链接指向路径</param>
/// <param name="ContentType">推断的 MIME 类型</param>
/// <param name="ModifiedAt">最后修改时间 UTC</param>
/// <param name="AccessedAt">最后访问时间 UTC</param>
public sealed record HostFileEntryItem(
    string Path,
    string ParentPath,
    string Name,
    string Extension,
    string EntryKind,
    long SizeBytes,
    int? UnixMode,
    string ModeText,
    string ModeOctal,
    int OwnerUid,
    int GroupGid,
    string OwnerName,
    string GroupName,
    bool IsHidden,
    bool IsReadOnly,
    bool Writable,
    string? SymlinkTarget,
    string ContentType,
    DateTimeOffset ModifiedAt,
    DateTimeOffset AccessedAt);

/// <summary>
/// 表示目录直接子项分页查询结果
/// </summary>
/// <param name="CurrentPath">当前目录规范化路径</param>
/// <param name="ParentPath">上级目录路径, 根目录时为空</param>
/// <param name="Writable">当前目录在当前执行身份下是否可写</param>
/// <param name="BlockedReason">路径命中保护边界时的不可写原因</param>
/// <param name="Breadcrumbs">路径面包屑列表</param>
/// <param name="Items">当前页条目数组</param>
/// <param name="Total">匹配总条数</param>
/// <param name="Page">当前页码</param>
/// <param name="PageSize">每页条数</param>
public sealed record HostFileListResult(
    string CurrentPath,
    string? ParentPath,
    bool Writable,
    string? BlockedReason,
    HostFileBreadcrumbItem[] Breadcrumbs,
    HostFileEntryItem[] Items,
    int Total,
    int Page,
    int PageSize);

/// <summary>
/// 表示左侧目录树懒加载的子目录节点数据
/// </summary>
/// <param name="Name">子目录名称</param>
/// <param name="Path">子目录绝对路径</param>
/// <param name="HasChildren">是否包含可见下级子目录</param>
/// <param name="IsHidden">是否为隐藏目录</param>
/// <param name="IsSymlink">是否为符号链接</param>
/// <param name="Writable">当前执行身份下是否可写</param>
public sealed record HostFileTreeNodeItem(
    string Name,
    string Path,
    bool HasChildren,
    bool IsHidden,
    bool IsSymlink,
    bool Writable);

/// <summary>
/// 表示单个文件或目录的详细属性读取结果
/// </summary>
/// <param name="Entry">条目元数据快照</param>
/// <param name="AccessedAt">最后访问时间 UTC</param>
/// <param name="BlockedWriteReason">路径被保护守卫拦截写入时的原因</param>
/// <param name="SupportsUnixMode">系统是否支持 POSIX 权限位修改</param>
/// <param name="DirectChildCount">目录直接子项数量</param>
public sealed record HostFilePropertiesResult(
    HostFileEntryItem Entry,
    DateTimeOffset AccessedAt,
    string? BlockedWriteReason,
    bool SupportsUnixMode,
    int DirectChildCount);

/// <summary>
/// 表示目录递归体积与子项统计结果
/// </summary>
/// <param name="Path">目标目录绝对路径</param>
/// <param name="TotalBytes">累计文件总字节数</param>
/// <param name="FileCount">累计文件数</param>
/// <param name="DirectoryCount">累计子目录数</param>
/// <param name="SkippedCount">因无权限或符号链接跳过的条目数</param>
/// <param name="CalculatedAt">统计完成时间 UTC</param>
public sealed record HostFileSizeResult(
    string Path,
    long TotalBytes,
    int FileCount,
    int DirectoryCount,
    int SkippedCount,
    DateTimeOffset CalculatedAt);

/// <summary>
/// 表示批量拷贝或移动的执行结果
/// </summary>
/// <param name="AffectedCount">成功处理的顶层条目数量</param>
/// <param name="TargetPaths">落地后的目标绝对路径列表</param>
public sealed record HostFileTransferResult(int AffectedCount, string[] TargetPaths);

/// <summary>
/// 表示批量删除的执行结果
/// </summary>
/// <param name="DeletedCount">实际删除的文件或目录数量</param>
public sealed record HostFileDeleteResult(int DeletedCount);

/// <summary>
/// 表示修改 POSIX 权限或只读标志的执行结果
/// </summary>
/// <param name="Path">目标绝对路径</param>
/// <param name="UpdatedCount">已更新的条目数量</param>
/// <param name="Entry">更新后的目标最新条目快照</param>
public sealed record HostFileSetPermissionsResult(
    string Path,
    int UpdatedCount,
    HostFileEntryItem Entry);

/// <summary>
/// 表示文本文件预览读取, 二进制检测, 语法语言识别与乐观锁摘要结果
/// </summary>
/// <param name="Path">文件规范化绝对路径</param>
/// <param name="Name">文件名</param>
/// <param name="Extension">小写扩展名</param>
/// <param name="Language">识别出的语法高亮语言标识</param>
/// <param name="SizeBytes">磁盘文件总字节大小</param>
/// <param name="Truncated">内容是否因超过预览上限而被截断</param>
/// <param name="IsBinary">是否被判定为二进制或非有效 UTF8 文件</param>
/// <param name="Editable">是否满足非二进制, 未截断且体积不超过在线编辑上限</param>
/// <param name="Writable">当前执行身份与安全守卫下该文件是否可直接写入</param>
/// <param name="HasUtf8Bom">原始文件是否携带 UTF8 BOM 字节序标记</param>
/// <param name="UnixMode">九位 POSIX 权限整数</param>
/// <param name="ModeOctal">八进制权限字符串如 0644</param>
/// <param name="OwnerName">文件所有者名称</param>
/// <param name="GroupName">文件所属组名称</param>
/// <param name="ModifiedAt">最后修改时间 UTC</param>
/// <param name="Sha256">可编辑完整文本文件的小写十六进制 SHA256 摘要</param>
/// <param name="Content">解码后的 UTF8 文本内容, 二进制文件时为空</param>
public sealed record HostFileContentResult(
    string Path,
    string Name,
    string Extension,
    string Language,
    long SizeBytes,
    bool Truncated,
    bool IsBinary,
    bool Editable,
    bool Writable,
    bool HasUtf8Bom,
    int? UnixMode,
    string ModeOctal,
    string OwnerName,
    string GroupName,
    DateTimeOffset ModifiedAt,
    string? Sha256,
    string? Content);

/// <summary>
/// 表示原子写入文本文件后的最新元数据与新哈希摘要结果
/// </summary>
/// <param name="Path">写入后的文件规范化绝对路径</param>
/// <param name="SizeBytes">写入后的文件总字节数</param>
/// <param name="Sha256">写入后文件的最新小写十六进制 SHA256 摘要</param>
/// <param name="ModeOctal">保留或应用的八进制权限字符串</param>
/// <param name="OwnerName">所有者用户名</param>
/// <param name="GroupName">所属组名称</param>
/// <param name="ModifiedAt">最新修改时间 UTC</param>
/// <param name="Entry">写入后的完整条目元数据快照</param>
public sealed record HostFileWriteContentResult(
    string Path,
    long SizeBytes,
    string Sha256,
    string ModeOctal,
    string OwnerName,
    string GroupName,
    DateTimeOffset ModifiedAt,
    HostFileEntryItem Entry);

/// <summary>
/// 表示受控二进制文件区间读取的元数据与原始字节分块结果
/// </summary>
/// <param name="Path">文件规范化绝对路径</param>
/// <param name="Name">文件名称</param>
/// <param name="Extension">小写文件扩展名</param>
/// <param name="ContentType">推断的 MIME 媒体类型</param>
/// <param name="TotalBytes">磁盘文件当前总字节长度</param>
/// <param name="Offset">本次读取的起始字节偏移量</param>
/// <param name="BytesRead">本次实际读取的字节数量</param>
/// <param name="EndOfFile">本次分块末尾是否已到达文件结尾</param>
/// <param name="ModifiedAt">文件最后修改时间 UTC</param>
/// <param name="Data">本次读取到的二进制字节切片</param>
public sealed record HostFileRangeResult(
    string Path,
    string Name,
    string Extension,
    string ContentType,
    long TotalBytes,
    long Offset,
    int BytesRead,
    bool EndOfFile,
    DateTimeOffset ModifiedAt,
    byte[] Data);

/// <summary>
/// 表示分块写入后的进度
/// </summary>
/// <param name="Path">目标文件路径</param>
/// <param name="NextOffset">下一块偏移</param>
/// <param name="TotalBytes">当前文件总长度</param>
public sealed record HostFileWriteRangeResult(string Path, long NextOffset, long TotalBytes);
