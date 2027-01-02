using System.Text.Json.Serialization;

namespace MistyBerry.DataStudio;

/// <summary>
/// 可持久化的连接档案
/// </summary>
/// <param name="Id">档案标识</param>
/// <param name="Name">显示名称</param>
/// <param name="Engine">引擎名</param>
/// <param name="Host">主机地址</param>
/// <param name="Port">服务端口</param>
/// <param name="Database">数据库名称</param>
/// <param name="Username">登录用户</param>
/// <param name="PasswordSecretReference">系统密钥引用</param>
/// <param name="SqliteFilePath">对应桌面契约的文件授权令牌, 不接受本机路径</param>
/// <param name="RedisDatabase">逻辑库序号</param>
/// <param name="SslMode">传输加密模式</param>
/// <param name="ReadOnly">是否只读</param>
/// <param name="Version">乐观锁版本</param>
/// <param name="CreatedAt">创建时间</param>
/// <param name="UpdatedAt">更新时间</param>
/// <param name="GroupName">连接分组名称</param>
/// <param name="EnvColor">环境警示色标识 none, dev, staging 或 prod</param>
internal sealed record Profile(
    string Id,
    string Name,
    string Engine,
    string? Host,
    int? Port,
    string? Database,
    string? Username,
    string? PasswordSecretReference,
    string? SqliteFilePath,
    int? RedisDatabase,
    string? SslMode,
    bool ReadOnly,
    int Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? GroupName = null,
    string? EnvColor = null);

/// <summary>
/// 创建或修改连接的临时请求
/// </summary>
/// <param name="Name">显示名称</param>
/// <param name="Engine">引擎名</param>
/// <param name="Host">主机地址</param>
/// <param name="Port">服务端口</param>
/// <param name="Database">数据库名称</param>
/// <param name="Username">登录用户</param>
/// <param name="PasswordSecretReference">系统密钥引用</param>
/// <param name="SqliteFilePath">对应桌面契约的文件授权令牌, 不接受本机路径</param>
/// <param name="RedisDatabase">逻辑库序号</param>
/// <param name="SslMode">传输加密模式</param>
/// <param name="ReadOnly">是否只读</param>
/// <param name="Version">乐观锁版本</param>
/// <param name="Password">仅用于转存至系统密钥库的口令</param>
/// <param name="GroupName">连接分组名称</param>
/// <param name="EnvColor">环境警示色标识 none, dev, staging 或 prod</param>
internal sealed record ProfileInput(
    string Name,
    string Engine,
    string? Host = null,
    int? Port = null,
    string? Database = null,
    string? Username = null,
    string? PasswordSecretReference = null,
    string? SqliteFilePath = null,
    int? RedisDatabase = null,
    string? SslMode = null,
    bool ReadOnly = true,
    int? Version = null,
    string? Password = null,
    string? GroupName = null,
    string? EnvColor = null)
{
    /// <summary>
    /// 仅显示引擎类型, 防止日志包含凭据
    /// </summary>
    /// <returns>引擎类型</returns>
    public override string ToString() => Engine;
}

/// <summary>
/// 当前账号的档案清单
/// </summary>
/// <param name="Items">连接列表</param>
/// <param name="Total">连接数</param>
internal sealed record ProfileList(
    Profile[] Items,
    int Total);

/// <summary>
/// 向调用方报告目标条目是否已经删除
/// </summary>
/// <param name="Deleted">是否删除成功</param>
internal sealed record DeleteResult(
    bool Deleted);

/// <summary>
/// 供桌面探测后端可用性的状态快照
/// </summary>
/// <param name="Status">运行状态</param>
/// <param name="Version">乐观锁版本</param>
internal sealed record RuntimeStatus(
    string Status,
    string Version);

/// <summary>
/// 对象浏览请求
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">对应桌面契约的文件授权令牌, 不接受本机路径</param>
/// <param name="Schema">对象命名空间</param>
/// <param name="Table">目标表</param>
internal sealed record ObjectInput(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Schema = null,
    string? Table = null);

/// <summary>
/// 筛选与分页请求
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">对应桌面契约的文件授权令牌, 不接受本机路径</param>
/// <param name="Schema">对象命名空间</param>
/// <param name="Table">目标表</param>
/// <param name="Page">页码</param>
/// <param name="PageSize">分页大小</param>
/// <param name="SortColumn">排序列</param>
/// <param name="SortOrder">排序方向</param>
/// <param name="FilterColumn">筛选列</param>
/// <param name="FilterOperator">筛选方式</param>
/// <param name="FilterValue">筛选值</param>
/// <param name="TimeoutSeconds">超时秒数</param>
internal sealed record PageInput(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string? Schema = null,
    string Table = "",
    int Page = 1,
    int PageSize = 50,
    string? SortColumn = null,
    string? SortOrder = null,
    string? FilterColumn = null,
    string? FilterOperator = null,
    string? FilterValue = null,
    int TimeoutSeconds = 30);

