using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Mind.Server;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Mind.Tests;

/// <summary>
/// 在真实前台接口与隔离私库中验收记忆筛选, 纠错和上下文隔离
/// </summary>
public sealed partial class MindServerTests
{
    /// <summary>
    /// 在所选项目中发起离线前台提问并提取回复
    /// </summary>
    /// <param name="text">用户输入</param>
    /// <param name="project">可选项目标识</param>
    /// <returns>助理实际答复</returns>
    private async Task<string> AskMemoryAsync(string text, string project = "")
    {
        var result = await SendJsonAsync(HttpMethod.Post, "/turns",
            new JsonObject { ["text"] = text, ["projectId"] = project, ["brainCoreOverride"] = "offline" });
        Assert.Equal(project, result["userTurn"]!["projectId"]!.ToString());
        return result["assistantTurn"]!["content"]!.ToString();
    }

    /// <summary>
    /// 明确保存, 一次要求和普通偏好走不同路径, 敏感消息在历史中只保存占位
    /// </summary>
    /// <returns>规则筛选和确认验证任务</returns>
    [Fact]
    public async Task MemoryScreensNoiseAndConfirmsBeforeRecall()
    {
        var store = _app.Services.GetRequiredService<MindStore>();
        var decisions = 0;
        _sdk.OnRouteCandidates = (request, _) =>
        {
            Assert.Equal("preference-scope", request.Purpose);
            Assert.True(request.LocalOnly);
            Assert.Equal(0, request.MaximumUsd);
            decisions++;
            return Task.FromResult(new MistyBerryAiCandidateResult("success", ["project"], Location: "local"));
        };
        await AskMemoryAsync("谢谢");
        await AskMemoryAsync("这次用英文");
        await AskMemoryAsync("不要记录：临时密文");
        await AskMemoryAsync("记住：密码是 abc9042");
        await AskMemoryAsync("今后本项目用中文");
        var overview = await SendJsonAsync(HttpMethod.Get, "/overview");
        Assert.DoesNotContain("临时密文", overview.ToJsonString());
        Assert.DoesNotContain("abc9042", overview.ToJsonString());
        Assert.Empty(await store.ListMemoriesAsync(Alice.AccountId, false));
        Assert.Equal(0, decisions);
        Assert.Contains("待确认", await AskMemoryAsync("今后本项目用中文", "产品甲"));
        var pending = Assert.Single(await store.ListMemoriesAsync(Alice.AccountId, false));
        Assert.Equal("pending", pending.Status);
        Assert.Contains("没有可用", await AskMemoryAsync("查记忆：语言", "产品甲"));
        var confirmation = new JsonObject
        {
            ["action"] = "confirm", ["memoryId"] = pending.MemoryId, ["expectedVersion"] = pending.Version,
            ["title"] = pending.Title, ["content"] = pending.Content, ["kind"] = pending.Kind
        };
        await SendJsonAsync(HttpMethod.Post, "/memories", confirmation, 409, Bob);
        await SendJsonAsync(HttpMethod.Post, "/memories", confirmation, 201);
        await SendJsonAsync(HttpMethod.Post, "/memories", confirmation, 409);
        await SendJsonAsync(HttpMethod.Delete, $"/memories/{pending.MemoryId}?version={pending.Version}", expectedStatus: 409);
        Assert.Equal(1, decisions);
        Assert.Contains("用中文", await AskMemoryAsync("回忆：语言", "产品甲"));
        await AskMemoryAsync("记住：本项目用英文", "产品乙");
        Assert.DoesNotContain("用中文", await AskMemoryAsync("回忆：语言", "产品乙"));
        Assert.Contains("用英文", await AskMemoryAsync("回忆：语言", "产品乙"));
        await AskMemoryAsync("今后本项目用英文", "产品甲");
        Assert.DoesNotContain("用英文", await AskMemoryAsync("回忆：语言", "产品甲"));
        await AskMemoryAsync("纠正：语言偏好=用日文", "产品甲");
        var answer = await AskMemoryAsync("回忆：语言", "产品甲");
        Assert.Contains("用日文", answer);
        Assert.DoesNotContain("用中文", answer);
        Assert.Contains("explicit-chat:turn_", answer);
        Assert.Equal(2, (await store.ListMemoriesAsync(Alice.AccountId, false)).Length);
        await AskMemoryAsync("忘掉：语言偏好", "产品乙");
        Assert.Equal("产品甲", Assert.Single(await store.ListMemoriesAsync(Alice.AccountId, false)).ProjectId);
    }

    /// <summary>
    /// 在途建议遭遇撤权后不能按旧代次写入, 不可信分类也不能把一次要求升级为长期事实
    /// </summary>
    /// <returns>并发策略变更验证任务</returns>
    [Fact]
    public async Task MemoryDecisionCannotRaceRevocationOrGrantPersistence()
    {
        var store = _app.Services.GetRequiredService<MindStore>();
        _sdk.OnRouteCandidates = async (_, ct) =>
        {
            await store.SyncLeaseAsync(Alice.AccountId, -1, ct);
            return new("success", ["project"], Location: "local");
        };
        Assert.Contains("未写入", await AskMemoryAsync("我喜欢简短的回答"));
        Assert.Empty(await store.ListMemoriesAsync(Alice.AccountId, false));
        _sdk.OnRouteCandidates = (_, _) => Task.FromResult(new MistyBerryAiCandidateResult("success", ["once"], Location: "local"));
        await AskMemoryAsync("我喜欢单行摘要");
        Assert.Empty(await store.ListMemoriesAsync(Alice.AccountId, false));
        _sdk.OnRouteCandidates = (_, _) => Task.FromResult(new MistyBerryAiCandidateResult("success", ["grant"], Location: "remote"));
        await AskMemoryAsync("我喜欢单行摘要");
        Assert.Equal("pending", Assert.Single(await store.ListMemoriesAsync(Alice.AccountId, false)).Status);
    }

