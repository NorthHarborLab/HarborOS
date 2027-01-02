using MistyBerry.AppSdk;
using MistyBerry.Sqlite;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 从内核注入的运行环境启动浏览器后端, 仅显式回环开发模式使用模拟沙箱
/// </summary>
internal static class Program
{
    /// <summary>
    /// 在监听应用套接字前完成私有数据库迁移, 退出时释放会话及依赖
    /// </summary>
    /// <param name="args">传给精简宿主的命令行参数</param>
    /// <returns>宿主停止并释放后的完成任务</returns>
    public static async Task Main(string[] args)
    {
        var builder = MistyBerryAppHost.CreateAppBuilder(args);
        builder.AddMistyBerryApp(BrowserJsonContext.Default);
        await using var app = await BuildAsync(builder);
        await app.RunAsync();
    }

    /// <summary>
    /// 为已注册应用 SDK 的宿主绑定账号隔离存储, 同屏网关, 受控服务和关机回调
    /// </summary>
    /// <param name="builder">已确定监听传输和 SDK 身份来源的构建器</param>
    /// <returns>迁移成功且尚未开始监听的应用, 由调用方释放</returns>
    internal static async Task<WebApplication> BuildAsync(WebApplicationBuilder builder)
    {
        builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        builder.Services.AddSingleton(sp => new SqliteDatabase(
            Path.Combine(sp.GetRequiredService<MistyBerryAppRuntime>().DataDir, "browser.db")));
        builder.Services.AddSingleton(sp => new BrowserStore(sp.GetRequiredService<SqliteDatabase>(),
            sp.GetService<Func<DateTimeOffset>>()));
        builder.Services.AddSingleton<ISandboxUnitClient>(sp =>
        {
            var runtime = sp.GetRequiredService<MistyBerryAppRuntime>();
            return runtime.IsKernelHosted
                ? KernelSandboxUnitClient.CreateFromEnvironment()
                : new LocalSimulatedSandboxUnitClient(runtime.DataDir);
        });
        builder.Services.AddSingleton(sp => new BrowserSessionManager(
            sp.GetRequiredService<MistyBerryAppRuntime>(), sp.GetRequiredService<BrowserStore>(),
            sp.GetRequiredService<IMistyBerryKernelSdkClient>(), sp.GetRequiredService<ISandboxUnitClient>(),
            sp.GetService<Func<string, ICdpSessionController>>(), clock: sp.GetService<Func<DateTimeOffset>>(),
            scoutHandler: sp.GetService<Func<HttpMessageHandler>>(), selkies: sp.GetService<ISelkiesRuntime>(),
            logger: sp.GetService<ILogger<BrowserSessionManager>>()));
        builder.Services.AddHostedService<BrowserIdleReaper>();

        var app = builder.Build();
        try
        {
            var db = app.Services.GetRequiredService<SqliteDatabase>();
            await db.ApplyMigrationsAsync(SqliteEmbeddedMigrations.LoadFromAssembly(
                typeof(BrowserStore).Assembly, "MistyBerry.Browser.Server.Migrations."));
            app.UseMistyBerryGateway(new MistyBerryGatewayOptions { EnableWebSockets = true });
            app.Use(BrowserEndpoints.HandleRequestAsync);
            var sessions = app.Services.GetRequiredService<BrowserSessionManager>();
            BrowserEndpoints.Map(app, sessions, app.Services.GetRequiredService<BrowserStore>());
            McpServiceEndpoints.Map(app, sessions);
            sessions.MapVerification(app);
            app.MapMistyBerryLifecycleHooks(onShutdown: (_, ct) => sessions.ShutdownAllAsync(ct));
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }
}

/// <summary>
/// 定期回收没有观看者且已空闲的会话, 失败时保留后续回收机会
/// </summary>
/// <param name="sessions">应用进程共享的会话管理器</param>
/// <param name="logger">记录回收失败次数的宿主日志</param>
internal sealed class BrowserIdleReaper(BrowserSessionManager sessions, ILogger<BrowserIdleReaper> logger) : BackgroundService
{
    /// <summary>
    /// 每三十秒串行检查空闲状态, 停机时由会话管理器完成最终封存
    /// </summary>
    /// <param name="stoppingToken">宿主停止后中断等待的令牌</param>
    /// <returns>后台轮询任务</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await sessions.ReapIdleSessionsOnceAsync(stoppingToken);
            }
            catch (AggregateException ex)
            {
                logger.LogError("Failed to close {Count} idle browser sessions", ex.InnerExceptions.Count);
            }
        }
    }
}
