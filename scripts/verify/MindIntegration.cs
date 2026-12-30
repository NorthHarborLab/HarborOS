using System.Diagnostics;
using System.Text.Json;
using Harbor.Crypto;
using Harbor.Kernel.Contracts;
using Harbor.Kernel.Packages;
using Harbor.Packager;
using Harbor.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Harbor.Kernel.Tests;

/// <summary>
/// 在临时内核和签名安装的原生应用之间核对主脑只读事件与桌面回执
/// </summary>
public sealed partial class M3PackageRuntimeTests
{
    /// <summary>
    /// 验证签名主脑通过在途身份对已生成的只读卡片排序, 停用策略后保持原顺序
    /// </summary>
    /// <returns>跨进程路由和计费核验任务</returns>
    [Fact]
    public async Task NativeMindRoundTripCandidatePolicy()
    {
        await InstallMindPairAsync("harbor-board");
        var snapshot = await SendJsonAsync("system/ai/routing");
        var policy = new AiCandidatePolicy("harbor-mind", snapshot.GetProperty("accountId").GetString()!,
            "decision", "card-order", ["decision/local/local.exact/1"], "order", false, 0, true, 0);
        const string body = """{"text":"代码和白板","inputModality":"text","brainCoreOverride":"offline","speakReply":false}""";
        var saved = await PutRouteAsync(policy);
        var sorted = await SendJsonAsync("apps/harbor-mind/turns", body);
        var cards = sorted.GetProperty("assistantTurn").GetProperty("screenCards");
        Assert.Equal("diff", cards[0].GetProperty("cardType").GetString());
        Assert.Equal("board", cards[1].GetProperty("cardType").GetString());
        await PutRouteAsync(saved with { Enabled = false });
        var original = await SendJsonAsync("apps/harbor-mind/turns", body);
        Assert.Equal("board", original.GetProperty("assistantTurn").GetProperty("screenCards")[0].GetProperty("cardType").GetString());
        var row = Assert.Single((await SendJsonAsync("system/ai/routing/usage")).EnumerateArray());
        Assert.Equal("app:harbor-mind", row.GetProperty("app").GetString());
        Assert.Equal("0", row.GetProperty("cost").GetString());
        Assert.Equal("success", row.GetProperty("status").GetString());
    }

