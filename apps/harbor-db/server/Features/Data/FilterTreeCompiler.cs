using System.Data.Common;
using System.Globalization;
using MistyBerry.DataStudio.Drivers;

namespace MistyBerry.DataStudio;

/// <summary>
/// 表示递归筛选树与多列排序规则编译后的参数化 SQL 片段结果
/// </summary>
/// <param name="WhereSql">带前导空格的 WHERE 子句, 无有效条件时为空字符串</param>
/// <param name="OrderBySql">带前导空格的 ORDER BY 子句, 无有效排序时为空字符串</param>
/// <param name="Parameters">按出现顺序排列的待绑定命令参数列表</param>
internal sealed record CompiledFilterAndSort(
    string WhereSql,
    string OrderBySql,
    IReadOnlyList<(string Name, object? Value)> Parameters)
{
    /// <summary>
    /// 将全部已编译参数安全绑定至目标 DbCommand
    /// </summary>
    /// <param name="command">目标数据库命令</param>
    public void BindTo(DbCommand command)
    {
        foreach (var (name, value) in Parameters)
        {
            DataStudioDriverHelpers.AddParameter(command, name, value);
        }
    }
}

/// <summary>
/// 将递归 AND/OR 组合条件树与多列排序规则编译为 100% 参数化且按方言转义的 SQL 子句
/// </summary>
internal static class FilterTreeCompiler
{
    /// <summary>
    /// 单棵筛选树允许编译的最大条件参数数量上限, 防止恶意超深请求耗尽参数槽
    /// </summary>
    private const int MaxCompiledParameters = 500;

    /// <summary>
    /// 递归筛选树允许的最大括号嵌套深度
    /// </summary>
    private const int MaxTreeDepth = 16;

    /// <summary>
    /// 按目标数据库引擎方言编译递归筛选树与多列排序列表
    /// </summary>
    /// <param name="engine">数据库引擎标识 sqlite, postgres 或 mysql</param>
    /// <param name="filterTree">可选根节点筛选树</param>
    /// <param name="sorts">可选多列排序数组</param>
    /// <param name="columnTypes">可选表列名到数据库类型名的不区分大小写字典</param>
    /// <returns>参数化 WHERE 与 ORDER BY 编译结果</returns>
    internal static CompiledFilterAndSort Compile(
        string engine,
        FilterGroupNode? filterTree,
        IReadOnlyList<SortSpecItem>? sorts,
        IReadOnlyDictionary<string, string>? columnTypes = null)
    {
        var normalizedEngine = DataStudioEngines.Normalize(engine);
        Func<string, string> quote = normalizedEngine == DataStudioEngines.MySql
            ? DataStudioDriverHelpers.QuoteBacktick
            : DataStudioDriverHelpers.QuoteDoubleQuote;

        var parameters = new List<(string Name, object? Value)>();
        var paramIndex = 0;

        var rootExpr = filterTree == null
            ? string.Empty
            : CompileNode(normalizedEngine, filterTree, quote, columnTypes, parameters, ref paramIndex, depth: 0);
        var whereSql = string.IsNullOrWhiteSpace(rootExpr) ? string.Empty : $" WHERE {rootExpr}";
        var orderSql = CompileSorts(sorts, quote);

        return new CompiledFilterAndSort(whereSql, orderSql, parameters);
    }

