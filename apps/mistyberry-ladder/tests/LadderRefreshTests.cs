using MistyBerry.AppSdk;
using Microsoft.AspNetCore.Http;
using System.Globalization;
using Xunit;

namespace MistyBerry.Ladder.Server.Tests;

/// <summary>
/// 在隔离私库中验证定时巡检的委托边界, 到期计算及与草稿编辑的并发行为
/// </summary>
public sealed class LadderRefreshTests
{
    /// <summary>
    /// 固定为周日的世界时基准, 使跨日星期转换和到期边界不依赖测试机器时区
    /// </summary>
    private static readonly DateTimeOffset Now = new(2025, 1, 5, 18, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// 每个巡检场景持有独立的临时数据库和未连接的测试客户端
    /// </summary>
    private sealed class Scenario : IDisposable
    {
        /// <summary>
        /// 仅保留至当前测试结束的隔离目录, 不读取真实应用数据
        /// </summary>
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("ladder-refresh-");

        /// <summary>
        /// 场景私有的持久化草稿和巡检运行记录
        /// </summary>
        internal LadderStore Store { get; }

        /// <summary>
        /// 运行巡检不需要连接内核, 使用不存在的套接字防止误用真实系统任务
        /// </summary>
        internal MistyBerryKernelSdkClient Sdk { get; }

        /// <summary>
        /// 将数据库文件和未连接的测试套接字路径限制在本场景目录
        /// </summary>
        internal Scenario()
        {
            Store = new LadderStore(_directory.FullName);
            Sdk = new MistyBerryKernelSdkClient(Path.Combine(_directory.FullName, "unused.sock"), "test");
        }

        /// <summary>
        /// 创建初始草稿和在测试基准时刻到期的五分钟检查计划
        /// </summary>
        /// <param name="profile">仅含虚构地址的未保存草稿</param>
        /// <returns>原子提交的首次计划及其修订号</returns>
        internal async Task<LadderRefreshScheduleDto> SeedAsync(LadderProfileDocument profile)
        {
            await Store.InitializeAsync(default);
            await Store.SaveProfileAsync(0, profile, default);
            return await Store.SaveScheduleAsync(new(true, "interval", 300, null, "UTC", "0"), default, Now);
        }

        /// <summary>
        /// 先释放数据库和测试客户端, 再清除本场景的临时文件
        /// </summary>
        public void Dispose()
        {
            Sdk.Dispose();
            Store.Dispose();
            _directory.Delete(true);
        }
    }

    /// <summary>
    /// 模拟内核清洗后注入的单一任务身份, 桌面身份和额外凭据都必须被拒绝
    /// </summary>
    [Fact]
    public void CallbackOnlyAcceptsAnUnprivilegedCronPost()
    {
        var request = new DefaultHttpContext().Request;
        request.Method = HttpMethods.Post;
        request.Path = LadderRefresh.Endpoint;
        var headers = request.Headers;
        headers[MistyBerryAppHost.HeaderAccountId] = "0";
        headers[MistyBerryAppHost.HeaderUsername] = "cron";
        headers[MistyBerryAppHost.HeaderIsAdmin] = "0";
        headers[MistyBerryAppHost.HeaderSudoActive] = "0";
        headers[MistyBerryAppHost.HeaderDelegatedTaskToken] = Guid.NewGuid().ToString("N");
        Assert.True(LadderRefresh.IsCron(request));
        request.Method = HttpMethods.Get;
        Assert.False(LadderRefresh.IsCron(request));
        request.Method = HttpMethods.Post;
        request.Path = "/control";
        Assert.False(LadderRefresh.IsCron(request));
        request.Path = LadderRefresh.Endpoint;
        foreach (var (key, value) in new[]
        {
            (MistyBerryAppHost.HeaderAccountId, "1"), (MistyBerryAppHost.HeaderUsername, "user"),
            (MistyBerryAppHost.HeaderIsAdmin, "1"), (MistyBerryAppHost.HeaderSudoActive, "1"),
            (MistyBerryAppHost.HeaderLinuxUid, "1000"), (MistyBerryAppHost.HeaderTraceId, "trace"),
            (MistyBerryAppHost.HeaderDelegatedTaskToken, Guid.Empty.ToString("N")),
            (MistyBerryAppHost.HeaderDelegatedTaskToken, "invalid")
        })
        {
            var original = headers[key];
            headers[key] = value;
            Assert.False(LadderRefresh.IsCron(request));
            headers[key] = original;
            Assert.True(LadderRefresh.IsCron(request));
        }

        headers.Append(MistyBerryAppHost.HeaderDelegatedTaskToken, Guid.NewGuid().ToString("N"));
        Assert.False(LadderRefresh.IsCron(request));
        headers.Remove(MistyBerryAppHost.HeaderDelegatedTaskToken);
        Assert.False(LadderRefresh.IsCron(request));
    }

    /// <summary>
    /// 上海周一凌晨对应世界时周日晚间, 五段和旧版六段的数字星期应指向相同时刻
    /// </summary>
    /// <param name="expression">表示周一三点的合法调度表达式</param>
    [Theory]
    [InlineData("0 3 * * 1")]
    [InlineData("0 0 3 ? * 2")]
    [InlineData("0 0 3 ? * MON")]
    [InlineData("0 0 3 ? * 2-6")]
    public void CalendarUsesSelectedZoneAndRegistersMinuteChecks(string expression)
    {
        var plan = new LadderRefreshScheduleDto(true, "cron", 300, expression, "Asia/Shanghai", "42", "");
        Assert.Equal(Now.AddHours(1), LadderRefresh.Next(plan, Now));
        var registration = LadderRefresh.Registration(plan);
        Assert.True(registration.Enabled);
        Assert.Equal("ladder-refresh", registration.JobKey);
        Assert.Equal("/internal/cron/refresh", registration.TargetEndpoint);
        Assert.Equal("* * * * *", registration.CronExpression);
        Assert.Equal("""{"revision":"42"}""", registration.PayloadJson);
    }

    /// <summary>
    /// 跨夏令时切换时保持当地九点执行, 非整分计划按原锚点跳过错过的轮次
    /// </summary>
    [Fact]
    public void CalendarAndIntervalAdvanceWithoutDrift()
    {
        var plan = new LadderRefreshScheduleDto(true, "cron", 90, "0 9 * * *", "America/New_York", "1", "");
        var before = new DateTimeOffset(2025, 3, 8, 14, 0, 0, TimeSpan.Zero);
        Assert.Equal(before.AddHours(23), LadderRefresh.Next(plan, before));
        plan = plan with { ScheduleKind = "interval", CronExpression = null };
        Assert.Equal(Now.AddSeconds(90), LadderRefresh.Next(plan, Now));
        plan = plan with { NextRunAt = Now.ToString("O", CultureInfo.InvariantCulture) };
        Assert.Equal(Now, LadderRefresh.Next(plan, Now.AddSeconds(-1)));
        Assert.Equal(Now.AddSeconds(90), LadderRefresh.Next(plan, Now));
        Assert.Equal(Now.AddSeconds(360), LadderRefresh.Next(plan, Now.AddSeconds(271)));
        Assert.Equal("* * * * *", LadderRefresh.Registration(plan).CronExpression);
        Assert.Equal("*/15 * * * *", LadderRefresh.Registration(plan with { IntervalSeconds = 900 }).CronExpression);
        Assert.Equal("0 * * * *", LadderRefresh.Registration(plan with { IntervalSeconds = 3600 }).CronExpression);
        Assert.False(LadderRefresh.Registration(plan with { AutoRefreshEnabled = false }).Enabled);
    }

    /// <summary>
    /// 拒绝越界间隔, 未知时区和内核无法准确执行的秒级表达式
    /// </summary>
    [Fact]
    public void InvalidPlansCannotBecomeMinuteJobs()
    {
        var plan = new LadderRefreshScheduleDto(true, "interval", 300, null, "UTC", "1", "");
        Assert.Throws<ArgumentException>(() => LadderRefresh.Next(plan with { IntervalSeconds = 59 }, Now));
        Assert.Throws<ArgumentException>(() => LadderRefresh.Next(plan with { IntervalSeconds = 31536001 }, Now));
        Assert.Throws<ArgumentException>(() => LadderRefresh.Next(plan with { TimeZoneId = "Unknown/Test" }, Now));
        Assert.Throws<ArgumentException>(() => LadderRefresh.Next(plan with { ScheduleKind = "unknown" }, Now));
        foreach (var expression in new[] { null, "bad", "*/5 * * * * ?", "0 0 3 ? * 8", "0 24 * * *", "0 0 31 2 *",
            "0 0 3 ? * ?", "? * * * *", "0 0 ? * * *" })
        {
            Assert.Throws<ArgumentException>(() => LadderRefresh.Next(plan with
            {
                ScheduleKind = "cron", CronExpression = expression
            }, Now));
        }
    }

    /// <summary>
    /// 创建具有唯一订阅标识的虚构来源, 默认恰好达到一小时刷新边界
    /// </summary>
    /// <param name="name">测试用主机名首段</param>
    /// <param name="hours">单条订阅间隔小时数, 零表示仅手动</param>
    /// <returns>带服务端私有地址的订阅记录</returns>
    private static LadderSubscriptionDto Source(string name, int hours = 1) =>
        new(Guid.NewGuid().ToString("N"), name, hours, Now.AddHours(-1).ToString("O", CultureInfo.InvariantCulture),
            "", Url: $"https://{name}.test/");

    /// <summary>
    /// 到期巡检从受控替身下载一份交换地址的订阅, 唯一原名保留锁定和组成员并合并同时修改的别名
    /// </summary>
    /// <returns>使用真实私库验证计划执行, 编译配置和显示视图的任务</returns>
    [Fact]
    public async Task ScheduledRotationPreservesIdentityAndAnAliasEditedDuringDownload()
    {
        using var fixture = new Scenario();
        var source = Source("rotate");
        var nodes = LadderLogic.ParseNodes("trojan://original@192.0.2.1:443#A\ntrojan://other@192.0.2.2:443#B", source.Id).Imported;
        var profile = LadderStore.DefaultProfile();
        var plan = await fixture.SeedAsync(profile with
        {
            Nodes = nodes,
            Subscriptions = [source],
            Policy = profile.Policy with
            {
                Bindings = [new("lock", "client", nodes[0].Id, Fallback: "locked")],
                Groups = [new("Auto", "url-test", nodes.Select(n => n.Id).ToArray())],
                Rules = [new("route", true, true, [new("DOMAIN", "demo.test", false)], nodes[0].Id)]
            }
        });
        using var refresh = new LadderRefresh(fixture.Store, fixture.Sdk, async (url, ct) =>
        {
            Assert.Equal(source.Url, url);
            var edited = await fixture.Store.SetAliasAsync(new(1, nodes[0].Id, "  B  "), ct);
            Assert.Equal(1, edited.Version);
            return "trojan://updated@192.0.2.1:443#B\ntrojan://rotated@192.0.2.2:443#A";
        });
        Assert.True(await refresh.RunAsync(plan.Revision, Now, default));
        var saved = await fixture.Store.ReadProfileAsync(default);
        Assert.Equal(2, saved.Version);
        Assert.Equal(2, saved.Nodes.Length);
        Assert.Equal(nodes.Select(n => n.Id), saved.Nodes.Select(n => n.Id));
        Assert.Equal(nodes[0].Id, Assert.Single(saved.Policy.Bindings).Outbound);
        Assert.Equal(nodes[0].Id, Assert.Single(saved.Policy.Rules).Outbound);
        Assert.Equal(nodes.Select(n => n.Id), Assert.Single(saved.Policy.Groups).Members);
        var rotated = saved.Nodes[0];
        Assert.Equal("192.0.2.2", rotated.Server);
        Assert.Equal("A", rotated.Name);
        Assert.Equal("B", rotated.Alias);
        var proxy = LadderPolicyCompiler.CompileNode(LadderMappers.ToEngineNode(rotated));
        Assert.Equal("rotated", proxy["password"]!.GetValue<string>());
        Assert.Equal(nodes[0].Id, proxy["name"]!.GetValue<string>());
        var view = LadderLogic.ToView(saved, LadderLogic.UnavailableRuntime(0, ""));
        Assert.Equal("A", view.Nodes[0].OriginalName);
        Assert.Equal("B", view.Nodes[0].Name);
        Assert.Null(view.Nodes[0].RawUri);
        Assert.Null(view.Subscriptions[0].Url);
        var state = await fixture.Store.ReadScheduleAsync(default);
        Assert.Equal("success", state.LastStatus);
        Assert.Equal(1, state.Succeeded);
    }

    /// <summary>
    /// 编辑或清空别名即时生效且不变更策略版本, 同一节点的过期编辑不能静默覆盖
    /// </summary>
    /// <returns>检查别名冲突和控制字符验证的任务</returns>
    [Fact]
    public async Task AliasEditsProtectOtherWindowsAndCanRestoreOriginalNames()
    {
        using var fixture = new Scenario();
        var node = LadderLogic.ParseNodes("trojan://original@node.test:443#original", "").Imported.Single();
        await fixture.SeedAsync(LadderStore.DefaultProfile() with { Nodes = [node] });
        await fixture.Store.SetAliasAsync(new(1, node.Id, "短名"), default);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Store.SetAliasAsync(new(1, node.Id, "过期编辑"), default));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Store.SetAliasAsync(new(0, node.Id, "过期编辑", "短名"), default));
        foreach (var invalid in new[] { "a\nb", "x\u202er", new string('a', 81) })
        {
            await Assert.ThrowsAsync<ArgumentException>(() =>
                fixture.Store.SetAliasAsync(new(1, node.Id, invalid, "短名"), default));
        }

