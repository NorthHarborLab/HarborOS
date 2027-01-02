using System.Text;
using System.Text.RegularExpressions;

namespace MistyBerry.ApiMan.Server;

/// <summary>
/// 表示从 .http 脚本文件解析出的单个请求定义草稿
/// </summary>
/// <param name="Name">请求标题</param>
/// <param name="Method">HTTP 方法</param>
/// <param name="Url">请求 URL</param>
/// <param name="Headers">请求头列表</param>
/// <param name="BodyMode">推断出的请求体模式</param>
/// <param name="BodyText">请求体文本</param>
/// <param name="AuthType">推断出的认证类型</param>
/// <param name="AuthToken">提取出的 Bearer 令牌</param>
internal sealed record ParsedHttpFileRequest(
    string Name,
    string Method,
    string Url,
    Pair[] Headers,
    string BodyMode,
    string? BodyText,
    string AuthType,
    string? AuthToken);

/// <summary>
/// 负责解析与生成标准 JetBrains / VS Code REST Client 兼容的 .http 接口集合脚本文件
/// </summary>
internal static class HttpFileConverter
{
    /// <summary>
    /// 匹配请求起始行 METHOD URL [HTTP/x.y] 的正则表达式
    /// </summary>
    private static readonly Regex RequestLineRegex = new(
        "^(GET|POST|PUT|PATCH|DELETE|HEAD|OPTIONS)\\s+(\\S+)(?:\\s+HTTP/[0-9.]+)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>
    /// 匹配文件级变量定义 @name = value 的正则表达式
    /// </summary>
    private static readonly Regex FileVariableRegex = new(
        "^@([A-Za-z_][A-Za-z0-9_.-]*)\\s*=\\s*(.*)$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    /// <summary>
    /// 将 .http 脚本内容解析为有序的请求草稿列表, 未包含合法请求行时抛出 400
    /// </summary>
    /// <param name="content">原始 .http 文件文本</param>
    /// <returns>按出现顺序排列的请求草稿数组</returns>
    public static ParsedHttpFileRequest[] Parse(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new ApiError(400, "api_http_file_empty", ".http 导入内容不能为空", "Invalid or empty HTTP script");
        }

        var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var lines = normalized.Split('\n');
        var fileVars = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rawLine in lines)
        {
            var trimmed = rawLine.Trim();
            var varMatch = FileVariableRegex.Match(trimmed);
            if (varMatch.Success)
            {
                fileVars[varMatch.Groups[1].Value] = varMatch.Groups[2].Value.Trim();
            }
        }

        var blocks = new List<(string? Title, List<string> Lines)>();
        string? currentTitle = null;
        var currentLines = new List<string>();

        foreach (var line in lines)
        {
            var trimmedStart = line.TrimStart();
            if (trimmedStart.StartsWith("###", StringComparison.Ordinal))
            {
                if (currentLines.Count > 0)
                {
                    blocks.Add((currentTitle, currentLines));
                    currentLines = new List<string>();
                }

                var titleText = trimmedStart[3..].Trim();
                currentTitle = string.IsNullOrWhiteSpace(titleText) ? null : titleText;
                continue;
            }

            currentLines.Add(line);
        }

        if (currentLines.Count > 0)
        {
            blocks.Add((currentTitle, currentLines));
        }

        var parsed = new List<ParsedHttpFileRequest>();
        foreach (var (blockTitle, blockLines) in blocks)
        {
            var item = TryParseSingleBlock(blockTitle, blockLines, fileVars, parsed.Count + 1);
            if (item is not null)
            {
                parsed.Add(item);
            }
        }

        if (parsed.Count == 0)
        {
            throw new ApiError(400, "api_http_file_no_requests", ".http 内容中未解析到合法的 METHOD URL 请求定义", "Invalid or empty HTTP script");
        }

        return parsed.ToArray();
    }

