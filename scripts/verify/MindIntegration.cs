using System.Diagnostics;
using System.Text.Json;
using MistyBerry.Crypto;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using MistyBerry.Packager;
using MistyBerry.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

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
        await InstallMindPairAsync("mistyberry-board");
        var snapshot = await SendJsonAsync("system/ai/routing");
        var policy = new AiCandidatePolicy("mistyberry-mind", snapshot.GetProperty("accountId").GetString()!,
            "decision", "card-order", ["decision/local/local.exact/1"], "order", false, 0, true, 0);
        const string body = """{"text":"代码和白板","inputModality":"text","brainCoreOverride":"offline","speakReply":false}""";
        var saved = await PutRouteAsync(policy);
        var sorted = await SendJsonAsync("apps/mistyberry-mind/turns", body);
        var cards = sorted.GetProperty("assistantTurn").GetProperty("screenCards");
        Assert.Equal("diff", cards[0].GetProperty("cardType").GetString());
        Assert.Equal("board", cards[1].GetProperty("cardType").GetString());
        await PutRouteAsync(saved with { Enabled = false });
        var original = await SendJsonAsync("apps/mistyberry-mind/turns", body);
        Assert.Equal("board", original.GetProperty("assistantTurn").GetProperty("screenCards")[0].GetProperty("cardType").GetString());
        var row = Assert.Single((await SendJsonAsync("system/ai/routing/usage")).EnumerateArray());
        Assert.Equal("app:mistyberry-mind", row.GetProperty("app").GetString());
        Assert.Equal("0", row.GetProperty("cost").GetString());
        Assert.Equal("success", row.GetProperty("status").GetString());
        await PutRouteAsync(policy with { Capability = "rerank", Channels = ["rerank/local/local.lexical/1"] });
        var reordered = await SendJsonAsync("apps/mistyberry-mind/turns", body);
        Assert.Equal("diff", reordered.GetProperty("assistantTurn").GetProperty("screenCards")[0].GetProperty("cardType").GetString());
        var question = reordered.GetProperty("userTurn");
        var continuation = $$"""{"text":"代码和白板","inputModality":"text","brainCoreOverride":"offline","resumeTurnId":"{{question.GetProperty("turnId").GetString()}}","conversationId":"{{question.GetProperty("conversationId").GetString()}}"}""";
        var resumed = await SendJsonAsync("apps/mistyberry-mind/turns", continuation);
        Assert.Empty(resumed.GetProperty("assistantTurn").GetProperty("screenCards").EnumerateArray());
        using var duplicate = await SendRawAsync("apps/mistyberry-mind/turns", continuation, 409);
        var log = await SendJsonAsync("apps/mistyberry-mind/operations");
        Assert.Equal("resume/offline", log.GetProperty("turns")[0].GetProperty("route").GetString());
        var rank = Assert.Single((await SendJsonAsync("system/ai/routing/usage?capability=rerank")).EnumerateArray());
        Assert.Equal("local.lexical", rank.GetProperty("model").GetString());
        Assert.Equal("0", rank.GetProperty("cost").GetString());
    }

    /// <summary>
    /// 在禁网签名应用中检查项目偏好, 来源版本, 真实本地重排账单和缺少工具时的停用
    /// </summary>
    /// <returns>跨进程记忆与退回核验任务</returns>
    [Fact]
    public async Task NativeMindRoundTripMemory()
    {
        var cpu = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MISTYBERRY_DECISION_STAGE"));
        if (cpu)
        {
            StageDecisionModels();
        }
        await InstallMindPairAsync("mistyberry-board");
        const string mind = "apps/mistyberry-mind/";
        var account = (await SendJsonAsync("system/ai/routing")).GetProperty("accountId").GetString()!;
        if (cpu)
        {
            await PutRouteAsync(new AiCandidatePolicy("mistyberry-mind", account, "decision", "preference-scope",
                ["decision/local/local.scope-zh/2"], "order", false, 0, true, 0));
        }
        await SendJsonAsync(mind + "turns", """{"text":"谢谢","brainCoreOverride":"offline"}""");
        await SendJsonAsync(mind + "turns", """{"text":"这次用英文","brainCoreOverride":"offline"}""");
        Assert.Empty((await SendJsonAsync(mind + "memories")).EnumerateArray());
        await SendJsonAsync(mind + "turns", """{"text":"今后本项目用中文","projectId":"alpha","brainCoreOverride":"offline"}""");
        var pending = Assert.Single((await SendJsonAsync(mind + "memories")).EnumerateArray());
        Assert.Equal("pending", pending.GetProperty("status").GetString());
        if (cpu)
        {
            var choice = Assert.Single((await SendJsonAsync("system/ai/routing/usage?capability=decision")).EnumerateArray());
            Assert.Equal("local.scope-zh", choice.GetProperty("model").GetString());
            if (Environment.GetEnvironmentVariable("MISTYBERRY_MIND_EXPECT_CPU_DENIED") == "1")
            {
                // 外层禁止再开命名空间时单独验证失败路径, 不把取消视为成功分类。
                Assert.Equal("cancelled", choice.GetProperty("status").GetString());
                Assert.Equal("ai_cpu_worker_failed", choice.GetProperty("error").GetString());
            }
            else
            {
                Assert.Equal("success", choice.GetProperty("status").GetString());
            }
            Assert.Equal("0", choice.GetProperty("cost").GetString());
        }
        var id = pending.GetProperty("memoryId").GetString();
        var confirm = $$"""
            {"memoryId":"{{id}}","expectedVersion":1,"action":"confirm","kind":"preference","title":"语言偏好","content":"今后本项目用中文","projectId":"alpha"}
            """;
        await SendJsonAsync(mind + "memories", confirm, 201);
        using var stale = await SendRawAsync(mind + "memories", confirm, 409);
        await SendJsonAsync(mind + "turns", """{"text":"记住：语言偏好=英文","projectId":"beta","brainCoreOverride":"offline"}""");
        await SendJsonAsync(mind + "turns", """{"text":"记住：语言文档=需求说明里的附件目录与排版规则由负责人统一维护并复审","projectId":"alpha","brainCoreOverride":"offline"}""");
        await SendJsonAsync(mind + "memories",
            """{"title":"语言草稿","content":"不可见","kind":"fact","sensitivity":"local_only","projectId":"alpha"}""", 201);
        const string query = """{"text":"回忆：语言","projectId":"alpha","brainCoreOverride":"offline"}""";
        var baseline = (await SendJsonAsync(mind + "turns", query)).GetProperty("assistantTurn").GetProperty("content").GetString()!;
        Assert.StartsWith("语言文档", baseline);
        Assert.DoesNotContain("英文", baseline);
        Assert.DoesNotContain("不可见", baseline);
        await PutRouteAsync(new AiCandidatePolicy("mistyberry-mind", account, "rerank", "memory-recall",
            ["rerank/local/local.lexical/1"], "order", false, 0, true, 0));
        var answer = (await SendJsonAsync(mind + "turns", query)).GetProperty("assistantTurn").GetProperty("content").GetString()!;
        Assert.StartsWith("语言偏好", answer);
        Assert.Contains("用中文", answer);
        Assert.Contains("需求说明", answer);
        Assert.DoesNotContain("不可见", answer);
        Assert.DoesNotContain("英文", answer);
        var rank = Assert.Single((await SendJsonAsync("system/ai/routing/usage?capability=rerank")).EnumerateArray());
        Assert.Equal("local.lexical", rank.GetProperty("model").GetString());
        Assert.Equal("success", rank.GetProperty("status").GetString());
        Assert.Equal("0", rank.GetProperty("cost").GetString());
        await SendJsonAsync(mind + "turns", """{"text":"纠正：语言偏好=日文","projectId":"alpha","brainCoreOverride":"offline"}""");
        var updated = (await SendJsonAsync(mind + "turns", query)).GetProperty("assistantTurn").GetProperty("content").GetString()!;
        Assert.Contains("日文", updated);
        Assert.DoesNotContain("用中文", updated);
        await SendJsonAsync(mind + "turns", """{"text":"忘掉：语言偏好","projectId":"alpha","brainCoreOverride":"offline"}""");
        var after = (await SendJsonAsync(mind + "turns", query)).GetProperty("assistantTurn").GetProperty("content").GetString()!;
        Assert.DoesNotContain("日文", after);
        Assert.Contains("需求说明", after);

        // 未安装 Agent 时只保存手动计划, 不能给流程计功或启用复用。
        using var draft = await SendRawAsync(mind + "plans",
            """{"action":"draft","workspace":"alpha","goal":"检查依赖","engine":"codex"}""", 204);
        var operations = await SendJsonAsync(mind + "operations");
        Assert.Empty(operations.GetProperty("procedures").EnumerateArray());
        var plan = Assert.Single(operations.GetProperty("plans").EnumerateArray());
        Assert.NotEqual("reuse", plan.GetProperty("path").GetString());
        Assert.Equal("ready", plan.GetProperty("stage").GetString());
        using var invalid = await SendRawAsync(mind + "plans", """{"action":"enable","procedureId":"unknown","version":1}""", 409);
    }

    /// <summary>
    /// 验证签名主脑和 Agent 通过真实工具票据与 CLI 流取得四份独立回执, 前三轮不复用
    /// </summary>
    /// <returns>只读流程跨进程验收任务</returns>
    [Fact]
    public async Task NativeMindRoundTripProcedure()
    {
        await InstallMindPairAsync("mistyberry-agent");
        const string mind = "apps/mistyberry-mind/";
        var core = _app!.Services.GetRequiredService<SqliteDatabase>();
        var ops = _app.Services.GetRequiredKeyedService<SqliteDatabase>("Ops");
        var engine = _app.Services.GetRequiredService<AiCliService>();
        var workspace = Directory.CreateDirectory(Path.Combine(_tempDir, "repository")).FullName;
        var cli = Path.Combine(_tempDir, "fixture-cli");
        await File.WriteAllTextAsync(cli, """
            #!/usr/bin/python3
            import json, sys, pathlib
            if '--version' in sys.argv:
                print('codex 0.1-fixture')
                sys.exit(0)
            for line in sys.stdin:
                msg = json.loads(line)
                if 'id' not in msg:
                    continue
                method = msg.get('method')
                result = {}
                if method == 'thread/start':
                    result = {'thread': {'id': 'fixture-thread'}}
                if method == 'turn/start':
                    revision = pathlib.Path(__file__).with_name('revision').read_text()
                    print(json.dumps({'jsonrpc': '2.0', 'method': 'item/agentMessage/delta', 'params': {'delta': revision}}), flush=True)
                    print(json.dumps({'jsonrpc': '2.0', 'method': 'turn/completed', 'params': {'turn': {'status':'completed', 'usage': {'costUsd':'0.0123'}}}}), flush=True)
                    result = {'turnId': 'fixture-turn'}
                print(json.dumps({'jsonrpc':'2.0', 'id':msg['id'], 'result':result}), flush=True)
            """);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(cli, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }
        var uid = (long)LinuxPeerCredentials.GetCurrentEffectiveUid();
        var account = await core.QueryScalarInt64Async("SELECT id FROM accounts WHERE username='admin';");
        await core.ExecuteWriteAsync("UPDATE accounts SET linux_uid=$uid WHERE username='admin';",
            p => p.AddWithValue("$uid", uid));
        await ops.ExecuteWriteAsync("""
            INSERT INTO sdk_workspaces(id,name,root_path,owner_account_id,linux_uid,created_at_ms,updated_at_ms)
            VALUES('ws-mind','Test',$root,$owner,$uid,1,1);
            """, p =>
        {
            p.AddWithValue("$owner", account);
            p.AddWithValue("$uid", uid);
            p.AddWithValue("$root", workspace);
        });
        await engine.UpdateConfigItemsAsync([new("agy", "Disabled", false, null, 1),
            new("codex", "Fixture", true, cli, 1)], CancellationToken.None);
        using var active = await SendRawAsync("desktop/presence", """{"state":"active","idleSeconds":0,"windowFocused":true}""", 204);
        var tasks = new HashSet<string>();
        foreach (var expected in new[] { "manual", "manual", "compare", "reuse" })
        {
            var sample = $"fresh-{tasks.Count + 1}";
            await File.WriteAllTextAsync(Path.Combine(_tempDir, "revision"), sample);
            using var draft = await SendRawAsync(mind + "plans",
                """{"action":"draft","goal":"检查依赖","workspace":"ws-mind","engine":"codex"}""", 204);
            var plan = (await SendJsonAsync(mind + "operations")).GetProperty("plans")[0];
            Assert.True(plan.GetProperty("path").GetString() == expected, plan.ToString());
            var next = await AdvanceMindPlanAsync(plan, "send");
            for (var i = 0; i < 10 && next.GetProperty("stage").GetString() == "tracking"; i++)
            {
                await Task.Delay(100);
                next = await AdvanceMindPlanAsync(next, "check");
            }
            Assert.True(next.GetProperty("stage").GetString() == "review", next.ToString());
            Assert.True(tasks.Add(next.GetProperty("task").GetString()!));
            Assert.Contains(sample, next.GetProperty("summary").GetString());
            var approved = await AdvanceMindPlanAsync(next, "approve");
            var delivery = await AdvanceMindPlanAsync(approved, "compare");
            Assert.Equal("unchanged", delivery.GetProperty("comparison").GetString());
            var operations = await SendJsonAsync(mind + "operations");
            var usage = operations.GetProperty("reviews")[0];
            Assert.Equal("0.0123", usage.GetProperty("cost").GetString());
            Assert.True(usage.GetProperty("tokens").GetInt32() > 0);
            var flow = Assert.Single(operations.GetProperty("procedures").EnumerateArray());
            Assert.Equal(tasks.Count, flow.GetProperty("successes").GetInt32());
            if (expected == "compare")
            {
                Assert.Equal("eligible", flow.GetProperty("stage").GetString());
                using var enabled = await SendRawAsync(mind + "plans",
                    $$"""{"action":"enable","procedureId":"{{flow.GetProperty("id").GetString()}}","version":1}""", 204);
            }
            if (expected == "reuse")
            {
                await File.WriteAllTextAsync(Path.Combine(workspace, "unexpected.txt"), "post-delivery");
                var changed = await AdvanceMindPlanAsync(delivery, "compare");
                Assert.Equal("changed", changed.GetProperty("comparison").GetString());
                File.Delete(Path.Combine(workspace, "unexpected.txt"));
                Assert.Equal(1, flow.GetProperty("uses").GetInt32());
                Assert.Equal(3, operations.GetProperty("procedureMetrics").GetArrayLength());
            }
        }

        // 在新一轮的派工与领取之间模拟工作区变化, 旧的成功证据不能覆盖这次校验失败。
        using var drift = await SendRawAsync(mind + "plans",
            """{"action":"draft","goal":"检查依赖","workspace":"ws-mind","engine":"codex"}""", 204);
        var current = (await SendJsonAsync(mind + "operations")).GetProperty("plans")[0];
        Assert.Equal("reuse", current.GetProperty("path").GetString());
        current = await AdvanceMindPlanAsync(current, "send");
        await File.WriteAllTextAsync(Path.Combine(workspace, "unexpected.txt"), "changed");
        for (var i = 0; i < 10 && current.GetProperty("stage").GetString() == "tracking"; i++)
        {
            await Task.Delay(100);
            current = await AdvanceMindPlanAsync(current, "check");
        }
        Assert.Equal("failed", current.GetProperty("stage").GetString());
        Assert.Equal("", current.GetProperty("summary").GetString());
        var paused = (await SendJsonAsync(mind + "operations")).GetProperty("procedures")[0];
        Assert.Equal("paused", paused.GetProperty("stage").GetString());
        Assert.Equal(4, paused.GetProperty("successes").GetInt32());
        Assert.Equal(1, paused.GetProperty("failures").GetInt32());
    }

    /// <summary>
    /// 仅凭当前计划操作号推进一次前台只读操作, 再读实际状态
    /// </summary>
    /// <param name="plan">上次读取的草稿或派工状态</param>
    /// <param name="action">本次人工批准的动作</param>
    /// <returns>原计划在操作后的状态</returns>
    private async Task<JsonElement> AdvanceMindPlanAsync(JsonElement plan, string action)
    {
        var id = plan.GetProperty("id").GetString();
        using var response = await SendRawAsync("apps/mistyberry-mind/plans",
            $$"""{"action":"{{action}}","planId":"{{id}}","operation":"{{plan.GetProperty("operation").GetString()}}"}""", 204);
        var plans = (await SendJsonAsync("apps/mistyberry-mind/operations")).GetProperty("plans");
        return Assert.Single(plans.EnumerateArray(), p => p.GetProperty("id").GetString() == id);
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
        await InstallMindPairAsync("mistyberry-board");
        const string delegation = "governance/delegations/mistyberry-mind";
        const string mind = "apps/mistyberry-mind/";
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
        var session = await supervisor.EnsureRunningAsync("mistyberry-mind");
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
        Assert.NotEqual(session.Pid, supervisor.GetSessionSnapshot("mistyberry-mind")?.Pid);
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
    /// 通过签名应用确认受托本地判断, 任务预算, 真实队列和显式关闭
    /// </summary>
    /// <returns>提醒判断的跨进程回归任务</returns>
    [Fact]
    public async Task NativeMindRoundTripWake()
    {
        await InstallMindPairAsync("mistyberry-board");
        const string mind = "apps/mistyberry-mind/";
        await SendJsonAsync("governance/delegations/mistyberry-mind", """{"scopes":["mind.soma.digest"],"ttlDays":1}""", method: "PUT");
        using var enable = await SendRawAsync(mind + "plans", """{"action":"enableWake"}""", 204);
        var info = await SendJsonAsync(mind + "operations");
        var scope = "task:mistyberry-mind:" + info.GetProperty("wakeTask").GetString();
        var account = (await SendJsonAsync("system/ai/routing")).GetProperty("accountId").GetString()!;
        await PutRouteAsync(new AiCandidatePolicy("mistyberry-mind", account, "decision", "soma-wake",
            ["decision/local/local.wake/1"], "order", false, 0, true, 0, AllowTasks: true));
        using var budget = await SendRawAsync("system/ai/budgets",
            $$"""{"scopeKey":"{{scope}}","dailyLimitUsd":"1","maxOutputTokens":256,"maxConcurrency":1,"updatedAtMs":0}""", 204, "PUT");
        var bus = _app!.Services.GetRequiredService<KernelEventBus>();
        var session = await _app.Services.GetRequiredService<AppProcessSupervisor>().EnsureRunningAsync("mistyberry-mind");
        await using var db = new SqliteDatabase(Path.Combine(session.DataDirectory, "mind.db"), readOnly: true);
        await bus.PublishInternalAsync("kernel", "os.sources.changed", """{"action":"granted"}""");
        var id = await bus.PublishInternalAsync("kernel", "os.sources.changed", """{"action":"granted"}""");
        await WaitForMindAsync(db, $"SELECT count(*) FROM mind_delivery WHERE event_id={id} AND status='pending'");
        var usage = Assert.Single((await SendJsonAsync("system/ai/routing/usage?capability=decision")).EnumerateArray());
        Assert.Equal("local.wake", usage.GetProperty("model").GetString());
        Assert.Equal("success", usage.GetProperty("status").GetString());
        Assert.Equal("0", usage.GetProperty("cost").GetString());
        using var disable = await SendRawAsync(mind + "plans", """{"action":"disableWake"}""", 204);
        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_accounts WHERE wake_task IS NOT NULL"));
    }

    /// <summary>
    /// 通过测试供应商验证离线转接口续接与研发排障布局, 不访问外网
    /// </summary>
    /// <returns>渠道切换的端到端验证任务</returns>
    [Fact]
    public async Task NativeMindRoundTripApi()
    {
        await InstallMindPairAsync("mistyberry-board");
        var provider = await SendJsonAsync("system/ai/providers",
            """{"name":"demo","protocol":"openai-compatible","baseUrl":"mock://local","secretKeyRef":"apikey","enabled":true}""", 201);
        await SendJsonAsync("system/ai/models", $$"""
            {"providerId":"{{provider.GetProperty("id").GetString()}}","logicalName":"demo","upstreamModel":"actual",
             "inputPricePer1M":"0","outputPricePer1M":"0","isDefault":true,"enabled":true}
            """, 201);
        const string path = "apps/mistyberry-mind/turns";
        var first = await SendJsonAsync(path, """{"text":"研发验收和排障","brainCoreOverride":"offline"}""");
        var cards = first.GetProperty("assistantTurn").GetProperty("screenCards");
        Assert.Contains("mistyberry-apiman", cards[0].GetProperty("choreographyJson").GetString(), StringComparison.Ordinal);
        Assert.Contains("host-logs", cards[1].GetProperty("choreographyJson").GetString(), StringComparison.Ordinal);
        Assert.Contains("open-service-logs", cards[1].GetProperty("choreographyJson").GetString(), StringComparison.Ordinal);
        Assert.Contains("/var/log", cards[1].GetProperty("choreographyJson").GetString(), StringComparison.Ordinal);
        var question = first.GetProperty("userTurn");
        var result = await SendJsonAsync(path, $$"""
            {"text":"研发验收和排障","brainCoreOverride":"api","resumeTurnId":"{{question.GetProperty("turnId").GetString()}}",
             "conversationId":"{{question.GetProperty("conversationId").GetString()}}"}
            """);
        var turn = result.GetProperty("assistantTurn");
        Assert.Equal("api:demo", turn.GetProperty("brainCoreUsed").GetString());
        Assert.Empty(turn.GetProperty("screenCards").EnumerateArray());
        var preview = await SendJsonAsync(path, """{"text":"研发验收 预览 5173","brainCoreOverride":"offline"}""");
        var layout = preview.GetProperty("assistantTurn").GetProperty("screenCards")[0].GetProperty("choreographyJson").GetString();
        Assert.Contains("preview-port", layout, StringComparison.Ordinal);
        Assert.Contains("5173", layout, StringComparison.Ordinal);
        const string growth = "apps/mistyberry-mind/growth";
        var dashboard = await SendJsonAsync(growth);
        var rating = $$"""
            {"action":"rate","confirmed":true,"revision":{{dashboard.GetProperty("revision").GetInt64()}},
             "target":"reply","id":"{{turn.GetProperty("turnId").GetString()}}","choice":"useful"}
            """;
        using var rated = await SendRawAsync(growth, rating, 204);
        using var duplicate = await SendRawAsync(growth, rating, 409);
        var after = await SendJsonAsync(growth);
        Assert.Single(after.GetProperty("drift").EnumerateArray());
        Assert.Contains(after.GetProperty("receipts").EnumerateArray(), item =>
            item.GetProperty("engine").GetString() == "api:demo" && item.GetProperty("rating").GetString() == "useful");
    }

    /// <summary>
    /// 验证原生主脑限定模型调用, 清单导出, 隔离候选两次安装与确认回退
    /// </summary>
    /// <returns>工作台的签名安装验收任务</returns>
    [Fact]
    public async Task NativeMindRoundTripWorkshop()
    {
        await InstallMindPairAsync("mistyberry-board");
        const string desk = "apps/mistyberry-mind/workshop";
        await SendJsonAsync("governance/delegations/mistyberry-mind", """{"scopes":["mind.soma.digest"],"ttlDays":1}""", method: "PUT");
        var provider = await SendJsonAsync("system/ai/providers",
            """{"name":"quorum","protocol":"openai-compatible","baseUrl":"mock://local","secretKeyRef":"apikey","enabled":true}""", 201);
        foreach (var channel in new[] { "one", "two" })
        {
            await SendJsonAsync("system/ai/models", $$"""
                {"providerId":"{{provider.GetProperty("id").GetString()}}","logicalName":"{{channel}}","upstreamModel":"{{channel}}",
                 "inputPricePer1M":"0","outputPricePer1M":"0","isDefault":{{(channel == "one" ? "true" : "false")}},"enabled":true}
                """, 201);
        }
        var review = await SendJsonAsync(desk, """
            {"action":"review","confirmed":true,"question":"检查范围","models":["one","two"],"evidence":["合成记录"]}
            """);
        Assert.Equal("quorum", review.GetProperty("mode").GetString());
        Assert.Equal(2, review.GetProperty("rows").GetArrayLength());
        var memory = await SendJsonAsync("apps/mistyberry-mind/memories", """
            {"kind":"fact","title":"资料","content":"合成样本","purpose":"chat","sensitivity":"normal","projectId":"工作"}
            """, 201);
        var selection = $$"""
            {"action":"export","confirmed":true,"mode":"archive","projectId":"工作",
             "entries":[{"id":"{{memory.GetProperty("memoryId").GetString()}}","version":1}]}
            """;
        var exported = await SendJsonAsync(desk, selection);
        Assert.Equal("资料\n合成样本", exported.GetProperty("entries")[0].GetProperty("text").GetString());
        var queued = await SendJsonAsync(desk, selection.Replace("export", "drill", StringComparison.Ordinal));
        Assert.Equal("waiting", queued.GetProperty("state").GetString());
        using var idle = await SendRawAsync("desktop/presence", """{"state":"idle","idleSeconds":120,"windowFocused":false}""", 204);
        var supervisor = _app!.Services.GetRequiredService<AppProcessSupervisor>();
        var session = await supervisor.EnsureRunningAsync("mistyberry-mind");
        await using var db = new SqliteDatabase(Path.Combine(session.DataDirectory, "mind.db"), readOnly: true);
        await WaitForMindAsync(db, "SELECT count(*) FROM mind_drill WHERE state='passed' AND backup IS NULL");
        Assert.Equal("passed", (await SendJsonAsync(desk)).GetProperty("state").GetString());
        await SendJsonAsync(desk, """{"action":"cancel","confirmed":true}""");

        var (pub, key) = PackageSigner.GenerateKeyPair();
        await SendJsonAsync("system/apps/publishers", JsonSerializer.Serialize(
            new TrustPublisherInput("Workshop test", pub), KernelJsonContext.Default.TrustPublisherInput), 201);
        var baseline = "";
        foreach (var patch in new[] { 0, 1 })
        {
            var candidate = await SendJsonAsync(desk, $$"""
                {"action":"candidate","confirmed":true,"kind":"checklist","patch":{{patch}},"request":"验证清单\n<input>\n检查状态"}
                """);
            var stage = Directory.CreateDirectory(Path.Combine(_tempDir, "micro-" + patch)).FullName;
            Directory.CreateDirectory(Path.Combine(stage, "web"));
            var files = candidate.GetProperty("files");
            Assert.Equal(4, files.EnumerateObject().Count());
            foreach (var path in new[] { "manifest.json", "web/app.css", "web/app.js", "web/index.html" })
            {
                var text = files.GetProperty(path).GetString()!;
                if (Environment.GetEnvironmentVariable("MISTYBERRY_MIND_VERIFIED_CANDIDATES") is { Length: > 0 } verified)
                {
                    Assert.Equal(await File.ReadAllTextAsync(Path.Combine(verified, "candidate-" + patch, path)), text);
                }
                await File.WriteAllTextAsync(Path.Combine(stage, path), text);
            }
            using var archive = new MemoryStream();
            MbpkgArchiveBuilder.PackDirectory(stage, archive, key, pub);
            var package = $$"""
                {"fileName":"mind-checklist.mbpkg","contentBase64":"{{Convert.ToBase64String(archive.ToArray())}}","grantedCapabilities":[],"allowDowngrade":false}
                """;
            var installed = await SendJsonAsync("system/apps/install", package, 201);
            Assert.Equal("1.0." + patch, installed.GetProperty("activeVersion").GetString());
            if (patch == 0)
            {
                baseline = package;
            }
        }
        using var rejected = await SendRawAsync("system/apps/install", baseline, 409);
        var rollback = await SendJsonAsync("system/apps/install", baseline.Replace(":false}", ":true}", StringComparison.Ordinal), 201);
        Assert.Equal("1.0.0", rollback.GetProperty("activeVersion").GetString());
    }

    /// <summary>
    /// 通过真实相册工具签出短期引用, 在隔离图库核对一次性兑换及重放拒绝
    /// </summary>
    /// <returns>相册与主脑的隔离交付任务</returns>
    [Fact]
    public async Task NativeMindRoundTripPhotoReference()
    {
        await InstallMindPairAsync("mistyberry-photos");
        var core = _app!.Services.GetRequiredService<SqliteDatabase>();
        var root = Directory.CreateDirectory(Path.Combine(_tempDir, "album")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(root, "山.png"), Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        // 隔离测试命名空间中该账号的主目录是临时文件系统, 仅授权测试图片所在目录。
        await core.ExecuteWriteAsync("""
            UPDATE accounts SET linux_uid=54999 WHERE username='admin';
            INSERT INTO source_grants(id,account_id,linux_uid,app_id,root,expires_at_ms)
            SELECT '123456789012345678901234567890ab',id,linux_uid,'mistyberry-photos',$root,9999999999999
            FROM accounts WHERE username='admin';
            """, p => p.AddWithValue("$root", root));
        var supervisor = _app.Services.GetRequiredService<AppProcessSupervisor>();
        var session = await supervisor.EnsureRunningAsync("mistyberry-photos");
        await using var library = new SqliteDatabase(Path.Combine(session.DataDirectory, "photos.db"), readOnly: true);
        await WaitForMindAsync(library, "SELECT count(*) FROM visible_assets WHERE path='山.png' AND fingerprint IS NOT NULL");
        var result = await SendJsonAsync("apps/mistyberry-mind/turns",
            """{"text":"搜索山照片","inputModality":"text","brainCoreOverride":"offline","speakReply":false}""");
        var card = Assert.Single(result.GetProperty("assistantTurn").GetProperty("screenCards").EnumerateArray());
        Assert.True(card.TryGetProperty("targetReference", out var token) && Guid.TryParseExact(token.GetString(), "N", out _), card.ToString());
        Assert.Equal("open-results", card.GetProperty("targetIntent").GetString());
        var path = "apps/mistyberry-photos/results/" + token.GetString();
        var redeemed = await SendJsonAsync(path, "{}");
        Assert.Equal("mistyberry-mind", redeemed.GetProperty("caller").GetString());
        var item = Assert.Single(redeemed.GetProperty("items").EnumerateArray());
        Assert.Equal("123456789012345678901234567890ab", item.GetProperty("source").GetString());
        Assert.False(item.TryGetProperty("path", out _));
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
            new MistyBerry.HostBridge.TidalExecutionGate(telemetryOverride: () => (10, 40)));
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        await AiRuntimeFixture.InstallAsync(_app!.Services);
        var stage = Environment.GetEnvironmentVariable("MISTYBERRY_MIND_TEST_STAGE")!;
        var (pub, key) = PackageSigner.GenerateKeyPair();
        await SendJsonAsync("system/apps/publishers", JsonSerializer.Serialize(
            new TrustPublisherInput("Mind test", pub), KernelJsonContext.Default.TrustPublisherInput), 201);
        string[] packages = provider == "mistyberry-photos" ? ["local-files", provider, "mistyberry-mind"] : [provider, "mistyberry-mind"];
        foreach (var id in packages)
        {
            var source = Path.Combine(stage, id);
            using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(source, "manifest.json")));
            Assert.Equal(id, manifest.RootElement.GetProperty("id").GetString());
            var caps = manifest.RootElement.GetProperty("capabilities").GetRawText();
            using var archive = new MemoryStream();
            MbpkgArchiveBuilder.PackDirectory(source, archive, key, pub);
            await SendJsonAsync("system/apps/install",
                $$"""{"fileName":"{{id}}.mbpkg","contentBase64":"{{Convert.ToBase64String(archive.ToArray())}}","grantedCapabilities":{{caps}}}""", 201);
        }
    }

    /// <summary>
    /// 使用跨源一次票据接收真实流, 确认同一流不能重复提交
    /// </summary>
    /// <returns>流式交互验证任务</returns>
    private async Task VerifyMindStreamAsync()
    {
        const string mind = "apps/mistyberry-mind/";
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
