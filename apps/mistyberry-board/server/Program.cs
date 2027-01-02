using MistyBerry.AppSdk;
using MistyBerry.Sqlite;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MistyBerry.Board.Server;

/// <summary>
/// 启动个人白板 Native AOT 后端进程, 挂载嵌入式 SQLite 迁移, 账号隔离网关与常驻到期提醒服务
/// </summary>
internal static class Program
{
    /// <summary>
    /// 构建监听内核 Unix 套接字或显式本地回环端口的精简宿主并运行至停机
    /// </summary>
    /// <param name="args">命令行启动参数</param>
    /// <returns>进程退出异步任务</returns>
    public static async Task Main(string[] args)
    {
        var builder = MistyBerryAppHost.CreateAppBuilder(args);
        builder.AddMistyBerryApp(BoardJsonContext.Default);
        await using var app = await BuildAsync(builder).ConfigureAwait(false);
        await app.RunAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// 注册白板数据库, 事件中心, 提醒派发器及 REST 与受控 MCP 路由并执行启动前迁移
    /// </summary>
    /// <param name="builder">已完成 SDK 宿主注册的构建器</param>
    /// <returns>迁移就绪的 WebApplication 实例</returns>
    internal static async Task<WebApplication> BuildAsync(WebApplicationBuilder builder)
    {
        builder.Services.Configure<RouteHandlerOptions>(static options =>
        {
            options.ThrowOnBadRequest = true;
        });

        builder.Services.TryAddSingleton<BoardShutdownCoordinator>();
        builder.Services.TryAddSingleton<BoardEventHub>();
        builder.Services.TryAddSingleton(static sp => new SqliteDatabase(
            Path.Combine(sp.GetRequiredService<MistyBerryAppRuntime>().DataDir, "board.db")));
        builder.Services.TryAddSingleton(static sp => new BoardStore(
            sp.GetRequiredService<SqliteDatabase>(),
            sp.GetRequiredService<MistyBerryAppRuntime>().DataDir,
            sp.GetRequiredService<BoardEventHub>(),
            sp.GetService<Func<DateTimeOffset>>()));
        builder.Services.TryAddSingleton<BoardReminderDispatcher>();
        builder.Services.AddHostedService<BoardReminderWorker>();

        var app = builder.Build();
        try
        {
            var db = app.Services.GetRequiredService<SqliteDatabase>();
            await db.ApplyMigrationsAsync(SqliteEmbeddedMigrations.LoadFromAssembly(
                typeof(BoardStore).Assembly,
                "MistyBerry.Board.Server.Migrations.")).ConfigureAwait(false);

            app.UseMistyBerryGateway(new MistyBerryGatewayOptions
            {
                RequireCallerByDefault = true,
                EnableWebSockets = false,
                AnonymousPaths = ["/_mistyberry/hooks/shutdown"],
            });
            app.Use(BoardEndpoints.HandleRequestAsync);

            var store = app.Services.GetRequiredService<BoardStore>();
            var events = app.Services.GetRequiredService<BoardEventHub>();
            var shutdown = app.Services.GetRequiredService<BoardShutdownCoordinator>();

            BoardEndpoints.Map(app, store, events, shutdown);
            McpServiceEndpoints.Map(app, store);
            app.MapMistyBerryLifecycleHooks(onShutdown: (_, _) =>
            {
                shutdown.SignalShutdown();
                events.CompleteAll();
                return Task.CompletedTask;
            });

            return app;
        }
        catch
        {
            await app.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}

/// <summary>
/// 扫描到期的白板任务提醒并通过内核 SDK 客户端尽力投递桌面系统通知
/// </summary>
/// <param name="store">白板数据存储层</param>
/// <param name="sdk">内核系统能力 SDK 客户端</param>
/// <param name="logger">提醒派发日志</param>
internal sealed class BoardReminderDispatcher(
    BoardStore store,
    IMistyBerryKernelSdkClient sdk,
    ILogger<BoardReminderDispatcher> logger)
{
    /// <summary>
    /// 执行一轮到期提醒认领与尽力通知发送, 离线或未获通知能力授权时不中断进程
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>本轮实际触发提醒的任务数量</returns>
    public async Task<int> ExecuteSweepOnceAsync(CancellationToken cancellationToken = default)
    {
        var fired = await store.ClaimDueRemindersAsync(cancellationToken).ConfigureAwait(false);
        foreach (var item in fired)
        {
            try
            {
                var severity = item.Priority is "urgent" or "high" ? "warning" : "info";
                var title = $"个人白板提醒: {item.Title}";
                var body = $"工作空间 [{item.WorkspaceName}] 中的任务 ({item.Title}) 已到达设定提醒时间";
                await sdk.SendNotificationAsync(
                        new MistyBerrySdkNotificationRequest(title, body, severity),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or IOException or InvalidOperationException)
            {
                logger.LogWarning("Best-effort board reminder notification skipped for task {TaskId}: {Error}", item.TaskId, ex.Message);
            }
        }

        return fired.Count;
    }
}

/// <summary>
/// 在 daemon 常驻生命周期下每 15 秒轮询一次任务提醒并在收到关机钩子时平滑停止
/// </summary>
/// <param name="dispatcher">单轮提醒扫描与通知派发器</param>
/// <param name="shutdown">关机钩子信号协调器</param>
/// <param name="logger">后台服务日志</param>
internal sealed class BoardReminderWorker(
    BoardReminderDispatcher dispatcher,
    BoardShutdownCoordinator shutdown,
    ILogger<BoardReminderWorker> logger) : BackgroundService
{
    /// <summary>
    /// 默认周期提醒扫描间隔秒数
    /// </summary>
    private const int SweepIntervalSeconds = 15;

    /// <summary>
    /// 运行 PeriodicTimer 循环直至宿主停止或内核发送关机钩子回调
    /// </summary>
    /// <param name="stoppingToken">宿主停机令牌</param>
    /// <returns>后台循环完成任务</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, shutdown.Token);
        var token = linkedCts.Token;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(SweepIntervalSeconds));

        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                try
                {
                    await dispatcher.ExecuteSweepOnceAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Unexpected failure during board reminder sweep");
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
    }
}
