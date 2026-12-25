using Microsoft.Data.Sqlite;

namespace Harbor.Sqlite;

/// <summary>
/// 在当前行有效期内按列序号读取强类型数据
/// </summary>
public readonly ref struct SqliteRow
{
    /// <summary>
    /// 持有已定位到当前行的数据读取器
    /// </summary>
    private readonly SqliteDataReader reader;

    /// <summary>
    /// 创建当前结果行的只读视图
    /// </summary>
    /// <param name="reader">已定位到当前行的读取器</param>
    public SqliteRow(SqliteDataReader reader)
    {
        this.reader = reader;
    }

    /// <summary>
    /// 判断列是否为空
    /// </summary>
    /// <param name="ordinal">从零开始的列序号</param>
    /// <returns>列是否为空</returns>
    public bool IsNull(int ordinal) =>
        reader.IsDBNull(ordinal);

    /// <summary>
    /// 读取长整数
    /// </summary>
    /// <param name="ordinal">从零开始的列序号</param>
    /// <returns>长整数</returns>
    public long GetInt64(int ordinal) =>
        reader.GetInt64(ordinal);

    /// <summary>
    /// 读取可空的长整数
    /// </summary>
    /// <param name="ordinal">从零开始的列序号</param>
    /// <returns>长整数或空值</returns>
    public long? GetNullableInt64(int ordinal) =>
        IsNull(ordinal) ? null : GetInt64(ordinal);

    /// <summary>
    /// 读取整数
    /// </summary>
    /// <param name="ordinal">从零开始的列序号</param>
    /// <returns>整数</returns>
    public int GetInt32(int ordinal) =>
        reader.GetInt32(ordinal);

    /// <summary>
    /// 读取可空的整数
    /// </summary>
    /// <param name="ordinal">从零开始的列序号</param>
    /// <returns>整数或空值</returns>
    public int? GetNullableInt32(int ordinal) =>
        IsNull(ordinal) ? null : GetInt32(ordinal);

    /// <summary>
    /// 读取可空的浮点数
    /// </summary>
    /// <param name="ordinal">从零开始的列序号</param>
    /// <returns>浮点数或空值</returns>
    public double? GetNullableDouble(int ordinal) =>
        IsNull(ordinal) ? null : reader.GetDouble(ordinal);

    /// <summary>
    /// 读取布尔值
    /// </summary>
    /// <param name="ordinal">从零开始的列序号</param>
    /// <returns>布尔值</returns>
    public bool GetBoolean(int ordinal) =>
        reader.GetBoolean(ordinal);

    /// <summary>
    /// 读取字符串
    /// </summary>
    /// <param name="ordinal">从零开始的列序号</param>
    /// <returns>字符串</returns>
    public string GetString(int ordinal) =>
        reader.GetString(ordinal);

    /// <summary>
    /// 读取可空的字符串
    /// </summary>
    /// <param name="ordinal">从零开始的列序号</param>
    /// <returns>字符串或空值</returns>
    public string? GetNullableString(int ordinal) =>
        IsNull(ordinal) ? null : GetString(ordinal);

    /// <summary>
    /// 读取二进制数据
    /// </summary>
    /// <param name="ordinal">从零开始的列序号</param>
    /// <returns>二进制数据</returns>
    public byte[] GetBytes(int ordinal) =>
        reader.GetFieldValue<byte[]>(ordinal);

    /// <summary>
    /// 读取可空的二进制数据
    /// </summary>
    /// <param name="ordinal">从零开始的列序号</param>
    /// <returns>二进制数据或空值</returns>
    public byte[]? GetNullableBytes(int ordinal) =>
        IsNull(ordinal) ? null : GetBytes(ordinal);

    /// <summary>
    /// 读取由 Unix 毫秒数转换的协调世界时
    /// </summary>
    /// <param name="ordinal">从零开始的列序号</param>
    /// <returns>由 Unix 毫秒数转换的协调世界时</returns>
    public DateTimeOffset GetUtcFromUnixMs(int ordinal) =>
        DateTimeOffset.FromUnixTimeMilliseconds(GetInt64(ordinal));

    /// <summary>
    /// 读取可空的由 Unix 毫秒数转换的协调世界时
    /// </summary>
    /// <param name="ordinal">从零开始的列序号</param>
    /// <returns>由 Unix 毫秒数转换的协调世界时或空值</returns>
    public DateTimeOffset? GetNullableUtcFromUnixMs(int ordinal) =>
        IsNull(ordinal) ? null : GetUtcFromUnixMs(ordinal);
}