        var restored = await fixture.Store.SetAliasAsync(new(1, node.Id, "", "短名"), default);
        Assert.Equal(1, restored.Version);
        Assert.Equal(node, Assert.Single(restored.Nodes));
    }

    /// <summary>
    /// 过期委托, 提前回调, 手动来源和禁用计划均不可下载, 无到期来源只记录空闲
    /// </summary>
    /// <returns>通过真实私库核对状态和版本号的任务</returns>
    [Fact]
    public async Task SkipsStaleEarlyDisabledAndIneligibleSourcesAsync()
    {
        using var fixture = new Scenario();
        var initial = LadderStore.DefaultProfile();
        var due = await fixture.SeedAsync(initial with
        {
            Subscriptions = [Source("manual", 0), Source("fresh", 2)],
            Policy = initial.Policy with
            {
                Sets = [new(Guid.NewGuid().ToString("N"), "本地", "domain", ["local.test"], false, 1, "", 0, 0),
                    new(Guid.NewGuid().ToString("N"), "手动", "domain", ["manual.test"], true, 0, "", 0, 0)]
            }
        });
        using var refresh = new LadderRefresh(fixture.Store, fixture.Sdk, (_, _) => throw new InvalidDataException());
        Assert.True(await refresh.RunAsync(null, Now, default));
        Assert.True(await refresh.RunAsync("0", Now, default));
        Assert.True(await refresh.RunAsync(due.Revision, Now.AddTicks(-1), default));
        Assert.Null((await fixture.Store.ReadScheduleAsync(default)).LastRunAt);
        Assert.True(await refresh.RunAsync(due.Revision, Now, default));
        var idle = await fixture.Store.ReadScheduleAsync(default);
        Assert.Equal("idle", idle.LastStatus);
        Assert.Null(idle.LastSucceededAt);
        Assert.Equal(Now.AddMinutes(5).ToString("O", CultureInfo.InvariantCulture), idle.NextRunAt);
        var disabled = await fixture.Store.SaveScheduleAsync(new(false, "interval", 300, null, "UTC", due.Revision), default, Now);
        Assert.True(await refresh.RunAsync(disabled.Revision, Now.AddHours(3), default));
        Assert.Equal(idle.LastRunAt, (await fixture.Store.ReadScheduleAsync(default)).LastRunAt);
        Assert.Equal(1, (await fixture.Store.ReadProfileAsync(default)).Version);
    }

    /// <summary>
    /// 到期订阅与远程集合跨批次混合成功和失败时, 保留失败来源并记录实际差异与计数
    /// </summary>
    /// <returns>检查部分成功和本轮重复回调的任务</returns>
    [Fact]
    public async Task PartialRefreshKeepsFailedSourcesAndMergesSuccessfulSetsAsync()
    {
        using var fixture = new Scenario();
        var initial = LadderStore.DefaultProfile();
        var old = Source("failed");
        var previous = LadderLogic.ParseNodes("trojan://old@old.test:443", old.Id).Imported.Single();
        var goodSet = new LadderRuleSetDto(Guid.NewGuid().ToString("N"), "集合", "domain", ["old.test", "keep.test"], true, 1, old.Updated, 0, 0);
        var badSet = goodSet with { Id = Guid.NewGuid().ToString("N"), Name = "无效集合" };
        var plan = await fixture.SeedAsync(initial with
        {
            Nodes = [previous],
            Subscriptions = [Source("ready"), old],
            Policy = initial.Policy with { Sets = [goodSet, badSet] },
            Sources = new() { [goodSet.Id] = "https://set.test/", [badSet.Id] = "https://invalid.test/" }
        });
        using var refresh = new LadderRefresh(fixture.Store, fixture.Sdk, (url, _) => Task.FromResult(url switch
        {
            "https://ready.test/" => "trojan://new@new.test:443",
            "https://failed.test/" => throw new HttpRequestException(),
            "https://set.test/" => "keep.test\nnew.test",
            "https://invalid.test/" => "# empty",
            _ => throw new InvalidDataException()
        }));
        Assert.False(await refresh.RunAsync(plan.Revision, Now, default));
        var result = await fixture.Store.ReadScheduleAsync(default);
        Assert.Equal("partial", result.LastStatus);
        Assert.Equal(2, result.Succeeded);
        Assert.Equal(2, result.Failed);
        Assert.Equal(Now.ToString("O", CultureInfo.InvariantCulture), result.LastSucceededAt);
        Assert.True(await refresh.RunAsync(plan.Revision, Now, default));
        Assert.Equal(result, await fixture.Store.ReadScheduleAsync(default));
        var saved = await fixture.Store.ReadProfileAsync(default);
        Assert.Equal(3, saved.Version);
        Assert.Equal(old, saved.Subscriptions[1]);
        Assert.Contains(previous, saved.Nodes);
        Assert.Contains(saved.Nodes, n => n.Server == "new.test");
        var updated = saved.Policy.Sets![0];
        Assert.Equal(new[] { "keep.test", "new.test" }, updated.Entries);
        Assert.Equal(1, updated.Added);
        Assert.Equal(1, updated.Removed);
        Assert.Equal(badSet.Entries, saved.Policy.Sets[1].Entries);
        Assert.Equal(badSet.Updated, saved.Policy.Sets[1].Updated);
    }

    /// <summary>
    /// 挂起第一次下载并再次投递同一修订, 同时只允许一个回调下载和提交
    /// </summary>
    /// <returns>不用固定休眠即可验证互斥行为的任务</returns>
    [Fact]
    public async Task ConcurrentDeliveryOnlyDownloadsOnceAsync()
    {
        using var fixture = new Scenario();
        var plan = await fixture.SeedAsync(LadderStore.DefaultProfile() with { Subscriptions = [Source("ready")] });
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        using var refresh = new LadderRefresh(fixture.Store, fixture.Sdk, async (_, token) =>
        {
            Interlocked.Increment(ref calls);
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
            return "trojan://new@new.test:443";
        });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var first = refresh.RunAsync(plan.Revision, Now, timeout.Token);
        await entered.Task.WaitAsync(timeout.Token);
        try
        {
            Assert.True(await refresh.RunAsync(plan.Revision, Now, timeout.Token));
            Assert.Equal(1, calls);
            Assert.Equal(1, (await fixture.Store.ReadProfileAsync(default)).Version);
        }
        finally
        {
            release.TrySetResult();
        }

        Assert.True(await first);
        Assert.Equal(2, (await fixture.Store.ReadProfileAsync(default)).Version);
        Assert.Equal("success", (await fixture.Store.ReadScheduleAsync(default)).LastStatus);
    }

    /// <summary>
    /// 下载期间另一个窗口先提交编辑时, 旧回调记录冲突但不覆盖新的草稿
    /// </summary>
    /// <returns>验证乐观并发冲突与下一轮时间推进的任务</returns>
    [Fact]
    public async Task ConcurrentEditWinsOverInFlightDownloadAsync()
    {
        using var fixture = new Scenario();
        var initial = LadderStore.DefaultProfile() with { Subscriptions = [Source("ready")] };
        var plan = await fixture.SeedAsync(initial);
        using var refresh = new LadderRefresh(fixture.Store, fixture.Sdk, async (_, token) =>
        {
            await fixture.Store.SaveProfileAsync(1, initial with { Sources = new() { ["manual"] = "saved" } }, token);
            return "trojan://new@new.test:443";
        });
        Assert.False(await refresh.RunAsync(plan.Revision, Now, default));
        var saved = await fixture.Store.ReadProfileAsync(default);
        Assert.Equal("saved", saved.Sources["manual"]);
        Assert.Empty(saved.Nodes);
        var result = await fixture.Store.ReadScheduleAsync(default);
        Assert.Equal("conflict", result.LastStatus);
        Assert.Null(result.LastSucceededAt);
        Assert.Equal(Now.AddMinutes(5).ToString("O", CultureInfo.InvariantCulture), result.NextRunAt);
    }

    /// <summary>
    /// 内核中止回调时不提前消耗本轮检查, 全部下载失败后仍保留来源并允许下一轮恢复
    /// </summary>
    /// <returns>验证取消传播, 失败计数和故障恢复的任务</returns>
    [Fact]
    public async Task InterruptedOrFailedDownloadsRemainEligibleForRetryAsync()
    {
        using var fixture = new Scenario();
        var source = Source("ready");
        var plan = await fixture.SeedAsync(LadderStore.DefaultProfile() with { Subscriptions = [source] });
        using var interrupted = new CancellationTokenSource();
        var attempts = 0;
        using var refresh = new LadderRefresh(fixture.Store, fixture.Sdk, (_, token) =>
        {
            attempts++;
            if (attempts == 1)
            {
                interrupted.Cancel();
                token.ThrowIfCancellationRequested();
            }

            return Task.FromResult(attempts == 2 ? "invalid" : "trojan://ok@recovered.test:443");
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refresh.RunAsync(plan.Revision, Now, interrupted.Token));
        Assert.Null((await fixture.Store.ReadScheduleAsync(default)).LastRunAt);
        Assert.False(await refresh.RunAsync(plan.Revision, Now, default));
        var failed = await fixture.Store.ReadScheduleAsync(default);
        Assert.Equal("failed", failed.LastStatus);
        Assert.Equal(1, failed.Failed);
        Assert.Equal(0, failed.Succeeded);
        Assert.Null(failed.LastSucceededAt);
        var original = await fixture.Store.ReadProfileAsync(default);
        Assert.Equal(1, original.Version);
        Assert.Equal(source, Assert.Single(original.Subscriptions));
        Assert.True(await refresh.RunAsync(plan.Revision, Now.AddMinutes(5), default));
        var succeeded = await fixture.Store.ReadScheduleAsync(default);
        Assert.Equal("success", succeeded.LastStatus);
        Assert.Equal(0, succeeded.Failed);
        Assert.Equal(1, succeeded.Succeeded);
        Assert.Equal("recovered.test", Assert.Single((await fixture.Store.ReadProfileAsync(default)).Nodes).Server);
    }

    /// <summary>
    /// 已过期的计划修订在调用内核前即被拒绝, 旧回调写回不能重置新计划运行状态
    /// </summary>
    /// <returns>使用旧计划模拟过时保存和延迟回调的任务</returns>
    [Fact]
    public async Task ScheduleRevisionGuardsRegistrationAndCompletionAsync()
    {
        using var fixture = new Scenario();
        var old = await fixture.SeedAsync(LadderStore.DefaultProfile());
        var changes = new LadderRefreshScheduleUpdateRequest(true, "interval", 600, null, "UTC", old.Revision);
        var current = await fixture.Store.SaveScheduleAsync(changes, default, Now.AddMinutes(10));
        using var refresh = new LadderRefresh(fixture.Store, fixture.Sdk);
        var conflict = await Assert.ThrowsAsync<InvalidOperationException>(() => refresh.SaveAsync(changes, default));
        Assert.Equal("ladder_schedule_conflict", conflict.Message);
        await fixture.Store.RecordRefreshAsync(old, Now, Now.AddMinutes(5), "success", 1, 0, default);
        Assert.Equal(current, await fixture.Store.ReadScheduleAsync(default));
    }
}
