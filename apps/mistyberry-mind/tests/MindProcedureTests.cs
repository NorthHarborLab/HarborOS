using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Mind.Server;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Mind.Tests;

/// <summary>
/// 用真实前台路由和私库核对流程证据, 配套离线代理回执
/// </summary>
public sealed partial class MindServerTests
{
    /// <summary>
    /// 受控任务的本次序号, 重复时模拟旧任务号重放
    /// </summary>
    private int _procedureTask;

    /// <summary>
    /// 模拟工具与执行环境的版本漂移
    /// </summary>
    private string _engineVersion = "v1";

    /// <summary>
    /// 安装返回独立操作号的只读工具, 每次派发记录当前任务和工作区
    /// </summary>
    /// <returns>可控制回执校验结果的测试数据</returns>
    private JsonObject ConfigureProcedures()
    {
        _sdk.AiBudgetSummary = new(_now.ToUnixTimeMilliseconds(), "0", 0, [], [new("codex", true, false, null, [])]);
        _app.Services.GetRequiredService<MindCortexService>().ProcedureEngines = (_, _, _) =>
            Task.FromResult(new MistyBerrySdkAiCliEngineListResponse([new("codex", "Codex", true, Version: _engineVersion)]));
        var receipt = new JsonObject
        {
            ["changedFilesCount"] = 0, ["insertions"] = 0, ["deletions"] = 0, ["status"] = "completed"
        };
        _sdk.RegisterMcpTool("agent.tasks.create", args =>
        {
            Assert.Equal("read-only-analysis", args["mode"]!.ToString());
            receipt["operationId"] = args["operationId"]!.ToString();
            receipt["workspaceId"] = args["workspaceId"]!.ToString();
            receipt["mode"] = args["mode"]!.ToString();
            receipt["taskId"] = "dsp_" + ++_procedureTask;
            receipt["summary"] = "fresh " + _procedureTask;
            return receipt.ToJsonString();
        });
        _sdk.RegisterMcpTool("agent.tasks.status", _ => receipt.ToJsonString());
        return receipt;
    }

    /// <summary>
    /// 以真实前台参数下达只读计划, 检查进入的路径
    /// </summary>
    /// <param name="path">期望的规划路径</param>
    /// <param name="goal">本次任务</param>
    /// <param name="workspace">目标工作区</param>
    /// <param name="replan">是否指定重新规划</param>
    /// <returns>计划状态快照</returns>
    private async Task<JsonNode> ProcedureDraftAsync(string path, string goal = "检查依赖", string workspace = "ws1", bool replan = false)
    {
        _now = _now.AddSeconds(1);
        await SendJsonAsync(HttpMethod.Post, "/plans", new JsonObject
        {
            ["action"] = "draft", ["workspace"] = workspace, ["goal"] = goal, ["engine"] = "codex", ["replan"] = replan
        }, 204);
        var plan = (await SendJsonAsync(HttpMethod.Get, "/operations"))["plans"]![0]!;
        Assert.Equal(path, plan["path"]!.ToString());
        return plan;
    }

    /// <summary>
    /// 读取唯一可见的流程版本
    /// </summary>
    /// <returns>本账号当前流程</returns>
    private async Task<JsonNode> ProcedureAsync() =>
        Assert.Single((await SendJsonAsync(HttpMethod.Get, "/operations"))["procedures"]!.AsArray())!;

    /// <summary>
    /// 使用用户看到的版本执行一次操作
    /// </summary>
    /// <param name="flow">原流程卡片</param>
    /// <param name="action">用户操作</param>
    /// <param name="expected">预期响应状态</param>
    /// <param name="caller">覆盖执行账号</param>
    /// <returns>更新任务</returns>
    private async Task ChangeFlowAsync(JsonNode flow, string action, int expected = 204, MistyBerryCallerIdentity? caller = null)
    {
        await SendJsonAsync(HttpMethod.Post, "/plans", new JsonObject
        {
            ["action"] = action, ["procedureId"] = flow["id"]!.ToString(), ["version"] = flow["version"]!.GetValue<int>()
        }, expected, caller);
    }

    /// <summary>
    /// 完成两次独立复核并经过第三次对照, 检查提前启用和重复复核
    /// </summary>
    /// <returns>用户已启用的首个流程</returns>
    private async Task<JsonNode> LearnProcedureAsync()
    {
        for (var i = 1; i <= 3; i++)
        {
            var draft = await ProcedureDraftAsync(i < 3 ? "manual" : "compare");
            await PlanStepAsync("send", "ready");
            await PlanStepAsync("approve", "review");
            await SendJsonAsync(HttpMethod.Post, "/plans", new JsonObject
            {
                ["action"] = "approve", ["planId"] = draft["id"]!.ToString(), ["operation"] = draft["operation"]!.ToString()
            }, 409);
            var flow = await ProcedureAsync();
            Assert.Equal(i, flow["successes"]!.GetValue<int>());
            Assert.Equal(i == 3 ? 1 : 0, flow["comparisons"]!.GetValue<int>());
            Assert.Equal(i == 3 ? "eligible" : "observing", flow["stage"]!.ToString());
            await ChangeFlowAsync(flow, "enable", i < 3 ? 409 : 204);
        }
        var enabled = await ProcedureAsync();
        Assert.Equal("enabled", enabled["stage"]!.ToString());
        return enabled;
    }

