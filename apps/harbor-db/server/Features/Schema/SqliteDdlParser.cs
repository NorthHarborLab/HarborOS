using System.Text.RegularExpressions;

namespace MistyBerry.DataStudio;

/// <summary>
/// 提供 SQLite 原始建表, 索引与触发器 DDL 文本的零反射词法解析辅助能力
/// </summary>
internal static class SqliteDdlParser
{
    /// <summary>
    /// 匹配 SQLite 触发器头部时机, 事件与目标表的编译期正则表达式
    /// </summary>
    private static readonly Regex TriggerHeaderPattern = new(
        @"(?is)^\s*CREATE\s+(?:TEMP(?:ORARY)?\s+)?TRIGGER\s+(?:IF\s+NOT\s+EXISTS\s+)?(?<name>""[^""]+""|`[^`]+`|\[[^\]]+\]|[A-Za-z_][A-Za-z0-9_]*)\s+(?<timing>BEFORE|AFTER|INSTEAD\s+OF)\s+(?<event>INSERT|DELETE|UPDATE(?:\s+OF\s+.+?)?)\s+ON\s+(?<table>""[^""]+""|`[^`]+`|\[[^\]]+\]|[A-Za-z_][A-Za-z0-9_]*)(?<rest>.*)$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// 匹配列定义内 GENERATED ALWAYS AS 或简写 AS 生成表达式的正则表达式
    /// </summary>
    private static readonly Regex GeneratedColumnPattern = new(
        @"(?is)\b(?:GENERATED\s+ALWAYS\s+)?AS\s*\((?<expr>.+)\)\s*(?<kind>STORED|VIRTUAL)?\b",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// 匹配列定义内 COLLATE 排序规则名称的正则表达式
    /// </summary>
    private static readonly Regex CollatePattern = new(
        @"(?i)\bCOLLATE\s+(?<coll>""[^""]+""|[A-Za-z_][A-Za-z0-9_]*)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// 保存从 SQLite CREATE TABLE 文本提取的扩展元数据快照
    /// </summary>
    /// <param name="TableComment">表级注释文本</param>
    /// <param name="WithoutRowId">是否包含 WITHOUT ROWID 选项</param>
    /// <param name="Strict">是否包含 STRICT 选项</param>
    /// <param name="AutoIncrementColumns">标记了 AUTOINCREMENT 的列名集合</param>
    /// <param name="ColumnComments">按列名索引的行内注释映射</param>
    /// <param name="GeneratedExpressions">按列名索引的生成列公式与存储类型映射</param>
    /// <param name="ColumnCollations">按列名索引的排序规则映射</param>
    /// <param name="Checks">解析出的表级与列级 CHECK 约束数组</param>
    internal sealed record ParsedSqliteTableDdl(
        string? TableComment,
        bool WithoutRowId,
        bool Strict,
        HashSet<string> AutoIncrementColumns,
        Dictionary<string, string> ColumnComments,
        Dictionary<string, (string Expression, string Kind)> GeneratedExpressions,
        Dictionary<string, string> ColumnCollations,
        TableCheckDesign[] Checks);

    /// <summary>
    /// 解析 SQLite CREATE TABLE 语句中的表选项, 行注释, 自增标记, 生成列公式与 CHECK 约束
    /// </summary>
    /// <param name="ddl">sqlite_master 中的原始建表 SQL</param>
    /// <returns>结构化扩展属性快照</returns>
    public static ParsedSqliteTableDdl ParseCreateTable(string? ddl)
    {
        var autoInc = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var colComments = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var generated = new Dictionary<string, (string Expression, string Kind)>(StringComparer.OrdinalIgnoreCase);
        var collations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var checks = new List<TableCheckDesign>();

        if (string.IsNullOrWhiteSpace(ddl))
        {
            return new ParsedSqliteTableDdl(null, false, false, autoInc, colComments, generated, collations, []);
        }

        var openParen = FindTopLevelOpenParen(ddl);
        var closeParen = openParen >= 0 ? FindMatchingCloseParen(ddl, openParen) : -1;
        if (openParen < 0 || closeParen <= openParen)
        {
            return new ParsedSqliteTableDdl(null, false, false, autoInc, colComments, generated, collations, []);
        }

        var tail = ddl[(closeParen + 1)..];
        var withoutRowId = Regex.IsMatch(tail, @"(?i)\bWITHOUT\s+ROWID\b", RegexOptions.CultureInvariant);
        var strict = Regex.IsMatch(tail, @"(?i)\bSTRICT\b", RegexOptions.CultureInvariant);

        var body = ddl[(openParen + 1)..closeParen];
        var tableComment = ExtractLeadingTableComment(body);

        var entries = SplitTableEntriesWithTrailingComments(body);
        var checkSeq = 1;
        foreach (var (clause, comment) in entries)
        {
            var trimmed = StripLeadingComments(clause).Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (IsTableConstraintClause(trimmed))
            {
                var tableCheck = TryExtractTableCheck(trimmed, ref checkSeq);
                if (tableCheck is not null)
                {
                    checks.Add(tableCheck);
                }

                continue;
            }

            var (colName, remainder) = ReadLeadingIdentifier(trimmed);
            if (string.IsNullOrWhiteSpace(colName))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(comment))
            {
                colComments[colName] = comment;
            }

            if (Regex.IsMatch(remainder, @"(?i)\bAUTOINCREMENT\b", RegexOptions.CultureInvariant))
            {
                autoInc.Add(colName);
            }

            var collMatch = CollatePattern.Match(remainder);
            if (collMatch.Success)
            {
                collations[colName] = UnquoteIdentifier(collMatch.Groups["coll"].Value);
            }

            var genMatch = GeneratedColumnPattern.Match(remainder);
            if (genMatch.Success)
            {
                var expr = ExtractBalancedCheckOrGenParen(remainder, "AS") ?? genMatch.Groups["expr"].Value.Trim();
                var kind = string.IsNullOrWhiteSpace(genMatch.Groups["kind"].Value)
                    ? "VIRTUAL"
                    : genMatch.Groups["kind"].Value.ToUpperInvariant();
                generated[colName] = (expr, kind);
            }

            var inlineCheck = TryExtractInlineColumnCheck(colName, remainder, ref checkSeq);
            if (inlineCheck is not null)
            {
                checks.Add(inlineCheck);
            }
        }

        return new ParsedSqliteTableDdl(
            tableComment,
            withoutRowId,
            strict,
            autoInc,
            colComments,
            generated,
            collations,
            checks.ToArray());
    }

    /// <summary>
    /// 从 sqlite_master 中的视图或表 DDL 提取首行说明注释
    /// </summary>
    /// <param name="ddl">原始 SQL 定义</param>
    /// <returns>提取到的注释文本或空值</returns>
    public static string? ExtractObjectComment(string? ddl)
    {
        if (string.IsNullOrWhiteSpace(ddl))
        {
            return null;
        }

        var openParen = FindTopLevelOpenParen(ddl);
        if (openParen >= 0)
        {
            var closeParen = FindMatchingCloseParen(ddl, openParen);
            if (closeParen > openParen)
            {
                var inside = ExtractLeadingTableComment(ddl[(openParen + 1)..closeParen]);
                if (!string.IsNullOrWhiteSpace(inside))
                {
                    return inside;
                }
            }
        }

        foreach (var rawLine in ddl.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("--", StringComparison.Ordinal))
            {
                var text = line[2..].Trim();
                if (text.StartsWith("@comment:", StringComparison.OrdinalIgnoreCase))
                {
                    text = text[9..].Trim();
                }

                return text.Length > 0 ? text : null;
            }
        }

        return null;
    }

    /// <summary>
    /// 从 SQLite CREATE INDEX 语句中提取可选的局部索引 WHERE 子句
    /// </summary>
    /// <param name="indexSql">CREATE INDEX 原始 SQL</param>
    /// <returns>WHERE 过滤表达式或空值</returns>
    public static string? ExtractIndexWhereClause(string? indexSql)
    {
        if (string.IsNullOrWhiteSpace(indexSql))
        {
            return null;
        }

        var openParen = FindTopLevelOpenParen(indexSql);
        if (openParen < 0)
        {
            return null;
        }

        var closeParen = FindMatchingCloseParen(indexSql, openParen);
        if (closeParen < 0 || closeParen + 1 >= indexSql.Length)
        {
            return null;
        }

        var tail = indexSql[(closeParen + 1)..].Trim().TrimEnd(';').Trim();
        if (tail.StartsWith("WHERE ", StringComparison.OrdinalIgnoreCase))
        {
            return tail[6..].Trim();
        }

        return null;
    }

    /// <summary>
    /// 将 SQLite CREATE TRIGGER 原始语句解析为可视化触发器设计节点
    /// </summary>
    /// <param name="triggerName">触发器名称</param>
    /// <param name="triggerSql">sqlite_master 中的触发器 SQL</param>
    /// <returns>结构化触发器设计记录</returns>
    public static TableTriggerDesign ParseTrigger(string triggerName, string? triggerSql)
    {
        if (string.IsNullOrWhiteSpace(triggerSql))
        {
            return new TableTriggerDesign(
                Name: triggerName,
                OriginalName: triggerName,
                Timing: "AFTER",
                Events: ["INSERT"],
                Body: "BEGIN SELECT 1; END",
                BodySql: "BEGIN SELECT 1; END",
                ForEach: "ROW",
                Level: "ROW");
        }

        var match = TriggerHeaderPattern.Match(triggerSql.Trim());
        if (!match.Success)
        {
            return new TableTriggerDesign(
                Name: triggerName,
                OriginalName: triggerName,
                Timing: "AFTER",
                Events: ["INSERT"],
                Body: triggerSql.Trim(),
                BodySql: triggerSql.Trim(),
                ForEach: "ROW",
                Level: "ROW",
                Definition: triggerSql.Trim());
        }

        var timing = Regex.Replace(match.Groups["timing"].Value.Trim(), @"\s+", " ").ToUpperInvariant();
        var rawEvent = match.Groups["event"].Value.Trim();
        var eventKey = rawEvent.StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase)
            ? "UPDATE"
            : rawEvent.ToUpperInvariant();
        var rest = match.Groups["rest"].Value.Trim();

        if (rest.StartsWith("FOR EACH ROW", StringComparison.OrdinalIgnoreCase))
        {
            rest = rest[12..].Trim();
        }

        string? whenCondition = null;
        var beginMatch = Regex.Match(rest, @"(?i)\bBEGIN\b", RegexOptions.CultureInvariant);
        if (beginMatch.Success)
        {
            var beforeBegin = rest[..beginMatch.Index].Trim();
            if (beforeBegin.StartsWith("WHEN ", StringComparison.OrdinalIgnoreCase))
            {
                whenCondition = beforeBegin[5..].Trim();
                if (whenCondition.StartsWith('(') && whenCondition.EndsWith(')') && whenCondition.Length >= 2)
                {
                    whenCondition = whenCondition[1..^1].Trim();
                }
            }

            var body = rest[beginMatch.Index..].Trim().TrimEnd(';').Trim();
            return new TableTriggerDesign(
                Name: triggerName,
                OriginalName: triggerName,
                Timing: timing,
                Events: [eventKey],
                Body: body,
                BodySql: body,
                ForEach: "ROW",
                Level: "ROW",
                WhenCondition: whenCondition,
                Enabled: true,
                Definition: triggerSql.Trim());
        }

        return new TableTriggerDesign(
            Name: triggerName,
            OriginalName: triggerName,
            Timing: timing,
            Events: [eventKey],
            Body: rest,
            BodySql: rest,
            ForEach: "ROW",
            Level: "ROW",
            WhenCondition: whenCondition,
            Enabled: true,
            Definition: triggerSql.Trim());
    }

