namespace MistyBerry.DataStudio;

/// <summary>
/// 表示一次数据工作台目标库连接所需的已解析连接参数, 密码仅在内存中短暂持有
/// </summary>
/// <param name="Engine">规范化引擎标识 sqlite, postgres, mysql 或 redis</param>
/// <param name="Host">网络数据库主机名或 IP 地址</param>
/// <param name="Port">网络数据库端口, 为空时使用引擎默认端口</param>
/// <param name="Database">目标数据库名称</param>
/// <param name="Username">登录用户名</param>
/// <param name="Password">从密钥库解析出的明文密码, 不得写入日志或响应</param>
/// <param name="SqliteFilePath">SQLite 数据库文件绝对路径</param>
/// <param name="RedisDatabase">Redis 逻辑库编号</param>
/// <param name="SslMode">传输加密模式 disable, prefer, require 或 verify-full</param>
/// <param name="ReadOnly">是否以只读方式打开连接并拒绝写入</param>
public sealed record DataStudioConnectionSettings(
    string Engine,
    string? Host,
    int? Port,
    string? Database,
    string? Username,
    string? Password,
    string? SqliteFilePath,
    int? RedisDatabase,
    string? SslMode,
    bool ReadOnly)
{
    /// <summary>
    /// 返回隐藏明文密码的连接参数文本, 防止调试日志泄露秘密
    /// </summary>
    /// <returns>不含密码的可读描述</returns>
    public override string ToString() =>
        $"{Engine}://{Username}@{Host}:{Port}/{Database ?? SqliteFilePath} readOnly={ReadOnly}";
}