    /// <summary>
    /// 模板只复用步骤, 不能重放旧任务授权或跳过新输入和人工确认
    /// </summary>
    /// <returns>非匹配条件, 跨账号和重新规划验证任务</returns>
    [Fact]
    public async Task ProcedureRequiresIndependentApprovalsAndFreshDispatch()
    {
        ConfigureProcedures();
        var active = await LearnProcedureAsync();
        await ChangeFlowAsync(active, "pause", 409, Bob);
        Assert.Empty((await SendJsonAsync(HttpMethod.Get, "/operations", caller: Bob))["procedures"]!.AsArray());
        await ProcedureDraftAsync("manual", goal: "检查依赖，仅限新增提交");
        await PlanStepAsync("close", "ready");
        await ProcedureDraftAsync("manual", workspace: "different");
        await PlanStepAsync("close", "ready");
        await ProcedureDraftAsync("replan", replan: true);
        await PlanStepAsync("close", "ready");
        var plan = await ProcedureDraftAsync("reuse");
        Assert.Empty(plan["summary"]!.ToString());
        Assert.Equal(3, _procedureTask);
        await PlanStepAsync("send", "ready");
        var result = (await SendJsonAsync(HttpMethod.Get, "/operations"))["plans"]![0]!;
        Assert.Equal("fresh 4", result["summary"]!.ToString());
        await PlanStepAsync("approve", "review");
        Assert.Equal(1, (await ProcedureAsync())["uses"]!.GetValue<int>());
        await ProcedureDraftAsync("reuse");
        await PlanStepAsync("send", "ready");
        await PlanStepAsync("redo", "review");
        var paused = await ProcedureAsync();
        Assert.Equal("paused", paused["stage"]!.ToString());
        Assert.Equal("redo", paused["reason"]!.ToString());
        var metrics = (await SendJsonAsync(HttpMethod.Get, "/operations"))["procedureMetrics"]!.AsArray();
        var reuse = Assert.Single(metrics, m => m!["path"]!.ToString() == "reuse")!;
        Assert.Equal(2, reuse["samples"]!.GetValue<int>());
        Assert.Equal(1, reuse["rework"]!.GetValue<int>());
        Assert.Equal(1, reuse["approved"]!.GetValue<int>());
        Assert.True(reuse["elapsedMs"]!.GetValue<long>() >= 0);
        Assert.True(reuse.AsObject().ContainsKey("tokens") && reuse["tokens"] is null);
        Assert.True(reuse.AsObject().ContainsKey("costUsd") && reuse["costUsd"] is null);
        await PlanStepAsync("close", "ready");
        await ProcedureDraftAsync("manual");
        await PlanStepAsync("send", "ready");
        await PlanStepAsync("approve", "review");
        var replacement = await ProcedureAsync();
        Assert.Equal(2, replacement["version"]!.GetValue<int>());
        Assert.Equal(1, replacement["successes"]!.GetValue<int>());
        await ChangeFlowAsync(active, "forget", 409);
        await ChangeFlowAsync(replacement, "correct");
        Assert.Equal("corrected", (await ProcedureAsync())["reason"]!.ToString());
        await ChangeFlowAsync(replacement, "forget");
        Assert.Empty((await SendJsonAsync(HttpMethod.Get, "/operations"))["procedures"]!.AsArray());
    }

    /// <summary>
    /// 多步骤回执只计一个成功计划, 重复任务号与非零写入绝不能成为独立成功
    /// </summary>
    /// <returns>去重和校验器验证任务</returns>
    [Fact]
    public async Task ProcedureRejectsReplayedTasksAndChangedFiles()
    {
        var receipt = ConfigureProcedures();
        await ProcedureDraftAsync("manual", "检查依赖；核对文档");
        await PlanStepAsync("send", "ready");
        await PlanStepAsync("approve", "review");
        Assert.Empty((await SendJsonAsync(HttpMethod.Get, "/operations"))["procedures"]!.AsArray());
        await PlanStepAsync("send", "ready");
        await PlanStepAsync("approve", "review");
        Assert.Equal(1, (await ProcedureAsync())["successes"]!.GetValue<int>());
        _procedureTask = 0;
        await ProcedureDraftAsync("manual", "检查依赖；核对文档");
        await PlanStepAsync("send", "ready");
        await PlanStepAsync("approve", "blocked", 409);
        Assert.Equal("duplicate", (await ProcedureAsync())["reason"]!.ToString());
        receipt["changedFilesCount"] = 1;
        await ProcedureDraftAsync("manual", "检查依赖；核对文档");
        await PlanStepAsync("send", "ready");
        await PlanStepAsync("approve", "blocked", 409);
        Assert.Equal("failed", (await ProcedureAsync())["reason"]!.ToString());
    }

