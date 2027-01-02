namespace MistyBerry.DataStudio;

/// <summary>
/// 表示 Redis 键扫描结果中的单个键
/// </summary>
/// <param name="Key">键名</param>
/// <param name="KeyType">键类型 string, hash, list, set, zset, stream 或 none</param>
/// <param name="TtlSeconds">剩余过期秒数, 永不过期时为空</param>
public sealed record RedisKeyItem(
    string Key,
    string KeyType,
    long? TtlSeconds);

/// <summary>
/// 表示一次 SCAN 游标扫描结果
/// </summary>
/// <param name="Cursor">下一次扫描游标, 0 表示扫描结束</param>
/// <param name="ServerInfoSummary">服务端版本, 模式与内存摘要</param>
/// <param name="DbSize">当前逻辑库键总数</param>
/// <param name="Items">本批次扫描到的键</param>
public sealed record RedisKeyScanResult(
    string Cursor,
    string ServerInfoSummary,
    long DbSize,
    RedisKeyItem[] Items);

/// <summary>
/// 表示集合型 Redis 键中的单个成员
/// </summary>
/// <param name="Field">hash 字段名或 stream 条目标识, 其余类型为空</param>
/// <param name="Value">成员值文本</param>
/// <param name="Score">zset 分值, 其余类型为空</param>
public sealed record RedisKeyEntry(
    string? Field,
    string Value,
    double? Score);

/// <summary>
/// 表示单个 Redis 键的类型, TTL 与值内容
/// </summary>
/// <param name="Key">键名</param>
/// <param name="KeyType">键类型</param>
/// <param name="TtlSeconds">剩余过期秒数, 永不过期时为空</param>
/// <param name="Size">字符串字节长度或集合成员数量</param>
/// <param name="StringValue">string 类型键的值文本</param>
/// <param name="Entries">集合型键的成员列表</param>
public sealed record RedisKeyValue(
    string Key,
    string KeyType,
    long? TtlSeconds,
    long Size,
    string? StringValue,
    RedisKeyEntry[] Entries);

/// <summary>
/// 表示保存 Redis 键的请求, 集合型键整体替换成员
/// </summary>
/// <param name="Key">键名</param>
/// <param name="KeyType">键类型 string, hash, list, set, zset 或 stream</param>
/// <param name="StringValue">string 类型键的值</param>
/// <param name="Entries">集合型键成员</param>
/// <param name="TtlSeconds">过期秒数, 为空或小于等于 0 时永不过期</param>
public sealed record RedisKeySaveRequest(
    string Key,
    string KeyType,
    string? StringValue,
    RedisKeyEntry[]? Entries,
    long? TtlSeconds);

/// <summary>
/// 表示经过安全策略解析的 Redis 命令行
/// </summary>
/// <param name="Command">大写命令名</param>
/// <param name="Arguments">按引号规则切分的参数列表</param>
/// <param name="IsWrite">是否为写命令</param>
/// <param name="IsForbidden">是否为硬性禁止的危险命令</param>
public sealed record RedisCommandDescriptor(
    string Command,
    string[] Arguments,
    bool IsWrite,
    bool IsForbidden);

/// <summary>
/// 表示 Redis 命令控制台执行结果
/// </summary>
/// <param name="Command">大写命令名</param>
/// <param name="IsWrite">是否为写命令</param>
/// <param name="DurationMs">执行耗时毫秒</param>
/// <param name="Output">格式化后的回复文本</param>
public sealed record RedisCommandResult(
    string Command,
    bool IsWrite,
    long DurationMs,
    string Output);
