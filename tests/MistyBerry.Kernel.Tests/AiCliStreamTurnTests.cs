using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证内核统一流式 CLI 会话端点的身份校验, 工作区鉴权, 分级预算门控, 协议归一化与取消强杀
/// </summary>
public sealed partial class AiCliStreamTurnTests : IAsyncLifetime
{
    /// <summary>
    /// 隔离测试根目录
    /// </summary>
    private readonly string _tempDir = Directory.CreateTempSubdirectory("mistyberry-ai-cli-stream-").FullName;

    /// <summary>
    /// 异步初始化测试夹具
    /// </summary>
    /// <returns>已完成任务</returns>
    public Task InitializeAsync() => Task.CompletedTask;

    /// <summary>
    /// 清理隔离测试临时目录
    /// </summary>
    /// <returns>异步清理任务</returns>
    public Task DisposeAsync()
    {
        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 端到端验证 /sdk/v1/ai/cli/turns/stream 的鉴权, 工作区校验, agy/codex 流式执行, 账本落库, 预算门控与取消强杀
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task UnifiedCliStreamEnforcesAuthWorkspaceBudgetAndNormalizesAgyAndCodexTurns()
    {
        var root = Path.Combine(_tempDir, "kernel");
        var workspaceDir = Path.Combine(_tempDir, "repo-owner");
        var otherWorkspaceDir = Path.Combine(_tempDir, "repo-other");
        var binDir = Path.Combine(_tempDir, "bin");
        var pidFile = Path.Combine(_tempDir, "cancel-target.pid");
        Directory.CreateDirectory(workspaceDir);
        Directory.CreateDirectory(otherWorkspaceDir);
        Directory.CreateDirectory(binDir);

        var fakeAgy = Path.Combine(binDir, "fake-agy.py");
        await File.WriteAllTextAsync(fakeAgy, $$$$$$"""
            #!/usr/bin/env python3
            import json, os, sys, time
            args = sys.argv[1:]
            if "--version" in args:
                print("agy 1.9.9-test")
                sys.exit(0)
            if args == ["usage", "--json"]:
                with open(__file__ + ".calls", "a") as f:
                    f.write("x")
                if os.path.exists(__file__ + ".transient"):
                    print("Error: timeout", file=sys.stderr)
                else:
                    print("Error: Eligibility check failed: Your current account is not eligible for Antigravity, "
                          "because it is not currently available in your location.", file=sys.stderr)
                sys.exit(1)
            assert "acp" in args and "--sandbox" in args
            selected_model = "gemini-default"
            sid = "agy-conv-42"
            def send(data):
                print(json.dumps({"jsonrpc":"2.0", **data}), flush=True)
            def update(kind, **fields):
                send({"method":"session/update","params":{"sessionId":sid,"update":{"sessionUpdate":kind, **fields}}})
            def session():
                return {"sessionId":sid, "configOptions":[
                    {"id":"model","currentValue":selected_model,"options":[{"value":"gemini-default"},{"value":"gemini-4-neon-high"}]},
                    {"id":"mode","currentValue":"default","options":[{"value":"plan"},{"value":"default"}]}]}
            for raw in sys.stdin:
                msg = json.loads(raw)
                method, req_id, params = msg.get("method"), msg.get("id"), msg.get("params") or {}
                if method == "initialize":
                    result = {"protocolVersion":1,"agentCapabilities":{"loadSession":True,"promptCapabilities":{"image":True},
                        "sessionCapabilities":{"list":{},"fork":{},"resume":{}}}}
                elif method == "session/list":
                    result = {"sessions":[{"sessionId":sid,"title":"ACP entry","cwd":os.getcwd()},
                        {"sessionId":"foreign","cwd":"/other"}]}
                elif method == "session/load":
                    update("user_message_chunk", content={"text":"first"})
                    update("agent_message_chunk", content={"text":"previous"})
                    result = session()
                elif method == "session/fork":
                    result = {"sessionId":"acp-fork"}
                elif method in ("session/new","session/resume"):
                    result = session()
                elif method == "session/set_config_option":
                    if params["configId"] == "model":
                        selected_model = params["value"]
                    result = session()
                elif method == "session/prompt":
                    prompt = params["prompt"][0]["text"]
                    assert params["sessionId"] == sid
                    if prompt == "hang":
                        with open({{{{{{JsonSerializer.Serialize(pidFile, MistyBerryAppSdkJsonContext.Default.String)}}}}}}, "w", encoding="utf-8") as f:
                            f.write(str(os.getpid()))
                        update("agent_message_chunk", content={"text":"holding"})
                        time.sleep(30)
                    if prompt == "cancel":
                        update("agent_message_chunk", content={"text":"waiting"})
                        notice = json.loads(next(sys.stdin))
                        assert notice["method"] == "session/cancel" and "id" not in notice
                        assert notice["params"] == {"sessionId":sid}
                        send({"id":req_id,"result":{"stopReason":"cancelled"}})
                        continue
                    if prompt == "image":
                        assert params["prompt"][1] == {"type":"image","mimeType":"image/png","data":"iVBORw0KGgo="}
                    if prompt in ("permission", "decline"):
                        send({"method":"session/request_permission","id":"permit","params":{"sessionId":sid,
                            "toolCall":{"toolCallId":"one","title":"touch README.md","kind":"edit"},
                            "options":[{"optionId":"always","kind":"allow_always"},{"optionId":"once","kind":"allow_once"},
                                       {"optionId":"no","kind":"reject_once"}]}})
                        decision = json.loads(next(sys.stdin))
                        expected = "once" if prompt == "permission" else "no"
                        assert decision["id"] == "permit"
                        assert decision["result"]["outcome"] == {"outcome":"selected","optionId":expected}
                    update("agent_thought_chunk", content={"text":"think-agy"})
                    update("tool_call", toolCallId="read", title="read_file", status="in_progress")
                    update("tool_call_update", toolCallId="read", title="read_file", status="completed")
                    draft = prompt == "fix-diff"
                    update("agent_message_chunk", content={"text": "  draft-agy:"+selected_model+":"+prompt+"  " if draft else "reply-agy:"+prompt})
                    result = {"stopReason":"end_turn", "usage":{"input_tokens":19 if draft else 11,"output_tokens":7 if draft else 17}}
                else:
                    raise ValueError(method)
                send({"id":req_id,"result":result})
            """);

        var engines = new[] { "opencode", "deepseek-harness", "cursor" };
        foreach (var name in engines)
        {
            var path = Path.Combine(binDir, name);
            await File.WriteAllTextAsync(path, """
                #!/usr/bin/env python3
                import sys, json, os
                engine = os.path.basename(__file__)
                if sys.argv[1:] == ["--version"]:
                    print(engine+" 1.0")
                    sys.exit(0)
                if sys.argv[1:] == ["status"] and engine == "cursor":
                    print("Not logged in" if os.path.exists(__file__+".logged-out") else "Logged in")
                    sys.exit(0)
                assert sys.argv[1:] == ["acp"]
                sid = "local-"+engine
                dsh = engine == "deepseek-harness"
                model = '["official","flash"]' if dsh else engine+"/next"
                logged = engine != "cursor"
                def send(**data):
                    print(json.dumps({"jsonrpc":"2.0", **data}), flush=True)
                def update(kind, **fields):
                    send(method="session/update",params={"sessionId":sid,"update":{"sessionUpdate":kind,**fields}})
                def options():
                    opts = [{"value":model,"name":"Native"}]
                    opt = [{"id":"model","category":"model","currentValue":"old","options":[{"group":"official","options":opts}] if dsh else opts}]
                    if not dsh:
                        opt += [{"id":"mode","currentValue":"plan","options":[{"value":"plan"},{"value":"agent" if engine=="cursor" else "build"}]}]
                    return opt
                for line in sys.stdin:
                    msg = json.loads(line)
                    args = msg["params"]
                    method = msg["method"]
                    if method == "initialize":
                        caps = {"list":{}}
                        if engine != "cursor":
                            caps["resume"] = {}
                        result = {"protocolVersion":1,"agentCapabilities":{"loadSession":not dsh,"sessionCapabilities":caps,
                            "promptCapabilities":{"image":not dsh}},"authMethods":[{"id":"cursor_login"}] if not logged else []}
                    elif method == "authenticate":
                        assert engine=="cursor" and args=={"methodId":"cursor_login"}
                        logged = True
                        result = {}
                    elif method == "session/list":
                        assert logged
                        result = {"sessions":[{"sessionId":sid,"cwd":os.getcwd()},{"sessionId":"other","cwd":"/foreign"}]}
                    elif method in ("session/new","session/load","session/resume"):
                        assert logged and args["cwd"]==os.getcwd()
                        if method != "session/new":
                            assert args["sessionId"]==sid and method==("session/load" if engine=="cursor" else "session/resume")
                        result = {"sessionId":sid, "configOptions":options()}
                        configured = set()
                    elif method=="session/set_config_option":
                        name = args["configId"]
                        assert args["value"]==(model if name=="model" else "agent" if engine=="cursor" else "build")
                        configured.add(name)
                        result = {}
                    elif method=="session/prompt":
                        assert configured==({"model"} if dsh else {"model","mode"})
                        prompt = args["prompt"][0]["text"]
                        if prompt=="stop":
                            update("agent_message_chunk",content={"text":"pending"})
                            cancel = json.loads(next(sys.stdin))
                            assert cancel["method"]=="session/cancel" and cancel["params"]["sessionId"]==sid
                            result = {"stopReason":"cancelled"}
                        else:
                            send(method="session/request_permission",id="approval",params={"sessionId":sid,
                                "toolCall":{"title":"edit sample","kind":"edit","toolCallId":"one"},
                                "options":[{"optionId":"ok","kind":"allow_once"}]})
                            decision=json.loads(next(sys.stdin))
                            assert decision["result"]["outcome"]=={"outcome":"selected","optionId":"ok"}
                            update("agent_message_chunk",content={"text":"ok-"+engine})
                            result = {"stopReason":"end_turn","usage":{"inputTokens":21,"outputTokens":13}}
                    else:
                        raise ValueError(method)
                    send(id=msg["id"],result=result)
                """);
        }

        var fakeCodex = Path.Combine(binDir, "fake-codex.py");
        await File.WriteAllTextAsync(fakeCodex, """
            #!/usr/bin/env python3
            import json, sys, os
            if "--version" in sys.argv[1:]:
                print("codex 0.99.0-test")
                sys.exit(0)
            thread_id = "codex-thread-7"
            for raw in sys.stdin:
                line = raw.strip()
                if not line:
                    continue
                msg = json.loads(line)
                method = msg.get("method", "")
                req_id = msg.get("id")
                params = msg.get("params") or {}
                if method == "initialize":
                    print(json.dumps({"jsonrpc": "2.0", "id": req_id, "result": {"ok": True}}), flush=True)
                elif method == "account/read":
                    print(json.dumps({"id":req_id,"result":{"account":{"type":"chatgpt","planType":"test"}}}), flush=True)
                elif method == "model/list":
                    print(json.dumps({"id":req_id,"result":{"data":[{"id":"test-model","displayName":"Test"}]}}), flush=True)
                elif method == "skills/list":
                    print(json.dumps({"id":req_id,"result":{"data":[{"skills":[{"name":"test-skill"}]}]}}), flush=True)
                elif method == "account/rateLimits/read":
                    window = {"primary":{"usedPercent":12,"windowDurationMins":10080}}
                    print(json.dumps({"id":req_id,"result":{"rateLimitsByLimitId":{"codex":window}}}), flush=True)
                elif method == "plugin/installed":
                    print(json.dumps({"id":req_id,"result":{"plugins":[{"id":"test-plugin","enabled":True}]}}), flush=True)
                elif method == "thread/list":
                    result = {"data":[{"id":"one", "cwd":os.getcwd(), "preview":"Local"},{"id":"other","cwd":"/other"}]}
                    print(json.dumps({"id":req_id, "result":result}),flush=True)
                elif method == "thread/read":
                    thread = {"id":params["threadId"], "cwd":os.getcwd() if params["threadId"] == "one" else "/other", "turns":[
                        {"id":"t1","items":[{"type":"agentMessage","text":"Visible"},{"type":"reasoning","text":"Hidden"}]}]}
                    print(json.dumps({"id":req_id, "result":{"thread":thread}}),flush=True)
                elif method == "mcpServerStatus/list":
                    server = {"name":"docs", "httpUrl":"hidden", "tools":{"lookup":{"description":"Find docs"}}}
                    print(json.dumps({"id":req_id, "result":{"data":[server]}}),flush=True)
                elif method == "thread/fork":
                    assert params["lastTurnId"] == "t1"
                    print(json.dumps({"id":req_id,"result":{"thread":{"id":"fork","cwd":os.getcwd(),"turns":[]}}}),flush=True)
                elif method in ("thread/archive", "thread/unarchive"):
                    print(json.dumps({"id":req_id,"result":{}}),flush=True)
                elif not method and req_id == "approve":
                    assert msg["result"]["decision"] == ("accept" if allow else "decline")
                    print(json.dumps({"method":"turn/completed","params":{"turn":{"id":"active","status":"completed"}}}),flush=True)
                elif method == "turn/steer":
                    assert params["expectedTurnId"] == "active" and params["input"][0]["text"] == "detail"
                    print(json.dumps({"id":req_id, "result":{"turnId":"active"}}),flush=True)
                elif method == "turn/interrupt":
                    assert params["turnId"] == "active"
                    print(json.dumps({"id":req_id, "result":{}}),flush=True)
                    print(json.dumps({"method":"turn/completed","params":{"turn":{"id":"active","status":"interrupted"}}}),flush=True)
                elif not method and req_id == "question":
                    assert msg["result"]["answers"]["choice"]["answers"] == ["A"]
                    print(json.dumps({"method":"item/commandExecution/outputDelta","params":{"itemId":"cmd","delta":"accepted"}}),flush=True)
                elif method == "thread/start":
                    print(json.dumps({"jsonrpc": "2.0", "id": req_id, "result": {"thread": {"id": thread_id}}}), flush=True)
                elif method == "thread/resume":
                    thread_id = params.get("threadId") or thread_id
                    print(json.dumps({"jsonrpc": "2.0", "id": req_id, "result": {"thread": {"id": thread_id}}}), flush=True)
                elif method == "turn/start":
                    text = params["input"][0]["text"]
                    if text == "review":
                        allow = params["approvalPolicy"] == "on-request"
                        print(json.dumps({"id":req_id,"result":{"turn":{"id":"active"}}}),flush=True)
                        print(json.dumps({"method":"item/commandExecution/requestApproval","id":"approve","params":{"command":"git status"}}),flush=True)
                        continue
                    if text == "interactive":
                        print(json.dumps({"id":req_id,"result":{"turn":{"id":"active"}}}),flush=True)
                        print(json.dumps({"method":"turn/started","params":{"turn":{"id":"active"}}}),flush=True)
                        print(json.dumps({"method":"item/tool/requestUserInput","id":"question","params":{"questions":[{"id":"choice","question":"Choose"}]}}),flush=True)
                        continue
                    print(json.dumps({"jsonrpc": "2.0", "method": "item/reasoning/textDelta", "params": {"delta": "think-codex"}}), flush=True)
                    print(json.dumps({"jsonrpc": "2.0", "method": "item/agentMessage/delta", "params": {"delta": "reply-codex:" + text + ":" + thread_id}}), flush=True)
                    print(json.dumps({"jsonrpc": "2.0", "method": "item/completed", "params": {"item": {"type": "commandExecution", "command": "git status"}}}), flush=True)
                    print(json.dumps({"jsonrpc": "2.0", "method": "thread/tokenUsage/updated", "params": {"tokenUsage": {"total": {"inputTokens": 23, "outputTokens": 31}}}}), flush=True)
                    print(json.dumps({"jsonrpc": "2.0", "method": "turn/completed", "params": {"turn": {"status": "completed"}}}), flush=True)
                    print(json.dumps({"jsonrpc": "2.0", "id": req_id, "result": {"turnId": "t1"}}), flush=True)
            """);

        if (OperatingSystem.IsLinux())
        {
            var execMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            File.SetUnixFileMode(fakeAgy, execMode);
            File.SetUnixFileMode(fakeCodex, execMode);
            foreach (var name in engines)
            {
                File.SetUnixFileMode(Path.Combine(binDir, name), execMode);
            }
        }

        var app = await KernelApplication.BuildInitializedAsync(
            [],
            opts =>
            {
                opts.DataDirectory = root;
                opts.HostAgentSocketPath = Path.Combine(root, "missing-agent.sock");
                opts.AutoSyncLinuxUsersOnStartup = false;
            },
            bindKestrelPorts: false,
            configureBuilder: b =>
            {
                b.WebHost.UseTestServer();
                b.Services.AddSingleton(_ => new HttpClient(new ChatProvider()));
            });

        try
        {
            await app.StartAsync();

            var coreDb = app.Services.GetRequiredService<SqliteDatabase>();
            var opsDb = app.Services.GetRequiredKeyedService<SqliteDatabase>("Ops");
            var aiDb = app.Services.GetRequiredKeyedService<SqliteDatabase>("Ai");
            var opts = app.Services.GetRequiredService<KernelOptions>();
            var supervisor = app.Services.GetRequiredService<AppProcessSupervisor>();
            var aiCli = app.Services.GetRequiredService<AiCliService>();
            var installer = app.Services.GetRequiredService<MbpkgPackageInstaller>();
            var kernelPid = Environment.ProcessId;
            await AiRuntimeFixture.InstallAsync(app.Services);
            var runtime = await supervisor.EnsureRunningAsync("ai-runtime");
            Assert.NotEqual(kernelPid, runtime.Pid);
            var nextVersion = AiRuntimeFixture.NextVersion(runtime.Version);
            using var upgrade = await AiRuntimeFixture.PackAsync(app.Services, nextVersion);

            var currentUid = LinuxPeerCredentials.GetCurrentEffectiveUid();
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await coreDb.ExecuteWriteAsync("""
                INSERT INTO accounts(id,username,display_name,password_hash,linux_uid,is_admin,created_at_ms,updated_at_ms)
                VALUES(301,'alice','Alice','none',$uid,0,$now,$now),
                      (302,'bob','Bob','none',$uid,0,$now,$now);
                """, p =>
            {
                p.AddWithValue("$uid", checked((long)currentUid));
                p.AddWithValue("$now", now);
            });

            await aiCli.UpdateConfigItemsAsync(
            [
                new AiCliEngineConfigItem("agy", "Fake Agy", true, fakeAgy, now),
                new AiCliEngineConfigItem("codex", "Fake Codex", true, fakeCodex, now),
            ], CancellationToken.None);

            await aiCli.UpdateConfigItemsAsync(engines.Select(name =>
                new AiCliEngineConfigItem(name, name, true, Path.Combine(binDir, name), now)).ToArray(), default);
            var logout = Path.Combine(binDir, "cursor.logged-out");
            await File.WriteAllTextAsync(logout, "");
            Assert.True((await aiCli.DiscoverEngineAsync(301, currentUid, false, "cursor", workspaceDir, true, default)).LoginRequired);
            File.Delete(logout);
            foreach (var name in engines)
            {
                var info = await aiCli.DiscoverEngineAsync(301, currentUid, false, name, workspaceDir, true, default);
                Assert.Equal(name, info.Engine);
                Assert.Equal("acp", info.Protocol);
                Assert.False(info.LoginRequired);
                Assert.Equal(name != "deepseek-harness", info.Modes.Contains("plan"));
                Assert.Contains("default", info.Modes);
                Assert.Equal(name != "deepseek-harness", Assert.Single(info.Models).InputModalities.Contains("image"));
                Assert.Empty(Assert.Single((await aiCli.QuotasAsync(301, currentUid, false, name, true, default)).Engines).Quotas);
            }

            var denied = Assert.Single((await aiCli.QuotasAsync(301, currentUid, false, "agy", false, default)).Engines);
            Assert.Equal(TimeSpan.FromMinutes(5), AiCliService.QuotaLifetime(denied));
            Assert.Equal(TimeSpan.FromSeconds(5), AiCliService.QuotaLifetime(denied with { Warnings = ["timeout"] }));
            Assert.Same(denied, AiCliService.SelectQuotaSnapshot(denied,
                denied with { Quotas = [new("weekly", 80, null)] }, DateTimeOffset.UtcNow));
            Assert.True(Assert.Single((await aiCli.QuotasAsync(301, currentUid, false, "agy", false, default)).Engines).FromCache);
            Assert.Equal("x", await File.ReadAllTextAsync(fakeAgy + ".calls"));
            await aiCli.QuotasAsync(301, currentUid, false, "agy", true, default);
            Assert.Equal("xx", await File.ReadAllTextAsync(fakeAgy + ".calls"));
            await File.WriteAllTextAsync(fakeAgy + ".transient", "");
            var transient = Assert.Single((await aiCli.QuotasAsync(301, currentUid, false, "agy", true, default)).Engines);
            Assert.Equal(TimeSpan.FromSeconds(5), AiCliService.QuotaLifetime(transient));
            Assert.Equal("xxxx", await File.ReadAllTextAsync(fakeAgy + ".calls"));

            var agyCatalog = await aiCli.DiscoverEngineAsync(301, currentUid, false, "agy", workspaceDir, true, default);
            Assert.Contains(agyCatalog.Models, model => model.Id == "gemini-default");
            Assert.Contains("image", agyCatalog.Models[0].InputModalities);
            Assert.Contains("resume", agyCatalog.SessionOperations!);
            var codexCatalog = await aiCli.DiscoverEngineAsync(301, currentUid, false, "codex", workspaceDir, true, default);
            Assert.Equal("test-model", Assert.Single(codexCatalog.Models).Id);
            Assert.Equal("test-skill", Assert.Single(codexCatalog.Commands).Name);
            Assert.Equal(88, Assert.Single(codexCatalog.Quotas).RemainingPercent);
            Assert.Equal("test-plugin", Assert.Single((await aiCli.ListExtensionsAsync(301, currentUid, false, "codex", "plugin", workspaceDir, default)).Items).Name);
            Assert.True((await aiCli.DiscoverEngineAsync(301, currentUid, false, "codex", workspaceDir, false, default)).FromCache);


            await opsDb.ExecuteWriteAsync("""
                INSERT INTO sdk_workspaces(id,name,root_path,owner_account_id,linux_uid,created_at_ms,updated_at_ms)
                VALUES('ws-alice','Alice Repo',$aliceRoot,301,$uid,$now,$now),
                      ('ws-bob','Bob Repo',$bobRoot,302,$uid,$now,$now);
                """, p =>
            {
                p.AddWithValue("$aliceRoot", workspaceDir);
                p.AddWithValue("$bobRoot", otherWorkspaceDir);
                p.AddWithValue("$uid", checked((long)currentUid));
                p.AddWithValue("$now", now);
            });

            var appId = "cli-stream-app";
            var serverDir = Path.Combine(opts.PrivateAppsDirectory, appId, "1.0.0", "server", "linux-x64");
            Directory.CreateDirectory(serverDir);
            var scriptPath = Path.Combine(serverDir, "run-backend.sh");
            await File.WriteAllTextAsync(scriptPath, """
                #!/usr/bin/env python3
                import os, socket, signal
                sock_path = os.environ["MISTYBERRY_APP_SOCKET"]
                token_out = os.path.join(os.environ["MISTYBERRY_APP_DATA_DIR"], "token.txt")
                with open(token_out, "w", encoding="utf-8") as f:
                    f.write(os.environ["MISTYBERRY_APP_INSTANCE_TOKEN"])
                if os.path.exists(sock_path):
                    os.unlink(sock_path)
                s = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
                s.bind(sock_path)
                s.listen(5)
                running = True
                def stop(_sig, _frame):
                    global running
                    running = False
                signal.signal(signal.SIGTERM, stop)
                s.settimeout(0.2)
                while running:
                    try:
                        conn, _ = s.accept()
                        conn.close()
                    except socket.timeout:
                        pass
                s.close()
                """);
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(scriptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            var manifest = new MistyBerryPackageManifest(
                1, appId, "CLI Stream Test App", "Test", "1.0.0", "lucide:terminal", "index.html",
                new MistyBerryWindowSize(800, 600), new MistyBerryWindowSize(400, 300),
                ["ai.invoke", "workspaces.read", "mcp.invoke", "workspaces.rw"],
                new MistyBerryAppBackendSpec("run-backend.sh", IdleTimeoutSeconds: 60, Headless: true),
                Headless: true);
            var manifestJson = JsonSerializer.Serialize(manifest, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest);
            await coreDb.ExecuteWriteAsync("""
                INSERT INTO installed_apps(app_id, name, active_version, enabled, has_backend, publisher_key_id, manifest_json, installed_at_ms, updated_at_ms)
                VALUES($id, 'CLI Stream', '1.0.0', 1, 1, 'test-key', $manifest, $now, $now);
                INSERT INTO app_versions(app_id, version, public_web_dir, private_server_dir, manifest_json, installed_at_ms)
                VALUES($id, '1.0.0', $pub, $srv, $manifest, $now);
                """, p =>
            {
                p.AddWithValue("$id", appId);
                p.AddWithValue("$manifest", manifestJson);
                p.AddWithValue("$pub", Path.Combine(opts.PublicPackagesDirectory, appId, "1.0.0"));
                p.AddWithValue("$srv", Path.Combine(opts.PrivateAppsDirectory, appId, "1.0.0", "server"));
                p.AddWithValue("$now", now);
            });
            foreach (var cap in manifest.Capabilities.Where(capability => capability != "workspaces.rw"))
            {
                await coreDb.ExecuteWriteAsync(
                    "INSERT INTO app_capability_grants(app_id, capability, approved_by, approved_at_ms) VALUES($id, $cap, 1, $now);",
                    p =>
                    {
                        p.AddWithValue("$id", appId);
                        p.AddWithValue("$cap", cap);
                        p.AddWithValue("$now", now);
                    });
            }

            var session = await supervisor.EnsureRunningAsync(appId);
            var instanceToken = (await File.ReadAllTextAsync(Path.Combine(session.DataDirectory, "token.txt"))).Trim();
            using (var sdkClient = new MistyBerryKernelSdkClient(opts.KernelSdkSocketPath, instanceToken))
            {
                // 1. 无显式调用身份必须被 403 ai_budget_required 拦截
                var noCaller = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                    sdkClient.OpenAiCliTurnStreamAsync(new MistyBerrySdkAiCliTurnRequest("agy", "hi", WorkspaceId: "ws-alice")));
                Assert.Equal(403, noCaller.StatusCode);
                Assert.Equal("ai_budget_required", noCaller.ErrorCode);

                var noCallerComplete = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                    sdkClient.CompleteAiCliTextAsync(new MistyBerrySdkAiCliCompleteRequest("codex", "gpt-6.1-sol", "hi", "mistyberry-code.commit-draft")));
                Assert.Equal(403, noCallerComplete.StatusCode);
                Assert.Equal("ai_budget_required", noCallerComplete.ErrorCode);

                var accessor = new HttpContextAccessor();
                var alice = new MistyBerryCallerIdentity(301, "alice", currentUid, false, false, "trace-alice");
                await supervisor.WithCallerAsync(appId, alice, async scoped =>
                {
                    var prev = accessor.HttpContext;
                    try
                    {
                        accessor.HttpContext = new DefaultHttpContext();
                        accessor.HttpContext.Request.Headers[MistyBerryAppHost.HeaderTraceId] = scoped.TraceId;


                        // 2. 越权工作区, 缺失工作区与写模式缺 workspaces.rw 能力均被拒绝
                        var missingWs = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                            sdkClient.OpenAiCliTurnStreamAsync(new MistyBerrySdkAiCliTurnRequest("agy", "hi")));
                        Assert.Equal(400, missingWs.StatusCode);
                        Assert.Equal("workspace_required", missingWs.ErrorCode);

                        var otherWs = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                            sdkClient.OpenAiCliTurnStreamAsync(new MistyBerrySdkAiCliTurnRequest("agy", "hi", WorkspaceId: "ws-bob")));
                        Assert.Equal(403, otherWs.StatusCode);
                        Assert.Equal("workspace_forbidden", otherWs.ErrorCode);

                        var writeDenied = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                            sdkClient.OpenAiCliTurnStreamAsync(new MistyBerrySdkAiCliTurnRequest("agy", "hi", Mode: "accept-edits", WorkspaceId: "ws-alice")));
                        Assert.Equal(403, writeDenied.StatusCode);
                        Assert.Equal("capability_denied", writeDenied.ErrorCode);

                        var noGrant = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                            sdkClient.OpenAiCliTurnStreamAsync(new("opencode", "test", Mode: "default", WorkspaceId: "ws-alice")));
                        Assert.Equal(403, noGrant.StatusCode);

                        // 3. 方案 A: 后台任务 (带 TaskId) 未配置 CLI 预占上限必须拒绝
                        var delegatedDenied = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                            sdkClient.OpenAiCliTurnStreamAsync(new MistyBerrySdkAiCliTurnRequest("agy", "hi", WorkspaceId: "ws-alice", TaskId: "bg-1")));
                        Assert.Equal(403, delegatedDenied.StatusCode);
                        Assert.Equal("ai_budget_required", delegatedDenied.ErrorCode);

                        // 4. 方案 A: 在途用户交互式会话无预占策略时允许执行, 并由内核归一化 agy 与 codex 流式事件且自动写账本
                        var agyEvents = new List<MistyBerrySdkAiCliTurnEvent>();
                        await foreach (var evt in sdkClient.StreamAiCliTurnAsync(
                            new MistyBerrySdkAiCliTurnRequest("agy", "hello-world", WorkspaceId: "ws-alice", Scene: "test-agy")))
                        {
                            agyEvents.Add(evt);
                        }

                        Assert.Contains(agyEvents, e => e.Kind == "session" && e.ExternalSessionId == "agy-conv-42");
                        Assert.Contains(agyEvents, e => e.Kind == "thinking" && e.Content == "think-agy");
                        Assert.Contains(agyEvents, e => e.Kind == "assistant" && e.Content == "reply-agy:hello-world");
                        Assert.Contains(agyEvents, e => e.Kind == "activity" && e.ToolName == "read_file" && e.Content!.Contains("completed"));
                        var agyDone = Assert.Single(agyEvents, e => e.Kind == "done");
                        Assert.Equal(11, agyDone.PromptTokens);
                        Assert.Equal(17, agyDone.CompletionTokens);

                        var codexEvents = new List<MistyBerrySdkAiCliTurnEvent>();
                        await foreach (var evt in sdkClient.StreamAiCliTurnAsync(
                            new MistyBerrySdkAiCliTurnRequest("codex", "fix-bug", ExternalSessionId: "codex-resume-9", WorkspaceId: "ws-alice", Scene: "test-codex")))
                        {
                            codexEvents.Add(evt);
                        }

                        Assert.Contains(codexEvents, e => e.Kind == "session" && e.ExternalSessionId == "codex-resume-9");
                        Assert.Contains(codexEvents, e => e.Kind == "thinking" && e.Content == "think-codex");
                        Assert.Contains(codexEvents, e => e.Kind == "assistant" && e.Content == "reply-codex:fix-bug:codex-resume-9");
                        Assert.Contains(codexEvents, e => e.Kind == "tool" && e.ToolName == "commandExecution");
                        var codexDone = Assert.Single(codexEvents, e => e.Kind == "done");
                        Assert.Equal(23, codexDone.PromptTokens);
                        Assert.Equal(31, codexDone.CompletionTokens);

                        var logged = await aiDb.QueryListAsync(
                            "SELECT model_logical_name,prompt_tokens,completion_tokens,status,meter FROM ai_invocations WHERE account_id=301 ORDER BY created_at_ms ASC;",
                            r => (r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetString(3), r.GetString(4)));
                        Assert.Equal(2, logged.Count);
                        Assert.Equal(("agy:default", 11, 17, "success", "cli"), logged[0]);
                        Assert.Equal(("codex:default", 23, 31, "success", "cli"), logged[1]);

                        // 5. 配置预占上限与日预算后进入严格原子预占并在超限时返回 429
                        await aiDb.ExecuteWriteAsync(
                            "INSERT INTO ai_cli_reservations(engine,model,ceiling_usd) VALUES('agy','default','0.6');");
                        await opsDb.ExecuteWriteAsync(
                            "INSERT INTO ai_budget_policies(scope_key,daily_limit_usd,max_output_tokens,max_concurrency,updated_at_ms) VALUES('global','1.0',4096,2,$now);",
                            p => p.AddWithValue("$now", now));

                        var reservedEvents = new List<MistyBerrySdkAiCliTurnEvent>();
                        await foreach (var evt in sdkClient.StreamAiCliTurnAsync(
                            new MistyBerrySdkAiCliTurnRequest("agy", "budgeted", WorkspaceId: "ws-alice")))
                        {
                            reservedEvents.Add(evt);
                        }

                        Assert.Contains(reservedEvents, e => e.Kind == "done");
                        var exceeded = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                            sdkClient.OpenAiCliTurnStreamAsync(new MistyBerrySdkAiCliTurnRequest("agy", "over-limit", WorkspaceId: "ws-alice")));
                        Assert.Equal(429, exceeded.StatusCode);
                        Assert.Equal("ai_budget_exceeded", exceeded.ErrorCode);

