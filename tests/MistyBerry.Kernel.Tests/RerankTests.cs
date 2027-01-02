using System.Diagnostics;
using System.Globalization;
using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 通过管理端与真实应用 SDK 验证同一本地重排能力的权限, 计量与稳定性
/// </summary>
public sealed partial class M3PackageRuntimeTests
{
    /// <summary>
    /// 可选本地判断只使用离散特征, 核对任务许可, 拒判与禁外发
    /// </summary>
    /// <returns>后台受托请求的校验任务</returns>
    [Fact]
    public async Task LocalWakeChecksDelegatedPolicy()
    {
        await StartKernelAsync(tidalGate: new TidalExecutionGate(telemetryOverride: () => (4, 40)));
        var account = (await SendJsonAsync("system/ai/routing")).GetProperty("accountId").GetString()!;
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        const string app = "mistyberry-mind";
        var services = _app!.Services;
        var options = services.GetRequiredService<MistyBerry.Kernel.Configuration.KernelOptions>();
        var supervisor = services.GetRequiredService<AppProcessSupervisor>();
        var core = services.GetRequiredService<MistyBerry.Sqlite.SqliteDatabase>();
        var token = await AiSpeechSdkTests.StartStubAppAsync(options, core, supervisor, app, ["ai.invoke"]);
        using var client = new MistyBerryKernelSdkClient(options.KernelSdkSocketPath, token);
        var caller = new MistyBerryCallerIdentity(long.Parse(account, CultureInfo.InvariantCulture), "admin", 1001, true, false, "");
        supervisor.RegisterDelegatedCaller(app, "wake-test", caller, TimeSpan.FromMinutes(1), "task:mistyberry-mind:digest");
        var bound = client.WithDelegatedTask("wake-test");
        var policy = await PutRouteAsync(new AiCandidatePolicy(app, account, "decision", "soma-wake",
            ["decision/local/local.wake/1"], "order", false, 0, true, 0));
        var input = new MistyBerryAiCandidateRequest(Guid.NewGuid(), "decision", "soma-wake", "110",
            [new("notify", "notify"), new("defer", "defer")], LogicalName: "local.wake", LocalOnly: true, MaximumUsd: 0, TimeoutMs: 350);
        Assert.Equal("no_route", (await bound.RouteCandidatesAsync(input)).Status);
        await PutRouteAsync(policy with { AllowTasks = true });
        Assert.Equal("ai_budget_required", (await bound.RouteCandidatesAsync(input with { RequestId = Guid.NewGuid() })).Status);
        var ops = services.GetRequiredKeyedService<MistyBerry.Sqlite.SqliteDatabase>("Ops");
        await ops.ExecuteWriteAsync("""
            INSERT INTO sdk_app_tasks(task_id,account_id,app_id,title,status,progress,cancellable,cancel_requested,created_at_ms,updated_at_ms)
                VALUES('mistyberry-mind:digest',$account,'mistyberry-mind','Digest','running',0,1,0,1,1);
            INSERT INTO ai_budget_policies(scope_key,daily_limit_usd,max_output_tokens,max_concurrency,updated_at_ms)
                VALUES('task:mistyberry-mind:digest','1',256,1,1);
            """, p => p.AddWithValue("$account", caller.AccountId));
        var result = await bound.RouteCandidatesAsync(input with { RequestId = Guid.NewGuid() });
        Assert.True(result.Status == "success", result.Status + "/" + result.Reason);
        Assert.Equal("local", result.Location);
        Assert.Equal(0m, result.CostUsd);
        Assert.Equal("defer", Assert.Single(result.Ids));
        Assert.Equal("notify", Assert.Single((await bound.RouteCandidatesAsync(input with { RequestId = Guid.NewGuid(), Query = "300" })).Ids));
        Assert.Empty((await bound.RouteCandidatesAsync(input with { RequestId = Guid.NewGuid(), Query = "unknown" })).Ids);
        await ops.ExecuteWriteAsync("UPDATE sdk_app_tasks SET cancel_requested=1 WHERE task_id='mistyberry-mind:digest';");
        Assert.Equal("ai_budget_required", (await bound.RouteCandidatesAsync(input with { RequestId = Guid.NewGuid() })).Status);
    }