    /// <summary>
    /// 通用问答跳过历史, 排序只见可用条目且在途删除与过期必须优先于先前的高分
    /// </summary>
    /// <returns>核权与超时回退验证任务</returns>
    [Fact]
    public async Task MemoryRerankingRechecksScopeExpiryAndDeletion()
    {
        var store = _app.Services.GetRequiredService<MindStore>();
        var account = Alice.AccountId;
        var first = await store.UpsertMemoryAsync(account, new("fact", "部署约定", "分批放量"), "manual-crystal", false);
        var second = await store.UpsertMemoryAsync(account, new("fact", "部署日期", "周一", TtlHours: 1), "manual-crystal", false);
        await store.UpsertMemoryAsync(account, new("fact", "部署隐私", "不可见", "local_only"), "manual-crystal", false);
        await store.UpsertMemoryAsync(account, new("fact", "部署日志", "不可见", Purpose: "journal"), "manual-crystal", false);
        await store.UpsertMemoryAsync(account, new("fact", "部署策略", "不可见", ProjectId: "other"), "manual-crystal", false);
        await store.UpsertMemoryAsync(account, new("fact", "布署", "不可见"), "manual-crystal", false);
        var calls = 0;
        _sdk.OnRouteCandidates = async (request, ct) =>
        {
            calls++;
            Assert.Equal("memory-recall", request.Purpose);
            Assert.Equal("rerank", request.Capability);
            Assert.True(request.LocalOnly);
            Assert.Equal(0, request.MaximumUsd);
            Assert.Equal(2, request.Candidates.Length);
            Assert.All(request.Candidates, c => Assert.DoesNotContain("不可见", c.Label));
            if (calls == 1)
            {
                throw new TimeoutException();
            }
            if (calls == 2)
            {
                return new("success", ["unknown", first.MemoryId], Location: "local");
            }
            if (calls == 4)
            {
                await store.ForgetMemoryAsync(account, first.MemoryId, ct);
                _now = _now.AddHours(2);
            }
            return new("success", [second.MemoryId, first.MemoryId], Location: "local");
        };
        await AskMemoryAsync("如何部署服务");
        Assert.Contains("没有可用", await AskMemoryAsync("回忆：部署管理"));
        Assert.Equal(0, calls);
        Assert.Contains("分批放量", await AskMemoryAsync("回忆：部署"));
        Assert.DoesNotContain("不可见", await AskMemoryAsync("回忆：部署"));
        Assert.StartsWith("部署日期", await AskMemoryAsync("回忆：部署"));
        Assert.Contains("没有可用", await AskMemoryAsync("回忆：部署"));
        Assert.Equal(4, calls);
    }

    /// <summary>
    /// 仅沿用一跳关系且按转义后的完整内容限制预算, 不能把同一问题续接到其他项目
    /// </summary>
    /// <returns>有界召回与跨项目检查任务</returns>
    [Fact]
    public async Task MemoryRelationsRespectContextBudgetAndCheckpoints()
    {
        var store = _app.Services.GetRequiredService<MindStore>();
        var account = Alice.AccountId;
        var a = await store.UpsertMemoryAsync(account, new("fact", "甲方规范", "样式说明"), "manual-crystal", false);
        var b = await store.UpsertMemoryAsync(account, new("fact", "图标", "线宽两像素", RelatedIds: [a.MemoryId]), "manual-crystal", false);
        await store.UpsertMemoryAsync(account, new("fact", "颜色", "深蓝", RelatedIds: [b.MemoryId]), "manual-crystal", false);
        var found = await AskMemoryAsync("回忆：甲方规范");
        Assert.Contains("线宽两像素", found);
        Assert.DoesNotContain("深蓝", found);
        var large = Enumerable.Range(1, 12).Select(i => a with { MemoryId = $"m{i}", Content = new string('中', 800) }).ToArray();
        Assert.Equal(2, MindCortexService.SelectContext(large, "甲方规范").Length);
        Assert.Equal(8, MindCortexService.SelectContext(large.Select(x => x with { Content = "简短" }).ToArray(), "甲方规范").Length);
        Assert.Empty(MindCortexService.SelectContext([a with { Content = new string('<', 950) }], "甲方规范"));
        var body = new JsonObject { ["text"] = "简单问候", ["projectId"] = "甲", ["brainCoreOverride"] = "offline" };
        var first = (await SendJsonAsync(HttpMethod.Post, "/turns", body))["userTurn"]!;
        body["resumeTurnId"] = first["turnId"]!.ToString();
        body["conversationId"] = first["conversationId"]!.ToString();
        body["projectId"] = "乙";
        await SendJsonAsync(HttpMethod.Post, "/turns", body, 409);
        body["projectId"] = "甲";
        await SendJsonAsync(HttpMethod.Post, "/turns", body);
        body["projectId"] = "../escape";
        await SendJsonAsync(HttpMethod.Post, "/turns", body, 400);
    }
}