    /// <summary>
    /// 覆盖零模型对话, 真实白板工具, 关窗后台提议, 重启, 拒绝与撤权保留用户记忆
    /// </summary>
    /// <param name="accept">接受分支同时模拟内核保留窗口滚动</param>
    /// <returns>独立原生应用验收任务</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeMindRoundTrip(bool accept)
    {
        await InstallMindPairAsync("harbor-board");
        const string delegation = "governance/delegations/harbor-mind";
        const string mind = "apps/harbor-mind/";
        const string snapshot = "desktop/companion/snapshot";
        await SendJsonAsync(delegation, """{"scopes":["mind.soma.digest"],"ttlDays":1}""", method: "PUT");
        await SendJsonAsync(mind + "memories", """{"title":"test","kind":"fact","content":"owner"}""", 201);
        var turn = await SendJsonAsync(mind + "turns",
            """{"text":"白板","inputModality":"text","brainCoreOverride":"offline","speakReply":false}""");
        var reply = turn.GetProperty("assistantTurn");
        Assert.Equal("offline", reply.GetProperty("brainCoreUsed").GetString());
        var card = Assert.Single(reply.GetProperty("screenCards").EnumerateArray());
        Assert.True(card.TryGetProperty("targetReference", out var workspace) && !string.IsNullOrEmpty(workspace.GetString()), card.ToString());

        await VerifyMindStreamAsync();
        var bus = _app!.Services.GetRequiredService<KernelEventBus>();
        var supervisor = _app.Services.GetRequiredService<AppProcessSupervisor>();
        var session = await supervisor.EnsureRunningAsync("harbor-mind");
        await using var db = new SqliteDatabase(Path.Combine(session.DataDirectory, "mind.db"), readOnly: true);
        const string alert = """{"level":"critical","smartAlerts":1}""";
        var eventId = await bus.PublishInternalAsync("kernel", "os.health.storage", alert);
        await WaitForMindAsync(db, $"SELECT count(*) FROM mind_delivery WHERE event_id={eventId} AND status='pending'");
        var proposals = (await SendJsonAsync(snapshot)).GetProperty("proposals");
        var proposal = Assert.Single(proposals.EnumerateArray(), p => p.GetProperty("dedupeKey").GetString() == $"soma:{eventId}");
        var pid = proposal.GetProperty("proposalId").GetString();
        using var child = Process.GetProcessById(session.Pid);
        Assert.StartsWith(_tempDir, child.MainModule!.FileName, StringComparison.Ordinal);
        child.Kill();
        await child.WaitForExitAsync();
        var reconnect = (await SendJsonAsync(snapshot)).GetProperty("proposals");
        Assert.Equal(pid, Assert.Single(reconnect.EnumerateArray()).GetProperty("proposalId").GetString());
        var choice = accept ? "accept" : "reject";
        await SendJsonAsync($"desktop/companion/proposals/{pid}/decide", $$"""{"decision":"{{choice}}"}""");
        if (accept)
        {
            // 仅滚动测试内核的日志, 丢弃决定事件, 强制经 410 和快照找回接受回执
            await bus.PublishInternalAsync("kernel", "os.health.storage", """{"level":"ok"}""");
            var first = await bus.PublishInternalAsync("kernel", "os.health.storage", """{"level":"ok"}""");
            var ops = _app.Services.GetRequiredKeyedService<SqliteDatabase>("Ops");
            await ops.ExecuteInWriteTransactionAsync((tx, ct) => tx.ExecuteAsync("DELETE FROM os_event_log WHERE sequence < $first", p => p.AddWithValue("$first", first), ct));
            await WaitForMindAsync(db, $"SELECT count(*) FROM mind_delivery WHERE event_id={eventId} AND status='accepted'");
            await WaitForMindAsync(db, $"SELECT count(*) FROM mind_event_receipts WHERE event_id={first} AND outcome='ignored'");
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_tare_baselines"));
            return;
        }
        await WaitForMindAsync(db, $"SELECT count(*) FROM mind_delivery WHERE event_id={eventId} AND status='rejected'");
        Assert.NotEqual(session.Pid, supervisor.GetSessionSnapshot("harbor-mind")?.Pid);
        var repeated = await bus.PublishInternalAsync("kernel", "os.health.storage", alert);
        await WaitForMindAsync(db, $"SELECT count(*) FROM mind_event_receipts WHERE event_id={repeated} AND outcome='grounded_suppressed'");
        Assert.Empty((await SendJsonAsync(snapshot)).GetProperty("proposals").EnumerateArray());
        using var revoked = await SendRawAsync(delegation, status: 204, method: "DELETE");
        await WaitForMindAsync(db, "SELECT count(*) FROM mind_accounts WHERE lease_generation=-1");
        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_delivery"));
        var overview = await SendJsonAsync(mind + "overview");
        Assert.Equal("owner", Assert.Single(overview.GetProperty("memories").EnumerateArray()).GetProperty("content").GetString());
    }

    /// <summary>
    /// 通过真实相册工具签出短期引用, 在空图库核对一次性兑换及重放拒绝
    /// </summary>
    /// <returns>相册与主脑的隔离交付任务</returns>
    [Fact]
    public async Task NativeMindRoundTripPhotoReference()
    {
        await InstallMindPairAsync("harbor-photos");
        var stage = Environment.GetEnvironmentVariable("HARBOR_MIND_TEST_STAGE")!;
        var manifest = await File.ReadAllTextAsync(Path.Combine(stage, "local-files", "manifest.json"));
        var core = _app!.Services.GetRequiredService<SqliteDatabase>();
        // sources 的 media-result 由内核直接处理, 只登记系统服务契约, 不挂载任何用户目录
        await core.ExecuteWriteAsync("""
            INSERT INTO installed_apps(app_id,name,active_version,enabled,has_backend,publisher_key_id,
                manifest_json,installed_at_ms,updated_at_ms)
            VALUES('local-files','Files',json_extract($m,'$.version'),1,1,'test',$m,1,1)
            ON CONFLICT(app_id) DO UPDATE SET manifest_json=$m,active_version=excluded.active_version,
                has_backend=1,enabled=1;
            """, p => p.AddWithValue("$m", manifest));
        var result = await SendJsonAsync("apps/harbor-mind/turns",
            """{"text":"搜索山照片","inputModality":"text","brainCoreOverride":"offline","speakReply":false}""");
        var card = Assert.Single(result.GetProperty("assistantTurn").GetProperty("screenCards").EnumerateArray());
        Assert.True(card.TryGetProperty("targetReference", out var token) && Guid.TryParseExact(token.GetString(), "N", out _), card.ToString());
        Assert.Equal("open-results", card.GetProperty("targetIntent").GetString());
        var path = "apps/harbor-photos/results/" + token.GetString();
        var redeemed = await SendJsonAsync(path, "{}");
        Assert.Equal("harbor-mind", redeemed.GetProperty("caller").GetString());
        Assert.Empty(redeemed.GetProperty("items").EnumerateArray());
        using var replay = await SendRawAsync(path, "{}", 404);
    }

