using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.AppSdk.Testing;
using Xunit;

namespace MistyBerry.AiSettings.Tests;

/// <summary>
/// 在临时用户目录验证桌面配置管理, 不访问登录账号的原生文件
/// </summary>
public sealed class WorkspaceTests : IDisposable
{
    /// <summary>
    /// 可推进的预览时间
    /// </summary>
    private sealed class Clock : TimeProvider
    {
        /// <summary>
        /// 已经过的模拟时间
        /// </summary>
        internal TimeSpan Offset;

        /// <summary>
        /// 返回测试时间
        /// </summary>
        /// <returns>模拟时间</returns>
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch + Offset;
    }

    /// <summary>
    /// 隔离账号目录
    /// </summary>
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("ai-settings-");

    /// <summary>
    /// 共用的清单状态
    /// </summary>
    private readonly Workspace workspace;

    /// <summary>
    /// 确认时钟
    /// </summary>
    private readonly Clock clock = new();

    /// <summary>
    /// 有授权的在途用户
    /// </summary>
    private readonly MistyBerryCallerIdentity actor = new(1, "demo", 1234, true, true, "request");

    /// <summary>
    /// 可撤销的应用权限
    /// </summary>
    private readonly FakeMistyBerryKernelSdkClient sdk = new()
    {
        Context = new("ai-settings", "1.3.0", ["ai.settings/read", "ai.settings/edit", "audit.write"], "/data")
    };

    /// <summary>
    /// 使用两个不同的技能正文和共享服务
    /// </summary>
    private const string Content = """
        {"schema":1,"skills":[{"name":"review","targets":["codex","agy"],"description":"Reviewer's notes",
        "body":"Base instructions","variants":{"agy":"Other instructions"},"files":{"references/notes.md":"Notes"}}],
        "mcp":[{"name":"docs","targets":["codex","agy"],"url":"https://example.invalid/mcp"}]}
        """;

    /// <summary>
    /// 初始临时工作区
    /// </summary>
    public WorkspaceTests() => workspace = new(root.FullName, clock);

    /// <summary>
    /// 清理临时文件
    /// </summary>
    public void Dispose() => root.Delete(true);

    /// <summary>
    /// 模拟网关绑定的显式操作
    /// </summary>
    /// <param name="op">固定操作名</param>
    /// <param name="version">期望清单版本</param>
    /// <param name="review">一次性预览</param>
    /// <param name="body">完整目标清单</param>
    /// <param name="user">测试身份</param>
    /// <returns>管理响应</returns>
    private Task<JsonObject> Run(string op, JsonObject? version = null, JsonObject? review = null,
        string? body = null, MistyBerryCallerIdentity? user = null) =>
        workspace.ExecuteAsync(user ?? actor, sdk, 1234, root.FullName, op, new JsonObject
        {
            ["version"] = version?["version"]?.ToString(), ["reviewId"] = review?["reviewId"]?.ToString(),
            ["profile"] = body == null ? null : JsonNode.Parse(body)
        }, CancellationToken.None);

