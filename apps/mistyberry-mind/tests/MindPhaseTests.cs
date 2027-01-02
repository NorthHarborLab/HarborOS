using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Mind.Server;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Mind.Tests;

/// <summary>
/// 验证只读任务和跨渠道续接边界
/// </summary>
public sealed partial class MindServerTests
{
    /// <summary>
    /// 核对用户显式启停任务, 混合模式不越过订阅配额
    /// </summary>
    /// <returns>前台开关验证任务</returns>
    [Fact]
    public async Task WakeRequiresOptInAndExhaustedCliCannotDispatch()
    {
        var store = _app.Services.GetRequiredService<MindStore>();
        var ct = CancellationToken.None;
        await SendJsonAsync(HttpMethod.Get, "/operations");
        Assert.Null(await store.WakeTaskAsync(Alice.AccountId, ct));
        var start = new JsonObject { ["action"] = "enableWake" };
        await SendJsonAsync(HttpMethod.Post, "/plans", start, 204);
        var task = await store.WakeTaskAsync(Alice.AccountId, ct);
        Assert.StartsWith("soma_", task);
        await SendJsonAsync(HttpMethod.Post, "/plans", start, 204);
        Assert.Equal(task, await store.WakeTaskAsync(Alice.AccountId, ct));
        await SendJsonAsync(HttpMethod.Post, "/plans", new JsonObject { ["action"] = "disableWake" }, 204);
        Assert.Null(await store.WakeTaskAsync(Alice.AccountId, ct));
        _app.Services.GetRequiredService<MindCortexService>().ProcedureEngines = (_, _, _) =>
            Task.FromResult(new MistyBerrySdkAiCliEngineListResponse([new("codex", "Codex", true, Version: "v1"), new("agy", "AGY", true)]));
        _sdk.AiBudgetSummary = new(_now.ToUnixTimeMilliseconds(), "0", 0, [],
            [new("codex", true, false, null, [new("day", 0, null)]), new("agy", true, true, null, [])]);
        var pulse = await _app.Services.GetRequiredService<MindCortexService>().CollectSystemPulseAsync(
            Alice.AccountId, Alice.TraceId, forceRefresh: true);
        Assert.Empty(pulse.AvailableCliEngines);
        var turn = new MindTurnDto("1", "chat", "user", "text", "previous", null, [], [], "api:test", 0, "0", 0, 1);
        Assert.Empty(MindCortexService.RecentForCore([turn], "cli-cleanroom:codex"));
        Assert.Single(MindCortexService.RecentForCore([turn, turn with { BrainCoreUsed = "offline" }, turn], "api:test"));
    }

    /// <summary>
    /// 核对本人当前问题只能续接一次, 撤权后不可重发
    /// </summary>
    /// <returns>跨渠道检查任务</returns>
    [Fact]
    public async Task ResumeRequiresCurrentQuestionAndFreshAuthorization()
    {
        var body = new JsonObject { ["text"] = "简单问候", ["brainCoreOverride"] = "api", ["inputModality"] = "text" };
        var first = await SendJsonAsync(HttpMethod.Post, "/turns", body);
        var question = first["userTurn"]!;
        body["conversationId"] = question["conversationId"]!.ToString();
        body["resumeTurnId"] = question["turnId"]!.ToString();
        body["brainCoreOverride"] = "offline";
        await SendJsonAsync(HttpMethod.Post, "/turns", body, 409, Bob);
        body["text"] = "篡改";
        await SendJsonAsync(HttpMethod.Post, "/turns", body, 409);
        body["text"] = "简单问候";
        var second = await SendJsonAsync(HttpMethod.Post, "/turns", body);
        await SendJsonAsync(HttpMethod.Post, "/turns", body, 409);
        var log = await SendJsonAsync(HttpMethod.Get, "/operations");
        Assert.Equal("resume/offline", log["turns"]![0]!["route"]!.ToString());
        Assert.Equal("turn/api/paused", log["turns"]![1]!["route"]!.ToString());
        body["resumeTurnId"] = second["userTurn"]!["turnId"]!.ToString();
        await _app.Services.GetRequiredService<MindStore>().SyncLeaseAsync(Alice.AccountId, -1, CancellationToken.None);
        await SendJsonAsync(HttpMethod.Post, "/turns", body, 409);
    }

