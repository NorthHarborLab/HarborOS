using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Mind.Server;
using MistyBerry.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Mind.Tests;

/// <summary>
/// 核对工作台从前台授权到后台闲时恢复与可携带资料的完整边界
/// </summary>
public sealed partial class MindServerTests
{
    /// <summary>
    /// 验证独立同源材料, 分歧, 别名拒绝和无渠道人工回退
    /// </summary>
    /// <returns>前台审议核验任务</returns>
    [Fact]
    public async Task WorkshopReviewRejectsAliasesAndKeepsModelInputsIndependent()
    {
        var cortex = _app.Services.GetRequiredService<MindCortexService>();
        cortex.ReviewModels = (_, _) => Task.FromResult(new MistyBerrySdkAiModelListResponse(
            [new("one", "first", "demo", "chat", true, "0", "0"), new("two", "second", "demo", "chat", false, "0", "0"),
             new("alias", "first", "demo", "chat", false, "0", "0")]));
        var prompts = new List<string>();
        cortex.ReviewChat = (_, req, _) =>
        {
            prompts.Add(req.Prompt);
            Assert.Null(req.Tools);
            Assert.InRange(req.MaxTokens!.Value, 1, 384);
            return Task.FromResult(new MistyBerrySdkAiChatResponse(req.ModelLogicalName!,
                req.ModelLogicalName == "one" ? "support\nE1 E99\n第一份意见" : "risk\n-\n第二份意见", 8, 9, "0.01"));
        };
        var body = new JsonObject
        {
            ["action"] = "review", ["question"] = "候选方案", ["evidence"] = new JsonArray("凭据"), ["models"] = new JsonArray()
        };
        await SendJsonAsync(HttpMethod.Post, "/workshop", body, 403);
        body["confirmed"] = true;
        Assert.Equal("manual", (await SendJsonAsync(HttpMethod.Post, "/workshop", body))["mode"]!.ToString());
        body["models"] = new JsonArray("one", "alias");
        await SendJsonAsync(HttpMethod.Post, "/workshop", body, 400);
        Assert.Empty(prompts);
        body["models"] = new JsonArray("one", "two");
        var review = await SendJsonAsync(HttpMethod.Post, "/workshop", body);
        Assert.Equal("quorum", review["mode"]!.ToString());
        Assert.True(review["disagreement"]!.GetValue<bool>());
        Assert.Equal("E1", Assert.Single(review["rows"]![0]!["references"]!.AsArray())!.ToString());
        Assert.Equal(2, prompts.Count);
        Assert.Equal(prompts[0], prompts[1]);
        Assert.DoesNotContain("第一份意见", prompts[1], StringComparison.Ordinal);
        cortex.ReviewChat = (_, req, _) => req.ModelLogicalName == "one" ?
            Task.FromResult(new MistyBerrySdkAiChatResponse("one", "unstructured", 1, 1, "0")) : throw new HttpRequestException();
        Assert.Equal("single", (await SendJsonAsync(HttpMethod.Post, "/workshop", body))["mode"]!.ToString());
        var calls = 0;
        cortex.ReviewChat = (_, _, _) =>
        {
            calls++;
            throw new MistyBerrySdkException(429, "ai_budget_exceeded", "budget");
        };
        var stopped = await SendJsonAsync(HttpMethod.Post, "/workshop", body);
        Assert.Equal(1, calls);
        Assert.Equal("policy", stopped["stopped"]!.ToString());
    }

