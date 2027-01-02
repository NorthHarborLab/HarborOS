using System.Data.Common;
using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using SQLitePCL;

namespace MistyBerry.DataStudio.Drivers;

/// <summary>
/// 提供关系型数据工作台驱动共用的单元格安全格式化, 标识符方言转义, 参数化过滤构造与结果集限流读取能力
/// </summary>
internal static class DataStudioDriverHelpers
{
    /// <summary>
    /// JavaScript Number.MAX_SAFE_INTEGER 边界常量, 超出该范围的 64 位整数以字符串返回以防前端精度丢失
    /// </summary>
    private const long MaxSafeJsInteger = 9_007_199_254_740_991L;

    /// <summary>
    /// 按双引号标准转义 SQLite 或 PostgreSQL 标识符
    /// </summary>
    /// <param name="identifier">待转义标识符</param>
    /// <returns>双引号包裹且内部双引号加倍的安全标识符</returns>
    public static string QuoteDoubleQuote(string? identifier)
    {
        ValidateIdentifier(identifier);
        return $"\"{identifier!.Trim().Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    /// <summary>
    /// 按反引号标准转义 MySQL 或 MariaDB 标识符
    /// </summary>
    /// <param name="identifier">待转义标识符</param>
    /// <returns>反引号包裹且内部反引号加倍的安全标识符</returns>
    public static string QuoteBacktick(string? identifier)
    {
        ValidateIdentifier(identifier);
        return $"`{identifier!.Trim().Replace("`", "``", StringComparison.Ordinal)}`";
    }

    /// <summary>
    /// 校验数据库对象标识符非空且不含空字节
    /// </summary>
    /// <param name="identifier">待校验标识符</param>
    public static void ValidateIdentifier(string? identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier) || identifier.Contains('\0', StringComparison.Ordinal))
        {
            throw new DataStudioException(400, "db_identifier_invalid", "数据库表名, 列名或 Schema 标识符不能为空");
        }
    }

    /// <summary>
    /// 将任意数据库原始字段值格式化为 JSON 契约安全的标量并在超过 64 KiB 时截断
    /// </summary>
    /// <param name="raw">底层驱动读取的字段值</param>
    /// <returns>可直接序列化的 string, number, boolean 或 null</returns>
    public static object? FormatCellValue(object? raw)
    {
        if (raw is null or DBNull)
        {
            return null;
        }

        switch (raw)
        {
            case bool booleanValue:
                return booleanValue;
            case byte byteValue:
                return (int)byteValue;
            case sbyte sbyteValue:
                return (int)sbyteValue;
            case short shortValue:
                return (int)shortValue;
            case ushort ushortValue:
                return (int)ushortValue;
            case int intValue:
                return intValue;
            case uint uintValue:
                return (long)uintValue;
            case long longValue:
                return longValue is >= -MaxSafeJsInteger and <= MaxSafeJsInteger
                    ? longValue
                    : longValue.ToString(CultureInfo.InvariantCulture);
            case ulong ulongValue:
                return ulongValue <= (ulong)MaxSafeJsInteger
                    ? (long)ulongValue
                    : ulongValue.ToString(CultureInfo.InvariantCulture);
            case float floatValue:
                return float.IsFinite(floatValue)
                    ? (double)floatValue
                    : floatValue.ToString(CultureInfo.InvariantCulture);
            case double doubleValue:
                return double.IsFinite(doubleValue)
                    ? doubleValue
                    : doubleValue.ToString(CultureInfo.InvariantCulture);
            case decimal decimalValue:
                return decimalValue.ToString(CultureInfo.InvariantCulture);
            case DateTime dateTimeValue:
            {
                var normalized = dateTimeValue.Kind == DateTimeKind.Unspecified
                    ? DateTime.SpecifyKind(dateTimeValue, DateTimeKind.Utc)
                    : dateTimeValue.ToUniversalTime();
                return normalized.ToString("O", CultureInfo.InvariantCulture);
            }
            case DateTimeOffset offsetValue:
                return offsetValue.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            case DateOnly dateOnlyValue:
                return dateOnlyValue.ToString("O", CultureInfo.InvariantCulture);
            case TimeOnly timeOnlyValue:
                return timeOnlyValue.ToString("O", CultureInfo.InvariantCulture);
            case TimeSpan timeSpanValue:
                return timeSpanValue.ToString("c", CultureInfo.InvariantCulture);
            case Guid guidValue:
                return guidValue.ToString("D");
            case byte[] bytesValue:
                return FormatBytesCell(bytesValue);
            case ReadOnlyMemory<byte> memoryBytes:
                return FormatBytesCell(memoryBytes.Span);
            case char[] charsValue:
                return TruncateUtf8String(new string(charsValue));
            case string stringValue:
                return TruncateUtf8String(stringValue);
            default:
                return TruncateUtf8String(Convert.ToString(raw, CultureInfo.InvariantCulture) ?? string.Empty);
        }
    }

    /// <summary>
    /// 按 64 KiB 边界格式化二进制字节数组为十六进制文本并附加截断提示
    /// </summary>
    /// <param name="bytes">字节切片</param>
    /// <returns>0x 前缀十六进制字符串</returns>
    public static string FormatBytesCell(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length <= DataStudioLimits.MaxCellBytes)
        {
            return "0x" + Convert.ToHexStringLower(bytes);
        }

        var truncatedBytes = bytes.Length - DataStudioLimits.MaxCellBytes;
        return
            $"0x{Convert.ToHexStringLower(bytes[..DataStudioLimits.MaxCellBytes])}…[truncated {truncatedBytes} bytes]";
    }

    /// <summary>
    /// 按 64 KiB UTF-8 字节上限在字符边界安全截断长文本并附加截断字节提示
    /// </summary>
    /// <param name="value">原始字符串</param>
    /// <returns>未超限时原样返回, 超限时返回截断后文本</returns>
    public static string TruncateUtf8String(string value)
    {
        var totalBytes = Encoding.UTF8.GetByteCount(value);
        if (totalBytes <= DataStudioLimits.MaxCellBytes)
        {
            return value;
        }

        var keptBytes = 0;
        var charEnd = 0;
        while (charEnd < value.Length)
        {
            var runeLength = char.IsSurrogatePair(value, charEnd) ? 2 : 1;
            var runeBytes = Encoding.UTF8.GetByteCount(value.AsSpan(charEnd, runeLength));
            if (keptBytes + runeBytes > DataStudioLimits.MaxCellBytes)
            {
                break;
            }

            keptBytes += runeBytes;
            charEnd += runeLength;
        }

        var omitted = totalBytes - keptBytes;
        return $"{value[..charEnd]}…[truncated {omitted} bytes]";
    }

    /// <summary>
    /// 在 SQLite 当前行的原生缓冲区上截断大字段, 避免先将完整 BLOB 或长文本复制到托管堆
    /// </summary>
    /// <param name="reader">定位到有效行的 SQLite 读取器</param>
    /// <param name="ordinal">从零开始的列序号</param>
    /// <returns>保留原始标量类型或带省略字节数的预览文本</returns>
    private static object? ReadSqliteCell(SqliteDataReader reader, int ordinal)
    {
        var statement = reader.Handle!;
        switch (raw.sqlite3_column_type(statement, ordinal))
        {
            case raw.SQLITE_BLOB:
                return FormatBytesCell(raw.sqlite3_column_blob(statement, ordinal));
            case raw.SQLITE_TEXT:
            {
                // 先请求 UTF-8 表示, 以兼容使用 UTF-16 存储的 SQLite 文件
                _ = raw.sqlite3_column_text(statement, ordinal);
                var bytes = raw.sqlite3_column_blob(statement, ordinal);
                if (bytes.Length <= DataStudioLimits.MaxCellBytes)
                {
                    return Encoding.UTF8.GetString(bytes);
                }

                var end = DataStudioLimits.MaxCellBytes;
                while (end > 0 && (bytes[end] & 0xC0) == 0x80)
                {
                    end--;
                }

                return $"{Encoding.UTF8.GetString(bytes[..end])}…[truncated {bytes.Length - end} bytes]";
            }
            default:
                return FormatCellValue(reader.GetValue(ordinal));
        }
    }

    /// <summary>
    /// 从已打开的 DbDataReader 读取全部结果集, 执行单结果集行数上限截断与单元格体积截断
    /// </summary>
    /// <param name="reader">数据读取器</param>
    /// <param name="titlePrefix">结果集标题前缀</param>
    /// <param name="maxRows">单结果集最大行数</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>结果集列表与累计影响行数</returns>
    public static async Task<(List<DataStudioResultSet> Sets, long AffectedRows)> ReadResultSetsAsync(
        DbDataReader reader,
        string titlePrefix,
        int maxRows,
        CancellationToken cancellationToken)
    {
        var sets = new List<DataStudioResultSet>();
        long totalAffected = 0;
        var setIndex = 0;

        do
        {
            setIndex++;
            var title = setIndex == 1 ? titlePrefix : $"{titlePrefix} #{setIndex}";
            if (reader.FieldCount > 0)
            {
                var columns = ExtractColumns(reader);
                var rows = new List<object?[]>(Math.Min(maxRows, 128));
                var truncated = false;

                while (await reader.ReadAsync(cancellationToken))
                {
                    if (rows.Count >= maxRows)
                    {
                        truncated = true;
                        break;
                    }

                    var row = new object?[columns.Length];
                    for (var colIndex = 0; colIndex < columns.Length; colIndex++)
                    {
                        row[colIndex] = reader is SqliteDataReader sqlite
                            ? ReadSqliteCell(sqlite, colIndex)
                            : FormatCellValue(reader.GetValue(colIndex));
                    }

                    rows.Add(row);
                }

                long? affected = reader.RecordsAffected >= 0 ? reader.RecordsAffected : null;
                if (affected is > 0)
                {
                    totalAffected += affected.Value;
                }

                var message = truncated
                    ? $"返回前 {rows.Count} 行 (已达 {maxRows} 行上限并截断)"
                    : $"返回 {rows.Count} 行";
                sets.Add(new DataStudioResultSet(
                    Title: title,
                    Columns: columns,
                    Rows: rows.ToArray(),
                    RowCount: rows.Count,
                    Truncated: truncated,
                    AffectedRows: affected,
                    Message: message));
            }
            else
            {
                var affected = reader.RecordsAffected >= 0 ? reader.RecordsAffected : 0;
                totalAffected += affected;
                sets.Add(new DataStudioResultSet(
                    Title: title,
                    Columns: [],
                    Rows: [],
                    RowCount: 0,
                    Truncated: false,
                    AffectedRows: affected,
                    Message: $"影响 {affected} 行"));
            }
        } while (await reader.NextResultAsync(cancellationToken));

        return (sets, totalAffected);
    }

    /// <summary>
    /// 提取 DbDataReader 当前结果集的列名与声明类型数组
    /// </summary>
    /// <param name="reader">数据读取器</param>
    /// <returns>结果列元数据数组</returns>
    public static DataStudioResultColumn[] ExtractColumns(DbDataReader reader)
    {
        var count = reader.FieldCount;
        var columns = new DataStudioResultColumn[count];
        for (var i = 0; i < count; i++)
        {
            var colName = reader.GetName(i);
            if (string.IsNullOrEmpty(colName))
            {
                colName = $"column_{i + 1}";
            }

            string dataType;
            try
            {
                dataType = reader.GetDataTypeName(i);
            }
            catch (Exception)
            {
                dataType = reader.GetFieldType(i).Name;
            }

            if (string.IsNullOrWhiteSpace(dataType))
            {
                dataType = reader.GetFieldType(i).Name;
            }

            columns[i] = new DataStudioResultColumn(colName, dataType);
        }

        return columns;
    }

    /// <summary>
    /// 构造参数化的单列 WHERE 过滤子句, 标识符按方言转义且过滤值一律绑定到命令参数
    /// </summary>
    /// <param name="filterColumn">可选过滤列名</param>
    /// <param name="filterOperator">过滤操作符</param>
    /// <param name="filterValue">过滤输入值</param>
    /// <param name="quoteIdentifier">方言标识符转义委托</param>
    /// <param name="parameterPlaceholder">参数占位符如 @p_filter</param>
    /// <param name="castColumnAsTextForLike">LIKE 匹配前是否需要将列显式转换为文本类型</param>
    /// <returns>WHERE 子句 SQL, 是否需要绑定参数以及绑定参数值</returns>
    public static (string WhereSql, bool HasParameter, object? ParameterValue) BuildParameterizedFilter(
        string? filterColumn,
        string? filterOperator,
        string? filterValue,
        Func<string, string> quoteIdentifier,
        string parameterPlaceholder,
        bool castColumnAsTextForLike)
    {
        if (string.IsNullOrWhiteSpace(filterColumn))
        {
            return (string.Empty, false, null);
        }

        var quotedCol = quoteIdentifier(filterColumn);
        var op = string.IsNullOrWhiteSpace(filterOperator) ? "eq" : filterOperator.Trim();

        if (op.Equals("isNull", StringComparison.OrdinalIgnoreCase)
            || op.Equals("is_null", StringComparison.OrdinalIgnoreCase))
        {
            return ($" WHERE {quotedCol} IS NULL", false, null);
        }

        if (op.Equals("isNotNull", StringComparison.OrdinalIgnoreCase)
            || op.Equals("is_not_null", StringComparison.OrdinalIgnoreCase))
        {
            return ($" WHERE {quotedCol} IS NOT NULL", false, null);
        }

        var rawVal = filterValue ?? string.Empty;
        var likeTarget = castColumnAsTextForLike ? $"CAST({quotedCol} AS TEXT)" : quotedCol;

        if (op.Equals("contains", StringComparison.OrdinalIgnoreCase))
        {
            return ($" WHERE {likeTarget} LIKE {parameterPlaceholder} ESCAPE '!'", true,
                $"%{EscapeLikePattern(rawVal)}%");
        }

        if (op.Equals("startsWith", StringComparison.OrdinalIgnoreCase)
            || op.Equals("starts_with", StringComparison.OrdinalIgnoreCase))
        {
            return ($" WHERE {likeTarget} LIKE {parameterPlaceholder} ESCAPE '!'", true,
                $"{EscapeLikePattern(rawVal)}%");
        }

        if (op.Equals("endsWith", StringComparison.OrdinalIgnoreCase)
            || op.Equals("ends_with", StringComparison.OrdinalIgnoreCase))
        {
            return ($" WHERE {likeTarget} LIKE {parameterPlaceholder} ESCAPE '!'", true,
                $"%{EscapeLikePattern(rawVal)}");
        }

        var sqlOp = op.ToLowerInvariant() switch
        {
            "eq" or "=" => "=",
            "neq" or "!=" or "<>" => "<>",
            "gt" or ">" => ">",
            "gte" or ">=" => ">=",
            "lt" or "<" => "<",
            "lte" or "<=" => "<=",
            _ => throw new DataStudioException(400, "db_filter_operator_invalid", $"不支持的表格过滤运算符: {filterOperator}"),
        };

        return ($" WHERE {quotedCol} {sqlOp} {parameterPlaceholder}", true, CoerceScalarFilterValue(rawVal));
    }

    /// <summary>
    /// 构造安全的 ORDER BY 子句, 排序方向严格约束为 ASC 或 DESC
    /// </summary>
    /// <param name="sortColumn">可选排序列</param>
    /// <param name="sortOrder">排序方向 asc 或 desc</param>
    /// <param name="quoteIdentifier">方言标识符转义委托</param>
    /// <returns>ORDER BY 子句或空字符串</returns>
    public static string BuildOrderByClause(
        string? sortColumn,
        string? sortOrder,
        Func<string, string> quoteIdentifier)
    {
        if (string.IsNullOrWhiteSpace(sortColumn))
        {
            return string.Empty;
        }

        var direction = string.Equals(sortOrder?.Trim(), "desc", StringComparison.OrdinalIgnoreCase)
            ? "DESC"
            : "ASC";
        return $" ORDER BY {quoteIdentifier(sortColumn)} {direction}";
    }

    /// <summary>
    /// 创建绑定请求取消令牌与语句超时秒数的组合取消令牌源
    /// </summary>
    /// <param name="timeoutSeconds">请求的超时秒数</param>
    /// <param name="cancellationToken">上游取消令牌</param>
    /// <returns>生效超时秒数与组合取消令牌源</returns>
    public static (int EffectiveTimeoutSeconds, CancellationTokenSource LinkedCts) CreateTimeoutScope(
        int? timeoutSeconds,
        CancellationToken cancellationToken)
    {
        var clamped = DataStudioLimits.ClampTimeout(timeoutSeconds);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(clamped));
        return (clamped, cts);
    }

    /// <summary>
    /// 为 DbCommand 添加单个具名参数
    /// </summary>
    /// <param name="command">目标数据库命令</param>
    /// <param name="name">参数名</param>
    /// <param name="value">参数值</param>
    public static void AddParameter(DbCommand command, string name, object? value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value ?? DBNull.Value;
        command.Parameters.Add(parameter);
    }

    /// <summary>
    /// 转义 LIKE 模式中的感叹号, 百分号与下划线通配符
    /// </summary>
    /// <param name="raw">用户输入文本</param>
    /// <returns>转义后的字面匹配片段</returns>
    private static string EscapeLikePattern(string raw) =>
        raw.Replace("!", "!!", StringComparison.Ordinal)
            .Replace("%", "!%", StringComparison.Ordinal)
            .Replace("_", "!_", StringComparison.Ordinal);

    /// <summary>
    /// 在等值或范围比较时保持字符串或布尔/数值兼容参数以适配强类型列比较
    /// </summary>
    /// <param name="raw">原始过滤文本</param>
    /// <returns>推断后的参数值</returns>
    private static object CoerceScalarFilterValue(string raw)
    {
        if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var longVal))
        {
            return longVal;
        }

        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var doubleVal)
            && double.IsFinite(doubleVal))
        {
            return doubleVal;
        }

        if (bool.TryParse(raw, out var boolVal))
        {
            return boolVal;
        }

        return raw;
    }
}
