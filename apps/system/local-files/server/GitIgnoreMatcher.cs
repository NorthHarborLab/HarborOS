namespace Harbor.Files.Server;

/// <summary>
/// 提供零反射的 .gitignore 风格目录索引忽略规则解析与匹配器
/// </summary>
internal sealed class GitIgnoreMatcher
{
    /// <summary>
    /// 系统内置的默认目录索引忽略规则模板
    /// </summary>
    internal const string DefaultIgnoreRulesText = """
        # 版本控制与系统缓存
        .git/
        .svn/
        .hg/
        .cache/
        .local/share/Trash/
        .harbor/

        # 依赖与构建产物
        node_modules/
        .pnpm-store/
        bower_components/
        dist/
        build/
        out/
        target/
        bin/
        obj/
        .artifacts/
        .runtime/

        # 语言与工具链缓存
        __pycache__/
        .venv/
        venv/
        .pytest_cache/
        .mypy_cache/
        .cargo/registry/
        .gradle/
        .idea/

        # 临时与交换文件
        *.tmp
        *.temp
        *.swp
        *.swo
        *~
        .DS_Store
        """;

    /// <summary>
    /// 单个目录内允许自动读取的 .gitignore/.harborignore 最大字节上限
    /// </summary>
    private const long MaxIgnoreFileBytes = 262144;

    /// <summary>
    /// 按生效顺序排列的已编译忽略规则列表
    /// </summary>
    private readonly IgnoreRule[] _rules;

    /// <summary>
    /// 是否无条件排除当前目录及全部后代路径
    /// </summary>
    private readonly bool _excludeSubtree;

    /// <summary>
    /// 获取当前匹配器是否触发整棵子树无条件排除
    /// </summary>
    internal bool IsSubtreeExcluded => _excludeSubtree;

    /// <summary>
    /// 初始化忽略规则匹配器
    /// </summary>
    /// <param name="rules">已解析的规则列表</param>
    /// <param name="excludeSubtree">是否无条件排除整棵子树</param>
    private GitIgnoreMatcher(IgnoreRule[] rules, bool excludeSubtree = false)
    {
        _rules = rules;
        _excludeSubtree = excludeSubtree;
    }

    /// <summary>
    /// 从多行规则文本解析忽略匹配器
    /// </summary>
    /// <param name="rulesText">规则文本</param>
    /// <returns>忽略规则匹配器实例</returns>
    internal static GitIgnoreMatcher Parse(string? rulesText)
    {
        if (string.IsNullOrWhiteSpace(rulesText))
        {
            return new GitIgnoreMatcher([]);
        }

        return new GitIgnoreMatcher(ParseRules(rulesText, ""));
    }

    /// <summary>
    /// 判断指定相对路径是否被当前规则集忽略
    /// </summary>
    /// <param name="relativePath">相对于扫描根目录的正斜杠路径</param>
    /// <param name="isDirectory">目标条目是否为目录</param>
    /// <returns>被忽略时返回真</returns>
    internal bool IsIgnored(string relativePath, bool isDirectory)
    {
        if (_excludeSubtree)
        {
            return true;
        }

        if (_rules.Length == 0 || string.IsNullOrEmpty(relativePath))
        {
            return false;
        }

        var normalized = NormalizeRelativePath(relativePath);
        if (normalized.Length == 0)
        {
            return false;
        }

        // 与 Git 行为一致: 若任一祖先目录被排除且未重新包含, 后代路径不再恢复
        var slashIndex = normalized.IndexOf('/');
        while (slashIndex > 0)
        {
            var ancestor = normalized[..slashIndex];
            if (EvaluateSingle(ancestor, isDirectory: true))
            {
                return true;
            }

            slashIndex = normalized.IndexOf('/', slashIndex + 1);
        }

        return EvaluateSingle(normalized, isDirectory);
    }

