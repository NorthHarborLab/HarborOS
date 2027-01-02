using System.Text;

namespace MistyBerry.DataStudio;

/// <summary>
/// 表示切分后的单条 SQL 语句及其读写分类
/// </summary>
/// <param name="Text">去除首尾空白与结尾分号的原始语句文本</param>
/// <param name="Classification">语句分类 read, write 或 ddl</param>
/// <param name="Keyword">决定分类的大写首关键字</param>
public sealed record SqlStatementInfo(
    string Text,
    string Classification,
    string Keyword);

/// <summary>
/// 剥离注释与字符串字面量后切分多语句并按首关键字分类为 read, write 或 ddl
/// </summary>
public static class SqlStatementClassifier
{
    /// <summary>
    /// 只读查询分类
    /// </summary>
    public const string Read = "read";

    /// <summary>
    /// 数据写入分类
    /// </summary>
    public const string Write = "write";

    /// <summary>
    /// 结构变更分类
    /// </summary>
    public const string Ddl = "ddl";

    /// <summary>
    /// 判定为只读查询的首关键字集合
    /// </summary>
    private static readonly HashSet<string> ReadKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT",
        "SHOW",
        "DESCRIBE",
        "DESC",
        "VALUES",
        "TABLE",
    };

    /// <summary>
    /// 判定为数据写入的首关键字集合
    /// </summary>
    private static readonly HashSet<string> WriteKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "INSERT",
        "UPDATE",
        "DELETE",
        "REPLACE",
        "MERGE",
        "CALL",
        "DO",
        "COPY",
    };

    /// <summary>
    /// 判定为结构或库级变更的首关键字集合
    /// </summary>
    private static readonly HashSet<string> DdlKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "CREATE",
        "ALTER",
        "DROP",
        "TRUNCATE",
        "VACUUM",
        "REINDEX",
        "ATTACH",
        "DETACH",
        "GRANT",
        "REVOKE",
        "COMMENT",
        "RENAME",
        "ANALYZE",
        "OPTIMIZE",
    };

    /// <summary>
    /// 即使不带等号赋值也会产生持久化副作用的 SQLite PRAGMA 名称集合
    /// </summary>
    private static readonly HashSet<string> MutatingPragmas = new(StringComparer.OrdinalIgnoreCase)
    {
        "writable_schema",
        "incremental_vacuum",
        "wal_checkpoint",
        "optimize",
        "shrink_memory",
    };

    /// <summary>
    /// 切分并分类 SQL 批次中的每条语句, 空批次抛出 400 db_sql_empty
    /// </summary>
    /// <param name="sql">用户提交的 SQL 文本</param>
    /// <returns>按出现顺序排列的语句列表</returns>
    public static IReadOnlyList<SqlStatementInfo> Split(string? sql)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            throw new DataStudioException(400, "db_sql_empty", "提交的 SQL 语句不能为空");
        }

        var rawSegments = SplitTopLevelStatements(sql);
        var results = new List<SqlStatementInfo>(rawSegments.Count);
        foreach (var rawSegment in rawSegments)
        {
            // MySQL 可执行注释不能按普通注释忽略
            if (rawSegment.Contains("/*!", StringComparison.Ordinal) ||
                rawSegment.Contains("/*M!", StringComparison.OrdinalIgnoreCase))
            {
                throw new DataStudioException(400, "db_executable_comment", "请展开可执行注释后再提交 SQL");
            }
            var tokens = TokenizeSanitized(rawSegment);
            if (tokens.Count == 0)
            {
                continue;
            }

            var (classification, keyword) = ClassifyTokens(tokens);
            results.Add(new SqlStatementInfo(rawSegment.Trim(), classification, keyword));
        }

        if (results.Count == 0)
        {
            throw new DataStudioException(400, "db_sql_empty", "剥离注释后未包含任何可执行 SQL 语句");
        }

        return results;
    }

    /// <summary>
    /// 返回整个批次的最高风险分类, 优先级 ddl 高于 write 高于 read
    /// </summary>
    /// <param name="sql">用户提交的 SQL 文本</param>
    /// <returns>批次整体分类</returns>
    public static string Classify(string? sql)
    {
        var statements = Split(sql);
        var hasWrite = false;
        foreach (var statement in statements)
        {
            if (string.Equals(statement.Classification, Ddl, StringComparison.Ordinal))
            {
                return Ddl;
            }

            if (string.Equals(statement.Classification, Write, StringComparison.Ordinal))
            {
                hasWrite = true;
            }
        }

        return hasWrite ? Write : Read;
    }

    /// <summary>
    /// 跟踪顶层 CREATE 或 ALTER 触发器, 函数, 存储过程与事件的 BEGIN 至 END 复合语句块嵌套深度
    /// </summary>
    internal struct CompoundBlockTracker
    {
        /// <summary>
        /// 当前语句首个顶层关键字
        /// </summary>
        private string? _firstWord;

        /// <summary>
        /// 当前圆括号嵌套深度
        /// </summary>
        private int _parenDepth;

        /// <summary>
        /// 当前语句是否已识别为可包含 BEGIN 复合体的触发器或例程定义头部
        /// </summary>
        private bool _isCompoundHeader;

        /// <summary>
        /// 是否已进入复合体顶层 BEGIN 块内部
        /// </summary>
        private bool _enteredCompoundBody;

        /// <summary>
        /// 当前尚未闭合的 BEGIN 与 CASE 嵌套层数
        /// </summary>
        private int _blockDepth;

        /// <summary>
        /// 是否刚扫描到待根据后继词元区分 END IF 与真实块闭合的 END 关键字
        /// </summary>
        private bool _pendingEnd;

        /// <summary>
        /// 判断当前分号是否处于未闭合的复合语句块内部
        /// </summary>
        public readonly bool IsInsideBlock => _blockDepth > 0;

        /// <summary>
        /// 在单条顶层语句切分完成后重置全部跟踪状态
        /// </summary>
        public void Reset()
        {
            _firstWord = null;
            _parenDepth = 0;
            _isCompoundHeader = false;
            _enteredCompoundBody = false;
            _blockDepth = 0;
            _pendingEnd = false;
        }

        /// <summary>
        /// 处理剥离注释与引号后的顶层标识符词元并更新复合块嵌套计数
        /// </summary>
        /// <param name="upperWord">已转为大写的词元文本</param>
        /// <param name="precededByDot">该词元前是否紧邻点号成员限定符</param>
        public void OnWord(string upperWord, bool precededByDot)
        {
            if (precededByDot)
            {
                ResolvePendingEndForSymbol();
                return;
            }

            if (_pendingEnd)
            {
                _pendingEnd = false;
                if (upperWord is "IF" or "LOOP" or "WHILE" or "REPEAT")
                {
                    return;
                }

                if (upperWord == "CASE")
                {
                    DecrementBlock();
                    return;
                }

                DecrementBlock();
            }

            if (_firstWord == null)
            {
                _firstWord = upperWord;
                return;
            }

            if (!_enteredCompoundBody)
            {
                if (!_isCompoundHeader)
                {
                    if ((_firstWord == "CREATE" || _firstWord == "ALTER") &&
                        _parenDepth == 0 &&
                        upperWord is "TRIGGER" or "PROCEDURE" or "FUNCTION" or "EVENT")
                    {
                        _isCompoundHeader = true;
                    }
                }
                else if (_parenDepth == 0 && upperWord == "BEGIN")
                {
                    _enteredCompoundBody = true;
                    _blockDepth = 1;
                }

                return;
            }

            if (upperWord is "BEGIN" or "CASE")
            {
                _blockDepth++;
            }
            else if (upperWord == "END")
            {
                _pendingEnd = true;
            }
        }

        /// <summary>
        /// 处理非空白且非注释的符号或字面量边界, 结算悬置的 END 关键字并维护括号深度
        /// </summary>
        /// <param name="symbol">当前非空白语法字符</param>
        public void OnSymbol(char symbol)
        {
            ResolvePendingEndForSymbol();
            if (symbol == '(')
            {
                _parenDepth++;
            }
            else if (symbol == ')')
            {
                _parenDepth = Math.Max(0, _parenDepth - 1);
            }
        }

        /// <summary>
        /// 当 END 后紧跟分号, 右括号或运算符等非关键字时确认闭合一层复合块
        /// </summary>
        private void ResolvePendingEndForSymbol()
        {
            if (!_pendingEnd)
            {
                return;
            }

            _pendingEnd = false;
            DecrementBlock();
        }

        /// <summary>
        /// 安全递减一层复合块深度并在归零时退出复合体模式
        /// </summary>
        private void DecrementBlock()
        {
            if (_blockDepth > 0)
            {
                _blockDepth--;
            }

            if (_blockDepth == 0)
            {
                _enteredCompoundBody = false;
            }
        }
    }

    /// <summary>
    /// 在跳过单行注释, 多行注释, 引号字面量及触发器或例程 BEGIN...END 复合块的前提下按顶层分号切分原始 SQL 文本
    /// </summary>
    /// <param name="sql">完整 SQL 文本</param>
    /// <returns>未为空白的原始单条语句片段列表</returns>
    private static List<string> SplitTopLevelStatements(string sql)
    {
        var segments = new List<string>();
        var tracker = new CompoundBlockTracker();
        var lastSigChar = '\0';
        var start = 0;
        var index = 0;
        var length = sql.Length;

        while (index < length)
        {
            var ch = sql[index];
            if (char.IsWhiteSpace(ch))
            {
                index++;
                continue;
            }

            if (ch == '-' && index + 1 < length && sql[index + 1] == '-')
            {
                index = SkipToLineEnd(sql, index + 2);
                continue;
            }

            if (ch == '#')
            {
                index = SkipToLineEnd(sql, index + 1);
                continue;
            }

            if (ch == '/' && index + 1 < length && sql[index + 1] == '*')
            {
                index = SkipBlockComment(sql, index + 2);
                continue;
            }

            if (ch is '\'' or '"' or '`')
            {
                tracker.OnSymbol(ch);
                lastSigChar = ch;
                index = SkipQuotedSpan(sql, index, ch);
                continue;
            }

            if (ch == '[')
            {
                tracker.OnSymbol(ch);
                lastSigChar = ']';
                index = SkipBracketSpan(sql, index);
                continue;
            }

            if (ch == '$' && TryReadDollarTag(sql, index, out var tag))
            {
                tracker.OnSymbol(ch);
                lastSigChar = '$';
                index = SkipDollarQuotedSpan(sql, index, tag);
                continue;
            }

            if (char.IsLetter(ch) || ch == '_')
            {
                var wordStart = index;
                index++;
                while (index < length && (char.IsLetterOrDigit(sql[index]) || sql[index] == '_'))
                {
                    index++;
                }

                tracker.OnWord(sql[wordStart..index].ToUpperInvariant(), lastSigChar == '.');
                lastSigChar = 'W';
                continue;
            }

            if (ch == ';')
            {
                tracker.OnSymbol(';');
                if (tracker.IsInsideBlock)
                {
                    lastSigChar = ';';
                    index++;
                    continue;
                }

                var slice = sql[start..index].Trim();
                if (slice.Length > 0)
                {
                    segments.Add(slice);
                }

                tracker.Reset();
                lastSigChar = '\0';
                index++;
                start = index;
                continue;
            }

            tracker.OnSymbol(ch);
            lastSigChar = ch;
            index++;
        }

        if (start < length)
        {
            var tail = sql[start..].Trim();
            if (tail.Length > 0)
            {
                segments.Add(tail);
            }
        }

        return segments;
    }

    /// <summary>
    /// 表示剥离注释与字符串字面量后的单个语法词元
    /// </summary>
    /// <param name="Value">词元大写关键字或符号</param>
    /// <param name="Depth">所处圆括号嵌套深度</param>
    private readonly record struct SqlToken(string Value, int Depth);

    /// <summary>
    /// 将单条 SQL 剥离注释与字符串字面量后解析为带括号深度的词元序列
    /// </summary>
    /// <param name="statement">单条 SQL 语句</param>
    /// <returns>词元序列</returns>
    private static List<SqlToken> TokenizeSanitized(string statement)
    {
        var tokens = new List<SqlToken>();
        var depth = 0;
        var index = 0;
        var length = statement.Length;

        while (index < length)
        {
            var ch = statement[index];
            if (char.IsWhiteSpace(ch))
            {
                index++;
                continue;
            }

            if (ch == '-' && index + 1 < length && statement[index + 1] == '-')
            {
                index = SkipToLineEnd(statement, index + 2);
                continue;
            }

            if (ch == '#')
            {
                index = SkipToLineEnd(statement, index + 1);
                continue;
            }

            if (ch == '/' && index + 1 < length && statement[index + 1] == '*')
            {
                index = SkipBlockComment(statement, index + 2);
                continue;
            }

            if (ch == '\'')
            {
                index = SkipQuotedSpan(statement, index, '\'');
                tokens.Add(new SqlToken("<STRING>", depth));
                continue;
            }

            if (ch is '"' or '`')
            {
                var next = SkipQuotedSpan(statement, index, ch);
                tokens.Add(new SqlToken("<IDENT>", depth));
                index = next;
                continue;
            }

            if (ch == '[')
            {
                index = SkipBracketSpan(statement, index);
                tokens.Add(new SqlToken("<IDENT>", depth));
                continue;
            }

            if (ch == '$' && TryReadDollarTag(statement, index, out var tag))
            {
                index = SkipDollarQuotedSpan(statement, index, tag);
                tokens.Add(new SqlToken("<STRING>", depth));
                continue;
            }

            if (ch == '(')
            {
                tokens.Add(new SqlToken("(", depth));
                depth++;
                index++;
                continue;
            }

            if (ch == ')')
            {
                depth = Math.Max(0, depth - 1);
                tokens.Add(new SqlToken(")", depth));
                index++;
                continue;
            }

            if (ch == '=')
            {
                tokens.Add(new SqlToken("=", depth));
                index++;
                continue;
            }

            if (char.IsLetter(ch) || ch == '_')
            {
                var wordStart = index;
                index++;
                while (index < length && (char.IsLetterOrDigit(statement[index]) || statement[index] == '_'))
                {
                    index++;
                }

                tokens.Add(new SqlToken(statement[wordStart..index].ToUpperInvariant(), depth));
                continue;
            }

            index++;
        }

        return tokens;
    }

    /// <summary>
    /// 根据词元序列判定语句属于 read, write 或 ddl
    /// </summary>
    /// <param name="tokens">词元序列</param>
    /// <returns>分类字符串与首关键字</returns>
    private static (string Classification, string Keyword) ClassifyTokens(List<SqlToken> tokens)
    {
        var startIndex = 0;
        while (startIndex < tokens.Count && tokens[startIndex].Value == "(")
        {
            startIndex++;
        }

        if (startIndex >= tokens.Count)
        {
            return (Read, "EMPTY");
        }

        var first = tokens[startIndex].Value;
        if (DdlKeywords.Contains(first))
        {
            return (Ddl, first);
        }

        if (WriteKeywords.Contains(first))
        {
            return (Write, first);
        }

        if (ReadKeywords.Contains(first))
        {
            if (tokens.Any(t => t.Value is "INTO" or "NEXTVAL" or "SETVAL" or "UPDATE"))
            {
                return (Write, first);
            }

            return (Read, first);
        }

        if (string.Equals(first, "PRAGMA", StringComparison.Ordinal))
        {
            var hasEqualsAtTopLevel = tokens.Skip(startIndex + 1)
                .Any(static token => token.Depth == 0 && string.Equals(token.Value, "=", StringComparison.Ordinal));
            var metadataOnly = tokens.Any(t => t.Value is "TABLE_INFO" or "TABLE_XINFO" or "INDEX_INFO"
                or "INDEX_XINFO" or "INDEX_LIST" or "FOREIGN_KEY_LIST" or "TABLE_LIST");
            if (hasEqualsAtTopLevel || (!metadataOnly && tokens.Any(t => t.Value == "(")))
            {
                return (Ddl, "PRAGMA");
            }

            foreach (var token in tokens.Skip(startIndex + 1))
            {
                if (token.Depth == 0 && MutatingPragmas.Contains(token.Value))
                {
                    return (Ddl, "PRAGMA");
                }
            }

            return (Read, "PRAGMA");
        }

        if (string.Equals(first, "EXPLAIN", StringComparison.Ordinal))
        {
            var hasAnalyze = tokens.Skip(startIndex + 1)
                .Take(4)
                .Any(static token => string.Equals(token.Value, "ANALYZE", StringComparison.Ordinal));
            if (!hasAnalyze)
            {
                return (Read, "EXPLAIN");
            }

            foreach (var token in tokens.Skip(startIndex + 1))
            {
                if (string.Equals(token.Value, "ANALYZE", StringComparison.Ordinal))
                {
                    continue;
                }

                if (DdlKeywords.Contains(token.Value))
                {
                    return (Ddl, "EXPLAIN");
                }

                if (WriteKeywords.Contains(token.Value))
                {
                    return (Write, "EXPLAIN");
                }
            }

            return (Read, "EXPLAIN");
        }

        if (string.Equals(first, "WITH", StringComparison.Ordinal))
        {
            foreach (var token in tokens.Skip(startIndex + 1))
            {
                if (DdlKeywords.Contains(token.Value))
                {
                    return (Ddl, "WITH");
                }

                if (WriteKeywords.Contains(token.Value))
                {
                    return (Write, "WITH");
                }
            }

            return (Read, "WITH");
        }

        return (Write, first);
    }

    /// <summary>
    /// 跳过单行注释直至换行符或文本末尾
    /// </summary>
    /// <param name="text">源文本</param>
    /// <param name="index">注释内容起始索引</param>
    /// <returns>换行后的下一字符索引</returns>
    private static int SkipToLineEnd(string text, int index)
    {
        while (index < text.Length && text[index] is not '\n' and not '\r')
        {
            index++;
        }

        return index;
    }

    /// <summary>
    /// 跳过多行块注释直至闭合标记或文本末尾
    /// </summary>
    /// <param name="text">源文本</param>
    /// <param name="index">块注释内容起始索引</param>
    /// <returns>闭合标记后的下一字符索引</returns>
    private static int SkipBlockComment(string text, int index)
    {
        while (index + 1 < text.Length)
        {
            if (text[index] == '*' && text[index + 1] == '/')
            {
                return index + 2;
            }

            index++;
        }

        return text.Length;
    }

    /// <summary>
    /// 跳过单引号, 双引号或反引号包裹的字面量并处理反斜杠与双写引号转义
    /// </summary>
    /// <param name="text">源文本</param>
    /// <param name="startIndex">起始引号索引</param>
    /// <param name="quote">引号字符</param>
    /// <returns>闭合引号后的下一字符索引</returns>
    private static int SkipQuotedSpan(string text, int startIndex, char quote)
    {
        var index = startIndex + 1;
        while (index < text.Length)
        {
            var current = text[index];
            if (current == '\\' && quote is '\'' or '"')
            {
                index += 2;
                continue;
            }

            if (current == quote)
            {
                if (index + 1 < text.Length && text[index + 1] == quote)
                {
                    index += 2;
                    continue;
                }

                return index + 1;
            }

            index++;
        }

        return text.Length;
    }

    /// <summary>
    /// 跳过方括号包裹的标识符字面量
    /// </summary>
    /// <param name="text">源文本</param>
    /// <param name="startIndex">左方括号索引</param>
    /// <returns>闭合右方括号后的下一字符索引</returns>
    private static int SkipBracketSpan(string text, int startIndex)
    {
        var index = startIndex + 1;
        while (index < text.Length)
        {
            if (text[index] == ']')
            {
                if (index + 1 < text.Length && text[index + 1] == ']')
                {
                    index += 2;
                    continue;
                }

                return index + 1;
            }

            index++;
        }

        return text.Length;
    }

    /// <summary>
    /// 尝试在当前美元符号处识别 PostgreSQL 美元引号起始标签
    /// </summary>
    /// <param name="text">源文本</param>
    /// <param name="startIndex">起始美元符号索引</param>
    /// <param name="tag">解析出的完整美元引号标签如 $$ 或 $body$</param>
    /// <returns>命中合法美元引号标签时返回 true</returns>
    private static bool TryReadDollarTag(string text, int startIndex, out string tag)
    {
        tag = string.Empty;
        var index = startIndex + 1;
        if (index < text.Length && text[index] == '$')
        {
            tag = "$$";
            return true;
        }

        if (index >= text.Length || !(char.IsLetter(text[index]) || text[index] == '_'))
        {
            return false;
        }

        var builder = new StringBuilder("$");
        while (index < text.Length && (char.IsLetterOrDigit(text[index]) || text[index] == '_'))
        {
            builder.Append(text[index]);
            index++;
        }

        if (index < text.Length && text[index] == '$')
        {
            builder.Append('$');
            tag = builder.ToString();
            return true;
        }

        return false;
    }

    /// <summary>
    /// 跳过 PostgreSQL 美元引号字面量直至匹配的闭合标签
    /// </summary>
    /// <param name="text">源文本</param>
    /// <param name="startIndex">起始标签首字符索引</param>
    /// <param name="tag">匹配的美元引号标签</param>
    /// <returns>闭合标签后的下一字符索引</returns>
    private static int SkipDollarQuotedSpan(string text, int startIndex, string tag)
    {
        var bodyStart = startIndex + tag.Length;
        var closeIndex = text.IndexOf(tag, bodyStart, StringComparison.Ordinal);
        return closeIndex < 0 ? text.Length : closeIndex + tag.Length;
    }
}
