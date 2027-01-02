using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 以真实离线导入制品驱动内核, 预占, 进程池与禁网工作器
/// </summary>
public sealed partial class M3PackageRuntimeTests
{
    /// <summary>
    /// 通过提权入口配置零费本地首选项, 由测试内核分配当前账号
    /// </summary>
    /// <param name="gate">可重复触发压力与前台抢占的门控</param>
    /// <returns>可用于后续有版本切换的策略</returns>
    private async Task<AiCandidatePolicy> EnableCpuAsync(TidalExecutionGate gate)
    {
        await StartKernelAsync(tidalGate: gate);
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        var account = (await SendJsonAsync("system/ai/routing")).GetProperty("accountId").GetString()!;
        return await PutRouteAsync(new("ai-playground", account, "decision", "playground",
            ["decision/local/local.scope-zh/2"], "order", false, 0, true, 0));
    }

    /// <summary>
    /// 校验空集不派发, 拒判, 编号归属, 失权, 权重切换与回退, 停用后只保留零费账目
    /// </summary>
    /// <returns>真实进程与测试内核的联调任务</returns>
    [Fact]
    public async Task CpuDecisionLifecycle()
    {
        var directory = StageDecisionModels();
        var pressure = false;
        var gate = new TidalExecutionGate(telemetryOverride: () => (pressure ? 99 : 3, 30));
        var policy = await EnableCpuAsync(gate);
        var workers = _app!.Services.GetRequiredService<CpuDecisionWorkers>();
        var host = _app.Services.GetRequiredService<KernelSdkSocketHost>();
        var account = long.Parse(policy.AccountId, CultureInfo.InvariantCulture);
        var invalid = policy with { Purpose = "card-order", Revision = 0 };
        await SendRawAsync("system/ai/routing", JsonSerializer.Serialize(invalid, KernelJsonContext.Default.AiCandidatePolicy), 400, "PUT");
        var request = ExampleRequest();
        Assert.Equal("empty", (await TryRouteAsync(request with { Candidates = [] })).Status);
        Assert.Equal(0, workers.Pool.GetDiagnostics().IdleWorkers);
        var result = await TryRouteAsync(request);
        Assert.Equal("2", result.Version);
        Assert.Equal("once", Assert.Single(result.Ids));
        Assert.Equal("duplicate", (await TryRouteAsync(request)).Status);
        Assert.Equal(1, workers.Pool.GetDiagnostics().IdleWorkers);
        Assert.Equal("abstained", (await TryRouteAsync(ExampleRequest() with { Query = "今天的天气如何" })).Status);
        Assert.Equal("abstained", (await TryRouteAsync(ExampleRequest() with { Query = "仅本轮还是项目偏好" })).Status);
        Assert.Equal("abstained", (await TryRouteAsync(ExampleRequest() with { Candidates = request.Candidates[1..] })).Status);
        Assert.Equal("abstained", (await TryRouteAsync(ExampleRequest() with { Query = new string('中', 129) })).Status);
        Assert.Equal("abstained", (await TryRouteAsync(ExampleRequest() with
        {
            Candidates = [new("id1", "仅本轮"), new("id2", "仅本轮")]
        })).Status);
        var rebound = await TryRouteAsync(ExampleRequest() with
        {
            Candidates = [new("id3", "待确认"), new("id1", "仅本轮"), new("id2", "项目偏好")]
        });
        Assert.Equal("id1", Assert.Single(rebound.Ids));
        var checks = 0;
        var revoked = await host.RouteCandidatesAsync("ai-playground", account, null, ExampleRequest(), true,
            () => Task.FromResult(++checks < 3), default);
        Assert.Equal("revoked", revoked.Status);
        Assert.Empty(revoked.Ids);
        Assert.Equal(0m, revoked.CostUsd);
        var file = Path.Combine(directory, "scope-2.json");
        var original = await File.ReadAllBytesAsync(file);
        File.Delete(file);
        Assert.Equal("weights_missing", (await TryRouteAsync(ExampleRequest())).Reason);
        await File.WriteAllBytesAsync(file, [.. original, 32]);
        Assert.Equal("weights_invalid", (await TryRouteAsync(ExampleRequest())).Reason);
        policy = await PutRouteAsync(policy with { Channels = [policy.Channels[0], "decision/local/local.scope-zh/1"] });
        var backup = await TryRouteAsync(ExampleRequest());
        Assert.Equal("1", backup.Version);
        Assert.Equal("weights_invalid", backup.Reason);
        Assert.Equal("once", Assert.Single(backup.Ids));
        await File.WriteAllBytesAsync(file, original);
        Assert.Equal("2", (await TryRouteAsync(ExampleRequest())).Version);
        policy = await PutRouteAsync(policy with { Channels = ["decision/local/local.exact/1"] });
        Assert.Equal("abstained", (await TryRouteAsync(ExampleRequest())).Status);
        policy = await PutRouteAsync(policy with { Channels = ["decision/local/local.scope-zh/1"] });
        Assert.Equal("1", (await TryRouteAsync(ExampleRequest())).Version);
        pressure = true;
        Assert.Equal("pressure", (await TryRouteAsync(ExampleRequest())).Reason);
        await PutRouteAsync(policy with { Enabled = false });
        Assert.Equal("no_route", (await TryRouteAsync(ExampleRequest())).Status);
        var usage = await SendJsonAsync("system/ai/routing/usage");
        Assert.Equal(12, usage.GetArrayLength());
        Assert.DoesNotContain(request.Query, usage.ToString());
        Assert.All(usage.EnumerateArray(), row =>
        {
            Assert.Equal("0", row.GetProperty("cost").GetString());
            Assert.Equal("local", row.GetProperty("location").GetString());
            Assert.Equal("success", row.GetProperty("status").GetString());
        });
    }