    /// <summary>
    /// 递归编译单个分组或叶子条件节点
    /// </summary>
    /// <param name="engine">数据库引擎标识</param>
    /// <param name="node">当前条件树节点</param>
    /// <param name="quote">方言标识符转义函数</param>
    /// <param name="columnTypes">可选列类型字典</param>
    /// <param name="parameters">累积参数集合</param>
    /// <param name="paramIndex">递增参数序号</param>
    /// <param name="depth">当前递归深度</param>
    /// <returns>不含 WHERE 关键字的布尔条件 SQL 片段</returns>
    private static string CompileNode(
        string engine,
        FilterGroupNode node,
        Func<string, string> quote,
        IReadOnlyDictionary<string, string>? columnTypes,
        List<(string Name, object? Value)> parameters,
        ref int paramIndex,
        int depth)
    {
        if (!node.Enabled)
        {
            return string.Empty;
        }
        if (depth > MaxTreeDepth)
        {
            throw new DataStudioException(400, "db_filter_too_deep", $"筛选条件树嵌套层数不能超过 {MaxTreeDepth} 层");
        }

        var hasSubItems = (node.Children is { Length: > 0 }) ||
                          (node.Conditions is { Length: > 0 }) ||
                          (node.Groups is { Length: > 0 });
        var isConditionKind = string.Equals(node.Kind?.Trim(), "condition", StringComparison.OrdinalIgnoreCase) ||
                              (!hasSubItems && !string.IsNullOrWhiteSpace(node.Column));

        if (isConditionKind)
        {
            if (string.IsNullOrWhiteSpace(node.Column))
            {
                return string.Empty;
            }

            return CompileCondition(
                engine,
                new FilterConditionItem(
                    Id: node.Id,
                    Enabled: node.Enabled,
                    Column: node.Column,
                    Operator: node.Operator ?? "eq",
                    Value: node.Value,
                    SecondValue: node.SecondValue,
                    Values: node.Values),
                quote,
                columnTypes,
                parameters,
                ref paramIndex);
        }

        var parts = new List<string>();
        if (node.Conditions != null)
        {
            foreach (var condition in node.Conditions)
            {
                if (!condition.Enabled || string.IsNullOrWhiteSpace(condition.Column))
                {
                    continue;
                }

                var compiled = CompileCondition(engine, condition, quote, columnTypes, parameters, ref paramIndex);
                if (!string.IsNullOrWhiteSpace(compiled))
                {
                    parts.Add(compiled);
                }
            }
        }

        if (node.Children != null)
        {
            foreach (var child in node.Children)
            {
                if (child == null || !child.Enabled)
                {
                    continue;
                }

                var compiled = CompileNode(engine, child, quote, columnTypes, parameters, ref paramIndex, depth + 1);
                if (!string.IsNullOrWhiteSpace(compiled))
                {
                    parts.Add(compiled);
                }
            }
        }

        if (node.Groups != null)
        {
            foreach (var subGroup in node.Groups)
            {
                if (subGroup == null || !subGroup.Enabled)
                {
                    continue;
                }

                var compiled = CompileNode(engine, subGroup, quote, columnTypes, parameters, ref paramIndex, depth + 1);
                if (!string.IsNullOrWhiteSpace(compiled))
                {
                    parts.Add(compiled);
                }
            }
        }

        if (parts.Count == 0)
        {
            return string.Empty;
        }
        if (parts.Count == 1)
        {
            return parts[0];
        }

        var logic = string.Equals(node.Logic?.Trim(), "OR", StringComparison.OrdinalIgnoreCase) ? "OR" : "AND";
        return "(" + string.Join($" {logic} ", parts) + ")";
    }