    /// <summary>
    /// 验证微应用只允许固定模板与纯文本数据, 可选写出供隔离 Forge 验证的合成样本
    /// </summary>
    /// <returns>候选审查任务</returns>
    [Fact]
    public async Task WorkshopGeneratesRestrictedVersionedCandidates()
    {
        var body = new JsonObject
        {
            ["action"] = "candidate", ["confirmed"] = true, ["kind"] = "checklist",
            ["request"] = "验证清单\n<input>\n检查状态", ["patch"] = 0
        };
        foreach (var version in new[] { 0, 1 })
        {
            body["patch"] = version;
            var candidate = await SendJsonAsync(HttpMethod.Post, "/workshop", body);
            var files = candidate["files"]!.AsObject();
            Assert.Equal(4, files.Count);
            Assert.DoesNotContain("<input>", files["web/index.html"]!.ToString(), StringComparison.Ordinal);
            var manifest = JsonNode.Parse(files["manifest.json"]!.ToString())!;
            Assert.Empty(manifest["capabilities"]!.AsArray());
            Assert.Null(manifest["backend"]);
            Assert.True(manifest["minSize"]!["height"]!.GetValue<int>() >= 150);
            Assert.True(manifest["defaultSize"]!["width"]!.GetValue<int>() >= 240);
            Assert.Equal("1.0." + version, manifest["version"]!.ToString());
            if (Environment.GetEnvironmentVariable("MISTYBERRY_MIND_FIXTURES") is { Length: > 0 } root)
            {
                await File.WriteAllTextAsync(Path.Combine(root, $"candidate-{version}.json"), candidate.ToJsonString());
            }
        }
        body["kind"] = "shell";
        await SendJsonAsync(HttpMethod.Post, "/workshop", body, 400);
        body["kind"] = "sum";
        body["patch"] = -1;
        await SendJsonAsync(HttpMethod.Post, "/workshop", body, 400);
    }

    /// <summary>
    /// 构造仅含当前条目编号和版本的显式清单
    /// </summary>
    /// <param name="memory">预期导出的当前版本</param>
    /// <returns>工作台请求</returns>
    private static JsonObject Selection(MindMemoryItemDto memory) => new()
    {
        ["action"] = "export", ["mode"] = "archive", ["confirmed"] = true, ["projectId"] = memory.ProjectId,
        ["entries"] = new JsonArray(new JsonObject { ["id"] = memory.MemoryId, ["version"] = memory.Version })
    };

    /// <summary>
    /// 确认传承需要独立授权, 快照和迁机不能带出旧授权, 私密或其他项目资料
    /// </summary>
    /// <returns>导出边界核验任务</returns>
    [Fact]
    public async Task WorkshopChecksSelectionAtExportAndRequiresSeparateInheritanceConsent()
    {
        var store = _app.Services.GetRequiredService<MindStore>();
        _now = DateTimeOffset.UtcNow;
        var input = new MindUpsertMemoryRequest("fact", "资料", "合成样本", ProjectId: "工作");
        var memory = await store.UpsertMemoryAsync(Alice.AccountId, input, null, false);
        var body = Selection(memory);
        await SendJsonAsync(HttpMethod.Post, "/workshop", body, 409, Bob);
        await SendJsonAsync(HttpMethod.Post, "/workshop", body, 403, delegatedToken: "background");
        body["projectId"] = "";
        await SendJsonAsync(HttpMethod.Post, "/workshop", body, 409);
        body["projectId"] = memory.ProjectId;
        body["mode"] = "heirloom";
        body["recipient"] = "family-1";
        await SendJsonAsync(HttpMethod.Post, "/workshop", body, 400);
        body["allowInheritance"] = true;
        foreach (var mode in new[] { "heirloom", "archive", "amber" })
        {
            body["mode"] = mode;
            body["recipient"] = mode == "heirloom" ? "family-1" : "";
            body["closing"] = mode == "amber" ? "年度结语" : "";
            var result = await SendJsonAsync(HttpMethod.Post, "/workshop", body);
            Assert.Equal("mind-selection-v1", result["format"]!.ToString());
            Assert.Equal("资料\n合成样本", Assert.Single(result["entries"]!.AsArray())!["text"]!.ToString());
            Assert.DoesNotContain("sourceRef", result.ToJsonString(), StringComparison.Ordinal);
            if (Environment.GetEnvironmentVariable("MISTYBERRY_MIND_FIXTURES") is { Length: > 0 } root)
            {
                await File.WriteAllTextAsync(Path.Combine(root, mode + ".json"), result.ToJsonString());
            }
        }
        body["entries"]![0]!["version"] = 9;
        await SendJsonAsync(HttpMethod.Post, "/workshop", body, 409);
        foreach (var blocked in new[] { input with { Title = "私密", Sensitivity = "local_only" },
            input with { Title = "随笔", Purpose = "journal" }, input with { Title = "锁定", Locked = true },
            input with { Title = "临时", TtlHours = 1 } })
        {
            var denied = await store.UpsertMemoryAsync(Alice.AccountId, blocked, null, false);
            await SendJsonAsync(HttpMethod.Post, "/workshop", Selection(denied), 409);
        }
    }