    /// <summary>
    /// 从工作区草稿到只读派发, 回执复核和限次重派
    /// </summary>
    /// <returns>前台网关与真实私库集成测试任务</returns>
    [Fact]
    public async Task ReadOnlyPlanRequiresVerifiedReceiptAndExplicitReview()
    {
        var draft = new JsonObject
        {
            ["action"] = "draft", ["workspace"] = "ws1", ["goal"] = "检查依赖；核对文档", ["engine"] = "codex"
        };
        await SendJsonAsync(HttpMethod.Post, "/plans", draft, 204);
        var plans = await SendJsonAsync(HttpMethod.Get, "/operations", caller: Bob);
        Assert.Empty(plans["plans"]!.AsArray());
        var receipt = new JsonObject
        {
            ["taskId"] = "dsp_test", ["workspaceId"] = "ws1", ["mode"] = "read-only-analysis",
            ["changedFilesCount"] = 0, ["insertions"] = 0, ["deletions"] = 0, ["summary"] = "已核对"
        };
        var calls = new List<string>();
        _sdk.RegisterMcpTool("agent.tasks.create", args =>
        {
            Assert.Equal("read-only-analysis", args["mode"]!.ToString());
            calls.Add(args["prompt"]!.ToString());
            receipt["operationId"] = args["operationId"]!.ToString();
            receipt["status"] = "queued";
            return receipt.ToJsonString();
        });
        _sdk.RegisterMcpTool("agent.tasks.status", args =>
        {
            Assert.Equal("dsp_test", args["taskId"]!.ToString());
            receipt["status"] = "completed";
            return receipt.ToJsonString();
        });
        await PlanStepAsync("approve", "ready", 409);
        await PlanStepAsync("send", "ready", 409);
        _app.Services.GetRequiredService<MindCortexService>().ProcedureEngines = (_, _, _) =>
            Task.FromResult(new MistyBerrySdkAiCliEngineListResponse([new("codex", "Codex", true, Version: "v1")]));
        _sdk.AiBudgetSummary = new(_now.ToUnixTimeMilliseconds(), "0", 0, [], [new("codex", true, false, null, [])]);
        await PlanStepAsync("send", "ready");
        await PlanStepAsync("send", "tracking", 409);
        await PlanStepAsync("check", "tracking");
        await PlanStepAsync("redo", "review");
        await PlanStepAsync("send", "ready");
        await PlanStepAsync("check", "tracking");
        await PlanStepAsync("redo", "review", 409);
        await PlanStepAsync("approve", "review");
        await PlanStepAsync("send", "ready");
        receipt["changedFilesCount"] = 1;
        await PlanStepAsync("check", "tracking");
        await PlanStepAsync("approve", "blocked", 409);
        Assert.Equal(["检查依赖", "检查依赖", "核对文档"], calls);
        var reviews = (await SendJsonAsync(HttpMethod.Get, "/operations"))["reviews"]!.AsArray();
        Assert.Equal(["blocked", "approved", "redo"], reviews.Select(r => r!["outcome"]!.ToString()));
        var records = (await SendJsonAsync(HttpMethod.Get, "/growth?projectId=ws1"))["tasks"]!.AsArray();
        Assert.Equal(3, records.Count);
        Assert.All(records, item => Assert.Equal("codex v1", item!["executor"]!.ToString()));
        var revoked = _sdk.RecordedCalls.Where(call => call.Operation == "RevokeMcpTicketAsync").ToArray();
        Assert.Equal(_sdk.RecordedCalls.Count(call => call.Operation == "IssueMcpTicketAsync"), revoked.Length);
        var used = 0;
        foreach (var call in revoked)
        {
            var status = await _sdk.GetMcpTicketStatusAsync(call.Target!);
            Assert.True(status.Revoked);
            Assert.Equal(1, status.MaxCalls);
            used += status.UsedCalls;
        }
        Assert.Equal(6, used);
        var snapshot = await _app.Services.GetRequiredService<MindStore>().GetSomaSnapshotAsync(Alice.AccountId, false);
        Assert.True(snapshot.Modulators.Single(m => m.Key == "ScarImpedance").Value > 0.32);
        await SendJsonAsync(HttpMethod.Post, "/plans", draft, 204);
        receipt["workspaceId"] = "wrong";
        await PlanStepAsync("send", "ready", 502);
        await PlanStepAsync("send", "unknown", 409);
        receipt["workspaceId"] = "ws1";
        receipt["changedFilesCount"] = 0;
        var lost = (await SendJsonAsync(HttpMethod.Get, "/operations"))["plans"]![0]!;
        await SendJsonAsync(HttpMethod.Post, "/plans", new JsonObject
        {
            ["action"] = "reconcile", ["planId"] = lost["id"]!.ToString(),
            ["operation"] = lost["operation"]!.ToString(), ["taskId"] = "dsp_test"
        }, 204);
        await PlanStepAsync("approve", "review");
        Assert.Equal(4, calls.Count);
        await _app.Services.GetRequiredService<MindStore>().SyncLeaseAsync(Alice.AccountId, -1, CancellationToken.None);
        Assert.Empty((await SendJsonAsync(HttpMethod.Get, "/operations"))["plans"]!.AsArray());
    }