    /// <summary>
    /// 编译单条原子过滤条件, 覆盖全部 20 类比较, 模糊, 空值, 空串, 区间与列表运算符
    /// </summary>
    /// <param name="engine">数据库引擎标识</param>
    /// <param name="item">单条原子条件</param>
    /// <param name="quote">方言标识符转义函数</param>
    /// <param name="columnTypes">可选列类型字典</param>
    /// <param name="parameters">累积参数集合</param>
    /// <param name="paramIndex">递增参数序号</param>
    /// <returns>编译后的单条件 SQL 表达式</returns>
    private static string CompileCondition(
        string engine,
        FilterConditionItem item,
        Func<string, string> quote,
        IReadOnlyDictionary<string, string>? columnTypes,
        List<(string Name, object? Value)> parameters,
        ref int paramIndex)
    {
        var columnName = item.Column.Trim();
        DataStudioDriverHelpers.ValidateIdentifier(columnName);
        string? declaredType = null;
        if (columnTypes != null && !columnTypes.TryGetValue(columnName, out declaredType))
        {
            foreach (var pair in columnTypes)
            {
                if (string.Equals(pair.Key, columnName, StringComparison.OrdinalIgnoreCase))
                {
                    declaredType = pair.Value;
                    break;
                }
            }
        }

        var quotedCol = quote(columnName);
        var textCastCol = engine == DataStudioEngines.MySql
            ? $"CAST({quotedCol} AS CHAR)"
            : $"CAST({quotedCol} AS TEXT)";
        var emptyCheckCol = engine == DataStudioEngines.Postgres
            ? $"CAST({quotedCol} AS TEXT)"
            : quotedCol;
        var op = NormalizeOperator(item.Operator);

        switch (op)
        {
            case "isnull":
                return $"{quotedCol} IS NULL";
            case "isnotnull":
                return $"{quotedCol} IS NOT NULL";
            case "isempty":
                return $"{emptyCheckCol} = ''";
            case "isnotempty":
                return $"{emptyCheckCol} <> ''";
            case "contains":
            {
                var p = NextParameter(parameters, ref paramIndex, $"%{EscapeLike(item.Value)}%");
                return $"{textCastCol} LIKE {p} ESCAPE '!'";
            }
            case "notcontains":
            {
                var p = NextParameter(parameters, ref paramIndex, $"%{EscapeLike(item.Value)}%");
                return $"{textCastCol} NOT LIKE {p} ESCAPE '!'";
            }
            case "icontains":
            {
                var p = NextParameter(parameters, ref paramIndex, $"%{EscapeLike(item.Value)}%");
                return engine == DataStudioEngines.Postgres
                    ? $"{textCastCol} ILIKE {p} ESCAPE '!'"
                    : $"LOWER({textCastCol}) LIKE LOWER({p}) ESCAPE '!'";
            }
            case "noticontains":
            {
                var p = NextParameter(parameters, ref paramIndex, $"%{EscapeLike(item.Value)}%");
                return engine == DataStudioEngines.Postgres
                    ? $"{textCastCol} NOT ILIKE {p} ESCAPE '!'"
                    : $"LOWER({textCastCol}) NOT LIKE LOWER({p}) ESCAPE '!'";
            }
            case "startswith":
            {
                var p = NextParameter(parameters, ref paramIndex, $"{EscapeLike(item.Value)}%");
                return $"{textCastCol} LIKE {p} ESCAPE '!'";
            }
            case "notstartswith":
            {
                var p = NextParameter(parameters, ref paramIndex, $"{EscapeLike(item.Value)}%");
                return $"{textCastCol} NOT LIKE {p} ESCAPE '!'";
            }
            case "endswith":
            {
                var p = NextParameter(parameters, ref paramIndex, $"%{EscapeLike(item.Value)}");
                return $"{textCastCol} LIKE {p} ESCAPE '!'";
            }
            case "notendswith":
            {
                var p = NextParameter(parameters, ref paramIndex, $"%{EscapeLike(item.Value)}");
                return $"{textCastCol} NOT LIKE {p} ESCAPE '!'";
            }
            case "between":
            case "notbetween":
            {
                var firstRaw = item.Value ?? (item.Values is { Length: >= 1 } ? item.Values[0] : string.Empty);
                var secondRaw = item.SecondValue ?? (item.Values is { Length: >= 2 } ? item.Values[1] : string.Empty);
                var (leftCol, v1) = CoerceColumnAndValue(engine, quotedCol, textCastCol, declaredType, firstRaw);
                var (_, v2) = CoerceColumnAndValue(engine, quotedCol, textCastCol, declaredType, secondRaw);
                var p1 = NextParameter(parameters, ref paramIndex, v1);
                var p2 = NextParameter(parameters, ref paramIndex, v2);
                var keyword = op == "between" ? "BETWEEN" : "NOT BETWEEN";
                return $"{leftCol} {keyword} {p1} AND {p2}";
            }
            case "inlist":
            case "notinlist":
            {
                var listItems = ExtractListValues(item.Values, item.Value);
                if (listItems.Count == 0)
                {
                    return op == "inlist" ? "1 = 0" : "1 = 1";
                }

                var placeholders = new List<string>(listItems.Count);
                var targetExpr = quotedCol;
                foreach (var rawElem in listItems)
                {
                    var (colExpr, coerced) = CoerceColumnAndValue(engine, quotedCol, textCastCol, declaredType, rawElem);
                    targetExpr = colExpr;
                    placeholders.Add(NextParameter(parameters, ref paramIndex, coerced));
                }

                var keyword = op == "inlist" ? "IN" : "NOT IN";
                return $"{targetExpr} {keyword} ({string.Join(", ", placeholders)})";
            }
            case "eq":
            case "neq":
            case "lt":
            case "lte":
            case "gt":
            case "gte":
            {
                var sqlOp = op switch
                {
                    "eq" => "=",
                    "neq" => "<>",
                    "lt" => "<",
                    "lte" => "<=",
                    "gt" => ">",
                    _ => ">=",
                };
                var (leftCol, coercedVal) = CoerceColumnAndValue(engine, quotedCol, textCastCol, declaredType, item.Value ?? string.Empty);
                var p = NextParameter(parameters, ref paramIndex, coercedVal);
                return $"{leftCol} {sqlOp} {p}";
            }
            default:
                throw new DataStudioException(400, "db_filter_operator_invalid", $"不支持的筛选运算符: {item.Operator}");
        }
    }

