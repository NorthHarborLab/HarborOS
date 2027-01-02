using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using MistyBerry.AppSdk;
using MistyBerry.Mind.Server;
using Xunit;

namespace MistyBerry.Mind.Tests;

/// <summary>
/// 检查洁净室授权边界和派工交付的持久化回执
/// </summary>
public sealed partial class MindServerTests
{
    /// <summary>
    /// 提供当前账户可用且有版本信息的单个工作区引擎
    /// </summary>
    /// <param name="engine">本次使用的引擎</param>
    /// <returns>配置后的主脑服务</returns>
    private MindCortexService AvailableEngine(string engine)
    {
        var cortex = _app.Services.GetRequiredService<MindCortexService>();
        cortex.ProcedureEngines = (_, _, _) =>
            Task.FromResult(new MistyBerrySdkAiCliEngineListResponse([new(engine, engine, true, Version: "v1")]));
        _sdk.AiBudgetSummary = new(_now.ToUnixTimeMilliseconds(), "0", 0, [], [new(engine, true, false, null, [])]);
        return cortex;
    }

    /// <summary>
    /// 仅在前台单独请求工具时借票, 计量采用成功终帧
    /// </summary>
    /// <param name="text">前台原始请求</param>
    /// <param name="issued">预期签发次数</param>
    /// <returns>流式对话验证任务</returns>
    [Theory]
    [InlineData("/pulse", 1)]
    [InlineData("/pressure", 1)]
    [InlineData("explain /pulse", 0)]
    public async Task CommanderBorrowsOneTicketAndPersistsUsage(string text, int issued)
    {
        var cortex = AvailableEngine("agy");
        _sdk.CliFrames = request =>
        {
            Assert.Equal("cleanroom", request.ExecutionMode);
            Assert.Equal("plan", request.Mode);
            Assert.Equal(issued == 1, !string.IsNullOrEmpty(request.McpSignedTicket));
            return [new("assistant", "answer"), new("done", PromptTokens: 12, CompletionTokens: 4, Done: true, CostDecimal: "0.012")];
        };
        var turn = await cortex.ExecuteTurnAsync(Alice, Alice.TraceId, new(text, BrainCoreOverride: "cli"), false, _ => Task.CompletedTask);
        Assert.Equal("cli-cleanroom:agy", turn.AssistantTurn.BrainCoreUsed);
        Assert.Equal(16, turn.AssistantTurn.TokenCount);
        Assert.Equal(issued, _sdk.RecordedCalls.Count(call => call.Operation == "IssueMcpTicketAsync"));
        Assert.Equal(issued, _sdk.RecordedCalls.Count(call => call.Operation == "RevokeMcpTicketAsync"));
        Assert.Equal("0.012", (await SendJsonAsync(HttpMethod.Get, "/growth"))["receipts"]![0]!["cost"]!.ToString());
    }

    /// <summary>
    /// 模拟断流后只允许用户本人主动续接一次, 不继承票据或伪造费用
    /// </summary>
    /// <returns>对话故障与重放验证任务</returns>
    [Fact]
    public async Task InterruptedCommanderDoesNotRetryOrReissueTools()
    {
        AvailableEngine("agy");
        _sdk.CliFrames = _ => throw new IOException("private details");
        var body = new JsonObject { ["text"] = "/pulse", ["brainCoreOverride"] = "cli" };
        var first = await SendJsonAsync(HttpMethod.Post, "/turns", body);
        Assert.Contains("cli_io_failed", first["assistantTurn"]!["content"]!.ToString());
        Assert.DoesNotContain("private details", first.ToJsonString());
        Assert.Single(_sdk.RecordedCalls, c => c.Operation == "OpenAiCliTurnStreamAsync");
        Assert.Single(_sdk.RecordedCalls, c => c.Operation == "RevokeMcpTicketAsync");
        body["conversationId"] = first["userTurn"]!["conversationId"]!.ToString();
        body["resumeTurnId"] = first["userTurn"]!["turnId"]!.ToString();
        _sdk.CliFrames = request =>
        {
            Assert.Null(request.McpSignedTicket);
            return [new("assistant", "ok"), new("done", Done: true)];
        };
        _now = _now.AddSeconds(1);
        var resumed = await SendJsonAsync(HttpMethod.Post, "/turns", body);
        Assert.Equal("cli-cleanroom:agy", resumed["assistantTurn"]!["brainCoreUsed"]!.ToString());
        await SendJsonAsync(HttpMethod.Post, "/turns", body, 409);
        Assert.Null((await SendJsonAsync(HttpMethod.Get, "/growth"))["receipts"]![0]!["cost"]);
        Assert.Equal(2, _sdk.RecordedCalls.Count(c => c.Operation == "OpenAiCliTurnStreamAsync"));
    }