    /// <summary>
    /// 在全新内核中创建临时发布者, 签名安装主脑和指定工具应用
    /// </summary>
    /// <param name="provider">主脑本轮调用的工具提供方</param>
    /// <returns>隔离环境安装任务</returns>
    private async Task InstallMindPairAsync(string provider)
    {
        // 固定宿主压力采样, 避免编译等外部负载混入本轮存储告警断言
        await StartKernelAsync(new FakeAptHostBridge(), tidalGate:
            new Harbor.HostBridge.TidalExecutionGate(telemetryOverride: () => (10, 40)));
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        var stage = Environment.GetEnvironmentVariable("HARBOR_MIND_TEST_STAGE")!;
        var (pub, key) = PackageSigner.GenerateKeyPair();
        await SendJsonAsync("system/apps/publishers", JsonSerializer.Serialize(
            new TrustPublisherInput("Mind test", pub), KernelJsonContext.Default.TrustPublisherInput), 201);
        foreach (var id in new[] { provider, "harbor-mind" })
        {
            var source = Path.Combine(stage, id);
            using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(source, "manifest.json")));
            Assert.Equal(id, manifest.RootElement.GetProperty("id").GetString());
            var caps = manifest.RootElement.GetProperty("capabilities").GetRawText();
            using var archive = new MemoryStream();
            HpkgArchiveBuilder.PackDirectory(source, archive, key, pub);
            await SendJsonAsync("system/apps/install",
                $$"""{"fileName":"{{id}}.hpkg","contentBase64":"{{Convert.ToBase64String(archive.ToArray())}}","grantedCapabilities":{{caps}}}""", 201);
        }
    }

    /// <summary>
    /// 使用跨源一次票据接收真实流, 确认同一流不能重复提交
    /// </summary>
    /// <returns>流式交互验证任务</returns>
    private async Task VerifyMindStreamAsync()
    {
        const string mind = "apps/harbor-mind/";
        var ticket = await SendJsonAsync(mind + "_stream-ticket", """{"path":"/turns/events"}""");
        using var open = new HttpRequestMessage(HttpMethod.Get, ticket.GetProperty("directUrl").GetString());
        open.Headers.Add("Origin", "http://192.168.1.232:82");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var response = await _client!.SendAsync(open, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(timeout.Token));
        Assert.Equal("event: ready", await reader.ReadLineAsync(timeout.Token));
        var line = await reader.ReadLineAsync(timeout.Token);
        Assert.StartsWith("data: ", line, StringComparison.Ordinal);
        using var data = JsonDocument.Parse(line![6..]);
        var path = mind + "turns/run/" + data.RootElement.GetProperty("streamId").GetString();
        const string input = """{"text":"白板","inputModality":"text","brainCoreOverride":"offline","speakReply":false}""";
        using var submitted = await SendRawAsync(path, input, 204);
        var frames = await reader.ReadToEndAsync(timeout.Token);
        Assert.Contains("board.workspaces.match", frames, StringComparison.Ordinal);
        Assert.Contains("\"phase\":\"running\"", frames, StringComparison.Ordinal);
        Assert.Contains("\"phase\":\"success\"", frames, StringComparison.Ordinal);
        Assert.Contains("event: done", frames, StringComparison.Ordinal);
        using var replay = await SendRawAsync(path, input, 404);
    }

    /// <summary>
    /// 只读核对常驻进程产出的持久回执, 等待期间不调用主脑以免意外唤醒
    /// </summary>
    /// <param name="db">临时主脑私库</param>
    /// <param name="sql">仅访问测试账号的断言查询</param>
    /// <returns>回执等待任务</returns>
    private static async Task WaitForMindAsync(SqliteDatabase db, string sql)
    {
        var elapsed = Stopwatch.StartNew();
        while (await db.QueryScalarInt64Async(sql) == 0)
        {
            Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(65), sql);
            await Task.Delay(500);
        }
    }
}
