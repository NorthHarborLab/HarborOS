using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证候选路由在隔离内核中与授权, 预占, 调用和管理记录形成闭环
/// </summary>
public sealed partial class M3PackageRuntimeTests
{
    /// <summary>
    /// 只计数不联网的单一渠道替身, 用于断言实际派发次数
    /// </summary>
    /// <param name="channel">固定报价和能力</param>
    private sealed class ProbeAdapter(AiCandidateChannel channel) : IAiCandidateAdapter
    {
        /// <summary>
        /// 本用例声明的不可变渠道版本
        /// </summary>
        public AiCandidateChannel Channel => channel;

        /// <summary>
        /// 模拟本地权重缺失或渠道停用
        /// </summary>
        public bool Available { get; set; } = true;

        /// <summary>
        /// 进入适配器的次数, 不能把预览或筛选算作派发
        /// </summary>
        public int Calls;

        /// <summary>
        /// 可注入断连, 无效回执和在途撤权行为
        /// </summary>
        public Func<CancellationToken, Task<CandidateReceipt>>? Respond;

        /// <summary>
        /// 返回第一项或指定故障
        /// </summary>
        /// <param name="input">有界候选</param>
        /// <param name="ct">取消信号</param>
        /// <returns>合成回执</returns>
        public Task<CandidateReceipt> InvokeAsync(CandidateInput input, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            return Respond?.Invoke(ct) ?? Task.FromResult(new CandidateReceipt([input.Candidates[0].Id], false, Channel.PriceUsd));
        }
    }

    /// <summary>
    /// 构造无用户数据的试验场请求, 调用号不复用
    /// </summary>
    /// <returns>仅使用合成标签</returns>
    private static MistyBerryAiCandidateRequest ExampleRequest() =>
        new(Guid.NewGuid(), "decision", "playground", "这次用英文",
            [new("once", "仅本轮"), new("project", "项目偏好"), new("confirm", "待确认")]);

    /// <summary>
    /// 通过真实受控入口提交候选
    /// </summary>
    /// <param name="request">本次限定</param>
    /// <returns>反序列化的公开回执</returns>
    private async Task<MistyBerryAiCandidateResult> TryRouteAsync(MistyBerryAiCandidateRequest request)
    {
        var body = JsonSerializer.Serialize(request, MistyBerryAppSdkJsonContext.Default.MistyBerryAiCandidateRequest);
        var response = await SendJsonAsync("system/ai/routing/test", body);
        return response.Deserialize(MistyBerryAppSdkJsonContext.Default.MistyBerryAiCandidateResult)!;
    }

    /// <summary>
    /// 经提权管理入口写入策略并读取新版本
    /// </summary>
    /// <param name="policy">先前版本和目标策略</param>
    /// <returns>已保存版本</returns>
    private async Task<AiCandidatePolicy> PutRouteAsync(AiCandidatePolicy policy)
    {
        var type = KernelJsonContext.Default.AiCandidatePolicy;
        return (await SendJsonAsync("system/ai/routing", JsonSerializer.Serialize(policy, type), 200, "PUT")).Deserialize(type)!;
    }