    /// <summary>
    /// 验证正常恢复, 篡改, 失配, 授权撤销, 用户取消及副本清理
    /// </summary>
    /// <param name="outcome">模拟的核验情况</param>
    /// <returns>带独立 SQLite 副本的演练任务</returns>
    [Theory]
    [InlineData("passed")]
    [InlineData("digest")]
    [InlineData("query")]
    [InlineData("manual")]
    [InlineData("expired")]
    [InlineData("cancel")]
    [InlineData("revoke")]
    public async Task WorkshopDrillRestoresOnlyInAuthorizedIdleWindow(string outcome)
    {
        var db = _app.Services.GetRequiredService<SqliteDatabase>();
        var store = _app.Services.GetRequiredService<MindStore>();
        var account = Alice.AccountId;
        var input = new MindUpsertMemoryRequest("fact", "范围", "核对查询数据");
        var memory = await store.UpsertMemoryAsync(account, input, null, false);
        var body = Selection(memory);
        body["action"] = "drill";
        await SendJsonAsync(HttpMethod.Post, "/workshop", body);
        await SendJsonAsync(HttpMethod.Post, "/workshop", body, 409);
        Assert.Equal("none", (await SendJsonAsync(HttpMethod.Get, "/workshop", caller: Bob))["state"]!.ToString());
        await store.DrillIfIdleAsync(account, _sdk, "lease", default);
        Assert.Equal("waiting", (await SendJsonAsync(HttpMethod.Get, "/workshop"))["state"]!.ToString());
        switch (outcome)
        {
            case "expired":
                _now = _now.AddDays(1);
                await store.ExpireDrillsAsync(default);
                break;
            case "digest":
                await db.ExecuteWriteAsync("UPDATE mind_drill SET backup=X'01';");
                break;
            case "manual":
                await db.ExecuteWriteAsync("UPDATE mind_drill SET backup=NULL;");
                break;
            case "query":
                await db.ExecuteWriteAsync("UPDATE mind_drill SET query_checksum='invalid';");
                break;
            case "cancel":
                await SendJsonAsync(HttpMethod.Post, "/workshop", new JsonObject { ["action"] = "cancel", ["confirmed"] = true });
                break;
            case "revoke":
                await store.SyncLeaseAsync(account, -1, default);
                break;
        }
        _sdk.Presence = new("idle", 120, false, _now.AddMinutes(-2).ToUnixTimeMilliseconds());
        await store.DrillIfIdleAsync(account, _sdk, "lease", default);
        if (outcome == "passed")
        {
            Assert.Equal("waiting", (await SendJsonAsync(HttpMethod.Get, "/workshop"))["state"]!.ToString());
        }
        _sdk.Presence = new("idle", 120, false, _now.ToUnixTimeMilliseconds());
        await store.DrillIfIdleAsync(account, _sdk, "lease", default);
        var result = await SendJsonAsync(HttpMethod.Get, "/workshop");
        Assert.Equal(outcome is "cancel" or "revoke" ? "none" : outcome, result["state"]!.ToString());
        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_drill WHERE backup IS NOT NULL;"));
        Assert.Equal(result["state"]!.ToString(), (await SendJsonAsync(HttpMethod.Get, "/overview"))["drillState"]!.ToString());
    }
}