    /// <summary>
    /// 将请求集合及其下属请求序列化为标准 .http 脚本文件内容
    /// </summary>
    /// <param name="collection">请求集合 DTO</param>
    /// <returns>UTF-8 换行规范化的 .http 文本</returns>
    public static string Format(Collection collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        var sb = new StringBuilder();
        sb.Append("# ").AppendLine(collection.Name);
        if (!string.IsNullOrWhiteSpace(collection.Description))
        {
            sb.Append("# ").AppendLine(collection.Description.Replace('\n', ' ').Replace('\r', ' '));
        }

        sb.AppendLine();
        for (var index = 0; index < collection.Requests.Length; index++)
        {
            var req = collection.Requests[index];
            sb.Append("### ").AppendLine(req.Name);

            var fullUrl = AppendEnabledQueryParams(req.Url, req.QueryParams);
            sb.Append(req.Method.ToUpperInvariant()).Append(' ').AppendLine(fullUrl);

            var hasAuthorizationHeader = false;
            var hasContentTypeHeader = false;
            foreach (var header in req.Headers)
            {
                if (!header.Enabled || string.IsNullOrWhiteSpace(header.Key))
                {
                    continue;
                }

                if (string.Equals(header.Key.Trim(), "Authorization", StringComparison.OrdinalIgnoreCase))
                {
                    hasAuthorizationHeader = true;
                }

                if (string.Equals(header.Key.Trim(), "Content-Type", StringComparison.OrdinalIgnoreCase))
                {
                    hasContentTypeHeader = true;
                }

                sb.Append(header.Key.Trim()).Append(": ").AppendLine(header.Value);
            }

            if (!hasAuthorizationHeader)
            {
                if (string.Equals(req.AuthType, "bearer", StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(req.AuthToken))
                {
                    sb.Append("Authorization: Bearer ").AppendLine(req.AuthToken);
                }
                else if (string.Equals(req.AuthType, "api-key", StringComparison.OrdinalIgnoreCase)
                         && !string.IsNullOrWhiteSpace(req.AuthHeaderName)
                         && !string.IsNullOrWhiteSpace(req.AuthToken))
                {
                    sb.Append(req.AuthHeaderName.Trim()).Append(": ").AppendLine(req.AuthToken);
                }
            }

            var renderedBody = RenderBodyForExport(req, out var defaultContentType);
            if (!string.IsNullOrEmpty(renderedBody) && !hasContentTypeHeader && !string.IsNullOrEmpty(defaultContentType))
            {
                sb.Append("Content-Type: ").AppendLine(defaultContentType);
            }

            if (!string.IsNullOrEmpty(renderedBody))
            {
                sb.AppendLine();
                sb.AppendLine(renderedBody);
            }

            if (index < collection.Requests.Length - 1)
            {
                sb.AppendLine();
            }
        }

        return sb.ToString().TrimEnd() + "\n";
    }

    /// <summary>
    /// 解析单个 ### 分隔块为请求草稿
    /// </summary>
    /// <param name="blockTitle">块标题</param>
    /// <param name="lines">块内原始行</param>
    /// <param name="fileVars">文件级变量字典</param>
    /// <param name="ordinal">当前请求序号</param>
    /// <returns>存在有效请求行时返回解析结果, 否则返回 null</returns>
    private static ParsedHttpFileRequest? TryParseSingleBlock(
        string? blockTitle,
        List<string> lines,
        Dictionary<string, string> fileVars,
        int ordinal)
    {
        var cursor = 0;
        string? method = null;
        string? url = null;
        string? commentTitle = null;

        while (cursor < lines.Count)
        {
            var trimmed = lines[cursor].Trim();
            cursor++;
            if (string.IsNullOrEmpty(trimmed) || FileVariableRegex.IsMatch(trimmed))
            {
                continue;
            }

            if (trimmed.StartsWith('#') || trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                var commentText = trimmed.TrimStart('#', '/').Trim();
                if (commentTitle is null && !string.IsNullOrWhiteSpace(commentText))
                {
                    commentTitle = commentText;
                }

                continue;
            }

            var match = RequestLineRegex.Match(trimmed);
            if (match.Success)
            {
                method = match.Groups[1].Value.ToUpperInvariant();
                url = ApplyFileVariables(match.Groups[2].Value.Trim(), fileVars);
                break;
            }
        }

        if (method is null || url is null)
        {
            return null;
        }

        var headers = new List<Pair>();
        string? contentType = null;
        var authType = "none";
        string? authToken = null;

        while (cursor < lines.Count)
        {
            var rawLine = lines[cursor];
            var trimmed = rawLine.Trim();
            cursor++;
            if (string.IsNullOrEmpty(trimmed))
            {
                break;
            }

            if (trimmed.StartsWith('#') || trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            if ((trimmed.StartsWith('?') || trimmed.StartsWith('&')) && headers.Count == 0)
            {
                url += ApplyFileVariables(trimmed, fileVars);
                continue;
            }

            var colonIndex = rawLine.IndexOf(':', StringComparison.Ordinal);
            if (colonIndex <= 0)
            {
                continue;
            }

            var headerName = rawLine[..colonIndex].Trim();
            var headerVal = ApplyFileVariables(rawLine[(colonIndex + 1)..].Trim(), fileVars);
            if (string.Equals(headerName, "Authorization", StringComparison.OrdinalIgnoreCase)
                && headerVal.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                authType = "bearer";
                authToken = headerVal[7..].Trim();
                continue;
            }

            if (string.Equals(headerName, "Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                contentType = headerVal;
            }

            headers.Add(new Pair(headerName, headerVal, Enabled: true));
        }

        var bodyLines = new List<string>();
        while (cursor < lines.Count)
        {
            bodyLines.Add(lines[cursor]);
            cursor++;
        }

        var rawBody = string.Join('\n', bodyLines).Trim('\r', '\n');
        var hasBody = !string.IsNullOrWhiteSpace(rawBody);
        var bodyText = hasBody ? ApplyFileVariables(rawBody, fileVars) : null;
        var bodyMode = InferBodyMode(contentType, hasBody);
        var effectiveName = blockTitle ?? commentTitle ?? $"{method} {ExtractShortPath(url)} #{ordinal}";

        return new ParsedHttpFileRequest(
            Name: effectiveName.Length <= 128 ? effectiveName : effectiveName[..128],
            Method: method,
            Url: url,
            Headers: headers.ToArray(),
            BodyMode: bodyMode,
            BodyText: bodyText,
            AuthType: authType,
            AuthToken: authToken);
    }

    /// <summary>
    /// 替换脚本文件顶部声明的 @var 文件级变量, 未命中的环境变量保留原 {{var}} 占位符
    /// </summary>
    /// <param name="input">输入字符串</param>
    /// <param name="fileVars">文件级变量字典</param>
    /// <returns>替换后的字符串</returns>
    private static string ApplyFileVariables(string input, Dictionary<string, string> fileVars)
    {
        if (fileVars.Count == 0 || !input.Contains("{{", StringComparison.Ordinal))
        {
            return input;
        }

        var length = input.Length;
        return Regex.Replace(input, @"\{\{([A-Za-z_][A-Za-z0-9_.-]*)\}\}", match =>
        {
            if (!fileVars.TryGetValue(match.Groups[1].Value, out var value))
            {
                return match.Value;
            }
            length += value.Length - match.Length;
            if (length > 2097152)
            {
                throw ApiError.Invalid();
            }
            return value;
        }, RegexOptions.NonBacktracking);
    }

    /// <summary>
    /// 转义查询字面量并保留环境变量和密钥占位符
    /// </summary>
    /// <param name="value">待编码字段</param>
    /// <returns>可再次导入的字段文本</returns>
    private static string EncodeField(string value)
    {
        var parts = Regex.Split(value, @"(\{\{[^{}]+\}\})");
        return string.Concat(parts.Select((part, index) => index % 2 == 0 ? Uri.EscapeDataString(part) : part));
    }

    /// <summary>
    /// 根据 Content-Type 推断请求体编辑模式
    /// </summary>
    /// <param name="contentType">Content-Type 头</param>
    /// <param name="hasBody">是否存在非空请求体</param>
    /// <returns>标准 bodyMode 字符串</returns>
    private static string InferBodyMode(string? contentType, bool hasBody)
    {
        if (!hasBody)
        {
            return "none";
        }

        if (string.IsNullOrWhiteSpace(contentType))
        {
            return "text";
        }

        if (contentType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            return "json";
        }

        if (contentType.Contains("xml", StringComparison.OrdinalIgnoreCase))
        {
            return "xml";
        }

        if (contentType.Contains("x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
        {
            return "form-urlencoded";
        }

        return "text";
    }

    /// <summary>
    /// 提取 URL 的简短路径供无标题请求生成可读名称
    /// </summary>
    /// <param name="url">URL 文本</param>
    /// <returns>简短路径</returns>
    private static string ExtractShortPath(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var parsed))
        {
            return string.IsNullOrEmpty(parsed.AbsolutePath) ? parsed.Host : parsed.AbsolutePath;
        }

        return url.Length <= 48 ? url : url[..48];
    }

    /// <summary>
    /// 将已启用的查询参数拼接到导出 URL 后方
    /// </summary>
    /// <param name="baseUrl">基础 URL</param>
    /// <param name="queryParams">查询参数数组</param>
    /// <returns>拼接后的 URL</returns>
    private static string AppendEnabledQueryParams(string baseUrl, Pair[] queryParams)
    {
        var active = queryParams
            .Where(static p => p.Enabled && !string.IsNullOrWhiteSpace(p.Key))
            .ToArray();
        if (active.Length == 0)
        {
            return baseUrl;
        }

        var separator = baseUrl.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        var query = string.Join(
            "&",
            active.Select(static p => $"{EncodeField(p.Key.Trim())}={EncodeField(p.Value)}"));
        return $"{baseUrl}{separator}{query}";
    }

    /// <summary>
    /// 渲染用于 .http 导出的请求体与默认 Content-Type
    /// </summary>
    /// <param name="request">请求 DTO</param>
    /// <param name="defaultContentType">输出默认 Content-Type</param>
    /// <returns>请求体文本或 null</returns>
    private static string? RenderBodyForExport(RequestSpec request, out string? defaultContentType)
    {
        defaultContentType = null;
        var mode = request.BodyMode.Trim().ToLowerInvariant();
        if (mode == "none")
        {
            return null;
        }

        if (mode == "form-urlencoded")
        {
            defaultContentType = "application/x-www-form-urlencoded";
            var enabledFields = request.FormFields.Where(static f => f.Enabled && !string.IsNullOrWhiteSpace(f.Key)).ToArray();
            if (enabledFields.Length > 0)
            {
                return string.Join(
                    "&",
                    enabledFields.Select(static f => $"{EncodeField(f.Key.Trim())}={EncodeField(f.Value)}"));
            }

            return request.BodyText;
        }

        defaultContentType = mode switch
        {
            "json" => "application/json",
            "xml" => "application/xml",
            _ => "text/plain",
        };
        return string.IsNullOrEmpty(request.BodyText) ? null : request.BodyText;
    }
}