                        // 6. 移除日限并验证客户端取消时内核主动终止子进程树
                        await opsDb.ExecuteWriteAsync("DELETE FROM ai_budget_policies;");
                        await aiDb.ExecuteWriteAsync("DELETE FROM ai_cli_reservations;");
                        using (var cancelCts = new CancellationTokenSource())
                        {
                            await using (var hangStream = await sdkClient.OpenAiCliTurnStreamAsync(
                                new MistyBerrySdkAiCliTurnRequest("agy", "hang", WorkspaceId: "ws-alice"),
                                cancelCts.Token))
                            {
                                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                                {
                                    await foreach (var evt in hangStream.ReadEventsAsync(cancelCts.Token))
                                    {
                                        if (evt.Kind == "assistant" && evt.Content == "holding")
                                        {
                                            await cancelCts.CancelAsync();
                                        }
                                    }
                                });
                            }
                        }

                        Assert.True(File.Exists(pidFile));
                        var killedPid = int.Parse((await File.ReadAllTextAsync(pidFile)).Trim());
                        var exited = false;
                        for (var i = 0; i < 40; i++)
                        {
                            if (!Directory.Exists($"/proc/{killedPid}"))
                            {
                                exited = true;
                                break;
                            }

                            await Task.Delay(50);
                        }

                        Assert.True(exited, $"CLI child process {killedPid} should have been terminated on cancellation");

                        // 交互控制使用第二条 SDK 请求, 读循环不能因等待回答而阻塞
                        var catalog = await sdkClient.ControlCodexAsync(new("ws-alice", "list"));
                        Assert.Single(catalog.Data["items"]!.AsArray());
                        var preview = await sdkClient.ControlCodexAsync(new("ws-alice", "read", ThreadId: "one"));
                        Assert.Contains("Visible", preview.Data.ToJsonString());
                        Assert.DoesNotContain("Hidden", preview.Data.ToJsonString());
                        var cross = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                            sdkClient.ControlCodexAsync(new("ws-alice", "read", ThreadId: "other")));
                        Assert.Equal(403, cross.StatusCode);
                        var tools = await sdkClient.ControlCodexAsync(new("ws-alice", "tools"));
                        Assert.Contains("docs/lookup", tools.Data.ToJsonString());
                        Assert.DoesNotContain("hidden", tools.Data.ToJsonString());
                        var control = Guid.NewGuid().ToString("N");
                        var events = new List<string>();
                        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15)))
                        {
                            await foreach (var evt in sdkClient.StreamAiCliTurnAsync(
                                new("codex", "interactive", WorkspaceId: "ws-alice", ControlId: control), timeout.Token))
                            {
                                events.Add(evt.Kind);
                                if (evt.Kind == "question")
                                {
                                    var busy = await Assert.ThrowsAsync<MbpkgInstallException>(() =>
                                        installer.InstallAsync(upgrade, [], false, 301, "alice", timeout.Token));
                                    Assert.Equal(409, busy.StatusCode);
                                    Assert.Equal("ai_runtime_busy", busy.ErrorCode);
                                    Assert.Equal(runtime.Pid, (await supervisor.EnsureRunningAsync("ai-runtime")).Pid);
                                    using (var document = JsonDocument.Parse(evt.Content!))
                                    {
                                        var inputId = document.RootElement.GetProperty("inputId").GetString();
                                        var answer = new MistyBerrySdkCodexRequest("ws-alice", "answer", control, inputId, Answers: [["A"]]);
                                        var wrong = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                                            sdkClient.ControlCodexAsync(answer with { ControlId = "other" }));
                                        Assert.Equal(409, wrong.StatusCode);
                                        await sdkClient.ControlCodexAsync(new("ws-alice", "steer", control, Text: "detail"));
                                        await sdkClient.ControlCodexAsync(answer);
                                        var duplicate = await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdkClient.ControlCodexAsync(answer));
                                        Assert.Equal(409, duplicate.StatusCode);
                                    }
                                }
                                else if (evt.Kind == "activity")
                                {
                                    Assert.Contains("accepted", evt.Content);
                                    await sdkClient.ControlCodexAsync(new("ws-alice", "interrupt", control));
                                }
                            }
                        }
                        Assert.Equal(["session", "question", "activity", "interrupted", "done"], events);
                        var stale = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                            sdkClient.ControlCodexAsync(new("ws-alice", "interrupt", control)));
                        Assert.Equal(409, stale.StatusCode);

                        upgrade.Position = 0;
                        await installer.InstallAsync(upgrade, [], false, 301, "alice");
                        var updated = await supervisor.EnsureRunningAsync("ai-runtime");
                        Assert.Equal(nextVersion, updated.Version);
                        Assert.NotEqual(runtime.Pid, updated.Pid);
                        Assert.Equal(kernelPid, Environment.ProcessId);
                        Assert.False((await aiCli.DiscoverEngineAsync(301, currentUid, false, "codex", workspaceDir, false, default)).FromCache);
                        Assert.Single((await sdkClient.ControlCodexAsync(new("ws-alice", "list"))).Data["items"]!.AsArray());

                        using (var reviewTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
                        {
                            foreach (var mode in new[] { "plan", "accept-edits" })
                            {
                                var editable = mode == "accept-edits";
                                if (editable)
                                {
                                    await coreDb.ExecuteWriteAsync(
                                        "INSERT INTO app_capability_grants(app_id, capability, approved_by, approved_at_ms) VALUES($id, 'workspaces.rw', 1, $now);",
                                        p =>
                                        {
                                            p.AddWithValue("$id", appId);
                                            p.AddWithValue("$now", now);
                                        });
                                }
                                var turnKey = Guid.NewGuid().ToString("N");
                                var approved = false;
                                var done = false;
                                await foreach (var evt in sdkClient.StreamAiCliTurnAsync(
                                    new("codex", "review", Mode: mode, WorkspaceId: "ws-alice", ControlId: turnKey), reviewTimeout.Token))
                                {
                                    if (evt.Kind == "approval")
                                    {
                                        Assert.True(editable);
                                        using (var approval = JsonDocument.Parse(evt.Content!))
                                        {
                                            var approvalId = approval.RootElement.GetProperty("approvalId").GetString();
                                            await sdkClient.ControlCodexAsync(new("ws-alice", "approve", turnKey, approvalId));
                                            approved = true;
                                        }
                                    }
                                    done |= evt.Kind == "done";
                                }
                                Assert.True(done);
                                Assert.Equal(editable, approved);
                            }
                            foreach (var name in engines)
                            {
                                var modelId = name == "deepseek-harness" ? """["official","flash"]""" : name + "/next";
                                foreach (var prompt in new[] { "first", "stop" })
                                {
                                    var key = Guid.NewGuid().ToString("N");
                                    var seen = new List<string>();
                                    await foreach (var evt in sdkClient.StreamAiCliTurnAsync(
                                        new(name, prompt, Mode: "default", Model: modelId, WorkspaceId: "ws-alice",
                                            ExternalSessionId: prompt == "stop" ? "local-" + name : null, ControlId: key), reviewTimeout.Token))
                                    {
                                        seen.Add(evt.Kind);
                                        if (evt.Kind == "approval")
                                        {
                                            using var details = JsonDocument.Parse(evt.Content!);
                                            Assert.Equal(name, details.RootElement.GetProperty("kind").GetString());
                                            var answer = new MistyBerrySdkCodexRequest("ws-alice", "approve", key,
                                                details.RootElement.GetProperty("approvalId").GetString(), Engine: name);
                                            await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdkClient.ControlCodexAsync(answer with { Engine = "agy" }));
                                            await sdkClient.ControlCodexAsync(answer);
                                        }
                                        if (evt.Kind == "assistant" && prompt == "stop")
                                        {
                                            await sdkClient.ControlCodexAsync(new("ws-alice", "interrupt", key, Engine: name));
                                        }
                                        if (evt.Kind == "done" && prompt == "first")
                                        {
                                            Assert.Equal(21, evt.PromptTokens);
                                            Assert.Equal(13, evt.CompletionTokens);
                                            Assert.Equal("local-" + name, evt.ExternalSessionId);
                                        }
                                    }
                                    Assert.Equal(prompt == "stop" ? new[] { "session", "assistant", "interrupted", "done" } :
                                        ["session", "approval", "assistant", "done"], seen);
                                }
                            }
                            var link = new MistyBerrySdkCodexRequest("ws-alice", "read", ThreadId: "local-deepseek-harness", Engine: "deepseek-harness");
                            var linked = await sdkClient.ControlCodexAsync(link);
                            Assert.False(linked.Data["canLoad"]!.GetValue<bool>());
                            Assert.False(linked.Data["canFork"]!.GetValue<bool>());
                            Assert.Empty(linked.Data["messages"]!.AsArray());
                            var outside = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                                sdkClient.ControlCodexAsync(link with { ThreadId = "other" }));
                            Assert.Equal(403, outside.StatusCode);
                            var listing = await sdkClient.ControlCodexAsync(new("ws-alice", "list", Engine: "agy"));
                            Assert.Single(listing.Data["items"]!.AsArray());
                            var read = new MistyBerrySdkCodexRequest("ws-alice", "read", ThreadId: "agy-conv-42", Engine: "agy");
                            var history = await sdkClient.ControlCodexAsync(read);
                            Assert.Equal(2, history.Data["messages"]!.AsArray().Count);
                            var cloned = await sdkClient.ControlCodexAsync(read with { Action = "fork", Revision = history.Data["revision"]!.ToString() });
                            Assert.Equal("acp-fork", cloned.Data["entry"]!["externalId"]!.ToString());
                            var deniedHistory = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                                sdkClient.ControlCodexAsync(read with { ThreadId = "foreign" }));
                            Assert.Equal(403, deniedHistory.StatusCode);
                            foreach (var prompt in new[] { "permission", "decline" })
                            {
                                var acpKey = Guid.NewGuid().ToString("N");
                                var decisions = 0;
                                await foreach (var evt in sdkClient.StreamAiCliTurnAsync(
                                    new("agy", prompt, Mode: "default", WorkspaceId: "ws-alice", ExternalSessionId: "agy-conv-42", ControlId: acpKey), reviewTimeout.Token))
                                {
                                    if (evt.Kind == "approval")
                                    {
                                        using var details = JsonDocument.Parse(evt.Content!);
                                        var approval = new MistyBerrySdkCodexRequest("ws-alice", prompt == "permission" ? "approve" : "decline", acpKey,
                                            details.RootElement.GetProperty("approvalId").GetString(), Engine: "agy");
                                        await sdkClient.ControlCodexAsync(approval);
                                        var duplicate = await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdkClient.ControlCodexAsync(approval));
                                        Assert.Equal(409, duplicate.StatusCode);
                                        decisions++;
                                    }
                                    Assert.NotEqual("error", evt.Kind);
                                }
                                Assert.Equal(1, decisions);
                            }

                            var cancelKey = Guid.NewGuid().ToString("N");
                            events.Clear();
                            await foreach (var evt in sdkClient.StreamAiCliTurnAsync(
                                new("agy", "cancel", WorkspaceId: "ws-alice", ControlId: cancelKey), reviewTimeout.Token))
                            {
                                events.Add(evt.Kind);
                                if (evt.Kind == "assistant")
                                {
                                    await sdkClient.ControlCodexAsync(new("ws-alice", "interrupt", cancelKey, Engine: "agy"), reviewTimeout.Token);
                                }
                            }
                            Assert.Equal(["session", "assistant", "interrupted", "done"], events);
                            var receivedImage = false;
                            await foreach (var evt in sdkClient.StreamAiCliTurnAsync(
                                new("agy", "image", WorkspaceId: "ws-alice", Images: [new("image/png", "iVBORw0KGgo=")]), reviewTimeout.Token))
                            {
                                Assert.NotEqual("error", evt.Kind);
                                receivedImage |= evt.Content == "reply-agy:image";
                            }
                            Assert.True(receivedImage);
                            var revision = preview.Data["revision"]!.ToString();
                            var fork = new MistyBerrySdkCodexRequest("ws-alice", "fork", ThreadId: "one", Revision: revision, ThroughTurnId: "t1");
                            var outdated = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                                sdkClient.ControlCodexAsync(fork with { Revision = "old" }));
                            Assert.Equal(409, outdated.StatusCode);
                            Assert.Equal("fork", (await sdkClient.ControlCodexAsync(fork)).Data["entry"]!["externalId"]!.ToString());
                            await sdkClient.ControlCodexAsync(fork with { Action = "archive", ThroughTurnId = null });
                            await sdkClient.ControlCodexAsync(fork with { Action = "unarchive", ThroughTurnId = null });
                        }

                        // 7. 停用引擎后立即返回 503 ai_cli_disabled
                        await aiCli.UpdateConfigItemsAsync(
                        [
                            new AiCliEngineConfigItem("agy", "Fake Agy", false, fakeAgy, now + 1),
                            new AiCliEngineConfigItem("codex", "Fake Codex", true, fakeCodex, now + 1),
                        ], CancellationToken.None);
                        var disabled = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                            sdkClient.OpenAiCliTurnStreamAsync(new MistyBerrySdkAiCliTurnRequest("agy", "blocked", WorkspaceId: "ws-alice")));
                        Assert.Equal(503, disabled.StatusCode);
                        Assert.Equal("ai_cli_disabled", disabled.ErrorCode);

                        var completeDisabled = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                            sdkClient.CompleteAiCliTextAsync(new MistyBerrySdkAiCliCompleteRequest("agy", "gemini-4-neon-high", "draft", "mistyberry-agent.commit-draft")));
                        Assert.Equal(503, completeDisabled.StatusCode);
                        Assert.Equal("ai_cli_disabled", completeDisabled.ErrorCode);

                        // 8. 恢复引擎并验证 /sdk/v1/ai/cli/complete 分级预算门控 (mistyberry-code 与 mistyberry-agent 提交消息草稿链路)
                        await aiCli.UpdateConfigItemsAsync(
                        [
                            new AiCliEngineConfigItem("agy", "Fake Agy", true, fakeAgy, now + 2),
                            new AiCliEngineConfigItem("codex", "Fake Codex", true, fakeCodex, now + 2),
                        ], CancellationToken.None);
                        await aiDb.ExecuteWriteAsync("DELETE FROM ai_invocations WHERE account_id=301;");

                        var codexDraft = await sdkClient.CompleteAiCliTextAsync(
                            new MistyBerrySdkAiCliCompleteRequest("codex", "gpt-6.1-sol", "feat-diff", "mistyberry-code.commit-draft"));
                        Assert.Equal("codex", codexDraft.Engine);
                        Assert.Equal("gpt-6.1-sol", codexDraft.Model);
                        Assert.Equal("reply-codex:feat-diff:codex-thread-7", codexDraft.Text);

                        var agyDraft = await sdkClient.CompleteAiCliTextAsync(
                            new MistyBerrySdkAiCliCompleteRequest("agy", "gemini-4-neon-high", "fix-diff", "mistyberry-agent.commit-draft"));
                        Assert.Equal("agy", agyDraft.Engine);
                        Assert.Equal("gemini-4-neon-high", agyDraft.Model);
                        Assert.Equal("draft-agy:gemini-4-neon-high:fix-diff", agyDraft.Text);

                        var completeLogged = await aiDb.QueryListAsync(
                            "SELECT caller_source,model_logical_name,prompt_tokens,completion_tokens,status,meter FROM ai_invocations WHERE account_id=301 ORDER BY created_at_ms ASC;",
                            r => (r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetString(4), r.GetString(5)));
                        Assert.Equal(2, completeLogged.Count);
                        Assert.Equal(("mistyberry-code.commit-draft", "codex:gpt-6.1-sol", 23, 31, "success", "cli"), completeLogged[0]);
                        Assert.Equal(("mistyberry-agent.commit-draft", "agy:gemini-4-neon-high", 19, 7, "success", "cli"), completeLogged[1]);

                        // 9. 受托后台调用未配置 ceiling_usd 时必须返回 403 ai_budget_required
                        supervisor.RegisterDelegatedCaller(appId, "delegated-tok-1", alice, TimeSpan.FromMinutes(2), $"task:{appId}:bg-draft");
                        accessor.HttpContext = new DefaultHttpContext();
                        accessor.HttpContext.Request.Headers[MistyBerryAppHost.HeaderDelegatedTaskToken] = "delegated-tok-1";
                        var delegatedCompleteDenied = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                            sdkClient.CompleteAiCliTextAsync(new MistyBerrySdkAiCliCompleteRequest("codex", "gpt-6.1-sol", "bg-diff", "mistyberry-agent.commit-draft")));
                        Assert.Equal(403, delegatedCompleteDenied.StatusCode);
                        Assert.Equal("ai_budget_required", delegatedCompleteDenied.ErrorCode);

                        // 10. 恢复前台身份并验证 model='default' 回退预占上限与日限拦截
                        accessor.HttpContext = new DefaultHttpContext();
                        accessor.HttpContext.Request.Headers[MistyBerryAppHost.HeaderTraceId] = scoped.TraceId;
                        await aiDb.ExecuteWriteAsync(
                            "INSERT INTO ai_cli_reservations(engine,model,ceiling_usd) VALUES('codex','default','0.6');");
                        await opsDb.ExecuteWriteAsync(
                            "INSERT INTO ai_budget_policies(scope_key,daily_limit_usd,max_output_tokens,max_concurrency,updated_at_ms) VALUES('global','1.0',4096,2,$now);",
                            p => p.AddWithValue("$now", now + 2));

                        await VerifyChatAsync(sdkClient, aiDb);
                        Assert.Equal(1L, await aiDb.QueryScalarInt64Async(
                            "SELECT COUNT(*) FROM ai_invocations WHERE account_id=301 AND status='unconfirmed' AND model_logical_name='runtime-model'"));
                        var budgetedDraft = await sdkClient.CompleteAiCliTextAsync(
                            new MistyBerrySdkAiCliCompleteRequest("codex", "gpt-6.1-sol", "budgeted-diff", "mistyberry-code.commit-draft"));
                        Assert.Equal("reply-codex:budgeted-diff:codex-thread-7", budgetedDraft.Text);
                        Assert.Equal(
                            (23, 31, "0.6", "unconfirmed"),
                            await aiDb.QuerySingleOrDefaultAsync(
                                "SELECT prompt_tokens,completion_tokens,cost_decimal,status FROM ai_invocations WHERE account_id=301 AND status='unconfirmed' AND meter='cli';",
                                r => (r.GetInt32(0), r.GetInt32(1), r.GetString(2), r.GetString(3))));

                        var completeExceeded = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                            sdkClient.CompleteAiCliTextAsync(new MistyBerrySdkAiCliCompleteRequest("codex", "gpt-6.1-sol", "over-limit-diff", "mistyberry-code.commit-draft")));
                        Assert.Equal(429, completeExceeded.StatusCode);
                        Assert.Equal("ai_budget_exceeded", completeExceeded.ErrorCode);
                    }
                    finally
                    {
                        accessor.HttpContext = prev;
                    }
                });
            }

            await supervisor.StopAppAsync(appId);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