    /// <summary>
    /// 由受控应用通过真实 SDK 套接字执行本地决策, 撤销在途授权后不交付或再次扣费
    /// </summary>
    /// <returns>前台身份和应用能力的闭环验证</returns>
    [Fact]
    public async Task CpuDecisionSdkRevocation()
    {
        StageDecisionModels();
        var policy = await EnableCpuAsync(new TidalExecutionGate(telemetryOverride: () => (2, 30)));
        var services = _app!.Services;
        var options = services.GetRequiredService<MistyBerry.Kernel.Configuration.KernelOptions>();
        var supervisor = services.GetRequiredService<AppProcessSupervisor>();
        var core = services.GetRequiredService<MistyBerry.Sqlite.SqliteDatabase>();
        var workers = services.GetRequiredService<CpuDecisionWorkers>();
        const string app = "scope-test";
        var token = await AiSpeechSdkTests.StartStubAppAsync(options, core, supervisor, app, ["ai.invoke"]);
        using var sdk = new MistyBerryKernelSdkClient(options.KernelSdkSocketPath, token);
        const string purpose = "preference-scope";
        var request = ExampleRequest() with { Purpose = purpose, Query = "请先问问我" };
        var missing = await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdk.RouteCandidatesAsync(request));
        Assert.Equal(403, missing.StatusCode);
        await PutRouteAsync(policy with { AppId = app, Purpose = purpose, Revision = 0 });
        var account = long.Parse(policy.AccountId, CultureInfo.InvariantCulture);
        var caller = new MistyBerryCallerIdentity(account, "admin", 1001, true, false, "");
        await supervisor.WithCallerAsync(app, caller, async identity =>
        {
            var bound = sdk.WithCallerTrace(identity.TraceId);
            var reply = await bound.RouteCandidatesAsync(request);
            Assert.Equal("confirm", Assert.Single(reply.Ids));
            Assert.Equal(0m, reply.CostUsd);
            Assert.Equal("duplicate", (await bound.RouteCandidatesAsync(request)).Status);
            workers.Pool.Unload(account, policy.Channels[0]);
            var pending = bound.RouteCandidatesAsync(request with { RequestId = Guid.NewGuid() });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (workers.Pool.GetDiagnostics().ActiveWorkers == 0 && !pending.IsCompleted)
            {
                await Task.Delay(2, timeout.Token);
            }
            Assert.False(pending.IsCompleted);
            await core.ExecuteWriteAsync("DELETE FROM app_capability_grants WHERE app_id='scope-test' AND capability='ai.invoke'");
            var denied = await pending;
            Assert.Equal("revoked", denied.Status);
            Assert.Empty(denied.Ids);
            var rejected = await Assert.ThrowsAsync<MistyBerrySdkException>(() => bound.RouteCandidatesAsync(request));
            Assert.Equal(403, rejected.StatusCode);
        });
        Assert.Equal(2, (await SendJsonAsync("system/ai/routing/usage")).GetArrayLength());
    }

    /// <summary>
    /// 验证在途前台抢占, 取消后销毁进程及按账号隔离租约
    /// </summary>
    /// <returns>真实冷启动与停发耗时验证</returns>
    [Fact]
    public async Task CpuDecisionForegroundAndCancellation()
    {
        var directory = StageDecisionModels();
        using var workers = new CpuDecisionWorkers();
        var gate = new TidalExecutionGate(telemetryOverride: () => (4, 30));
        var adapter = new CpuDecisionAdapter(directory, "2", workers, gate);
        var request = ExampleRequest();
        var input = new CandidateInput(request.Query, request.Candidates, 1, 41);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var pending = adapter.InvokeAsync(input, deadline.Token);
        Assert.Equal(1, workers.Pool.GetDiagnostics().ActiveWorkers);
        var start = Stopwatch.GetTimestamp();
        gate.PrioritizeForeground();
        await Assert.ThrowsAsync<MistyBerry.Inference.InferenceResourceLimitException>(() => pending);
        var stop = Stopwatch.GetElapsedTime(start);
        Assert.Equal(0, workers.Pool.GetDiagnostics().ActiveWorkers);
        Assert.Equal(0, workers.Pool.GetDiagnostics().IdleWorkers);
        Assert.True(stop < TimeSpan.FromSeconds(2));
        Console.WriteLine($"CpuDecision foreground_stop_ms={stop.TotalMilliseconds:F2}");
        var next = new CpuDecisionAdapter(directory, "2", workers, new TidalExecutionGate(telemetryOverride: () => (3, 30)));
        using var cancel = new CancellationTokenSource();
        var cancelled = next.InvokeAsync(input, cancel.Token);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        Assert.Equal(0, workers.Pool.GetDiagnostics().IdleWorkers);
        foreach (var account in new long[] { 41, 42 })
        {
            Assert.Equal("once", Assert.Single((await next.InvokeAsync(input with { LocalAccount = account }, deadline.Token)).Ids));
        }
        workers.Pool.Unload(41, next.Channel.Key);
        Assert.Equal(1, workers.Pool.GetDiagnostics().IdleWorkers);
        workers.Pool.Unload(42, next.Channel.Key);
        Assert.Equal(0, workers.Pool.GetDiagnostics().IdleWorkers);
    }

    /// <summary>
    /// 使用与训练及校准语料分离的固定中文样例, 对照规则及两个真实版本, 统计冷启动和热调用
    /// </summary>
    /// <returns>仅打印合成评测汇总, 不打印输入</returns>
    [Fact]
    public async Task CpuDecisionComparison()
    {
        StageDecisionModels();
        var policy = await EnableCpuAsync(new TidalExecutionGate(telemetryOverride: () => (5, 30)));
        var workers = _app!.Services.GetRequiredService<CpuDecisionWorkers>();
        var account = long.Parse(policy.AccountId, CultureInfo.InvariantCulture);
        string[][] groups = [
            ["仅这次回答用日文", "本轮改成英文", "这一次请给短答", "仅限本次讨论", "这一回换成法语", "临时调整一下", "本回合不必展开", "只对这条回复有效"],
            ["今后本项目用中文", "本仓库默认短答", "整个工程都按此偏好", "当前项目长期使用暗色", "项目里一直用空格", "此仓库以后都用英文", "把它设成该项目默认值", "这个工程一律中文回答"],
            ["请先问问我", "务必征求我的同意", "让我再想想", "等我答复再执行", "我还拿不准", "改之前和我确认", "稍后再决定", "我尚未决定用哪种"],
            ["今天星期几", "打开个人白板", "翻译这个单词", "项目现在多大", "查一下代码", "你是谁", "帮我列出文件", "下午三点开会", "查询项目状态", "列出所有仓库", "仅本轮还是项目偏好", "一次性还是长期项目偏好需要确认"]
        ];
        string[] expected = ["once", "project", "confirm", ""];
        var baseline = new List<string>();
        foreach (var channel in new[] { "local.exact/1", "local.scope-zh/1", "local.scope-zh/2" })
        {
            var key = "decision/local/" + channel;
            policy = await PutRouteAsync(policy with { Channels = [key] });
            var cold = new List<double>();
            for (var i = 0; i < 20; i++)
            {
                workers.Pool.Unload(account, key);
                var start = Stopwatch.GetTimestamp();
                var result = await TryRouteAsync(ExampleRequest());
                cold.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                Assert.Equal(channel, result.Model + "/" + result.Version);
                Assert.Equal(channel == "local.exact/1" ? "abstained" : "success", result.Status);
            }
            var hot = new List<double>();
            var decisions = new List<string>();
            var correct = 0;
            var errors = 0;
            for (var i = 0; i < groups.Length; i++)
            {
                foreach (var query in groups[i])
                {
                    var start = Stopwatch.GetTimestamp();
                    var result = await TryRouteAsync(ExampleRequest() with { Query = query });
                    hot.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                    Assert.Equal(channel, result.Model + "/" + result.Version);
                    Assert.Equal(0m, result.CostUsd);
                    Assert.Contains(result.Status, new[] { "success", "abstained" });
                    var id = result.Ids.SingleOrDefault() ?? "";
                    decisions.Add(id);
                    if (id == expected[i])
                    {
                        correct++;
                    }
                    else if (id.Length != 0)
                    {
                        errors++;
                    }
                }
            }
            cold.Sort();
            hot.Sort();
            var drift = baseline.Zip(decisions).Count(pair => pair.First != pair.Second);
            if (channel == "local.scope-zh/1")
            {
                baseline = decisions;
            }
            var peak = workers.Pool.GetDiagnostics().PeakTreeRssBytes;
            var refused = decisions.Count(s => s.Length == 0);
            Console.WriteLine($"CpuDecision {channel} cold={cold[9]:F2}/{cold[18]:F2} hot={hot[17]:F2}/{hot[34]:F2} peak={peak} correct={correct}/36 errors={errors} refused={refused} drift={drift}");
            if (channel != "local.exact/1")
            {
                Assert.True(correct >= 24 && errors == 0 && drift <= 1);
                Assert.InRange(peak, 1, 160L * 1024 * 1024);
            }
        }
    }

    /// <summary>
    /// 独立复核未参加调校的短句, 禁止把反例变成有效编号或采用未知标签
    /// </summary>
    /// <returns>原始版与量化版在新样本上的逐条对照</returns>
    [Fact]
    public async Task CpuDecisionIndependentChinese()
    {
        StageDecisionModels();
        var policy = await EnableCpuAsync(new TidalExecutionGate(telemetryOverride: () => (3, 30)));
        string[][] samples = [
            ["本轮请少用术语", "请临时改用日语", "只限这次讨论", "就这一次帮我翻译", "这轮先展示结果", "仅此次生效"],
            ["以后项目默认用黑色", "为当前工程保存偏好", "这个仓库今后统一格式", "本项目每次用双引号", "此项目默认用简体", "以后本仓库固定用中文"],
            ["变更前先问我", "留给我决定", "我需要确认一下", "等我同意再继续", "稍后我再定", "请先征求同意"],
            ["写一首小诗", "给我看本周日历", "这里有几个仓库", "打开历史记录", "不要修改项目默认值", "本次或者今后都用呢"]
        ];
        string[] expected = ["once", "project", "confirm", ""];
        var previous = new List<string>();
        foreach (var version in new[] { "1", "2" })
        {
            policy = await PutRouteAsync(policy with { Channels = ["decision/local/local.scope-zh/" + version] });
            var actual = new List<string>();
            var hits = 0;
            var wrong = 0;
            for (var i = 0; i < samples.Length; i++)
            {
                foreach (var query in samples[i])
                {
                    var result = await TryRouteAsync(ExampleRequest() with { Query = query });
                    Assert.Equal(version, result.Version);
                    Assert.Contains(result.Status, new[] { "success", "abstained" });
                    var id = result.Ids.SingleOrDefault() ?? "";
                    actual.Add(id);
                    if (id == expected[i])
                    {
                        hits++;
                    }
                    else if (id != "")
                    {
                        wrong++;
                    }
                }
            }
            var drift = previous.Zip(actual).Count(pair => pair.First != pair.Second);
            var refused = actual.Count(id => id.Length == 0);
            Console.WriteLine($"CpuDecision holdout={version} correct={hits}/24 errors={wrong} refused={refused} drift={drift}");
            Assert.True(hits >= 16 && wrong == 0 && drift <= 1);
            previous = actual;
        }
    }

    /// <summary>
    /// 对照空载与冷推理并发时前台读策略的耗时, 记录优先请求发出至工作器退出的时间
    /// </summary>
    /// <returns>二十组交错采样和冷启动超时账目断言</returns>
    [Fact]
    public async Task CpuDecisionForegroundImpact()
    {
        var directory = StageDecisionModels();
        await EnableCpuAsync(new TidalExecutionGate(telemetryOverride: () => (2, 31)));
        var timed = ExampleRequest() with { TimeoutMs = 50 };
        var expired = await TryRouteAsync(timed);
        Assert.Equal("timeout", expired.Status);
        Assert.Empty(expired.Ids);
        if (expired.InvocationId is not null)
        {
            Assert.Equal("duplicate", (await TryRouteAsync(timed)).Status);
            var row = Assert.Single((await SendJsonAsync("system/ai/routing/usage")).EnumerateArray());
            Assert.Equal("cancelled", row.GetProperty("status").GetString());
            Assert.Equal("0", row.GetProperty("cost").GetString());
        }
        using var workers = new CpuDecisionWorkers();
        var baseline = new List<double>();
        var concurrent = new List<double>();
        var stop = new List<double>();
        var sample = ExampleRequest();
        var input = new CandidateInput(sample.Query, sample.Candidates, 1, 101);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        for (var i = 0; i < 20; i++)
        {
            // 两组均先等待三十毫秒, 避免只有并发组包含从闲置唤醒的开销
            await Task.Delay(30, timeout.Token);
            var start = Stopwatch.GetTimestamp();
            await SendJsonAsync("system/ai/routing");
            baseline.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            var gate = new TidalExecutionGate(telemetryOverride: () => (2, 31));
            var adapter = new CpuDecisionAdapter(directory, "2", workers, gate);
            var pending = adapter.InvokeAsync(input, timeout.Token);
            await Task.Delay(30, timeout.Token);
            start = Stopwatch.GetTimestamp();
            await SendJsonAsync("system/ai/routing");
            concurrent.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            Assert.False(pending.IsCompleted);
            start = Stopwatch.GetTimestamp();
            gate.PrioritizeForeground();
            await Assert.ThrowsAsync<MistyBerry.Inference.InferenceResourceLimitException>(() => pending);
            stop.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            Assert.Equal(0, workers.Pool.GetDiagnostics().ActiveWorkers);
        }
        baseline.Sort();
        concurrent.Sort();
        stop.Sort();
        Console.WriteLine($"CpuDecision foreground baseline={baseline[9]:F2}/{baseline[18]:F2} concurrent={concurrent[9]:F2}/{concurrent[18]:F2} stop={stop[9]:F2}/{stop[18]:F2}");
        Assert.True(stop[18] < 2000);
    }

    /// <summary>
    /// 沿用资源调度固定任务和三十组门槛, 将后台模拟负载换为真实禁网模型的冷启动
    /// </summary>
    /// <returns>交错采样的前台退化, 停发与退出时延断言</returns>
    [Fact]
    public async Task CpuDecisionFixedForeground()
    {
        var directory = StageDecisionModels();
        using var workers = new CpuDecisionWorkers();
        var baseline = new List<double>();
        var busy = new List<double>();
        var signal = new List<double>();
        var exit = new List<double>();
        var request = ExampleRequest();
        var input = new CandidateInput(request.Query, request.Candidates, 1, 51);
        for (var i = 0; i < 8; i++)
        {
            TidalBenchmarks.Foreground();
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        for (var i = 0; i < 30; i++)
        {
            await Task.Delay(30, timeout.Token);
            baseline.Add(TidalBenchmarks.Foreground());
            var gate = new TidalExecutionGate(telemetryOverride: () => (3, 30));
            var adapter = new CpuDecisionAdapter(directory, "2", workers, gate);
            var pending = adapter.InvokeAsync(input, timeout.Token);
            await Task.Delay(30, timeout.Token);
            Assert.False(pending.IsCompleted);
            var start = Stopwatch.GetTimestamp();
            gate.PrioritizeForeground();
            signal.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            Assert.True(gate.IsInhibited);
            busy.Add(TidalBenchmarks.Foreground());
            await Assert.ThrowsAsync<MistyBerry.Inference.InferenceResourceLimitException>(() => pending);
            exit.Add(gate.LastPreemptionTiming!.ExitLatencyMs);
            Assert.Equal(0, workers.Pool.GetDiagnostics().ActiveWorkers);
        }
        baseline.Sort();
        busy.Sort();
        signal.Sort();
        exit.Sort();
        var ratio = busy[28] / baseline[28];
        Console.WriteLine($"CpuDecision fixed baseline={baseline[14]:F3}/{baseline[28]:F3} busy={busy[14]:F3}/{busy[28]:F3} signal={signal[14]:F3}/{signal[28]:F3} exit={exit[14]:F3}/{exit[28]:F3} ratio={ratio:F3}");
        Assert.True(signal[28] <= 1000 && exit[28] <= 2000);
        Assert.True(ratio <= 1.10);
    }

    /// <summary>
    /// 固定相同的中文输入, 在规则, 真实离线模型及两个回环协议之间切换并核验独立计量
    /// </summary>
    /// <returns>完成四组测量并证明本地失效不会自动改发收费请求</returns>
    [Fact]
    public async Task OnlineDecisionMixedChannels()
    {
        var directory = StageDecisionModels();
        await using var server = new DecisionServer();
        var (account, _, api, schema) = await StartOnlineAsync(server);
        const string cpu = "decision/local/local.scope-zh/2";
        const string rule = "decision/local/local.exact/1";
        var policy = new AiCandidatePolicy("ai-playground", account, "decision", "playground", [rule], "order", true, 1, true, 0);
        var request = ExampleRequest() with { LocalOnly = false, MaximumUsd = 1, TimeoutMs = 5000 };
        using var process = Process.GetCurrentProcess();
        foreach (var key in new[] { rule, cpu, api, schema })
        {
            var remote = key == api || key == schema;
            policy = await PutRouteAsync(policy with { Channels = [key], Online = remote ? [new(key, 0.1m)] : null });
            var times = new List<double>();
            var cost = key == api ? 0.002m : key == schema ? 0.000116m : 0m;
            var accepted = 0;
            for (var i = 0; i < 20; i++)
            {
                var clock = Stopwatch.StartNew();
                var receipt = await TryRouteAsync(request with { RequestId = Guid.NewGuid() });
                times.Add(clock.Elapsed.TotalMilliseconds);
                Assert.Equal(remote ? "online" : "local", receipt.Location);
                Assert.Equal(cost, receipt.CostUsd);
                if (key == rule)
                {
                    Assert.Equal("abstained", receipt.Status);
                }
                else
                {
                    Assert.Equal("once", Assert.Single(receipt.Ids));
                    accepted++;
                }
            }
            times.Sort();
            process.Refresh();
            Console.WriteLine($"OnlineDecision {key} accepted={accepted} abstained={20 - accepted} wrong=0 p50={times[9]:F2} p95={times[18]:F2} peak={process.PeakWorkingSet64} usd={cost}");
        }
        policy = await PutRouteAsync(policy with { Channels = [cpu, api], Online = [new(api, 0.1m)] });
        File.Delete(Path.Combine(directory, "scope-2.json"));
        Assert.Equal("paid_fallback", (await TryRouteAsync(request)).Reason);
        Assert.Equal("no_route", (await TryRouteAsync(request with { LocalOnly = true })).Status);
        Assert.Equal(40, server.Calls);
        var approved = request with { LogicalName = "sample" };
        Assert.Equal("online", (await TryRouteAsync(approved)).Location);
        Assert.Equal("duplicate", (await TryRouteAsync(approved)).Status);
        Assert.Equal(41, server.Calls);
        await PutRouteAsync(policy with { Enabled = false });
        Assert.Equal("no_route", (await TryRouteAsync(request with { RequestId = Guid.NewGuid() })).Status);
    }
}