    /// <summary>
    /// 验证中文词组, 英文词, 同分稳定, 零命中, 结果上限和用途隔离
    /// </summary>
    /// <returns>两种场景的隔离端到端任务</returns>
    [Fact]
    public async Task RerankReusesLocalChannel()
    {
        await StartKernelAsync(tidalGate: new TidalExecutionGate(telemetryOverride: () => (4, 40)));
        var account = (await SendJsonAsync("system/ai/routing")).GetProperty("accountId").GetString()!;
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        var policy = await PutRouteAsync(new AiCandidatePolicy("ai-playground", account, "rerank", "playground",
            ["rerank/local/local.lexical/1"], "order", false, 0, true, 0));
        var req = ExampleRequest() with { Capability = "rerank", Limit = 3, Query = "项目偏好设置",
            Candidates = [new("x", "当前事项"), new("y", "项目偏好"), new("z", "项目偏好")] };
        Assert.Equal("empty", (await TryRouteAsync(req with { Candidates = [] })).Status);
        Assert.Empty((await TryRouteAsync(req with { Query = "天气", RequestId = Guid.NewGuid() })).Ids);
        var times = new List<double>();
        for (var i = 0; i < 20; i++)
        {
            var start = Stopwatch.StartNew();
            var hit = await TryRouteAsync(req with { RequestId = Guid.NewGuid() });
            times.Add(start.Elapsed.TotalMilliseconds);
            Assert.Equal("success", hit.Status);
            Assert.Equal(["y", "z"], hit.Ids);
            Assert.Equal(0m, hit.CostUsd);
        }
        times.Sort();
        using var process = Process.GetCurrentProcess();
        Console.WriteLine($"Rerank position=2->1 correct=20/20 p50={times[9]:F2} p95={times[18]:F2} peak={process.PeakWorkingSet64} cost=0");
        var services = _app!.Services;
        var options = services.GetRequiredService<MistyBerry.Kernel.Configuration.KernelOptions>();
        var supervisor = services.GetRequiredService<AppProcessSupervisor>();
        var core = services.GetRequiredService<MistyBerry.Sqlite.SqliteDatabase>();
        const string app = "search-demo";
        var token = await AiSpeechSdkTests.StartStubAppAsync(options, core, supervisor, app, ["ai.invoke"]);
        using var client = new MistyBerryKernelSdkClient(options.KernelSdkSocketPath, token);
        var caller = new MistyBerryCallerIdentity(long.Parse(account, CultureInfo.InvariantCulture), "admin", 1001, true, false, "");
        await supervisor.WithCallerAsync(app, caller, async identity =>
        {
            var bound = client.WithCallerTrace(identity.TraceId);
            Assert.Equal("no_route", (await bound.RouteCandidatesAsync(req)).Status);
            await PutRouteAsync(policy with { AppId = app, Purpose = "search", Revision = 0 });
            var search = req with { Purpose = "search", Query = "Build TEST", Limit = 1,
                Candidates = [new("x", "test"), new("y", "build test")] };
            Assert.Equal("y", Assert.Single((await bound.RouteCandidatesAsync(search)).Ids));
            Assert.Equal("duplicate", (await bound.RouteCandidatesAsync(search)).Status);
            await core.ExecuteWriteAsync("DELETE FROM app_capability_grants WHERE app_id='search-demo' AND capability='ai.invoke'");
            var denied = await Assert.ThrowsAsync<MistyBerrySdkException>(() => bound.RouteCandidatesAsync(search));
            Assert.Equal(403, denied.StatusCode);
        });
        Assert.Equal(22, (await SendJsonAsync("system/ai/routing/usage?capability=rerank")).GetArrayLength());
    }

    /// <summary>
    /// 逐一注入越界, 超长, 非有限分数, 超时和在途撤销, 不向调用方泄漏部分编号
    /// </summary>
    /// <returns>故障和账目验证任务</returns>
    [Fact]
    public async Task RerankRejectsInvalidAndRevoked()
    {
        var probe = new ProbeAdapter(new("invalid", "1", "rerank", "local", 0, "call"));
        await StartKernelAsync(tidalGate: new TidalExecutionGate(telemetryOverride: () => (4, 40)), candidateAdapters: [probe]);
        var account = (await SendJsonAsync("system/ai/routing")).GetProperty("accountId").GetString()!;
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        var policy = await PutRouteAsync(new AiCandidatePolicy("ai-playground", account, "rerank", "playground",
            [probe.Channel.Key], "order", false, 0, true, 0));
        CandidateReceipt[] invalid = [
            new(["once", "once"], false, 0), new(["outside"], false, 0),
            new(["once", "project", "confirm"], false, 0), new(["once"], false, 0, [double.PositiveInfinity])
        ];
        foreach (var value in invalid)
        {
            probe.Respond = _ => Task.FromResult(value);
            var rejected = await TryRouteAsync(ExampleRequest() with { Capability = "rerank", Limit = 2 });
            Assert.Equal("invalid_response", rejected.Status);
            Assert.Empty(rejected.Ids);
        }
        probe.Respond = async ct =>
        {
            await Task.Delay(5000, ct);
            return new CandidateReceipt(["once"], false, 0);
        };
        var timeout = await TryRouteAsync(ExampleRequest() with { Capability = "rerank", TimeoutMs = 400 });
        Assert.Empty(timeout.Ids);
        Assert.NotEqual("success", timeout.Status);
        probe.Respond = async _ =>
        {
            await PutRouteAsync(policy with { Enabled = false });
            return new CandidateReceipt(["once"], false, 0);
        };
        var stale = await TryRouteAsync(ExampleRequest() with { Capability = "rerank" });
        Assert.Equal("revoked", stale.Status);
        Assert.Empty(stale.Ids);
        Assert.Equal(6, probe.Calls);
    }
}