    /// <summary>
    /// 版本变化, 休眠过期和用户暂停撤销草稿, 恢复前强制重验
    /// </summary>
    /// <param name="reason">触发停用的条件</param>
    /// <returns>旧操作防重放验证任务</returns>
    [Theory]
    [InlineData("changed")]
    [InlineData("expired")]
    [InlineData("paused")]
    public async Task ProcedureInvalidatesOldDraft(string reason)
    {
        ConfigureProcedures();
        var active = await LearnProcedureAsync();
        var plan = await ProcedureDraftAsync("reuse");
        if (reason == "changed")
        {
            _engineVersion = "v2";
        }
        else if (reason == "expired")
        {
            _now = _now.AddDays(15);
        }
        else
        {
            await ChangeFlowAsync(active, "pause");
        }
        await SendJsonAsync(HttpMethod.Post, "/plans", new JsonObject
        {
            ["action"] = "send", ["planId"] = plan["id"]!.ToString(), ["operation"] = plan["operation"]!.ToString()
        }, 409);
        Assert.Equal(reason, (await ProcedureAsync())["reason"]!.ToString());
        Assert.Equal(3, _procedureTask);
        var store = _app.Services.GetRequiredService<MindStore>();
        await store.SyncLeaseAsync(Alice.AccountId, -1, CancellationToken.None);
        Assert.Empty((await SendJsonAsync(HttpMethod.Get, "/operations"))["procedures"]!.AsArray());
        Assert.False(await store.HasProceduresAsync(Alice.AccountId, CancellationToken.None));
    }

    /// <summary>
    /// 旧计划在等待外部回执时被遗忘, 撤权或依赖发生变化均不得交付原结果
    /// </summary>
    /// <param name="change">模拟在途更改</param>
    /// <returns>迟到回执即时失效测试</returns>
    [Theory]
    [InlineData("forget")]
    [InlineData("revoke")]
    [InlineData("version")]
    public async Task ProcedureDiscardsLateReceipts(string change)
    {
        var receipt = ConfigureProcedures();
        var active = await LearnProcedureAsync();
        await ProcedureDraftAsync("reuse");
        var store = _app.Services.GetRequiredService<MindStore>();
        _sdk.RegisterMcpTool("agent.tasks.create", async (args, token) =>
        {
            if (change == "forget")
            {
                await store.ChangeProcedureAsync(Alice.AccountId,
                    new MindPlanAction("forget", ProcedureId: active["id"]!.ToString(), Version: 1), token);
            }
            else if (change == "revoke")
            {
                await store.SyncLeaseAsync(Alice.AccountId, -1, token);
            }
            else
            {
                _engineVersion = "v2";
            }
            receipt["operationId"] = args["operationId"]!.ToString();
            receipt["taskId"] = "dsp_late";
            receipt["summary"] = "must not deliver";
            return new MistyBerrySdkMcpToolCallResult([new MistyBerrySdkMcpToolContent("text", receipt.ToJsonString())]);
        });
        await PlanStepAsync("send", "ready", change == "revoke" ? 409 : 204);
        var state = await SendJsonAsync(HttpMethod.Get, "/operations");
        Assert.DoesNotContain("must not deliver", state.ToJsonString());
        if (change == "version")
        {
            Assert.Equal("paused", (await ProcedureAsync())["stage"]!.ToString());
        }
        else
        {
            Assert.Empty(state["procedures"]!.AsArray());
        }
        if (change != "revoke")
        {
            await PlanStepAsync("approve", "blocked", 409);
        }
        else
        {
            await store.SyncLeaseAsync(Alice.AccountId, 5, CancellationToken.None);
            var restored = await SendJsonAsync(HttpMethod.Get, "/operations");
            Assert.Empty(restored["plans"]!.AsArray());
            Assert.Empty(restored["procedures"]!.AsArray());
        }
    }

    /// <summary>
    /// 水位与旧快照不一致时拒绝列出和操作全部历史流程, 计划与复核证据
    /// </summary>
    /// <returns>快照防复活测试</returns>
    [Fact]
    public async Task ProcedureHidesHistoryBehindDeletionFence()
    {
        ConfigureProcedures();
        var active = await LearnProcedureAsync();
        var plan = await ProcedureDraftAsync("reuse");
        await File.WriteAllTextAsync(Path.Combine(_dataDir, "mind.db.101.checkpoint"), "later-checkpoint");
        var operations = await SendJsonAsync(HttpMethod.Get, "/operations");
        Assert.Empty(operations["plans"]!.AsArray());
        Assert.Empty(operations["reviews"]!.AsArray());
        Assert.Empty(operations["procedures"]!.AsArray());
        await ChangeFlowAsync(active, "enable", 409);
        await SendJsonAsync(HttpMethod.Post, "/plans", new JsonObject
        {
            ["action"] = "send", ["planId"] = plan["id"]!.ToString(), ["operation"] = plan["operation"]!.ToString()
        }, 409);
        Assert.Equal(3, _procedureTask);
    }
}
