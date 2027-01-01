using System.Text.Json.Nodes;
using Harbor.AppSdk;
using Harbor.Browser.Server;
using Harbor.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Harbor.Browser.Tests;

/// <summary>
/// 通过真实路由验证引擎设置的账号隔离, 运行中会话一致性与主脑契约
/// </summary>
public sealed partial class BrowserEndpointTests
{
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
        /// 模拟本地标签指向的镜像
        /// </summary>
        public string Image { get; set; } = "first";

        /// <summary>
        /// 已完成授权校验的启动次数
        /// </summary>
        public int Starts { get; private set; }

        /// <summary>
        /// 返回当前测试镜像对应的固定规格
        /// </summary>
        /// <param name="scoped">当前请求的内核客户端</param>
        /// <param name="ct">查询取消信号</param>
        /// <returns>模拟规格</returns>
        public Task<SelkiesContainer.Template> ResolveAsync(IHarborKernelSdkClient scoped, CancellationToken ct) =>
            Task.FromResult(new SelkiesContainer.Template(Image, "[]"));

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
            Starts++;
            return Task.CompletedTask;
        }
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
        var id = await StartAsync(profile);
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
            "Harbor.Browser.Server.Migrations.");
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