    /// <summary>
    /// 验证输入约束, 能力过滤, 稳定同分与回执边界
    /// </summary>
    [Fact]
    public void CandidateRoutingIsBoundedAndDeterministic()
    {
        var r = ExampleRequest();
        var cpu = new ProbeAdapter(new("cpu", "1", "decision", "local", 0, "call", 50, 0.7m));
        var cloud = new ProbeAdapter(new("api", "2", "decision", "online", 0.1m, "candidate", 20, 0.8m));
        var routes = new IAiCandidateAdapter[] { cpu, cloud }.ToDictionary(a => a.Channel.Key);
        var p = new AiCandidatePolicy("x", "1", "decision", "playground", [cpu.Channel.Key, cloud.Channel.Key],
            "speed", true, 1, true, 1);
        Assert.Same(cpu, AiCandidateRouter.Select(p, r, routes, false).Adapter);
        Assert.Null(AiCandidateRouter.Select(p, r, routes, true).Adapter);
        Assert.False(AiCandidateRouter.Valid(r with { Candidates = [r.Candidates[0], r.Candidates[0]] }));
        Assert.False(AiCandidateRouter.Valid(r with { Limit = 2 }));
        Assert.False(AiCandidateRouter.Valid(r with { Capability = "chat" }));
        Assert.False(AiCandidateRouter.Accept(r, new(["unknown"], false, 0), 0));
        Assert.False(AiCandidateRouter.Accept(r, new(["once"], false, 0, [double.NaN]), 0));
        Assert.False(AiCandidateRouter.Accept(r, new(["once"], false, 1), 0));
        var rank = r with { Capability = "rerank", Limit = 3 };
        Assert.True(AiCandidateRouter.Accept(rank, new([], false, 0), 0));
        Assert.False(AiCandidateRouter.Accept(rank, new(["once", "once"], false, 0), 0));
        Assert.True(AiCandidateRouter.Accept(r, new([], true, 0), 0));
        var remote = r with { LocalOnly = false, MaximumUsd = 1 };
        Assert.Same(cloud, AiCandidateRouter.Select(p, remote, routes, false).Adapter);
        Assert.Same(cpu, AiCandidateRouter.Select(p with { Priority = "cost" }, remote, routes, false).Adapter);
        Assert.Same(cpu, AiCandidateRouter.Select(p, remote with { MaximumUsd = 0.2m }, routes, false).Adapter);
        Assert.Same(cpu, AiCandidateRouter.Select(p with { AllowRemote = false }, remote, routes, false).Adapter);
        Assert.Null(AiCandidateRouter.Select(p, r with { LogicalName = "unknown" }, routes, false).Adapter);
        var tie = new ProbeAdapter(cpu.Channel with { Model = "cpu2" });
        routes.Add(tie.Channel.Key, tie);
        var paired = p with { Channels = [cpu.Channel.Key, tie.Channel.Key] };
        Assert.Same(cpu, AiCandidateRouter.Select(paired, r, routes, false).Adapter);
        cpu.Available = false;
        var fallback = AiCandidateRouter.Select(paired, r, routes, false);
        Assert.Same(tie, fallback.Adapter);
        Assert.Equal("unavailable", fallback.Reason);
        Assert.Equal(0, cpu.Calls + cloud.Calls + tie.Calls);
    }