    /// <summary>
    /// 编译多列 ORDER BY 子句, 仅保留启用且列名非空的排序规则
    /// </summary>
    /// <param name="sorts">多列排序输入列表</param>
    /// <param name="quote">方言标识符转义函数</param>
    /// <returns>带前导空格的 ORDER BY 子句或空字符串</returns>
    internal static string CompileSorts(IReadOnlyList<SortSpecItem>? sorts, Func<string, string> quote)
    {
        if (sorts is null || sorts.Count == 0)
        {
            return string.Empty;
        }

        var clauses = new List<string>(sorts.Count);
        foreach (var sort in sorts)
        {
            if (sort == null || !sort.Enabled || string.IsNullOrWhiteSpace(sort.Column))
            {
                continue;
            }

            var cleanCol = sort.Column.Trim();
            DataStudioDriverHelpers.ValidateIdentifier(cleanCol);
            var direction = string.Equals(sort.Direction?.Trim(), "DESC", StringComparison.OrdinalIgnoreCase)
                ? "DESC"
                : "ASC";
            clauses.Add($"{quote(cleanCol)} {direction}");
        }

        return clauses.Count == 0 ? string.Empty : $" ORDER BY {string.Join(", ", clauses)}";
    }

    /// <summary>
    /// 分配下一个具名命令参数并校验参数总数不超过安全上限
    /// </summary>
    /// <param name="parameters">参数累积列表</param>
    /// <param name="paramIndex">递增参数序号</param>
    /// <param name="value">绑定值</param>
    /// <returns>形如 @p_f0 的占位符名称</returns>
    private static string NextParameter(
        List<(string Name, object? Value)> parameters,
        ref int paramIndex,
        object? value)
    {
        if (paramIndex >= MaxCompiledParameters)
        {
            throw new DataStudioException(400, "db_filter_too_many_params", $"筛选条件参数数量不能超过 {MaxCompiledParameters} 个");
        }

        var name = $"@p_f{paramIndex}";
        paramIndex++;
        parameters.Add((name, value));
        return name;
    }

    /// <summary>
    /// 将客户端提交的运算符名称归一化为无下划线小写标准标识
    /// </summary>
    /// <param name="rawOperator">原始运算符文本</param>
    /// <returns>归一化运算符标识</returns>
    private static string NormalizeOperator(string? rawOperator)
    {
        if (string.IsNullOrWhiteSpace(rawOperator))
        {
            return "eq";
        }

        var clean = rawOperator.Trim().Replace("_", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
        return clean switch
        {
            "=" => "eq",
            "!=" or "<>" => "neq",
            "<" => "lt",
            "<=" => "lte",
            ">" => "gt",
            ">=" => "gte",
            "in" => "inlist",
            "notin" => "notinlist",
            _ => clean,
        };
    }

    /// <summary>
    /// 按感叹号转义符转义 LIKE 与 ILIKE 模式中的通配符
    /// </summary>
    /// <param name="raw">原始输入值</param>
    /// <returns>转义后的安全匹配串</returns>
    private static string EscapeLike(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return string.Empty;
        }

        return raw
            .Replace("!", "!!", StringComparison.Ordinal)
            .Replace("%", "!%", StringComparison.Ordinal)
            .Replace("_", "!_", StringComparison.Ordinal);
    }

    /// <summary>
    /// 从显式数组或逗号分隔字符串提取 inList 与 notInList 的多值集合
    /// </summary>
    /// <param name="values">可选数组参数</param>
    /// <param name="fallbackText">可选逗号分隔回退文本</param>
    /// <returns>去除空白项后的值列表</returns>
    private static List<string> ExtractListValues(string[]? values, string? fallbackText)
    {
        var result = new List<string>();
        if (values is { Length: > 0 })
        {
            foreach (var item in values)
            {
                if (item != null)
                {
                    result.Add(item);
                }
            }

            return result;
        }

        if (string.IsNullOrWhiteSpace(fallbackText))
        {
            return result;
        }

        foreach (var part in fallbackText.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            result.Add(part);
        }

        return result;
    }