    /// <summary>
    /// 从 SQLite CREATE VIEW 语句中剥离头部保留纯净的 SELECT 查询文本
    /// </summary>
    /// <param name="viewSql">sqlite_master 中的原始视图 SQL</param>
    /// <returns>核心 SELECT 查询语句</returns>
    public static string ExtractViewSelectSql(string? viewSql)
    {
        if (string.IsNullOrWhiteSpace(viewSql))
        {
            return "SELECT 1";
        }

        var match = Regex.Match(
            viewSql,
            @"(?is)^\s*CREATE\s+(?:TEMP(?:ORARY)?\s+)?VIEW\s+(?:IF\s+NOT\s+EXISTS\s+)?(?:""[^""]+""|`[^`]+`|\[[^\]]+\]|[A-Za-z_][A-Za-z0-9_]*)(?:\s*\([^\)]*\))?\s+AS\s+(?<body>.+)$",
            RegexOptions.CultureInvariant);
        if (match.Success)
        {
            return match.Groups["body"].Value.Trim().TrimEnd(';').Trim();
        }

        return viewSql.Trim().TrimEnd(';').Trim();
    }

    /// <summary>
    /// 在跳过注释与引号字面量的前提下定位建表语句首个顶层左圆括号
    /// </summary>
    /// <param name="sql">原始 SQL 文本</param>
    /// <returns>左圆括号索引, 未找到时返回 -1</returns>
    private static int FindTopLevelOpenParen(string sql)
    {
        var i = 0;
        while (i < sql.Length)
        {
            var ch = sql[i];
            if (ch == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                while (i < sql.Length && sql[i] is not '\n' and not '\r')
                {
                    i++;
                }

                continue;
            }

            if (ch == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < sql.Length && !(sql[i] == '*' && sql[i + 1] == '/'))
                {
                    i++;
                }

                i += 2;
                continue;
            }

            if (ch is '\'' or '"' or '`')
            {
                i = SkipQuoted(sql, i, ch);
                continue;
            }

            if (ch == '[')
            {
                while (i < sql.Length && sql[i] != ']')
                {
                    i++;
                }

                i++;
                continue;
            }

            if (ch == '(')
            {
                return i;
            }

            i++;
        }