    /// <summary>
    /// 核验无渠道, 本地, 混合, 仅远程及预算不足, 并发同号请求最多派发一次
    /// </summary>
    /// <returns>含数据库断言的端到端任务</returns>
    [Fact]
    public async Task CandidateRoutingPolicyDispatchAndReconciliation()
    {
        var cpu = new ProbeAdapter(new("cpu", "zh1", "decision", "local", 0, "call"));
        var api = new ProbeAdapter(new("api", "v3", "decision", "online", 0.1m, "call"));
        await StartKernelAsync(tidalGate: new TidalExecutionGate(telemetryOverride: () => (5, 30)), candidateAdapters: [cpu, api]);
        var snapshot = await SendJsonAsync("system/ai/routing");
        var account = snapshot.GetProperty("accountId").GetString()!;
        var policy = new AiCandidatePolicy("ai-playground", account, "decision", "playground",
            [cpu.Channel.Key, api.Channel.Key], "order", false, 0, true, 0);
        var body = JsonSerializer.Serialize(policy, KernelJsonContext.Default.AiCandidatePolicy);
        Assert.Equal("no_route", (await TryRouteAsync(ExampleRequest())).Status);
        await SendRawAsync("system/ai/routing", body, 403, "PUT");
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        policy = await PutRouteAsync(policy);
        await SendRawAsync("system/ai/routing", body, 409, "PUT");
        Assert.Equal("empty", (await TryRouteAsync(ExampleRequest() with { Candidates = [] })).Status);
        var local = await TryRouteAsync(ExampleRequest());
        Assert.Equal("success", local.Status);
        Assert.Equal("once", Assert.Single(local.Ids));
        Assert.Equal(0, local.CostUsd);
        Assert.Equal(1, cpu.Calls);
        cpu.Available = false;
        var req = ExampleRequest() with { LocalOnly = false, MaximumUsd = 1 };
        Assert.Equal("no_route", (await TryRouteAsync(req)).Status);
        policy = await PutRouteAsync(policy with { AllowRemote = true });
        Assert.Equal("no_route", (await TryRouteAsync(req)).Status);
        policy = await PutRouteAsync(policy with { MaximumUsd = 1 });
        Assert.Equal("no_route", (await TryRouteAsync(ExampleRequest())).Status);
        Assert.Equal("paid_fallback", (await TryRouteAsync(req)).Reason);
        req = req with { LogicalName = "api" };
        Assert.Equal("ai_budget_required", (await TryRouteAsync(req)).Status);
        Assert.Equal(0, api.Calls);
        const string budget = """{"scopeKey":"global","dailyLimitUsd":"1","maxOutputTokens":100,"maxConcurrency":4,"updatedAtMs":0}""";
        await SendRawAsync("system/ai/budgets", budget, 204, "PUT");
        var twins = await Task.WhenAll(TryRouteAsync(req), TryRouteAsync(req));
        Assert.Single(twins, a => a.Status == "duplicate");
        Assert.Equal("logical_name", Assert.Single(twins, a => a.Status == "success").Reason);
        Assert.Equal(1, api.Calls);
        policy = await PutRouteAsync(policy with { Channels = [api.Channel.Key] });
        api.Respond = _ => throw new IOException("sensitive response");
        var lost = ExampleRequest() with { LocalOnly = false, MaximumUsd = 1 };
        Assert.Equal("unconfirmed", (await TryRouteAsync(lost)).Status);
        Assert.Equal("duplicate", (await TryRouteAsync(lost)).Status);
        Assert.Equal(2, api.Calls);
        var usage = await SendJsonAsync("system/ai/routing/usage?capability=decision");
        Assert.Equal(3, usage.GetArrayLength());
        Assert.DoesNotContain("sensitive", usage.GetRawText());
        Assert.DoesNotContain("这次", usage.ToString());
        var pending = Assert.Single(usage.EnumerateArray(), item => item.GetProperty("status").GetString() == "unconfirmed");
        Assert.Equal("0.1", pending.GetProperty("cost").GetString());
        Assert.Equal("ai_io_failed", pending.GetProperty("error").GetString());
        await SendRawAsync("system/ai/budgets", budget.Replace("\"1\"", "\"0\"", StringComparison.Ordinal), 204, "PUT");
        Assert.Equal("ai_budget_exceeded", (await TryRouteAsync(lost with { RequestId = Guid.NewGuid() })).Status);
        await PutRouteAsync(policy with { Enabled = false });
        Assert.Equal("no_route", (await TryRouteAsync(lost)).Status);
        Assert.Equal(2, api.Calls);
    }