    /// <summary>
    /// 以客户端收到的计划版本执行单个动作
    /// </summary>
    /// <param name="action">用户选择</param>
    /// <param name="expected">前置状态</param>
    /// <param name="status">应答状态码</param>
    /// <returns>动作请求任务</returns>
    private async Task PlanStepAsync(string action, string expected, int status = 204)
    {
        var plan = (await SendJsonAsync(HttpMethod.Get, "/operations"))["plans"]![0]!;
        Assert.Equal(expected, plan["stage"]!.ToString());
        await SendJsonAsync(HttpMethod.Post, "/plans", new JsonObject
        {
            ["action"] = action, ["operation"] = plan["operation"]!.ToString(), ["planId"] = plan["id"]!.ToString()
        }, status);
    }

    /// <summary>
    /// 验证五类提醒竞争同一窗口, 累计值不衰减且脉冲按时间减半
    /// </summary>
    /// <returns>时钟与队列验证任务</returns>
    [Fact]
    public async Task PriorityAndDecayUseRealQueueAndClock()
    {
        var store = _app.Services.GetRequiredService<MindStore>();
        var ct = CancellationToken.None;
        var id = Alice.AccountId;
        string[] signals = ["os.tasks.completed", "mind.care", "os.sources.changed", "mind.user.request", "os.health.storage"];
        for (var i = 0; i < signals.Length; i++)
        {
            var evt = new MindSomaEventInput(101 + i, signals[i], signals[i], 5, 3);
            Assert.Equal("breakdown_proposed", (await store.EvaluateAndCommitEventAsync(id, evt, false)).Outcome);
        }
        var before = (await store.GetSomaSnapshotAsync(id, false)).Modulators.ToDictionary(m => m.Key, m => m.Value);
        Assert.Equal(8, before.Count);
        for (var i = 4; i >= 0; i--)
        {
            var item = Assert.Single(await store.PendingAsync(id, ct));
            Assert.Equal(101L + i, item.Id);
            await store.ConfirmAsync(id, item.Id, new MistyBerrySdkCompanionProposalDto("cmp" + i, "mistyberry-mind",
                item.Request.DedupeKey, "proposal", "title", "body", null, null, "accepted", null, 0, 1234, null), ct);
            Assert.Empty(await store.PendingAsync(id, ct));
            _now = _now.AddMinutes(1);
        }
        _now = _now.AddMinutes(10);
        var after = (await store.GetSomaSnapshotAsync(id, false)).Modulators.ToDictionary(m => m.Key, m => m.Value);
        Assert.Equal(before["EnigmaCharge"], after["EnigmaCharge"]);
        Assert.Equal(before["EntropyCharge"], after["EntropyCharge"]);
        Assert.True(after["SyncResonance"] > before["SyncResonance"]);
        Assert.Equal((before["FaultSpike"] + 0.05) / 2, after["FaultSpike"], 3);
        Assert.Equal((before["OverclockSurge"] + 0.05) / 2, after["OverclockSurge"], 3);
        Assert.Equal(16, (await store.OperationsAsync(id, ct))["samples"]!.AsArray().Count);
    }
}
