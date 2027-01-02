using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using Xunit;

namespace MistyBerry.AiRuntime.Tests;

/// <summary>
/// 在独立主目录验证引擎分派和不同原生配置的所有权约束
/// </summary>
public sealed class ManagementTests : IDisposable
{
    /// <summary>
    /// 每个测试单独持有的临时目录
    /// </summary>
    private readonly DirectoryInfo home = Directory.CreateTempSubdirectory("runtime-management-");

    /// <summary>
    /// 同步到两端的原生能力声明
    /// </summary>
    private const string Both = """
        {"schema":1,"skills":[{"name":"review","targets":["codex","agy"],"source":"default.md","variants":{"agy":"google.md"}}],
         "mcp":[{"name":"docs","url":"https://example.invalid/mcp","targets":["codex","agy"]},
                {"name":"local","command":"node","args":["--stdio","双引号\""],"targets":["codex","agy"]},
                {"name":"account","url":"https://account.invalid/mcp","bearerTokenEnv":"ACCESS_KEY","targets":["codex"]}]}
        """;

    /// <summary>
    /// 写入受控技能正文
    /// </summary>
    public ManagementTests()
    {
        Put("default.md", "---\nname: review\ndescription: Review\n---\nCodex skill\n");
        Put("google.md", "---\nname: review\ndescription: Review\n---\nAgy skill\n");
        Put("profile.json", Both);
    }

    /// <summary>
    /// 释放隔离目录
    /// </summary>
    public void Dispose() => home.Delete(true);