/// <summary>
/// 执行 SQL 的请求
/// </summary>
/// <param name="ConnectionId">连接标识</param>
/// <param name="SqliteFilePath">对应桌面契约的文件授权令牌, 不接受本机路径</param>
/// <param name="Sql">查询文本</param>
/// <param name="MaxRows">结果行数上限</param>
/// <param name="TimeoutSeconds">超时秒数</param>
/// <param name="ConfirmWrite">用户是否已确认写入</param>
internal sealed record SqlInput(
    string? ConnectionId = null,
    string? SqliteFilePath = null,
    string Sql = "",
    int MaxRows = 500,
    int TimeoutSeconds = 30,
    bool ConfirmWrite = false);

/// <summary>
/// 文件授权请求
/// </summary>
/// <param name="GrantToken">系统文件授权令牌</param>
internal sealed record GrantInput(
    string GrantToken);

/// <summary>
/// 待编辑的脚本文本
/// </summary>
/// <param name="Text">脚本内容</param>
internal sealed record ScriptContent(
    string Text);

/// <summary>
/// 授权文件预览
/// </summary>
/// <param name="FilePath">文件授权令牌</param>
/// <param name="FileName">文件名</param>
/// <param name="SizeBytes">文件字节数</param>
/// <param name="WritableByProcess">授权是否允许写入</param>
/// <param name="ExistingConnectionId">已有连接标识</param>
/// <param name="Tables">对象预览</param>
internal sealed record Inspection(
    string FilePath,
    string FileName,
    long SizeBytes,
    bool WritableByProcess,
    string? ExistingConnectionId,
    DataStudioObjectItem[] Tables);

/// <summary>
/// 游标扫描请求
/// </summary>
/// <param name="Cursor">扫描游标</param>
/// <param name="Pattern">匹配模式</param>
/// <param name="Count">扫描数量提示</param>
internal sealed record ScanInput(
    string? Cursor = null,
    string? Pattern = null,
    int Count = 200);

/// <summary>
/// 按键名操作的请求
/// </summary>
/// <param name="Key">键名</param>
/// <param name="ConfirmWrite">用户是否已确认写入</param>
internal sealed record KeyInput(
    string Key = "",
    bool ConfirmWrite = false);

/// <summary>
/// 替换键内容的请求
/// </summary>
/// <param name="Key">键名</param>
/// <param name="KeyType">键类型</param>
/// <param name="StringValue">字符串值</param>
/// <param name="Entries">集合内容</param>
/// <param name="TtlSeconds">过期秒数</param>
/// <param name="ConfirmWrite">用户是否已确认写入</param>
internal sealed record SaveInput(
    string Key = "",
    string KeyType = "string",
    string? StringValue = null,
    RedisKeyEntry[]? Entries = null,
    long? TtlSeconds = null,
    bool ConfirmWrite = false);

/// <summary>
/// 返回本次键值写入操作的处理结果
/// </summary>
/// <param name="Saved">是否保存成功</param>
/// <param name="Key">键名</param>
internal sealed record SaveResult(
    bool Saved,
    string Key);

/// <summary>
/// 控制台命令请求
/// </summary>
/// <param name="CommandLine">命令文本</param>
/// <param name="ConfirmWrite">用户是否已确认写入</param>
internal sealed record CommandInput(
    string CommandLine = "",
    bool ConfirmWrite = false);

/// <summary>
/// 为请求, 档案与结果单元格在编译期生成 JSON 契约
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Profile))]
[JsonSerializable(typeof(ProfileInput))]
[JsonSerializable(typeof(ProfileList))]
[JsonSerializable(typeof(DeleteResult))]
[JsonSerializable(typeof(RuntimeStatus))]
[JsonSerializable(typeof(ObjectInput))]
[JsonSerializable(typeof(PageInput))]
[JsonSerializable(typeof(SqlInput))]
[JsonSerializable(typeof(GrantInput))]
[JsonSerializable(typeof(ScriptContent))]
[JsonSerializable(typeof(Inspection))]
[JsonSerializable(typeof(ScanInput))]
[JsonSerializable(typeof(KeyInput))]
[JsonSerializable(typeof(SaveInput))]
[JsonSerializable(typeof(SaveResult))]
[JsonSerializable(typeof(CommandInput))]
[JsonSerializable(typeof(DataStudioTestResult))]
[JsonSerializable(typeof(DataStudioObjectList))]
[JsonSerializable(typeof(DataStudioTableDescription))]
[JsonSerializable(typeof(DataStudioTablePage))]
[JsonSerializable(typeof(DataStudioExecutionResult))]
[JsonSerializable(typeof(RedisKeyScanResult))]
[JsonSerializable(typeof(RedisKeyValue))]
[JsonSerializable(typeof(RedisCommandResult))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(string?[][]))]
[JsonSerializable(typeof(object?[][]))]
[JsonSerializable(typeof(System.Text.Json.JsonElement))]
[JsonSerializable(typeof(Dictionary<string, System.Text.Json.JsonElement>))]
[JsonSerializable(typeof(Dictionary<string, System.Text.Json.JsonElement>[]))]
internal partial class DbJson : JsonSerializerContext;