    /// <summary>
    /// 读取指定目录下的 .nomedia、.gitignore 与 .harborignore 并返回子匹配器
    /// </summary>
    /// <param name="directoryFullPath">当前目录绝对路径</param>
    /// <param name="directoryRelativePath">当前目录相对于扫描根的路径</param>
    /// <param name="respectGitignore">是否遵循目录内忽略文件</param>
    /// <returns>扩展后的匹配器或原实例</returns>
    internal GitIgnoreMatcher ExtendForDirectory(
        string directoryFullPath,
        string directoryRelativePath,
        bool respectGitignore)
    {
        if (_excludeSubtree)
        {
            return this;
        }

        if (HasUnconditionalSubtreeExclusion(directoryFullPath))
        {
            return new GitIgnoreMatcher(_rules, excludeSubtree: true);
        }

        if (!respectGitignore)
        {
            return this;
        }

        List<IgnoreRule>? extra = null;
        var scope = NormalizeScopePrefix(directoryRelativePath);
        foreach (var fileName in new[] { ".gitignore", ".harborignore" })
        {
            var candidate = Path.Combine(directoryFullPath, fileName);
            try
            {
                using var info = new LinuxFileNode(candidate);
                if (!info.Regular || info.Stat.Links != 1 || info.Stat.Size is <= 0 or > MaxIgnoreFileBytes)
                {
                    continue;
                }

                using var input = File.OpenRead(info.Reference);
                var buffer = new byte[info.Stat.Size];
                input.ReadExactly(buffer);
                var content = System.Text.Encoding.UTF8.GetString(buffer).TrimStart('\uFEFF');
                var parsed = ParseRules(content, scope);
                if (parsed.Length > 0)
                {
                    extra ??= [];
                    extra.AddRange(parsed);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileFault)
            {
            }
        }

        if (extra is null || extra.Count == 0)
        {
            return this;
        }

        var merged = new IgnoreRule[_rules.Length + extra.Count];
        Array.Copy(_rules, merged, _rules.Length);
        extra.CopyTo(merged, _rules.Length);
        return new GitIgnoreMatcher(merged);
    }

    /// <summary>
    /// 检查目录是否包含 .nomedia 或零字节 .harborignore 以无条件排除整棵子树
    /// </summary>
    /// <param name="directoryFullPath">当前目录绝对路径</param>
    /// <returns>命中无条件排除标记时返回真</returns>
    private static bool HasUnconditionalSubtreeExclusion(string directoryFullPath)
    {
        foreach (var marker in new[] { ".nomedia", ".harborignore" })
        {
            var candidate = Path.Combine(directoryFullPath, marker);
            try
            {
                using var info = new LinuxFileNode(candidate);
                if (!info.Regular || info.Stat.Links != 1)
                {
                    continue;
                }

                if (marker == ".nomedia" || info.Stat.Size == 0)
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileFault)
            {
            }
        }

        return false;
    }

    /// <summary>
    /// 对单个路径本身按规则顺序求值并遵循最后匹配规则胜出原则
    /// </summary>
    /// <param name="normalizedPath">已规范化的相对路径</param>
    /// <param name="isDirectory">是否为目录</param>
    /// <returns>最终是否处于忽略状态</returns>
    private bool EvaluateSingle(string normalizedPath, bool isDirectory)
    {
        var ignored = false;
        var lastSlash = normalizedPath.LastIndexOf('/');
        var baseName = lastSlash >= 0 ? normalizedPath[(lastSlash + 1)..] : normalizedPath;

        for (var i = 0; i < _rules.Length; i++)
        {
            var rule = _rules[i];
            if (rule.DirectoryOnly && !isDirectory)
            {
                continue;
            }

            if (rule.ScopePrefix.Length > 0)
            {
                if (!normalizedPath.StartsWith(rule.ScopePrefix, StringComparison.Ordinal))
                {
                    continue;
                }
            }

            var scopedPath = rule.ScopePrefix.Length > 0
                ? normalizedPath[rule.ScopePrefix.Length..]
                : normalizedPath;
            var matched = rule.Anchored
                ? MatchPathPattern(rule.Pattern, scopedPath)
                : MatchSegmentOrPath(rule.Pattern, baseName);

            if (matched)
            {
                ignored = !rule.IsNegation;
            }
        }

        return ignored;
    }

    /// <summary>
    /// 解析单个忽略文件文本为作用域绑定的规则数组
    /// </summary>
    /// <param name="text">忽略文件正文</param>
    /// <param name="scopePrefix">规则生效目录前缀</param>
    /// <returns>规则数组</returns>
    private static IgnoreRule[] ParseRules(string text, string scopePrefix)
    {
        var list = new List<IgnoreRule>();
        var normalizedScope = NormalizeScopePrefix(scopePrefix);
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            // 去除未转义的尾随空格
            var end = line.Length;
            while (end > 0 && line[end - 1] == ' ')
            {
                if (end >= 2 && line[end - 2] == '\\')
                {
                    break;
                }

                end--;
            }

            line = line[..end];
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var negation = false;
            if (line[0] == '!')
            {
                negation = true;
                line = line[1..];
            }
            else if (line.StartsWith("\\#", StringComparison.Ordinal) || line.StartsWith("\\!", StringComparison.Ordinal))
            {
                line = line[1..];
            }

            if (line.Length == 0)
            {
                continue;
            }

            // 去除尾随空格转义符
            line = line.Replace("\\ ", " ", StringComparison.Ordinal);

            var directoryOnly = false;
            if (line.EndsWith('/'))
            {
                directoryOnly = true;
                line = line.TrimEnd('/');
            }

            if (line.Length == 0)
            {
                continue;
            }

            var anchored = line.StartsWith('/');
            if (anchored)
            {
                line = line.TrimStart('/');
            }
            else if (line.Contains('/'))
            {
                anchored = true;
            }

            if (line.Length == 0)
            {
                continue;
            }

            list.Add(new IgnoreRule(normalizedScope, line, negation, directoryOnly, anchored));
        }

        return list.ToArray();
    }