    /// <summary>
    /// 根据数据库方言与已知列声明类型将字符串输入转换为强类型兼容参数, 防止 PostgreSQL 隐式类型冲突
    /// </summary>
    /// <param name="engine">数据库引擎标识</param>
    /// <param name="quotedCol">转义后的原列标识符</param>
    /// <param name="textCastCol">显式转文本的列表达式</param>
    /// <param name="declaredType">可选列声明类型</param>
    /// <param name="rawValue">原始字符串值</param>
    /// <returns>左侧列表达式与转换后的绑定参数值</returns>
    private static (string ColumnExpr, object Value) CoerceColumnAndValue(
        string engine,
        string quotedCol,
        string textCastCol,
        string? declaredType,
        string rawValue)
    {
        if (string.IsNullOrWhiteSpace(declaredType))
        {
            return (quotedCol, CoerceUntypedScalar(rawValue));
        }

        var lower = declaredType.Trim().ToLowerInvariant();
        if (lower.Contains("char", StringComparison.Ordinal) ||
            lower.Contains("text", StringComparison.Ordinal) ||
            lower.Contains("clob", StringComparison.Ordinal) ||
            lower is "name" or "citext")
        {
            return (quotedCol, rawValue);
        }

        if (lower.StartsWith("bool", StringComparison.Ordinal) || lower == "bit(1)")
        {
            if (bool.TryParse(rawValue, out var b))
            {
                return (quotedCol, b);
            }
            if (rawValue is "1" or "t" or "yes")
            {
                return (quotedCol, true);
            }
            if (rawValue is "0" or "f" or "no")
            {
                return (quotedCol, false);
            }
        }

        if (lower.Contains("int", StringComparison.Ordinal) ||
            lower.Contains("serial", StringComparison.Ordinal))
        {
            if (long.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l))
            {
                return (quotedCol, l);
            }
        }

        if (lower.Contains("numeric", StringComparison.Ordinal) ||
            lower.Contains("decimal", StringComparison.Ordinal) ||
            lower == "money")
        {
            if (decimal.TryParse(rawValue, NumberStyles.Number, CultureInfo.InvariantCulture, out var dec))
            {
                return (quotedCol, dec);
            }
        }

        if (lower.Contains("float", StringComparison.Ordinal) ||
            lower.Contains("double", StringComparison.Ordinal) ||
            lower.Contains("real", StringComparison.Ordinal))
        {
            if (double.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var dbl) &&
                double.IsFinite(dbl))
            {
                return (quotedCol, dbl);
            }
        }

        if (lower == "uuid" && Guid.TryParse(rawValue, out var guid))
        {
            return (quotedCol, guid);
        }

        if (engine == DataStudioEngines.Postgres)
        {
            if (lower == "date" && DateOnly.TryParse(rawValue, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
            {
                return (quotedCol, d);
            }
            if (lower.StartsWith("timestamp", StringComparison.Ordinal) &&
                DateTimeOffset.TryParse(rawValue, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
            {
                return (quotedCol, lower.Contains("with time zone", StringComparison.Ordinal) || lower == "timestamptz"
                    ? dto.UtcDateTime
                    : DateTime.SpecifyKind(dto.DateTime, DateTimeKind.Unspecified));
            }
            if (lower.StartsWith("time", StringComparison.Ordinal) &&
                TimeOnly.TryParse(rawValue, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
            {
                return (quotedCol, t);
            }

            // 对枚举, 网络类型或 JSON 等 PostgreSQL 强类型列采用安全文本转换比较
            return (textCastCol, rawValue);
        }

        return (quotedCol, CoerceUntypedScalar(rawValue));
    }

    /// <summary>
    /// 在未知列类型时按整数, 浮点数, 布尔值或原始字符串顺序推断标量参数
    /// </summary>
    /// <param name="raw">原始文本</param>
    /// <returns>推断出的参数值</returns>
    private static object CoerceUntypedScalar(string raw)
    {
        if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var longVal))
        {
            return longVal;
        }
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var doubleVal) &&
            double.IsFinite(doubleVal))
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
