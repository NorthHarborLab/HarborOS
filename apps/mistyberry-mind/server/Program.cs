using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Sqlite;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 启动 MistyBerry Mind 主脑一期 Native AOT 常驻后端, 挂载私有 mind.db 迁移, 多模态对话网关与 Soma 后台神经巡检服务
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
        builder.AddMistyBerryApp(MindJsonContext.Default);
        await using var app = await BuildAsync(builder).ConfigureAwait(false);
        await app.RunAsync().ConfigureAwait(false);
    }

 /// <summary>
 /// 注册主脑 SQLite 门控, Soma 存储, 脑核编排器, 语音桥接器及后台委托消费者并完成数据库迁移
 /// </summary>
 /// <param name="builder">已完成 SDK 注册的 WebApplicationBuilder</param>
 /// <returns>迁移就绪的 WebApplication 实例</returns>
    internal static async Task<WebApplication> BuildAsync(WebApplicationBuilder builder)
    {
        builder.Services.Configure<RouteHandlerOptions>(static options =>
        {
            options.ThrowOnBadRequest = true;
        });

        builder.Services.TryAddSingleton<MindShutdownCoordinator>();
        builder.Services.TryAddSingleton(static sp => new SqliteDatabase(
            Path.Combine(sp.GetRequiredService<MistyBerryAppRuntime>().DataDir, "mind.db")));
        builder.Services.TryAddSingleton(static sp => new MindStore(
            sp.GetRequiredService<SqliteDatabase>(),
            sp.GetService<Func<DateTimeOffset>>()));
        builder.Services.TryAddSingleton<IMindSpeechBridge, MindKernelSpeechClient>();
        builder.Services.TryAddSingleton<MindCortexService>();
        builder.Services.TryAddSingleton<MindSomaBackgroundDispatcher>();
        builder.Services.AddHostedService<MindSomaWorker>();

        var app = builder.Build();
        try
        {
            var db = app.Services.GetRequiredService<SqliteDatabase>();
            await db.ApplyMigrationsAsync(SqliteEmbeddedMigrations.LoadFromAssembly(
                typeof(MindStore).Assembly,
                "MistyBerry.Mind.Server.Migrations.")).ConfigureAwait(false);

            app.UseMistyBerryGateway(new MistyBerryGatewayOptions
            {
                RequireCallerByDefault = true,
                EnableWebSockets = false,
                AnonymousPaths = ["/_mistyberry/hooks/shutdown"],
            });
            app.Use(MindEndpoints.HandleRequestAsync);

            var store = app.Services.GetRequiredService<MindStore>();
            var cortex = app.Services.GetRequiredService<MindCortexService>();
            var speech = app.Services.GetRequiredService<IMindSpeechBridge>();
            var shutdown = app.Services.GetRequiredService<MindShutdownCoordinator>();

            MindEndpoints.Map(app, store, cortex, speech);
            app.MapMistyBerryLifecycleHooks(onShutdown: (_, _) =>
            {
                shutdown.SignalShutdown();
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
/// 按已授权账号逐个租赁短时后台只读委托令牌, 消费内核事件游标, 同步提议去皮回执并在击穿阈值时投递低打扰伴生卡片
/// </summary>
/// <param name="store">主脑私有存储门控</param>
/// <param name="sdk">内核系统能力 SDK 客户端</param>
/// <param name="logger">后台神经巡检日志</param>
internal sealed class MindSomaBackgroundDispatcher(
    MindStore store,
    IMistyBerryKernelSdkClient sdk,
    ILogger<MindSomaBackgroundDispatcher> logger)
{
 /// <summary>
 /// 对全部已登记账号执行一轮零大模型开销的纯 CPU 确定性 Soma 神经事件消费与状态同步
 /// </summary>
 /// <param name="ct">取消令牌</param>
 /// <returns>本轮成功完成委托核权与对账的账号数</returns>
    public async Task<int> ExecutePulseSweepOnceAsync(CancellationToken ct = default)
    {
        await store.ExpireDrillsAsync(ct);
        var accounts = await store.ListKnownAccountIdsAsync(ct).ConfigureAwait(false);
        var syncedCount = 0;

        foreach (var accountId in accounts)
        {
            try
            {
                // 零隐式调用方身份: 必须先向内核租赁有效且剥离 Sudo 的后台只读委托令牌
                var lease = await sdk.LeaseBackgroundDelegationAsync(
                    new MistyBerrySdkBackgroundDelegationLeaseRequest(
                        accountId,
                        $"soma-sweep-{accountId}",
                        "mind.soma.digest",
                        TtlSeconds: 60),
                    ct).ConfigureAwait(false);

                await store.SyncLeaseAsync(accountId, lease.Generation, ct);
                var delegated = sdk.WithDelegatedTask(lease.DelegatedTaskToken);
                var (_, gate) = await store.GetSomaSnapshotAsync(accountId, false, ct: ct);
                MistyBerrySdkEventPollResponse page;
                try
                {
                    page = await delegated.PollEventsAsync("os.*", gate.LastEventCursor, 32, ct);
                }
                catch (MistyBerrySdkException ex) when (ex.StatusCode == 410 && ex.ErrorCode == "event_cursor_expired")
                {
                    var snapshot = await sdk.ListCompanionProposalsAsync(lease.DelegatedTaskToken, ct);
                    await store.RecoverAsync(accountId, snapshot.Items, ct);
                    page = await delegated.PollEventsAsync("os.*", 0, 32, ct);
                }

                // 先补发上轮未确认的提议, 确保同一页的决定可以按内核编号关联
                if (page.Items.Any(e => e.Topic == "os.companion.decided"))
                {
                    await FlushAsync(lease, ct);
                }
                foreach (var evt in page.Items)
                {
                    var (step, decision) = Classify(evt);
                    await store.EvaluateAndCommitEventAsync(accountId,
                        new MindSomaEventInput(evt.Id, evt.Topic, evt.Topic, step, step, evt.Topic),
                        false, ct, decision);
                }
                await FlushAsync(lease, ct);
                syncedCount++;
                await store.DrillIfIdleAsync(accountId, delegated, lease.DelegatedTaskToken, ct);
                await store.GrowthIdleAsync(accountId, delegated, lease.DelegatedTaskToken, ct);
            }
            catch (MistyBerrySdkException ex) when (ex.StatusCode == 403 && ex.ErrorCode == "delegation_denied")
            {
                await store.SyncLeaseAsync(accountId, -1, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or IOException or InvalidOperationException)
            {
                logger.LogDebug("Skipped background Soma sweep for account {AccountId}: {Reason}", accountId, ex.Message);
            }
        }

        return syncedCount;
    }

    /// <summary>
    /// 在实际外发前复查委托代次, 断连后以相同投递键重试
    /// </summary>
    /// <param name="lease">本轮委托</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>本批投递任务</returns>
    private async Task FlushAsync(MistyBerrySdkBackgroundDelegationLeaseResponse lease, CancellationToken ct)
    {
        var pending = await store.PendingAsync(lease.AccountId, ct);
        if (pending.Count == 0)
        {
            return;
        }
        var wakeTask = await store.WakeTaskAsync(lease.AccountId, ct);
        var current = await sdk.LeaseBackgroundDelegationAsync(
            new MistyBerrySdkBackgroundDelegationLeaseRequest(lease.AccountId, wakeTask ?? $"soma-send-{lease.AccountId}", "mind.soma.digest", 60), ct);
        if (current.Generation != lease.Generation)
        {
            await store.SyncLeaseAsync(lease.AccountId, current.Generation, ct);
            throw new InvalidOperationException("delegation_changed");
        }
        foreach (var item in pending)
        {
            try
            {
                if (wakeTask is not null && await store.DeferAsync(lease.AccountId, item.Id, sdk.WithDelegatedTask(current.DelegatedTaskToken), ct))
                {
                    continue;
                }
                var proposal = await sdk.SubmitCompanionProposalAsync(item.Request, current.DelegatedTaskToken, ct);
                await store.ConfirmAsync(lease.AccountId, item.Id, proposal, ct);
            }
            catch (MistyBerrySdkException ex) when (ex.StatusCode == 429)
            {
                // 内核队列已满时保留原投递键, 继续消费可能释放队列的决定
                return;
            }
        }
    }

    /// <summary>
    /// 只让真实告警触发提议, 忽略恢复信号及伴生自身广播, 仅采纳本应用的决定
    /// </summary>
    /// <param name="evt">内核授权可见事件</param>
    /// <returns>告警阶梯和可选决定</returns>
    private static (int Step, (string Id, string Status)? Decision) Classify(MistyBerrySdkEvent evt)
    {
        try
        {
            if (JsonNode.Parse(evt.PayloadJson) is JsonObject payload)
            {
                if (evt.Topic == "os.companion.decided" && payload["appId"]?.ToString() == "mistyberry-mind" &&
                    payload["proposalId"]?.ToString() is { Length: > 0 } id &&
                    payload["decision"]?.ToString() is string status && status is "accepted" or "rejected" or "grounded")
                {
                    return (0, (id, status));
                }
                var step = evt.Topic switch
                {
                    "os.sources.changed" when payload["action"]?.ToString() == "granted" => 1,
                    "os.tasks.completed" when payload["version"]?.ToString() == "1" => 1,
                    "os.health.storage" => payload["level"]?.ToString() switch { "critical" => 3, "warning" => 2, _ => 0 },
                    "os.resources.pressure" when payload["paused"]?.ToString() == "true" &&
                        payload["reason"]?.ToString() is not ("foreground" or "cooldown") => 2,
                    "os.health.governance" when int.TryParse(payload["unresolvedOperations"]?.ToString(), out var ops) && ops > 0 ||
                        int.TryParse(payload["unconfirmedAi"]?.ToString(), out var bills) && bills > 0 => 2,
                    _ => 0
                };
                return (step, null);
            }
        }
        catch (JsonException)
        {
            // 畸形载荷只推进游标, 不进入下一层
        }
        return (0, null);
    }
}

/// <summary>
/// 在 daemon 常驻模式下周期驱动纯 CPU Soma Bus 后台事件对账, 绝不触发任何无授权大模型轮询烧钱
/// </summary>
/// <param name="dispatcher">单轮 Soma 委托对账器</param>
/// <param name="shutdown">关机钩子信号协调器</param>
/// <param name="logger">后台服务日志</param>
internal sealed class MindSomaWorker(
    MindSomaBackgroundDispatcher dispatcher,
    MindShutdownCoordinator shutdown,
    ILogger<MindSomaWorker> logger) : BackgroundService
{
 /// <summary>
 /// 默认纯本地事件游标巡检周期秒数
 /// </summary>
    private const int SweepIntervalSeconds = 20;

 /// <summary>
 /// 运行周期巡检直至收到宿主停止或内核关机钩子信号
 /// </summary>
 /// <param name="stoppingToken">宿主停机令牌</param>
 /// <returns>循环完成任务</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, shutdown.Token);
        var token = linked.Token;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(SweepIntervalSeconds));

        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                try
                {
                    await dispatcher.ExecutePulseSweepOnceAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Unexpected failure during Mind Soma background sweep");
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
    }
}