        return -1;
    }

    /// <summary>
    /// 查找与给定左圆括号配对的闭合右圆括号位置
    /// </summary>
    /// <param name="sql">原始 SQL 文本</param>
    /// <param name="openIndex">左圆括号起始索引</param>
    /// <returns>闭合右圆括号索引, 未闭合时返回 -1</returns>
    private static int FindMatchingCloseParen(string sql, int openIndex)
    {
        var depth = 0;
        var i = openIndex;
        while (i < sql.Length)
        {
            var ch = sql[i];
            if (ch == '-' && i + 1 < sql.Length && sql[i + 1] == '-')
            {
                while (i < sql.Length && sql[i] is not '\n' and not '\r')
                {
                    i++;
                }

                continue;
            }

            if (ch == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < sql.Length && !(sql[i] == '*' && sql[i + 1] == '/'))
                {
                    i++;
                }

                i += 2;
                continue;
            }

            if (ch is '\'' or '"' or '`')
            {
                i = SkipQuoted(sql, i, ch);
                continue;
            }

            if (ch == '(')
            {
                depth++;
            }
            else if (ch == ')')
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }

            i++;
        }

        return -1;
    }

    /// <summary>
    /// 跳过引号包裹的字符串或标识符字面量
    /// </summary>
    /// <param name="text">源文本</param>
    /// <param name="start">起始引号位置</param>
    /// <param name="quote">引号字符</param>
    /// <returns>闭合引号后的下一个字符索引</returns>
    private static int SkipQuoted(string text, int start, char quote)
    {
        var i = start + 1;
        while (i < text.Length)
        {
            if (text[i] == quote)
            {
                if (i + 1 < text.Length && text[i + 1] == quote)
                {
                    i += 2;
                    continue;
                }

                return i + 1;
            }

            i++;
        }

        return text.Length;
    }

    /// <summary>
    /// 提取 CREATE TABLE 圆括号内部顶部的约定表注释行
    /// </summary>
    /// <param name="body">建表括号内的主体文本</param>
    /// <returns>表级注释或空值</returns>
    private static string? ExtractLeadingTableComment(string body)
    {
        foreach (var rawLine in body.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith("/* @table-comment:", StringComparison.OrdinalIgnoreCase) &&
                line.EndsWith("*/", StringComparison.Ordinal))
            {
                return line[18..^2].Trim();
            }

            if (line.StartsWith("-- @table:", StringComparison.OrdinalIgnoreCase))
            {
                return line[10..].Trim();
            }

            break;
        }

        return null;
    }

    /// <summary>
    /// 按顶层逗号拆分 CREATE TABLE 内部条目并捕获紧随逗号后的单行字段注释
    /// </summary>
    /// <param name="body">建表圆括号内部文本</param>
    /// <returns>条目子句与行尾注释二元组列表</returns>
    private static List<(string Clause, string? Comment)> SplitTableEntriesWithTrailingComments(string body)
    {
        var result = new List<(string Clause, string? Comment)>();
        var depth = 0;
        var start = 0;
        var i = 0;

        while (i < body.Length)
        {
            var ch = body[i];
            if (ch == '-' && i + 1 < body.Length && body[i + 1] == '-')
            {
                while (i < body.Length && body[i] is not '\n' and not '\r')
                {
                    i++;
                }

                continue;
            }

            if (ch == '/' && i + 1 < body.Length && body[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < body.Length && !(body[i] == '*' && body[i + 1] == '/'))
                {
                    i++;
                }

                i += 2;
                continue;
            }

            if (ch is '\'' or '"' or '`')
            {
                i = SkipQuoted(body, i, ch);
                continue;
            }

            if (ch == '(')
            {
                depth++;
                i++;
                continue;
            }

            if (ch == ')')
            {
                depth = Math.Max(0, depth - 1);
                i++;
                continue;
            }

            if (ch == ',' && depth == 0)
            {
                var clause = body[start..i];
                var nextStart = i + 1;
                string? trailingComment = null;

                // 检查逗号后同一行是否紧跟 -- 字段注释
                var scan = nextStart;
                while (scan < body.Length && body[scan] is ' ' or '\t')
                {
                    scan++;
                }

                if (scan + 1 < body.Length && body[scan] == '-' && body[scan + 1] == '-')
                {
                    var commentStart = scan + 2;
                    var lineEnd = commentStart;
                    while (lineEnd < body.Length && body[lineEnd] is not '\r' and not '\n')
                    {
                        lineEnd++;
                    }

                    trailingComment = body[commentStart..lineEnd].Trim();
                    nextStart = lineEnd;
                }

                var inlineComment = ExtractTrailingInlineComment(clause);
                result.Add((clause, !string.IsNullOrWhiteSpace(trailingComment) ? trailingComment : inlineComment));
                start = nextStart;
                i = nextStart;
                continue;
            }

            i++;
        }

        if (start < body.Length)
        {
            var lastClause = body[start..];
            var inlineComment = ExtractTrailingInlineComment(lastClause);
            result.Add((lastClause, inlineComment));
        }

        return result;
    }

    /// <summary>
    /// 提取单条列定义末尾没有逗号时的行内单行注释
    /// </summary>
    /// <param name="clause">单条定义片段</param>
    /// <returns>注释文本或空值</returns>
    private static string? ExtractTrailingInlineComment(string clause)
    {
        var lines = clause.Split('\n');
        for (var idx = lines.Length - 1; idx >= 0; idx--)
        {
            var line = lines[idx].Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith("--", StringComparison.Ordinal))
            {
                if (line.StartsWith("-- @table:", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return line[2..].Trim();
            }

            var commentPos = FindTopLevelLineComment(line);
            if (commentPos >= 0)
            {
                return line[(commentPos + 2)..].Trim();
            }

            break;
        }

        return null;
    }

    /// <summary>
    /// 查找单行 SQL 片段中不在引号内的双横线注释起始下标
    /// </summary>
    /// <param name="line">单行 SQL 文本</param>
    /// <returns>注释起始下标, 不存在时返回 -1</returns>
    private static int FindTopLevelLineComment(string line)
    {
        var i = 0;
        while (i + 1 < line.Length)
        {
            var ch = line[i];
            if (ch is '\'' or '"' or '`')
            {
                i = SkipQuoted(line, i, ch);
                continue;
            }

            if (ch == '-' && line[i + 1] == '-')
            {
                return i;
            }

            i++;
        }

        return -1;
    }

    /// <summary>
    /// 剥离条目开头的块注释与行注释
    /// </summary>
    /// <param name="clause">原始子句文本</param>
    /// <returns>去除前导注释后的子句</returns>
    private static string StripLeadingComments(string clause)
    {
        var i = 0;
        while (i < clause.Length)
        {
            while (i < clause.Length && char.IsWhiteSpace(clause[i]))
            {
                i++;
            }

            if (i + 1 < clause.Length && clause[i] == '-' && clause[i + 1] == '-')
            {
                while (i < clause.Length && clause[i] is not '\n' and not '\r')
                {
                    i++;
                }

                continue;
            }

            if (i + 1 < clause.Length && clause[i] == '/' && clause[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < clause.Length && !(clause[i] == '*' && clause[i + 1] == '/'))
                {
                    i++;
                }

                i += 2;
                continue;
            }

            break;
        }

        return i < clause.Length ? clause[i..] : string.Empty;
    }

    /// <summary>
    /// 判断建表子句是否属于表级约束而非普通列声明
    /// </summary>
    /// <param name="clause">已剥离前导注释的子句</param>
    /// <returns>属于表级约束时返回 true</returns>
    private static bool IsTableConstraintClause(string clause) =>
        Regex.IsMatch(
            clause,
            @"^(?i)(CONSTRAINT|PRIMARY\s+KEY|UNIQUE|CHECK|FOREIGN\s+KEY)\b",
            RegexOptions.CultureInvariant);

    /// <summary>
    /// 读取列声明开头的标识符并返回列名与后续修饰文本
    /// </summary>
    /// <param name="clause">列定义文本</param>
    /// <returns>列名与剩余定义二元组</returns>
    private static (string Name, string Remainder) ReadLeadingIdentifier(string clause)
    {
        if (clause.Length == 0)
        {
            return (string.Empty, string.Empty);
        }

        var first = clause[0];
        if (first is '"' or '`')
        {
            var end = SkipQuoted(clause, 0, first);
            var raw = clause[..end];
            return (UnquoteIdentifier(raw), clause[end..].Trim());
        }

        if (first == '[')
        {
            var close = clause.IndexOf(']');
            if (close > 0)
            {
                return (clause[1..close], clause[(close + 1)..].Trim());
            }
        }

        var idx = 0;
        while (idx < clause.Length && !char.IsWhiteSpace(clause[idx]) && clause[idx] != '(')
        {
            idx++;
        }

        return (clause[..idx], clause[idx..].Trim());
    }

    /// <summary>
    /// 去除双引号, 反引号或方括号标识符外层转义符号
    /// </summary>
    /// <param name="raw">原始带引号标识符</param>
    /// <returns>还原后的纯标识符文本</returns>
    private static string UnquoteIdentifier(string raw)
    {
        var t = raw.Trim();
        if (t.Length >= 2 && t[0] == '"' && t[^1] == '"')
        {
            return t[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal);
        }

        if (t.Length >= 2 && t[0] == '`' && t[^1] == '`')
        {
            return t[1..^1].Replace("``", "`", StringComparison.Ordinal);
        }

        if (t.Length >= 2 && t[0] == '[' && t[^1] == ']')
        {
            return t[1..^1];
        }

        return t;
    }

    /// <summary>
    /// 尝试从表级约束子句中提取命名或匿名的 CHECK 约束
    /// </summary>
    /// <param name="clause">表级约束子句</param>
    /// <param name="seq">匿名检查约束自增序号</param>
    /// <returns>解析成功时返回检查约束设计项</returns>
    private static TableCheckDesign? TryExtractTableCheck(string clause, ref int seq)
    {
        string? name = null;
        var working = clause;
        if (working.StartsWith("CONSTRAINT ", StringComparison.OrdinalIgnoreCase))
        {
            var afterKeyword = working[11..].TrimStart();
            var (conName, rem) = ReadLeadingIdentifier(afterKeyword);
            name = conName;
            working = rem;
        }

        if (!working.StartsWith("CHECK", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var expr = ExtractBalancedCheckOrGenParen(working, "CHECK");
        if (string.IsNullOrWhiteSpace(expr))
        {
            return null;
        }

        var finalName = string.IsNullOrWhiteSpace(name) ? $"chk_{seq}" : name;
        seq++;
        return new TableCheckDesign(finalName, expr, OriginalName: finalName);
    }

    /// <summary>
    /// 尝试从列定义尾部提取行内 CHECK 约束
    /// </summary>
    /// <param name="columnName">所属列名</param>
    /// <param name="remainder">列修饰文本</param>
    /// <param name="seq">匿名检查约束序号</param>
    /// <returns>存在行内 CHECK 时返回约束设计项</returns>
    private static TableCheckDesign? TryExtractInlineColumnCheck(string columnName, string remainder, ref int seq)
    {
        if (!Regex.IsMatch(remainder, @"(?i)\bCHECK\s*\(", RegexOptions.CultureInvariant))
        {
            return null;
        }

        var expr = ExtractBalancedCheckOrGenParen(remainder, "CHECK");
        if (string.IsNullOrWhiteSpace(expr))
        {
            return null;
        }

        var name = $"chk_{columnName}_{seq}";
        seq++;
        return new TableCheckDesign(name, expr, OriginalName: name);
    }

    /// <summary>
    /// 提取指定关键字如 CHECK 或 AS 后首对平衡圆括号内部的完整表达式
    /// </summary>
    /// <param name="text">包含关键字的 SQL 片段</param>
    /// <param name="keyword">目标前缀关键字</param>
    /// <returns>括号内的表达式文本或空值</returns>
    private static string? ExtractBalancedCheckOrGenParen(string text, string keyword)
    {
        var match = Regex.Match(text, $@"(?i)\b{Regex.Escape(keyword)}\s*\(", RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return null;
        }

        var openIndex = match.Index + match.Length - 1;
        var closeIndex = FindMatchingCloseParen(text, openIndex);
        if (closeIndex <= openIndex)
        {
            return null;
        }

        return text[(openIndex + 1)..closeIndex].Trim();
    }
}