    /// <summary>
    /// 覆盖工作区引擎, 关联用量, 限时比较, 错工作区和单次人工确认
    /// </summary>
    /// <param name="engine">待验证的引擎</param>
    /// <returns>派工与差异归因验证任务</returns>
    [Theory]
    [InlineData("opencode")]
    [InlineData("deepseek-harness")]
    [InlineData("cursor")]
    public async Task DispatchReceiptBindsUsageAndSingleAttribution(string engine)
    {
        var receipt = ConfigureProcedures();
        AvailableEngine(engine);
        receipt["engine"] = engine;
        receipt["costDecimal"] = "0.0123";
        receipt["promptTokens"] = 9;
        receipt["completionTokens"] = 2;
        await SendJsonAsync(HttpMethod.Post, "/plans", new JsonObject
        {
            ["action"] = "draft", ["workspace"] = "ws1", ["goal"] = "检查范围", ["engine"] = engine
        }, 204);
        await PlanStepAsync("send", "ready");
        await PlanStepAsync("approve", "review");
        var plan = (await SendJsonAsync(HttpMethod.Get, "/operations"))["plans"]![0]!;
        var reason = new JsonObject
        {
            ["action"] = "attribute", ["operation"] = plan["operation"]!.ToString(),
            ["planId"] = plan["id"]!.ToString(), ["attribution"] = "rework"
        };
        receipt["comparison"] = "unchanged";
        await PlanStepAsync("compare", "completed");
        await SendJsonAsync(HttpMethod.Post, "/plans", reason, 409);
        receipt["comparison"] = "changed";
        receipt["workspaceId"] = "other";
        await PlanStepAsync("compare", "completed", 502);
        receipt["workspaceId"] = "ws1";
        await PlanStepAsync("compare", "completed");
        if (engine == "cursor")
        {
            _now = _now.AddMinutes(31);
            await SendJsonAsync(HttpMethod.Post, "/plans", reason, 409);
            return;
        }
        await SendJsonAsync(HttpMethod.Post, "/plans", reason, 204);
        await SendJsonAsync(HttpMethod.Post, "/plans", reason, 409);
        var task = Assert.Single((await SendJsonAsync(HttpMethod.Get, "/growth?projectId=ws1"))["tasks"]!.AsArray())!;
        Assert.Equal("rework", task["attribution"]!.ToString());
        Assert.Equal("0.0123", task["cost"]!.ToString());
        Assert.Equal(11, task["tokens"]!.GetValue<int>());
        Assert.Empty((await SendJsonAsync(HttpMethod.Get, "/growth?projectId=ws1", caller: Bob))["tasks"]!.AsArray());
    }

    /// <summary>
    /// 模拟 API 流式结算, 断线后由用户切换渠道且只重发当前问题
    /// </summary>
    /// <returns>跨渠道回执与检查点验证任务</returns>
    [Fact]
    public async Task ApiStreamCanResumeToCleanroomAfterIoFailure()
    {
        var cortex = AvailableEngine("agy");
        _sdk.AiModels = new([new("chat", "chat", "fixture", "openai", true, "1", "2")]);
        _sdk.OnChatCompletionAsync = (_, _) => Task.FromResult(new MistyBerrySdkAiChatResponse("chat", "previous-secret", 5, 11, "0.032"));
        var first = await cortex.ExecuteTurnAsync(Alice, Alice.TraceId, new("hello", BrainCoreOverride: "api"), false, _ => Task.CompletedTask);
        Assert.Equal("api:chat", first.AssistantTurn.BrainCoreUsed);
        Assert.Equal(16, first.AssistantTurn.TokenCount);
        Assert.Equal("0.032", (await SendJsonAsync(HttpMethod.Get, "/growth"))["receipts"]![0]!["cost"]!.ToString());
        _sdk.OnChatCompletionAsync = (_, _) => throw new IOException();
        _now = _now.AddSeconds(1);
        var request = new MindSendTurnRequest("new-question", first.UserTurn.ConversationId, BrainCoreOverride: "api");
        var failed = await cortex.ExecuteTurnAsync(Alice, Alice.TraceId, request, false, _ => Task.CompletedTask);
        Assert.Contains("api_io_failed", failed.AssistantTurn.Content);
        Assert.DoesNotContain(_sdk.RecordedCalls, c => c.Operation == "OpenAiCliTurnStreamAsync");
        _sdk.CliFrames = cli =>
        {
            Assert.DoesNotContain("previous-secret", cli.Prompt);
            Assert.Contains("new-question", cli.Prompt);
            return [new("assistant", "ok"), new("done", Done: true, CostDecimal: "0")];
        };
        _now = _now.AddSeconds(1);
        var resumed = await cortex.ExecuteTurnAsync(Alice, Alice.TraceId,
            request with { BrainCoreOverride = "cli", ResumeTurnId = failed.UserTurn.TurnId }, false, _ => Task.CompletedTask);
        Assert.Equal("cli-cleanroom:agy", resumed.AssistantTurn.BrainCoreUsed);
        Assert.Equal("0", (await SendJsonAsync(HttpMethod.Get, "/growth"))["receipts"]![0]!["cost"]!.ToString());
    }
}
