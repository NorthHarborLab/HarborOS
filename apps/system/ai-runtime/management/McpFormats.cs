using System.Text;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using Tomlyn.Parsing;
using Tomlyn.Syntax;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 仅将显式声明的 MCP 服务映射到引擎原生格式, 从不启动服务
/// </summary>
/// <param name="Path">相对于当前用户主目录的固定配置路径</param>
/// <param name="Bearer">是否支持按环境变量名引用授权令牌</param>
internal abstract record McpFormat(string Path, bool Bearer)
{
    /// <summary>
    /// 验证可移植字段及平台专属认证选项, 拒绝隐式降级
    /// </summary>
    /// <param name="item">单个服务项</param>
    internal void Validate(JsonObject item)
    {
        Profile.CheckKeys(item, "name", "targets", "command", "args", "url", "bearerTokenEnv");
        if (this is JsonMcp { Platform: "deepseek-harness" } &&
            (Profile.Text(item, "name").Length > 32 || item.ContainsKey("command") &&
                !System.IO.Path.IsPathFullyQualified(Profile.Text(item, "command"))))
        {
            throw new ArgumentException("invalid_acp_server");
        }
        if (item.ContainsKey("url"))
        {
            if (item.ContainsKey("command") || item.ContainsKey("args") ||
                !Uri.TryCreate(Profile.Text(item, "url"), UriKind.Absolute, out var url) ||
                (url.Scheme != "https" && !(url.Scheme == "http" && url.IsLoopback)) ||
                url.UserInfo.Length != 0 || url.Fragment.Length != 0 || url.Query.Length != 0)
            {
                throw new ArgumentException("invalid_mcp_url");
            }
            if (item.ContainsKey("bearerTokenEnv"))
            {
                var env = Profile.Text(item, "bearerTokenEnv");
                if (!Bearer || char.IsAsciiDigit(env[0]) || env.Length > 128 ||
                    env.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
                {
                    throw new ArgumentException("unsupported_bearer_environment");
                }
            }
            return;
        }
        var executable = Profile.Text(item, "command");
        if (item.ContainsKey("bearerTokenEnv") || executable.StartsWith('-') ||
            (!System.IO.Path.IsPathFullyQualified(executable) &&
                executable.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.'))) ||
            (item.ContainsKey("args") && item["args"] is not JsonArray { Count: <= 96 }))
        {
            throw new ArgumentException("invalid_stdio_server");
        }
        foreach (var value in item["args"]?.AsArray() ?? [])
        {
            if (value is not JsonValue v || !v.TryGetValue<string>(out var arg) || arg.Length > 4096 ||
                arg.Any(char.IsControl) || new[] { "password", "api-key", "api_key", "secret", "token", "authorization" }
                    .Any(word => arg.Contains(word, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException("invalid_or_sensitive_argument");
            }
        }
    }

    /// <summary>
    /// 将期望配置与当前原生配置合并, 不覆盖外部修改
    /// </summary>
    /// <param name="original">原生配置正文</param>
    /// <param name="prior">上次提交的摘要</param>
    /// <param name="servers">当前选中的服务</param>
    /// <param name="next">本次所有权摘要</param>
    /// <returns>待原子写入的文本</returns>
    internal abstract string Merge(string original, JsonObject prior, SortedDictionary<string, JsonObject> servers, JsonObject next);
}

/// <summary>
/// 维护 Codex 配置中的独立 TOML 区段, 保留外部区域的注释和排版
/// </summary>
internal sealed record CodexMcp() : McpFormat(".codex/config.toml", true)
{
    /// <summary>
    /// 托管配置段起点
    /// </summary>
    private const string Begin = "# >>> MistyBerry AI Runtime MCP v1\n";

    /// <summary>
    /// 托管配置段终点
    /// </summary>
    private const string End = "# <<< MistyBerry AI Runtime MCP v1\n";

    /// <summary>
    /// 将已排除控制字符的字符串编码为单行 TOML 基本字符串
    /// </summary>
    /// <param name="value">原始字段</param>
    /// <returns>含引号的 TOML 字符串</returns>
    private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    /// <summary>
    /// 按 TOML 语法还原引号和裸键, 不通过字符串搜索推断服务范围
    /// </summary>
    /// <param name="node">语法树中的单个键</param>
    /// <returns>逻辑名称</returns>
    private static string Key(SyntaxNode? node) => node switch
    {
        BareKeySyntax bare => bare.Key?.Text ?? throw new InvalidDataException(),
        StringValueSyntax quoted => quoted.Value ?? throw new InvalidDataException(),
        _ => throw new InvalidDataException()
    };

    /// <summary>
    /// 校验点分键及隐式父表, 避免外部环境变量被合并到托管服务
    /// </summary>
    /// <param name="tree">移除托管段后的原生语法树</param>
    /// <param name="names">待写入或移除的服务器名</param>
    private static void CheckExternal(DocumentSyntax tree, HashSet<string> names)
    {
        foreach (var pair in tree.KeyValues)
        {
            if (pair.Key is { } key && Key(key.Key) == "mcp_servers" &&
                (!key.DotKeys.Any() || names.Contains(Key(key.DotKeys.First().Key))))
            {
                throw new InvalidDataException("codex_name_conflict");
            }
        }
        foreach (var table in tree.Tables)
        {
            if (table.Name is not { } name || Key(name.Key) != "mcp_servers")
            {
                continue;
            }
            if (name.DotKeys.Any() ? names.Contains(Key(name.DotKeys.First().Key)) :
                table.Items.Any(pair => pair.Key is { } key && names.Contains(Key(key.Key))))
            {
                throw new InvalidDataException("codex_name_conflict");
            }
        }
    }

    /// <summary>
    /// 校验原生文件后替换本工具拥有的区段并拒绝重复表
    /// </summary>
    /// <param name="original">当前 TOML 正文</param>
    /// <param name="prior">原有托管区段摘要</param>
    /// <param name="servers">目标服务清单</param>
    /// <param name="next">更新后的摘要</param>
    /// <returns>校验通过的 TOML</returns>
    internal override string Merge(string original, JsonObject prior, SortedDictionary<string, JsonObject> servers, JsonObject next)
    {
        var start = original.IndexOf(Begin, StringComparison.Ordinal);
        var end = original.IndexOf(End, StringComparison.Ordinal);
        if (prior["block"] is { } hash)
        {
            if (start < 0 || end < start || original.LastIndexOf(Begin, StringComparison.Ordinal) != start ||
                original.LastIndexOf(End, StringComparison.Ordinal) != end ||
                Profile.Hash(original[start..(end + End.Length)]) != hash.ToString())
            {
                throw new InvalidDataException("codex_managed_block_changed");
            }
            original = original.Remove(start, end + End.Length - start);
        }
        else if (start >= 0 || end >= 0)
        {
            throw new InvalidDataException("codex_unowned_block");
        }
        try
        {
            var tree = SyntaxParser.ParseStrict(original, validate: true);
            var names = servers.Keys.ToHashSet(StringComparer.Ordinal);
            foreach (var known in prior["names"]?.AsArray() ?? [])
            {
                names.Add(known!.ToString());
            }
            CheckExternal(tree, names);
            if (servers.Count == 0)
            {
                return original;
            }
            var block = new StringBuilder(Begin);
            foreach (var (name, server) in servers)
            {
                block.Append("[mcp_servers.").Append(Quote(name)).Append("]\n");
                if (server["url"] is { } url)
                {
                    block.Append("url = ").Append(Quote(url.ToString())).Append('\n');
                    if (server["bearerTokenEnv"] is { } env)
                    {
                        block.Append("bearer_token_env_var = ").Append(Quote(env.ToString())).Append('\n');
                    }
                }
                else
                {
                    block.Append("command = ").Append(Quote(server["command"]!.ToString())).Append('\n');
                    var args = (server["args"]?.AsArray() ?? []).Select(v => Quote(v!.ToString()));
                    block.Append("args = [").Append(string.Join(", ", args)).Append("]\n");
                }
            }
            var text = block.Append(End).ToString();
            var merged = original + (original.Length == 0 || original.EndsWith('\n') ? "" : "\n") + text;
            SyntaxParser.ParseStrict(merged, validate: true);
            next["block"] = Profile.Hash(text);
            next["names"] = new JsonArray(servers.Keys.Select(name => (JsonNode)name).ToArray());
            return merged;
        }
        catch (Tomlyn.TomlException)
        {
            throw new InvalidDataException("codex_config_invalid_or_duplicate");
        }
    }
}

/// <summary>
/// 按名称合并各平台的 JSON 配置, 仅替换上次提交后未变动的项
/// </summary>
/// <param name="Platform">固定的平台代码</param>
/// <param name="File">相对用户主目录的配置文件</param>
internal sealed record JsonMcp(string Platform, string File) : McpFormat(File, false)
{
    /// <summary>
    /// 将单项配置映射到原生结构, DeepSeek 仅暂存待复核的声明
    /// </summary>
    /// <param name="server">已通过目标格式校验的声明</param>
    /// <returns>不包含授权目标或凭据的服务项</returns>
    private JsonObject Project(JsonObject server)
    {
        if (server["url"] is { } url)
        {
            return Platform == "opencode"
                ? new JsonObject { ["type"] = "remote", ["url"] = url.ToString() }
                : new JsonObject { [Platform == "agy" ? "serverUrl" : "url"] = url.ToString() };
        }
        var command = server["command"]!.ToString();
        var args = server["args"]?.DeepClone().AsArray() ?? new JsonArray();
        if (Platform == "opencode")
        {
            args.Insert(0, command);
            return new JsonObject { ["type"] = "local", ["command"] = args };
        }
        return new JsonObject { ["command"] = command, ["args"] = args };
    }

    /// <summary>
    /// 按平台选择顶层映射与服务格式, 保留用户自有服务
    /// </summary>
    /// <param name="original">当前 JSON 文件</param>
    /// <param name="prior">上一次托管服务摘要</param>
    /// <param name="servers">目标服务清单</param>
    /// <param name="next">更新后的摘要</param>
    /// <returns>合并后的原生配置</returns>
    internal override string Merge(string original, JsonObject prior, SortedDictionary<string, JsonObject> servers, JsonObject next)
    {
        var root = string.IsNullOrWhiteSpace(original) ? new JsonObject() : Profile.Parse(original);
        var key = Platform == "opencode" ? "mcp" : "mcpServers";
        if (!root.ContainsKey(key))
        {
            root[key] = new JsonObject();
        }
        var items = root[key]?.AsObject() ?? throw new InvalidDataException($"invalid_{Platform}_config");
        foreach (var (name, digest) in prior["entries"]?.AsObject() ?? [])
        {
            if (items[name] is not JsonObject entry || Profile.Hash(entry.ToJsonString()) != digest?.ToString())
            {
                throw new InvalidDataException($"{Platform}_managed_entry_changed");
            }
            items.Remove(name);
        }
        var entries = new JsonObject();
        foreach (var (name, server) in servers)
        {
            if (items.ContainsKey(name))
            {
                throw new InvalidDataException($"{Platform}_name_conflict");
            }
            var projected = Project(server);
            items[name] = projected;
            entries[name] = Profile.Hash(projected.ToJsonString());
        }
        next["entries"] = entries;
        return root.ToJsonString(ManagementJson.Default.Options) + "\n";
    }
}

/// <summary>
/// 按照原生平台格式写出带缩进的 JSON 文档
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(JsonObject))]
internal sealed partial class ManagementJson : JsonSerializerContext;