    /// <summary>
    /// 验证预览无副作用以及撤权递归超时和错误结果均不能交付
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task CandidateRoutingRejectsStaleInvalidAndRecursiveCalls()
    {
        var cpu = new ProbeAdapter(new("cpu", "1", "decision", "local", 0, "call"));
        await StartKernelAsync(tidalGate: new TidalExecutionGate(telemetryOverride: () => (5, 30)), candidateAdapters: [cpu]);
        var host = _app!.Services.GetRequiredService<KernelSdkSocketHost>();
        var account = (await SendJsonAsync("system/ai/routing")).GetProperty("accountId").GetString()!;
        var uid = long.Parse(account, System.Globalization.CultureInfo.InvariantCulture);
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        var policy = await PutRouteAsync(new("ai-playground", account, "decision", "playground",
            [cpu.Channel.Key], "order", false, 0, true, 0));
        var body = JsonSerializer.Serialize(ExampleRequest(), MistyBerryAppSdkJsonContext.Default.MistyBerryAiCandidateRequest);
        var preview = await SendJsonAsync("system/ai/routing/test?preview=1", body);
        Assert.Equal("preview", preview.GetProperty("status").GetString());
        Assert.Equal(0, (await SendJsonAsync("system/ai/routing/usage")).GetArrayLength());
        Assert.Equal("no_route", (await host.RouteCandidatesAsync("ai-playground", uid + 1, null,
            ExampleRequest(), true, () => Task.FromResult(true), default)).Status);
        Assert.Equal("no_route", (await host.RouteCandidatesAsync("ai-playground", uid, "task:ai-playground:test",
            ExampleRequest(), false, () => Task.FromResult(true), default)).Status);
        var checks = 0;
        var stopped = await host.RouteCandidatesAsync("ai-playground", uid, null, ExampleRequest(), true,
            () => Task.FromResult(++checks == 1), default);
        Assert.Equal("revoked", stopped.Status);
        Assert.Equal(0, cpu.Calls);
        var row = Assert.Single((await SendJsonAsync("system/ai/routing/usage")).EnumerateArray());
        Assert.Equal("cancelled", row.GetProperty("status").GetString());
        Assert.Equal("0", row.GetProperty("cost").GetString());
        cpu.Respond = _ => Task.FromResult(new CandidateReceipt(["unknown"], false, 0));
        var invalid = await TryRouteAsync(ExampleRequest());
        Assert.Equal("invalid_response", invalid.Status);
        Assert.Empty(invalid.Ids);
        cpu.Respond = _ => throw new TimeoutException();
        var timed = ExampleRequest();
        var expired = await TryRouteAsync(timed);
        Assert.Equal("unconfirmed", expired.Status);
        Assert.Equal("ai_timeout", expired.Reason);
        Assert.Equal("duplicate", (await TryRouteAsync(timed)).Status);
        using var disconnect = new CancellationTokenSource();
        cpu.Respond = async token =>
        {
            await disconnect.CancelAsync();
            await Task.Delay(Timeout.Infinite, token);
            return new(["once"], false, 0);
        };
        var interrupted = await host.RouteCandidatesAsync("ai-playground", uid, null, ExampleRequest(), true,
            () => Task.FromResult(true), disconnect.Token);
        Assert.Equal("unconfirmed", interrupted.Status);
        Assert.Empty(interrupted.Ids);
        MistyBerryAiCandidateResult? nested = null;
        cpu.Respond = async token =>
        {
            nested = await host.RouteCandidatesAsync("ai-playground", uid, null, ExampleRequest(), true,
                () => Task.FromResult(true), token);
            await PutRouteAsync(policy with { Enabled = false });
            return new(["once"], false, 0);
        };
        var stale = await TryRouteAsync(ExampleRequest());
        Assert.Equal("forbidden", nested?.Status);
        Assert.Equal("revoked", stale.Status);
        Assert.Empty(stale.Ids);
        var history = await SendJsonAsync("system/ai/routing/usage");
        var revoked = Assert.Single(history.EnumerateArray(), r => r.GetProperty("id").GetString() == stale.InvocationId);
        Assert.Equal("ai_revoked", revoked.GetProperty("error").GetString());
        Assert.Equal(4, cpu.Calls);
    }

    /// <summary>
    /// 断网规则拒判与重排空集分离且重启恢复不重复派发
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task CandidateRoutingExactRuleAndRestartRecovery()
    {
        await StartKernelAsync(tidalGate: new TidalExecutionGate(telemetryOverride: () => (5, 30)));
        var host = _app!.Services.GetRequiredService<KernelSdkSocketHost>();
        var db = _app.Services.GetRequiredKeyedService<MistyBerry.Sqlite.SqliteDatabase>("Ai");
        var account = (await SendJsonAsync("system/ai/routing")).GetProperty("accountId").GetString()!;
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        foreach (var cap in new[] { "decision", "rerank" })
        {
            await PutRouteAsync(new("ai-playground", account, cap, "playground",
                [$"{cap}/local/local.exact/1"], "quality", false, 0, true, 0));
        }
        var miss = await TryRouteAsync(ExampleRequest());
        Assert.Equal("abstained", miss.Status);
        var rank = ExampleRequest() with { Capability = "rerank", Limit = 2 };
        var empty = await TryRouteAsync(rank);
        Assert.Equal("success", empty.Status);
        Assert.Empty(empty.Ids);
        var hit = await TryRouteAsync(rank with { RequestId = Guid.NewGuid(), Query = "项目偏好" });
        Assert.Equal("project", Assert.Single(hit.Ids));
        await db.ExecuteWriteAsync("UPDATE ai_invocations SET status='reserved', dispatched=CASE WHEN meter='rerank' THEN 1 ELSE 0 END");
        Assert.Equal(3, await host.RecoverReservationsAsync(default));
        Assert.Equal(0, await host.RecoverReservationsAsync(default));
        Assert.Equal("duplicate", (await TryRouteAsync(rank)).Status);
        var rows = await SendJsonAsync("system/ai/routing/usage?capability=rerank");
        Assert.Equal(2, rows.GetArrayLength());
        Assert.All(rows.EnumerateArray(), item => Assert.Equal("unconfirmed", item.GetProperty("status").GetString()));
    }

