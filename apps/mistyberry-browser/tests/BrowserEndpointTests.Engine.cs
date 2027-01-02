using System.Net.Sockets;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.AppSdk.Testing;
using MistyBerry.Browser.Server;
using MistyBerry.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Browser.Tests;

/// <summary>
/// 通过真实路由验证引擎设置的账号隔离, 运行中会话一致性与主脑契约
/// </summary>
public sealed partial class BrowserEndpointTests
{
    /// <summary>
    /// 手动浏览首次并发创建仅产生一个独立仓, 账号间隔离且默认协作仍匿名
    /// </summary>
    /// <returns>个人仓创建, 封存和删除重建验证任务</returns>
    [Fact]
    public async Task DefaultPersonalIsLazyPrivateAndReusable()
    {
        const string path = "/profiles/personal";
        var anonymous = await ProfileAsync();
        await RequestAsync(path, new(), 403, dispatch: true);
        var previous = await RequestAsync("/profiles", new JsonObject { ["kind"] = "authenticated", ["name"] = "Personal browsing" });
        var created = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => RequestAsync(path, new())));
        var profile = Assert.Single(created.Select(x => x["id"]!.ToString()).Distinct());
        Assert.All(created, item => Assert.True(item["personalDefault"]!.GetValue<bool>()));
        Assert.NotEqual(previous["id"]!.ToString(), profile);
        Assert.NotEqual(profile, (await RequestAsync(path, new(), caller: Other))["id"]!.ToString());
        var id = await StartAsync(profile);
        await RequestAsync("/sessions", new JsonObject { ["profileId"] = profile }, 409);
        var diagnostics = "/sessions/" + id + "/diagnostics";
        var snapshot = await RequestAsync(diagnostics);
        Assert.Equal(0, snapshot["network"]!["connected"]!.GetValue<int>());
        Assert.Null(snapshot["resources"]);
        Assert.DoesNotContain("mistyberry.test", snapshot.ToJsonString());
        await RequestAsync(diagnostics, status: 404, caller: Other);
        await RequestAsync(diagnostics, status: 403, dispatch: true);
        var observation = await RequestAsync("/mcp-service/observe", Observe("anon-ephemeral", ""), dispatch: true);
        var other = "/sessions/" + observation["sessionId"]!.ToString();
        Assert.Equal(anonymous, (await RequestAsync(other))["profileId"]!.ToString());
        await RequestAsync(other, delete: true);
        await RequestAsync("/sessions/" + id, delete: true);
        await RequestAsync(diagnostics, status: 404);
        var next = await RequestAsync(path, new());
        Assert.True(next["sealed"]!.GetValue<bool>());
        Assert.Equal(profile, next["id"]!.ToString());
        await RequestAsync("/profiles/" + profile, delete: true);
        Assert.NotEqual(profile, (await RequestAsync(path, new()))["id"]!.ToString());
    }

    /// <summary>
    /// 只有提权前台可更改规格, 非法参数不能覆盖已有授权, 主脑与个人使用相同配置
    /// </summary>
    /// <returns>验证设置持久化和隔离约束的任务</returns>
    [Fact]
    public async Task DesktopPreferencesApplyToBothModes()
    {
        var elevated = Caller with { IsAdmin = true, SudoActive = true };
        await RequestAsync("/engine/check", new(), 403);
        await RequestAsync("/engine/check", new(), 403, elevated, dispatch: true);
        var options = new JsonObject
        {
            ["locale"] = "en-GB", ["timeZone"] = "Europe/London",
            ["cpuMilli"] = 2500, ["memoryMiB"] = 2048, ["shmMiB"] = 512, ["webStore"] = false,
        };
        var preference = new JsonObject { ["engine"] = "selkies", ["desktop"] = options };
        await RequestAsync("/engine", preference, 403);
        await RequestAsync("/engine", preference, caller: elevated);
        foreach (var key in new[] { "cpuMilli", "memoryMiB", "shmMiB", "locale", "timeZone" })
        {
            var bad = preference.DeepClone().AsObject();
            bad["desktop"]![key] = key is "locale" or "timeZone" ? "UTC\nPATH=/" : 2048;
            if (key == "memoryMiB")
            {
                bad["desktop"]![key] = -1;
            }
            await RequestAsync("/engine", bad, 400, elevated);
            await RequestAsync("/engine/build", bad, 400, elevated);
        }
        Assert.True(JsonNode.DeepEquals(options, (await RequestAsync("/state"))["desktop"]));
        Assert.False(JsonNode.DeepEquals(options, (await RequestAsync("/state", caller: Other))["desktop"]));
        var profile = await ProfileAsync();
        await RequestAsync("/sessions", new JsonObject { ["profileId"] = profile });
        var expected = new DesktopOptions("en-GB", "Europe/London", 2500, 2048, 512);
        Assert.Equal(expected, _desktop.LastDesktop);
        await RequestAsync("/engine", new JsonObject { ["engine"] = "native" });
        await RequestAsync("/engine", new JsonObject { ["engine"] = "selkies" }, caller: elevated);
        await RequestAsync("/mcp-service/observe", Observe(profile, ""), dispatch: true);
        Assert.Equal(2, _desktop.Starts);
        Assert.Equal(expected, _desktop.LastDesktop);
    }

    /// <summary>
    /// 控制管道结束后回收容器会话并允许复用原会话仓
    /// </summary>
    /// <returns>验证独立关闭和再次启动的任务</returns>
    [Fact]
    public async Task DesktopExitReleasesSession()
    {
        await RequestAsync("/engine", new JsonObject { ["engine"] = "selkies" },
            caller: Caller with { IsAdmin = true, SudoActive = true });
        var profile = await ProfileAsync();
        var id = await StartAsync(profile, "collaboration");
        await _cdp.DisposeAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while ((await RequestAsync("/state"))["sessions"]!.AsArray().Count != 0)
        {
            await Task.Delay(10, timeout.Token);
        }
        await RequestAsync("/sessions/" + id, status: 404);
        var next = await StartAsync(profile, "collaboration");
        Assert.NotEqual(id, next);
        await RequestAsync("/sessions/" + next, delete: true);
    }

    /// <summary>
    /// 独立于真实宿主的镜像与启动记录
    /// </summary>
    private readonly TestSelkies _desktop = new();

    /// <summary>
    /// 替换外部容器操作, 仍走真实配置, 启动, 管道和主脑路由
    /// </summary>
    private sealed class TestSelkies : ISelkiesRuntime
    {
        /// <summary>
        /// 记录上次交给启动器的实际桌面规格
        /// </summary>
        public DesktopOptions? LastDesktop { get; private set; }

        /// <summary>
        /// 模拟本地标签指向的镜像
        /// </summary>
        public string Image { get; set; } = "first";

        /// <summary>
        /// 由文件选择测试提供的私有桌面监听器
        /// </summary>
        internal Socket? Portal { get; set; }

        /// <summary>
        /// 已完成授权校验的启动次数
        /// </summary>
        public int Starts { get; private set; }

        /// <summary>
        /// 由测试控制构建完成时间和结果
        /// </summary>
        public TaskCompletionSource<string> Build { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// 记录实际进入构建流程的次数
        /// </summary>
        public int Builds { get; private set; }

        /// <summary>
        /// 用可控的异步结果代替真实构建
        /// </summary>
        /// <param name="scoped">请求身份</param>
        /// <param name="ct">客户端取消信号</param>
        /// <returns>模拟验收的镜像编号</returns>
        public async Task<string> BuildAsync(IMistyBerryKernelSdkClient scoped, CancellationToken ct)
        {
            Builds++;
            return await Build.Task.WaitAsync(ct);
        }

        /// <summary>
        /// 返回当前测试镜像对应的固定规格
        /// </summary>
        /// <param name="scoped">当前请求的内核客户端</param>
        /// <param name="ct">查询取消信号</param>
        /// <returns>模拟规格</returns>
        public Task<SelkiesContainer.Template> ResolveAsync(IMistyBerryKernelSdkClient scoped, CancellationToken ct) =>
            Image.Length == 0
                ? throw new BrowserApiException(503, "selkies_image_missing", "缺少镜像", "Missing image")
                : Task.FromResult(new SelkiesContainer.Template(Image, "[]"));

        /// <summary>
        /// 记录启动的容器会话且不访问真实 Docker
        /// </summary>
        /// <param name="container">容器资源</param>
        /// <param name="template">已核准规格</param>
        /// <param name="bridge">模拟目录</param>
        /// <param name="width">屏幕宽度</param>
        /// <param name="height">屏幕高度</param>
        /// <param name="ct">取消信号</param>
        /// <returns>已完成的启动任务</returns>
        public Task StartAsync(SelkiesContainer container, SelkiesContainer.Template template,
            string bridge, int width, int height, CancellationToken ct)
        {
            LastDesktop = template.Desktop;
            Starts++;
            Portal?.Bind(new UnixDomainSocketEndPoint(Path.Combine(bridge, "portal.sock")));
            Portal?.Listen(1);
            if (container.Personal)
            {
                var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                listener.Bind(new UnixDomainSocketEndPoint(Path.Combine(bridge, "window.sock")));
                listener.Listen(1);
                _ = ServeWindowAsync(listener);
            }
            return Task.CompletedTask;
        }

        /// <summary>
        /// 只提供几何响应, 无调试套接字或浏览器页面能力
        /// </summary>
        /// <param name="listener">测试专属监听器</param>
        /// <returns>个人窗口连接结束任务</returns>
        private static async Task ServeWindowAsync(Socket listener)
        {
            using var owner = listener;
            using var socket = await listener.AcceptAsync();
            using var stream = new NetworkStream(socket);
            var buffer = new byte[5];
            var reply = new byte[9];
            reply[0] = 1;
            while (await stream.ReadAtLeastAsync(buffer, 5, false) == 5)
            {
                await stream.WriteAsync(reply);
            }
        }
    }

    /// <summary>
    /// 拒绝后台构建, 已有镜像不重建, 同时只允许一项构建, 标签被替换时不授权
    /// </summary>
    /// <param name="replace">验收后是否模拟被其他进程替换</param>
    /// <param name="revoke">构建期间是否主动切回系统沙箱</param>
    /// <returns>前台配置和互斥验证任务</returns>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task BuildOnlyFromElevatedForeground(bool replace, bool revoke)
    {
        const string path = "/engine/build";
        var caller = Caller with { SudoActive = true };
        await RequestAsync(path, new(), 403, caller, dispatch: true);
        await RequestAsync("/engine/image", status: 403, caller: caller, dispatch: true);
        await RequestAsync(path, new(), 403);
        await RequestAsync(path, new(), 409, caller);
        Assert.Equal(0, _desktop.Builds);
        _desktop.Image = "";
        var state = await RequestAsync("/engine/image");
        Assert.False(state["ready"]!.GetValue<bool>());
        Assert.Equal(SelkiesContainer.Image, state["image"]!.GetValue<string>());
        await RequestAsync("/engine", new JsonObject { ["engine"] = "selkies" }, 503, caller);
        Assert.Equal(0, _desktop.Builds);
        using var request = MistyBerryTestCallerHeaders.ApplyCallerHeaders(new HttpRequestMessage(HttpMethod.Post, path), caller);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.True(response.IsSuccessStatusCode);
        await RequestAsync(path, new(), 409, caller);
        Assert.Equal("native", (await RequestAsync("/state"))["engine"]!.ToString());
        if (revoke)
        {
            await RequestAsync("/engine", new JsonObject { ["engine"] = "native" });
        }
        _desktop.Image = replace ? "replacement" : "verified";
        _desktop.Build.SetResult("verified");
        var result = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.Equal(1, _desktop.Builds);
        var expected = revoke ? "selkies_preference_changed" : replace ? "selkies_image_changed" : "selkies";
        Assert.Equal(expected, result[replace || revoke ? "code" : "engine"]!.ToString());
        Assert.Equal(replace || revoke ? "native" : "selkies", (await RequestAsync("/state"))["engine"]!.ToString());
        Assert.Equal("native", (await RequestAsync("/state", caller: Other))["engine"]!.ToString());
    }

    /// <summary>
    /// 验收失败只写失败审计, 不保存引擎或授权
    /// </summary>
    /// <returns>构建失败验证任务</returns>
    [Fact]
    public async Task FailedImageBuildPreservesEngine()
    {
        _desktop.Image = "";
        _desktop.Build.SetException(SelkiesImageBuilder.Failed());
        var result = await RequestAsync("/engine/build", new(), caller: Caller with { SudoActive = true });
        Assert.Equal("selkies_build_failed", result["code"]!.ToString());
        Assert.Equal("native", (await RequestAsync("/state"))["engine"]!.ToString());
        Assert.DoesNotContain(_sdk.AuditEntries, entry => entry.Action == "browser.authorize");
        Assert.Contains(_sdk.AuditEntries, entry => entry.Action == "browser.build" && entry.Outcome == "failed");
    }

    /// <summary>
    /// 验证原生默认值, 配置时一次授权, 切换设置不改变已有主脑会话
    /// </summary>
    /// <returns>列出, 切换和恢复原生引擎的验证任务</returns>
    [Fact]
    public async Task EnginePreferenceOnlyChangesNewSessionsForOwner()
    {
        Assert.Equal("native", (await RequestAsync("/state"))["engine"]!.ToString());
        var profile = await ProfileAsync();
        var id = await StartAsync(profile, "collaboration");
        await RequestAsync("/engine", new JsonObject { ["engine"] = "other" }, 400);
        var settings = new JsonObject { ["engine"] = "selkies" };
        await RequestAsync("/engine", settings, 403, dispatch: true);
        var denied = await RequestAsync("/engine", settings, 403);
        Assert.Equal("sudo_elevation_required", denied["code"]!.ToString());
        Assert.Equal("native", (await RequestAsync("/state"))["engine"]!.ToString());
        var elevated = Caller with { IsAdmin = true, SudoActive = true };
        await RequestAsync("/engine", settings, 403, elevated, dispatch: true);
        await RequestAsync("/engine", settings, caller: elevated);
        Assert.Single(_sdk.AuditEntries, entry => entry.Action == "browser.authorize");
        Assert.Equal("selkies", (await RequestAsync("/state"))["engine"]!.ToString());
        Assert.Equal("native", (await RequestAsync("/state", caller: Other))["engine"]!.ToString());
        Assert.Equal("native", (await RequestAsync("/sessions/" + id))["engine"]!.ToString());
        var observed = await RequestAsync("/mcp-service/observe", Observe(profile, id), dispatch: true);
        Assert.Equal(id, observed["sessionId"]!.ToString());
        Assert.False(observed.ContainsKey("engine"));
        await RequestAsync("/sessions/" + id, delete: true);
        var launch = new JsonObject { ["profileId"] = profile };
        var cold = await RequestAsync("/mcp-service/observe", Observe(profile, ""), dispatch: true);
        var path = "/sessions/" + cold["sessionId"]!.ToString();
        Assert.Equal("selkies", (await RequestAsync(path))["engine"]!.ToString());
        Assert.False(cold.ContainsKey("engine"));
        Assert.Single(_sdk.AuditEntries, entry => entry.Action == "browser.start");
        await RequestAsync(path, delete: true);
        var manual = await RequestAsync("/sessions", launch);
        Assert.Equal("selkies", manual["engine"]!.ToString());
        await RequestAsync("/sessions/" + manual["id"]!.ToString(), delete: true);
        _desktop.Image = "replacement";
        var expired = await RequestAsync("/mcp-service/observe", Observe(profile, ""), 409, dispatch: true);
        Assert.Equal("selkies_approval_required", expired["code"]!.ToString());
        await RequestAsync("/sessions", launch, 409, elevated);
        Assert.Equal(2, _desktop.Starts);
        await RequestAsync("/engine", settings, caller: elevated);
        var renewed = await RequestAsync("/mcp-service/observe", Observe(profile, ""), dispatch: true);
        Assert.Equal(3, _desktop.Starts);
        await RequestAsync("/sessions/" + renewed["sessionId"]!.ToString(), delete: true);
        Assert.Empty(Sandbox.RecordedStartRequests);
        await RequestAsync("/engine", new JsonObject { ["engine"] = "native" });
        Assert.Single(_sdk.AuditEntries, entry => entry.Action == "browser.revoke");
        await RequestAsync("/engine", settings, 403);
        var native = await RequestAsync("/mcp-service/observe", Observe(profile, ""), dispatch: true);
        var session = await RequestAsync("/sessions/" + native["sessionId"]!.ToString());
        Assert.Equal("native", session["engine"]!.ToString());
        Assert.Single(Sandbox.RecordedStartRequests);
        var store = _app.Services.GetRequiredService<BrowserStore>();
        Assert.Null((await store.GetEngineAsync(Caller.AccountId, default)).ApprovedSpec);
    }

    /// <summary>
    /// 从只有偏好的旧库升级, 无授权时拒绝启动且不会自动授权旧账号
    /// </summary>
    /// <returns>旧库备份, 中断恢复和重复迁移的验证任务</returns>
    [Fact]
    public async Task UpgradeDoesNotGrantDockerAccess()
    {
        var profile = await ProfileAsync();
        var live = _app.Services.GetRequiredService<SqliteDatabase>();
        await live.ExecuteWriteAsync("INSERT INTO browser_engine(account_id,engine) VALUES ($id, 'selkies')",
            p => p.AddWithValue("$id", Caller.AccountId), default);
        var denied = await RequestAsync("/mcp-service/observe", Observe(profile, ""), 409, dispatch: true);
        Assert.Equal("selkies_approval_required", denied["code"]!.ToString());
        Assert.Equal(0, _desktop.Starts);
        Assert.Empty(Sandbox.RecordedStartRequests);

        var path = Path.Combine(_root, "upgrade.db");
        var migrations = SqliteEmbeddedMigrations.LoadFromAssembly(typeof(BrowserStore).Assembly,
            "MistyBerry.Browser.Server.Migrations.");
        await using (var db = new SqliteDatabase(path))
        {
            await db.ApplyMigrationsAsync(migrations.Where(m => m.Version <= 3).ToArray());
            await db.ExecuteWriteAsync("INSERT INTO browser_engine(account_id,engine) VALUES ($id, 'selkies')",
                p => p.AddWithValue("$id", Caller.AccountId), default);
            using var cancelled = new CancellationTokenSource();
            await cancelled.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => db.ApplyMigrationsAsync(migrations, cancelled.Token));
        }
        var copy = path + ".backup";
        File.Copy(path, copy);
        foreach (var file in new[] { path, copy })
        {
            await using var restored = new SqliteDatabase(file);
            await restored.ApplyMigrationsAsync(migrations);
            await restored.ApplyMigrationsAsync(migrations);
            var engine = await new BrowserStore(restored).GetEngineAsync(Caller.AccountId, default);
            Assert.Equal("selkies", engine.Engine);
            Assert.Null(engine.ApprovedSpec);
        }
    }
}