    /// <summary>
    /// 生成测试文件
    /// </summary>
    /// <param name="relative">测试相对路径</param>
    /// <param name="text">文件内容</param>
    private void Put(string relative, string text)
    {
        var file = Path.Combine(home.FullName, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    /// <summary>
    /// 读取测试目录中的指定文件
    /// </summary>
    /// <param name="relative">测试路径</param>
    /// <returns>文件正文</returns>
    private string Get(string relative) => File.ReadAllText(Path.Combine(home.FullName, relative));

    /// <summary>
    /// 预览当前清单
    /// </summary>
    /// <returns>预览摘要</returns>
    private JsonObject Plan() => Management.Execute(home.FullName, ["plan", Path.Combine(home.FullName, "profile.json")]);

    /// <summary>
    /// 按指定预览确认
    /// </summary>
    /// <param name="plan">用户复核的预览</param>
    private void Commit(JsonObject plan) =>
        Management.Execute(home.FullName, ["apply", Path.Combine(home.FullName, "profile.json"), plan["revision"]!.ToString()]);

    /// <summary>
    /// 验证原生配置并保留原有非托管条目, 重复提交幂等
    /// </summary>
    [Fact]
    public void FanOutPreservesExistingFilesAndRemovesOnlyManagedEntries()
    {
        const string toml = "model = 'original' # untouched\n[mcp_servers.old]\ncommand='original'\n";
        const string json = """{"test":true,"mcpServers":{"old":{"command":"original","env":{"KEEP":"private"}}}}""";
        Put(".codex/config.toml", toml);
        Put(".gemini/config/mcp_config.json", json);
        var preview = Plan();
        Assert.DoesNotContain("private", preview.ToJsonString());
        Assert.False(Directory.Exists(Path.Combine(home.FullName, ".codex/skills")));
        Commit(preview);
        var actual = Get(".codex/config.toml");
        Assert.StartsWith(toml, actual);
        Assert.Contains("bearer_token_env_var = \"ACCESS_KEY\"", actual);
        Assert.Contains("Codex skill", Get(".codex/skills/review/SKILL.md"));
        Assert.Contains("Agy skill", Get(".gemini/config/skills/review/SKILL.md"));
        var servers = Profile.Parse(Get(".gemini/config/mcp_config.json"))["mcpServers"]!.AsObject();
        Assert.Equal("https://example.invalid/mcp", servers["docs"]!["serverUrl"]!.ToString());
        Assert.Equal("双引号\"", servers["local"]!["args"]![1]!.ToString());
        Assert.False(servers.ContainsKey("account"));
        Assert.Empty(Plan()["changes"]!.AsArray());
        Assert.Equal(3, Management.Execute(home.FullName, ["list"])["mcp"]!["codex"]!.AsArray().Count);
        Put("profile.json", """{"schema":1,"mcp":[],"skills":[]}""");
        Commit(Plan());
        Assert.Equal(toml, Get(".codex/config.toml"));
        Assert.True(JsonNode.DeepEquals(Profile.Parse(json), Profile.Parse(Get(".gemini/config/mcp_config.json"))));
        Assert.False(File.Exists(Path.Combine(home.FullName, ".codex/skills/review/SKILL.md")));
        Assert.Empty(Plan()["changes"]!.AsArray());
    }

    /// <summary>
    /// 支持两端有差异的技能附件, 删除时保留用户新建文件
    /// </summary>
    [Fact]
    public void SynchronizesOnlyExplicitSkillAssets()
    {
        Put("references/rules.md", "only declared assets");
        Put("scripts/sample.sh", "echo example");
        Put("scripts/unselected.sh", "not selected");
        var config = Profile.Parse(Both);
        config["skills"]![0]!["files"] = new JsonArray("references/rules.md", "scripts/sample.sh");
        Put("profile.json", config.ToJsonString());
        Commit(Plan());
        Assert.Equal("only declared assets", Get(".gemini/config/skills/review/references/rules.md"));
        Assert.Equal("echo example", Get(".codex/skills/review/scripts/sample.sh"));
        Assert.False(File.Exists(Path.Combine(home.FullName, ".codex/skills/review/scripts/unselected.sh")));
        Put(".codex/skills/review/references/local.md", "unmanaged");
        Put("profile.json", """{"schema":1,"skills":[],"mcp":[]}""");
        Commit(Plan());
        Assert.Equal("unmanaged", Get(".codex/skills/review/references/local.md"));
        Assert.False(File.Exists(Path.Combine(home.FullName, ".codex/skills/review/scripts/sample.sh")));
    }

    /// <summary>
    /// 拒绝在资源名中逃出清单目录, 未通过检查之前不触碰配置
    /// </summary>
    [Fact]
    public void DeniesEscapingAssetPath()
    {
        var config = Profile.Parse(Both);
        config["skills"]![0]!["files"] = new JsonArray("references/../../unsafe.md");
        Put("profile.json", config.ToJsonString());
        Assert.Throws<ArgumentException>(() => Plan());
        Assert.False(Directory.Exists(Path.Combine(home.FullName, ".codex")));
    }

    /// <summary>
    /// 提交前目标被并发占用时保留另一平台的原始配置
    /// </summary>
    [Fact]
    public void RechecksLiveFilesBeforeFirstWrite()
    {
        Put(".codex/config.toml", "model='test'");
        var config = Profile.Parse(Both);
        config["skills"] = new JsonArray();
        Put("profile.json", config.ToJsonString());
        var agy = Path.Combine(home.FullName, ".gemini/config/mcp_config.json");
        var plan = new SyncPlan(home.FullName, Profile.Load(Path.Combine(home.FullName, "profile.json")));
        var preview = plan.Preview();
        Directory.CreateDirectory(Path.GetDirectoryName(agy)!);
        using var locked = new FileStream(agy, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        Assert.ThrowsAny<IOException>(() => plan.Commit(preview["revision"]!.ToString()));
        Assert.Equal("model='test'", Get(".codex/config.toml"));
    }

    /// <summary>
    /// 当后续平台生成结果超过文件上限时, 回退此前已写入的托管项
    /// </summary>
    [Fact]
    public void UndoesEarlierWritesOnLateFailure()
    {
        var large = new JsonObject { ["user"] = new string('a', 2 * 1024 * 1024 - 60) }.ToJsonString();
        Put(".gemini/config/mcp_config.json", large);
        Put(".codex/config.toml", "model='original'\n");
        var preview = Plan();
        Assert.Equal("output_too_large", Assert.Throws<IOException>(() => Commit(preview)).Message);
        Assert.Equal("model='original'\n", Get(".codex/config.toml"));
        Assert.Equal(large, Get(".gemini/config/mcp_config.json"));
        Assert.False(File.Exists(Path.Combine(home.FullName, ".codex/skills/review/SKILL.md")));
        Assert.False(File.Exists(Path.Combine(home.FullName, ".config/mistyberry-ai-runtime/managed.json")));
    }

    /// <summary>
    /// 拒绝过期预览与外部改写, 不产生跨平台部分提交
    /// </summary>
    [Fact]
    public void StaleAndForeignContentCannotBeOverwritten()
    {
        var preview = Plan();
        Put(".codex/config.toml", "model='changed'\n");
        Assert.Throws<InvalidOperationException>(() => Commit(preview));
        Assert.False(Directory.Exists(Path.Combine(home.FullName, ".gemini")));
        Commit(Plan());
        var original = Get(".codex/config.toml");
        Put(".gemini/config/mcp_config.json", Get(".gemini/config/mcp_config.json").Replace("example.invalid", "changed.invalid"));
        Assert.Throws<InvalidDataException>(() => Plan());
        Assert.Equal(original, Get(".codex/config.toml"));
    }

    /// <summary>
    /// 拒绝隐式或显式同名配置及链接目标
    /// </summary>
    /// <param name="toml">用户已有的配置片段</param>
    [Theory]
    [InlineData("[mcp_servers.docs]\ncommand='external'")]
    [InlineData("[mcp_servers.'docs'.env]\nA='private'")]
    [InlineData("mcp_servers.docs.url='https://other.invalid'")]
    [InlineData("[mcp_servers]\ndocs.command='external'")]
    [InlineData("not valid TOML!")]
    public void RejectsCodexNameConflict(string toml)
    {
        Put(".codex/config.toml", toml);
        Assert.Throws<InvalidDataException>(() => Plan());
        Assert.Equal(toml, Get(".codex/config.toml"));
    }

    /// <summary>
    /// 外部原生技能与目录软链接均不可被托管声明接管
    /// </summary>
    [Fact]
    public void RejectsLinksAndUnownedSkills()
    {
        Directory.CreateSymbolicLink(Path.Combine(home.FullName, ".gemini"), home.FullName);
        Assert.Throws<IOException>(() => Plan());
        Directory.Delete(Path.Combine(home.FullName, ".gemini"));
        Put(".codex/skills/review/SKILL.md", "external");
        Assert.Throws<InvalidDataException>(() => Plan());
    }

    /// <summary>
    /// 拒绝无效的引擎标识, 任意命令参数, 凭据或不支持的配置
    /// </summary>
    /// <param name="item">未受支持的声明</param>
    [Theory]
    [InlineData("""{"name":"a","targets":["api"],"command":"example"}""")]
    [InlineData("""{"name":"a","targets":["deepseek-harness"],"command":"relative"}""")]
    [InlineData("""{"name":"a","targets":["cursor"],"url":"https://example.invalid","bearerTokenEnv":"KEY"}""")]
    [InlineData("""{"name":"a","targets":["unknown"],"command":"example"}""")]
    [InlineData("""{"name":"a","targets":["codex","agy"],"url":"https://example.invalid","bearerTokenEnv":"TOKEN"}""")]
    [InlineData("""{"name":"a","targets":["codex"],"url":"https://user:pass@example.invalid"}""")]
    [InlineData("""{"name":"a","targets":["agy"],"command":"example","args":["--token","value"]}""")]
    [InlineData("""{"name":"a","targets":["agy"],"command":"example","env":{"TOKEN":"value"}}""")]
    [InlineData("""{"name":"../a","targets":["codex"],"command":"example"}""")]
    public void RefusesInvalidOrLossyConfiguration(string item)
    {
        Put("profile.json", "{\"schema\":1,\"skills\":[],\"mcp\":[" + item + "]}");
        Assert.Throws<ArgumentException>(() => Plan());
    }

    /// <summary>
    /// 同一声明生成五种原生配置, 撤销后新轮次看不到已移除的工具
    /// </summary>
    [Fact]
    public void WorkspaceProfilesRoundTripWithScopedAcpServers()
    {
        const string file = ".config/mistyberry-ai-runtime/deepseek-harness.json";
        Put(".cursor/mcp.json", """{"mcpServers":{"keep":{"command":"old"}}}""");
        Put("profile.json", """
            {"schema":1,"skills":[{"name":"review","source":"default.md","targets":["codex","agy","cursor","opencode","deepseek-harness"]}],
             "mcp":[{"name":"docs","url":"https://example.invalid/mcp","targets":["codex","agy","cursor","opencode","deepseek-harness"]},
                    {"name":"local","command":"/usr/bin/node","args":["--stdio"],"targets":["cursor","opencode","deepseek-harness"]}]}
            """);
        Commit(Plan());
        Assert.Empty(Plan()["changes"]!.AsArray());
        foreach (var id in new[] { "opencode", "deepseek-harness", "cursor" })
        {
            var adapter = RuntimeSession.Resolve(id);
            Assert.True(LocalProfile.IsWorkspaceEngine(id));
            Assert.Equal("acp", adapter.Definition.Transport);
            Assert.Contains("control", adapter.Handlers.Keys);
            Assert.DoesNotContain("complete", adapter.Handlers.Keys);
            Assert.Equal(Get("default.md"), Get($"{adapter.Definition.Skills}/review/SKILL.md"));
        }
        var open = Profile.Parse(Get(".config/opencode/opencode.json"))["mcp"]!;
        Assert.Equal("remote", open["docs"]!["type"]!.ToString());
        Assert.Equal("--stdio", open["local"]!["command"]![1]!.ToString());
        Assert.Equal("https://example.invalid/mcp", Profile.Parse(Get(".cursor/mcp.json"))["mcpServers"]!["docs"]!["url"]!.ToString());
        var saved = Get(file);
        var servers = SyncPlan.AcpServers(home.FullName);
        Assert.Equal("http", servers[0]!["type"]!.ToString());
        Assert.Empty(servers[1]!["env"]!.AsArray());
        Put(file, saved.Replace("/usr/bin/node", "/different"));
        Assert.Throws<InvalidDataException>(() => SyncPlan.AcpServers(home.FullName));
        Put(file, saved);
        Put("profile.json", """{"schema":1,"mcp":[],"skills":[]}""");
        Commit(Plan());
        Assert.Empty(SyncPlan.AcpServers(home.FullName));
        Assert.Equal("old", Profile.Parse(Get(".cursor/mcp.json"))["mcpServers"]!["keep"]!["command"]!.ToString());
    }

    /// <summary>
    /// 确认原生调用只包含调用方明确传入的内容, 不继承 CLI 的工具或系统指令
    /// </summary>
    [Fact]
    public void RawApiNeverLoadsCliContext()
    {
        var request = RuntimeSession.ChatMessages(new MistyBerrySdkAiChatRequest("hi"));
        Assert.True(JsonNode.DeepEquals(Profile.Parse("""{"messages":[{"role":"user","content":"hi"}]}"""), request));
        Assert.Null(RuntimeSession.Resolve("api").Definition.Mcp);
        Assert.Null(RuntimeSession.Resolve("api").Definition.Skills);
        Assert.True(RuntimeSession.Resolve("codex").Handlers.ContainsKey("control"));
        Assert.True(RuntimeSession.Resolve("agy").Handlers.ContainsKey("control"));
        Assert.Throws<ArgumentException>(() => RuntimeSession.Resolve("deepseek-cli"));
        Assert.Equal(6, RuntimeSession.Capabilities().Count);
    }

    /// <summary>
    /// 拒绝未知输入与长期权限, 工具事件只暴露可展示字段
    /// </summary>
    [Fact]
    public void AcpLimitsGrantsAndMetadata()
    {
        using var document = System.Text.Json.JsonDocument.Parse("""
            {"options":[{"kind":"allow_always","optionId":"permanent"}],
             "sessionUpdate":"tool_call_update","rawInput":{"password":"secret"},"status":"completed"}
            """);
        var frame = document.RootElement;
        Assert.Equal(["text"], RuntimeSession.AcpInputs(frame));
        Assert.Empty(RuntimeSession.AcpOperations(frame));
        Assert.Null(RuntimeSession.LiveTurn.OnceOption(frame, "allow_once"));
        var size = 1024;
        var activity = RuntimeSession.AcpEvent(frame, ref size);
        Assert.DoesNotContain("secret", activity!.Content);
        Assert.Contains("completed", activity.Content);
        size = 0;
        Assert.Null(RuntimeSession.AcpEvent(frame, ref size));
    }

    /// <summary>
    /// 图片只能通过显式用户消息的结构化输入进入模型协议
    /// </summary>
    [Fact]
    public void InlineImagesAreTyped()
    {
        var image = new MistyBerrySdkAiImage("image/png", "iVBORw0KGgo=");
        Assert.False(MistyBerrySdkAiImage.Valid([image with { MimeType = "image/jpeg" }]));
        Assert.False(MistyBerrySdkAiImage.Valid([image with { Data = "https://example.invalid" }]));
        var body = RuntimeSession.ChatMessages(new MistyBerrySdkAiChatRequest(Messages: [new("user", "read", Images: [image])]));
        Assert.Equal("data:image/png;base64,iVBORw0KGgo=", body["messages"]![0]!["content"]![1]!["image_url"]!["url"]!.ToString());
        Assert.Throws<InvalidDataException>(() =>
            RuntimeSession.ChatMessages(new MistyBerrySdkAiChatRequest(Messages: [new("system", "read", Images: [image])])));
    }
}
