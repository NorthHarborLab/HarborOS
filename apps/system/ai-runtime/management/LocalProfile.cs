using System.Text.Json.Nodes;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 封装桌面清单的纯文本入口, 不解析前端传入的本机文件地址
/// </summary>
public sealed class LocalProfile
{
    /// <summary>
    /// 验证完成的目标配置
    /// </summary>
    private readonly Profile profile;

    /// <summary>
    /// 暴露已验证的配置供预览和提交
    /// </summary>
    /// <param name="profile">管理清单</param>
    private LocalProfile(Profile profile) => this.profile = profile;

    /// <summary>
    /// 提供与原生引擎相同的能力目录
    /// </summary>
    /// <returns>各平台的能力和目录</returns>
    public static JsonArray Engines() => new(EngineDefinition.Engines.Select(engine => engine.Describe()).ToArray());

    /// <summary>
    /// 仅接受已注册且支持工作区轮次的原生 CLI
    /// </summary>
    /// <param name="id">待核验的引擎代码</param>
    /// <returns>是否允许经 CLI 提交工作区请求</returns>
    public static bool IsWorkspaceEngine(string? id) =>
        EngineDefinition.Engines.Any(engine => engine.Id == id && engine.Features.Contains("workspace"));

    /// <summary>
    /// 列出当前用户托管的文件和服务名称
    /// </summary>
    /// <param name="home">已绑定的主目录</param>
    /// <returns>不包含原生配置正文的托管清单</returns>
    public static JsonObject Inventory(string home) => SyncPlan.Inventory(home);

    /// <summary>
    /// 验证技能正文并使用带引号的单行描述构造 Markdown 文档
    /// </summary>
    /// <param name="name">技能名称</param>
    /// <param name="description">技能摘要</param>
    /// <param name="value">技能正文</param>
    /// <returns>可供平台发现的技能</returns>
    private static string Document(string name, string description, JsonNode? value)
    {
        var body = value?.GetValue<string>();
        var text = $"---\nname: {name}\ndescription: '{description.Replace("'", "''")}'\n---\n{body}";
        if (string.IsNullOrWhiteSpace(body) || text.Length > 65536 || text.Contains('\0') ||
            text.Contains("PRIVATE KEY-----", StringComparison.Ordinal))
        {
            throw new ArgumentException("invalid_skill_document");
        }
        return text;
    }

    /// <summary>
    /// 将桌面编辑器的技能正文及其变体转为虚拟文件, 全程复用原生配置校验
    /// </summary>
    /// <param name="document">包含全部技能和服务的声明</param>
    /// <returns>可生成同步预览的配置</returns>
    public static LocalProfile Parse(JsonObject document)
    {
        var root = document.DeepClone().AsObject();
        if (root["skills"] is not JsonArray { Count: <= 96 } skills)
        {
            throw new ArgumentException("missing_or_oversized_list");
        }
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in skills)
        {
            var item = row?.AsObject() ?? throw new ArgumentException();
            Profile.CheckKeys(item, "name", "targets", "description", "body", "variants", "files");
            var name = Profile.Text(item, "name");
            var description = Profile.Text(item, "description");
            if (!Profile.ValidName(name) || description.Length > 1024 || description.Contains("PRIVATE KEY-----", StringComparison.Ordinal))
            {
                throw new ArgumentException("invalid_skill_metadata");
            }
            var source = $"{name}/SKILL.md";
            sources.Add(source, Document(name, description, item["body"]));
            item.Remove("body");
            item.Remove("description");
            item["source"] = source;
            if (item.ContainsKey("variants"))
            {
                var variants = item["variants"]?.AsObject() ?? throw new ArgumentException("invalid_variants");
                foreach (var (engine, body) in variants.ToArray())
                {
                    var file = $"{name}/{EngineDefinition.Resolve(engine).Id}.md";
                    sources.Add(file, Document(name, description, body));
                    variants[engine] = file;
                }
            }
            if (item.ContainsKey("files"))
            {
                var files = item["files"]?.AsObject() ?? throw new ArgumentException("invalid_skill_files");
                var names = new JsonArray();
                foreach (var (path, text) in files)
                {
                    if (!Profile.AllowedAsset(path))
                    {
                        throw new ArgumentException("invalid_skill_asset");
                    }
                    sources.Add($"{name}/{path}", text?.GetValue<string>() ?? throw new ArgumentException());
                    names.Add((JsonNode)path);
                }
                item["files"] = names;
            }
        }
        return new LocalProfile(Profile.Create(root, path => sources[path]));
    }

    /// <summary>
    /// 在指定用户的实际配置上计算预览
    /// </summary>
    /// <param name="home">已绑定的主目录</param>
    /// <returns>变更文件及审核摘要</returns>
    public JsonObject Preview(string home) => new SyncPlan(home, profile).Preview();

    /// <summary>
    /// 逐平台核对授权与磁盘结果, 冲突时不签发可提交的摘要
    /// </summary>
    /// <param name="home">当前用户主目录</param>
    /// <returns>包含资源状态的只读预览</returns>
    public JsonObject Review(string home) => new SyncPlan(home, profile, true).Preview();

    /// <summary>
    /// 从文件重新计算预览并在摘要匹配时提交
    /// </summary>
    /// <param name="home">已绑定的主目录</param>
    /// <param name="revision">用户已审核的摘要</param>
    public void Apply(string home, string revision) => new SyncPlan(home, profile).Commit(revision);
}