    /// <summary>
    /// 规范化目录作用域前缀以统一结尾斜杠
    /// </summary>
    /// <param name="scope">原始相对目录</param>
    /// <returns>空串或以正斜杠结尾的前缀</returns>
    private static string NormalizeScopePrefix(string scope)
    {
        var clean = NormalizeRelativePath(scope);
        return clean.Length == 0 ? "" : clean + "/";
    }

    /// <summary>
    /// 规范化相对路径去除首尾斜杠并统一正斜杠
    /// </summary>
    /// <param name="path">原始路径</param>
    /// <returns>规范化相对路径</returns>
    private static string NormalizeRelativePath(string path) =>
        path.Replace('\\', '/').Trim('/');

    /// <summary>
    /// 使用无回溯风险的段级匹配判断未锚定单段模式是否命中名称
    /// </summary>
    /// <param name="pattern">单段通配模式</param>
    /// <param name="name">文件或目录名</param>
    /// <returns>是否命中</returns>
    private static bool MatchSegmentOrPath(string pattern, string name) =>
        MatchSegmentGlob(pattern.AsSpan(), name.AsSpan());

    /// <summary>
    /// 匹配支持双星跨目录通配符的锚定路径模式
    /// </summary>
    /// <param name="pattern">路径模式</param>
    /// <param name="path">相对于作用域的路径</param>
    /// <returns>是否命中</returns>
    private static bool MatchPathPattern(string pattern, string path)
    {
        var patternParts = pattern.Split('/');
        var pathParts = path.Split('/');
        return MatchSegments(patternParts, pathParts);
    }

    /// <summary>
    /// 使用动态规划匹配路径段数组并支持 ** 跨零或多级目录
    /// </summary>
    /// <param name="patternParts">模式路径段</param>
    /// <param name="pathParts">目标路径段</param>
    /// <returns>是否匹配</returns>
    private static bool MatchSegments(string[] patternParts, string[] pathParts)
    {
        var pLen = patternParts.Length;
        var sLen = pathParts.Length;
        var prev = new bool[sLen + 1];
        var curr = new bool[sLen + 1];
        prev[0] = true;

        for (var i = 1; i <= pLen; i++)
        {
            var pSeg = patternParts[i - 1];
            Array.Clear(curr);
            if (pSeg == "**")
            {
                curr[0] = prev[0];
                for (var j = 1; j <= sLen; j++)
                {
                    curr[j] = prev[j] || curr[j - 1];
                }
            }
            else
            {
                for (var j = 1; j <= sLen; j++)
                {
                    if (prev[j - 1] && MatchSegmentGlob(pSeg.AsSpan(), pathParts[j - 1].AsSpan()))
                    {
                        curr[j] = true;
                    }
                }
            }

            (prev, curr) = (curr, prev);
        }

        return prev[sLen];
    }