    /// <summary>
    /// 用固定样例比较规则与三个模拟环境, 记录测试宿主的端到端耗时和内存, 不作为模型评测
    /// </summary>
    /// <param name="mode">环境名称</param>
    /// <returns>路由与账单对照任务</returns>
    [Theory]
    [InlineData("rules")]
    [InlineData("cpu")]
    [InlineData("online")]
    [InlineData("mixed")]
    public async Task CandidateRoutingSamples(string mode)
    {
        var cpu = new ProbeAdapter(new("cpu", "1", "decision", "local", 0, "call", 20, 0.7m));
        var api = new ProbeAdapter(new("api", "1", "decision", "online", 0.001m, "call", 10, 0.8m));
        IAiCandidateAdapter[] adapters = mode switch
        {
            "cpu" => [cpu],
            "online" => [api],
            "mixed" => [cpu, api],
            _ => []
        };
        await StartKernelAsync(tidalGate: new TidalExecutionGate(telemetryOverride: () => (5, 30)), candidateAdapters: adapters);
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        var account = (await SendJsonAsync("system/ai/routing")).GetProperty("accountId").GetString()!;
        const string budget = """{"scopeKey":"global","dailyLimitUsd":"1","maxOutputTokens":100,"maxConcurrency":4,"updatedAtMs":0}""";
        await SendRawAsync("system/ai/budgets", budget, 204, "PUT");
        string[] keys = mode == "rules" ? ["decision/local/local.exact/1"] : adapters.Select(a => a.Channel.Key).ToArray();
        var policy = await PutRouteAsync(new("ai-playground", account, "decision", "playground",
            keys, "cost", mode is "mixed" or "online", 0.001m, true, 0));
        var times = new List<double>();
        var ids = new HashSet<string>();
        var refused = 0;
        decimal cost = 0;
        var sample = ExampleRequest() with { LocalOnly = !policy.AllowRemote, MaximumUsd = 0.001m };
        for (var i = 0; i < 20; i++)
        {
            if (mode == "mixed" && i == 10)
            {
                policy = await PutRouteAsync(policy with { Priority = "quality" });
            }
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            var result = await TryRouteAsync(sample with { RequestId = Guid.NewGuid() });
            times.Add(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            Assert.NotNull(result.InvocationId);
            Assert.True(ids.Add(result.InvocationId));
            Assert.Equal(policy.Revision, result.PolicyVersion);
            Assert.Equal(mode == "online" || mode == "mixed" && i >= 10 ? "online" : "local", result.Location);
            if (result.Status == "abstained")
            {
                refused++;
                Assert.Empty(result.Ids);
            }
            else
            {
                Assert.Equal("success", result.Status);
                Assert.Equal("once", Assert.Single(result.Ids));
            }
            cost += result.CostUsd!.Value;
        }
        Assert.Equal(mode == "rules" ? 20 : 0, refused);
        Assert.Equal(mode == "cpu" ? 20 : mode == "mixed" ? 10 : 0, cpu.Calls);
        Assert.Equal(mode == "online" ? 20 : mode == "mixed" ? 10 : 0, api.Calls);
        Assert.Equal(api.Calls * 0.001m, cost);
        var rows = (await SendJsonAsync("system/ai/routing/usage")).EnumerateArray().ToArray();
        Assert.Equal(20, rows.Length);
        Assert.All(rows, r => Assert.Contains(r.GetProperty("id").GetString()!, ids));
        Assert.Equal(cost, rows.Sum(r => decimal.Parse(r.GetProperty("cost").GetString()!, System.Globalization.CultureInfo.InvariantCulture)));
        times.Sort();
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        Console.WriteLine($"{mode} P50={times[9]:F2} P95={times[18]:F2} peakRSS={process.PeakWorkingSet64} refused={refused} totalUSD={cost}");
    }
}