    /// <summary>
    /// 验证两端同步, 变体, 附件, 幂等, 归属撤回和日志最小化
    /// </summary>
    /// <returns>异步验证</returns>
    [Fact]
    public async Task RoundTrip()
    {
        var start = await Run("read");
        var saved = await Run("save", start, body: Content);
        Assert.Equal(saved.ToJsonString(), (await Run("read")).ToJsonString());
        var preview = await Run("plan", saved);
        Assert.DoesNotContain("instructions", preview.ToJsonString());
        Assert.All(preview["resources"]!.AsArray(), item => Assert.Equal("grant", item!["state"]!.ToString()));
        var dir = root.FullName;
        Assert.False(Directory.Exists(Path.Combine(dir, ".codex")));
        await Run("apply", saved, preview);
        Assert.Contains("Base instructions", File.ReadAllText(Path.Combine(dir, ".codex/skills/review/SKILL.md")));
        Assert.Contains("Other instructions", File.ReadAllText(Path.Combine(dir, ".gemini/config/skills/review/SKILL.md")));
        Assert.True(File.Exists(Path.Combine(dir, ".gemini/config/skills/review/references/notes.md")));
        Assert.Contains("docs", File.ReadAllText(Path.Combine(dir, ".codex/config.toml")));
        Assert.Contains("docs", File.ReadAllText(Path.Combine(dir, ".gemini/config/mcp_config.json")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run("apply", saved, preview));
        Assert.Empty((await Run("plan", saved))["changes"]!.AsArray());
        var empty = await Run("save", saved, body: start["profile"]!.ToJsonString());
        var remove = await Run("plan", empty);
        Assert.Contains("docs", remove["inventory"]!.ToJsonString());
        Assert.All(remove["resources"]!.AsArray(), item => Assert.Equal("revoke", item!["state"]!.ToString()));
        await Run("apply", empty, remove);
        Assert.False(File.Exists(Path.Combine(dir, ".codex/skills/review/SKILL.md")));
        Assert.Equal(6, sdk.AuditEntries.Count);
        Assert.Empty((await Run("plan", empty))["resources"]!.AsArray());
        Assert.All(sdk.AuditEntries, log => Assert.Equal("1-1234", log.Target));
    }

    /// <summary>
    /// 外部修改使整批同步不可提交, 其余平台保留独立状态
    /// </summary>
    /// <returns>冲突拒绝验证</returns>
    [Fact]
    public async Task ChangedResourceBlocksAllWrites()
    {
        var saved = await Run("save", await Run("read"), body: Content);
        var first = await Run("plan", saved);
        await Run("apply", saved, first);
        var path = Path.Combine(root.FullName, ".codex/skills/review/SKILL.md");
        File.AppendAllText(path, "private-change");
        var plan = await Run("plan", saved);
        Assert.True(plan["blocked"]!.GetValue<bool>());
        Assert.Null(plan["reviewId"]);
        Assert.DoesNotContain("private-change", plan.ToJsonString());
        Assert.Single(plan["resources"]!.AsArray(), row => row!["state"]!.ToString() == "conflict");
        Assert.Contains(plan["resources"]!.AsArray(), row => row!["target"]!.ToString() == "agy" && row["state"]!.ToString() == "synced");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run("apply", saved, first));
        Assert.EndsWith("private-change", File.ReadAllText(path));
    }

    /// <summary>
    /// 复核短时提权, 非空 UID, 在途管理员身份及撤销授权
    /// </summary>
    /// <returns>拒绝路径</returns>
    [Fact]
    public async Task DeniesMissingOrRevokedAuthority()
    {
        foreach (var denied in new[] { actor with { LinuxUid = null }, actor with { LinuxUid = 7654 },
            actor with { IsAdmin = false }, actor with { SudoActive = false }, actor with { TraceId = "" } })
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Run("save", user: denied));
        }
        var state = await Run("read", user: actor with { SudoActive = false });
        var review = await Run("plan", state);
        sdk.Context = sdk.Context with { GrantedCapabilities = ["ai.settings/read"] };
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Run("apply", state, review));
        Assert.Empty(sdk.AuditEntries);
    }

    /// <summary>
    /// 防止过期, 跨账号和过时版本的确认写入
    /// </summary>
    /// <returns>异步校验结果</returns>
    [Fact]
    public async Task StaleAndForeignReviews()
    {
        var first = await Run("read");
        var saved = await Run("save", first, body: Content);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run("save", first, body: Content));
        var other = actor with { AccountId = 2 };
        var review = await Run("plan", saved);
        Assert.Empty((await Run("read", user: other))["profile"]!["skills"]!.AsArray());
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run("apply", first, review, user: other));
        clock.Offset = TimeSpan.FromMinutes(6);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run("apply", saved, review));
        review = await Run("plan", saved);
        var dir = Directory.CreateDirectory(Path.Combine(root.FullName, ".codex"));
        var file = Path.Combine(dir.FullName, "config.toml");
        File.WriteAllText(file, "# external");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run("apply", saved, review));
        Assert.Equal("# external", File.ReadAllText(file));
    }

    /// <summary>
    /// 拒绝不可信的文件路径, 秘密和不支持的变体
    /// </summary>
    /// <param name="source">原始字段</param>
    /// <param name="replacement">无效字段</param>
    /// <returns>拒绝写入的验证结果</returns>
    [Theory]
    [InlineData("references/notes.md", "../other.md")]
    [InlineData("Base instructions", "PRIVATE KEY-----")]
    [InlineData("https://example.invalid/mcp", "https://user:pass@example.invalid/mcp")]
    [InlineData("\"url\"", "\"bearerTokenEnv\":\"TOKEN_ENV\",\"url\"")]
    [InlineData("\"body\"", "\"source\"")]
    public async Task RejectsInvalidDeclarations(string source, string replacement)
    {
        var start = await Run("read");
        await Assert.ThrowsAsync<ArgumentException>(() => Run("save", start, body: Content.Replace(source, replacement)));
        Assert.Empty(sdk.AuditEntries);
    }
}