    /// <summary>
    /// 在单个路径段内执行支持 *, ? 与字符类的确定性通配匹配
    /// </summary>
    /// <param name="pattern">单段模式</param>
    /// <param name="text">目标文本</param>
    /// <returns>是否匹配</returns>
    private static bool MatchSegmentGlob(ReadOnlySpan<char> pattern, ReadOnlySpan<char> text)
    {
        var pLen = pattern.Length;
        var tLen = text.Length;
        var dp = new bool[tLen + 1];
        var next = new bool[tLen + 1];
        dp[0] = true;

        var pi = 0;
        while (pi < pLen)
        {
            Array.Clear(next);
            var ch = pattern[pi];
            if (ch == '*')
            {
                next[0] = dp[0];
                for (var ti = 1; ti <= tLen; ti++)
                {
                    next[ti] = dp[ti] || next[ti - 1];
                }

                pi++;
            }
            else if (ch == '?')
            {
                for (var ti = 1; ti <= tLen; ti++)
                {
                    next[ti] = dp[ti - 1];
                }

                pi++;
            }
            else if (ch == '[')
            {
                var closeIdx = FindCharClassEnd(pattern, pi);
                if (closeIdx < 0)
                {
                    for (var ti = 1; ti <= tLen; ti++)
                    {
                        next[ti] = dp[ti - 1] && text[ti - 1] == '[';
                    }

                    pi++;
                }
                else
                {
                    var classSpan = pattern.Slice(pi + 1, closeIdx - pi - 1);
                    for (var ti = 1; ti <= tLen; ti++)
                    {
                        next[ti] = dp[ti - 1] && MatchCharClass(classSpan, text[ti - 1]);
                    }

                    pi = closeIdx + 1;
                }
            }
            else
            {
                var literal = ch;
                if (ch == '\\' && pi + 1 < pLen)
                {
                    pi++;
                    literal = pattern[pi];
                }

                for (var ti = 1; ti <= tLen; ti++)
                {
                    next[ti] = dp[ti - 1] && text[ti - 1] == literal;
                }

                pi++;
            }

            (dp, next) = (next, dp);
        }

        return dp[tLen];
    }

    /// <summary>
    /// 查找字符类右方括号位置
    /// </summary>
    /// <param name="pattern">模式切片</param>
    /// <param name="start">左方括号下标</param>
    /// <returns>右方括号下标或负一</returns>
    private static int FindCharClassEnd(ReadOnlySpan<char> pattern, int start)
    {
        var idx = start + 1;
        if (idx < pattern.Length && pattern[idx] is '!' or '^')
        {
            idx++;
        }

        if (idx < pattern.Length && pattern[idx] == ']')
        {
            idx++;
        }

        while (idx < pattern.Length)
        {
            if (pattern[idx] == '\\' && idx + 1 < pattern.Length)
            {
                idx += 2;
                continue;
            }

            if (pattern[idx] == ']')
            {
                return idx;
            }

            idx++;
        }

        return -1;
    }

    /// <summary>
    /// 判断字符是否命中方括号字符类定义
    /// </summary>
    /// <param name="spec">不含外层方括号的字符类内容</param>
    /// <param name="ch">待测试字符</param>
    /// <returns>是否匹配</returns>
    private static bool MatchCharClass(ReadOnlySpan<char> spec, char ch)
    {
        var negated = false;
        var idx = 0;
        if (spec.Length > 0 && spec[0] is '!' or '^')
        {
            negated = true;
            idx = 1;
        }

        var matched = false;
        while (idx < spec.Length)
        {
            var startChar = spec[idx++];
            if (startChar == '\\' && idx < spec.Length)
            {
                startChar = spec[idx++];
            }

            if (idx + 1 < spec.Length && spec[idx] == '-')
            {
                idx++;
                var endChar = spec[idx++];
                if (endChar == '\\' && idx < spec.Length)
                {
                    endChar = spec[idx++];
                }

                if (ch >= startChar && ch <= endChar)
                {
                    matched = true;
                }
            }
            else if (ch == startChar)
            {
                matched = true;
            }
        }

        return negated ? !matched : matched;
    }

    /// <summary>
    /// 表示单条已解析的 .gitignore 风格规则
    /// </summary>
    /// <param name="ScopePrefix">规则生效的目录前缀</param>
    /// <param name="Pattern">去除修饰符后的模式主体</param>
    /// <param name="IsNegation">是否为感叹号反向包含规则</param>
    /// <param name="DirectoryOnly">是否仅匹配目录</param>
    /// <param name="Anchored">是否锚定于作用域根目录</param>
    private readonly record struct IgnoreRule(
        string ScopePrefix,
        string Pattern,
        bool IsNegation,
        bool DirectoryOnly,
        bool Anchored);
}
