using System.Text.Json;
using System.Text.Json.Nodes;
using Harbor.AppSdk;
using Harbor.Sqlite;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Harbor.Mind.Server;

/// <summary>
/// 启动 Harbor Mind 主脑一期 Native AOT 常驻后端, 挂载私有 mind.db 迁移, 多模态对话网关与 Soma 后台神经巡检服务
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
        var builder = HarborAppHost.CreateAppBuilder(args);
        builder.AddHarborApp(MindJsonContext.Default);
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
            Path.Combine(sp.GetRequiredService<HarborAppRuntime>().DataDir, "mind.db")));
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
                "Harbor.Mind.Server.Migrations.")).ConfigureAwait(false);

            app.UseHarborGateway(new HarborGatewayOptions
            {
                RequireCallerByDefault = true,
                EnableWebSockets = false,
                AnonymousPaths = ["/_harbor/hooks/shutdown"],
            });
            app.Use(MindEndpoints.HandleRequestAsync);

            var store = app.Services.GetRequiredService<MindStore>();
            var cortex = app.Services.GetRequiredService<MindCortexService>();
            var speech = app.Services.GetRequiredService<IMindSpeechBridge>();
            var shutdown = app.Services.GetRequiredService<MindShutdownCoordinator>();

            MindEndpoints.Map(app, store, cortex, speech);
            app.MapHarborLifecycleHooks(onShutdown: (_, _) =>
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
    IHarborKernelSdkClient sdk,
    ILogger<MindSomaBackgroundDispatcher> logger)
{
 /// <summary>
 /// 对全部已登记账号执行一轮零大模型开销的纯 CPU 确定性 Soma 神经事件消费与状态同步
 /// </summary>
 /// <param name="ct">取消令牌</param>
 /// <returns>本轮成功完成委托核权与对账的账号数</returns>
    public async Task<int> ExecutePulseSweepOnceAsync(CancellationToken ct = default)
    {
        var accounts = await store.ListKnownAccountIdsAsync(ct).ConfigureAwait(false);
        var syncedCount = 0;

        foreach (var accountId in accounts)
        {
            try
            {
                // 零隐式调用方身份: 必须先向内核租赁有效且剥离 Sudo 的后台只读委托令牌
                var lease = await sdk.LeaseBackgroundDelegationAsync(
                    new HarborSdkBackgroundDelegationLeaseRequest(
                        accountId,
                        $"soma-sweep-{accountId}",
                        "mind.soma.digest",
                        TtlSeconds: 60),
                    ct).ConfigureAwait(false);

                var delegated = sdk.WithDelegatedTask(lease.DelegatedTaskToken);
                var (_, gateBefore) = await store.GetSomaSnapshotAsync(accountId, prefersEnglish: false, ct: ct)
                    .ConfigureAwait(false);

                var polled = await delegated.PollEventsAsync("os.*", gateBefore.LastEventCursor, limit: 32, ct)
                    .ConfigureAwait(false);

                foreach (var evt in polled.Items)
                {
                    // 响应用户在桌面浮层做出的拒绝或接地去皮决定
                    if (string.Equals(evt.Topic, "os.companion.decided", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleCompanionDecisionPayloadAsync(accountId, evt.PayloadJson, ct).ConfigureAwait(false);
                        continue;
                    }

                    var eval = await store.EvaluateAndCommitEventAsync(
                        accountId,
                        new MindSomaEventInput(
                            evt.Id,
                            evt.Topic,
                            DedupeKey: $"{evt.Topic}:{evt.Id / 10}",
                            SeverityStep: evt.Topic.Contains("health", StringComparison.OrdinalIgnoreCase) ? 2 : 1,
                            MetricValue: 1.0,
                            Summary: evt.Topic),
                        prefersEnglish: false,
                        ct).ConfigureAwait(false);

                    if (eval.Outcome == "breakdown_proposed" &&
                        !string.IsNullOrWhiteSpace(eval.ProposalTitle) &&
                        !string.IsNullOrWhiteSpace(eval.ProposalSummary))
                    {
                        await delegated.SubmitCompanionProposalAsync(
                            new HarborSdkCompanionProposalRequest(
                                DedupeKey: eval.DedupeKey,
                                Kind: evt.Topic.Contains("health", StringComparison.OrdinalIgnoreCase) ? "warning" : "proposal",
                                Title: eval.ProposalTitle!,
                                Summary: eval.ProposalSummary!,
                                TtlSeconds: 3600),
                            lease.DelegatedTaskToken,
                            ct).ConfigureAwait(false);
                    }
                }

                syncedCount++;
            }
            catch (HarborSdkException ex) when (ex.StatusCode == 403)
            {
                // 用户暂停或撤销后台委托时立即递增代次清理衍生引用, 绝不越权继续消费
                await store.RevokeAndAdvanceGenerationAsync(accountId, newGeneration: 0, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HarborSdkException or HttpRequestException or IOException or InvalidOperationException)
            {
                logger.LogDebug("Skipped background Soma sweep for account {AccountId}: {Reason}", accountId, ex.Message);
            }
        }

        return syncedCount;
    }

 /// <summary>
 /// 解析 os.companion.decided 事件载荷并在用户选择 ground 或 reject 时同步写入电子秤去皮基线
 /// </summary>
 /// <param name="accountId">账号标识</param>
 /// <param name="payloadJson">事件 JSON 文本</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>异步处理任务</returns>
    private async Task HandleCompanionDecisionPayloadAsync(long accountId, string? payloadJson, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return;
        }

        try
        {
            if (JsonNode.Parse(payloadJson) is JsonObject obj)
            {
                var decision = obj["decision"]?.ToString();
                var dedupeKey = obj["dedupeKey"]?.ToString();
                if (decision is "ground" or "reject" && !string.IsNullOrWhiteSpace(dedupeKey))
                {
                    await store.GroundModulatorAsync(
                        accountId,
                        new MindGroundRequest("EntropyCharge", dedupeKey, $"decision:{decision}"),
                        baselineMetric: 1.0,
                        prefersEnglish: false,
                        ct).ConfigureAwait(false);
                }
            }
        }
        catch (JsonException)
        {
        }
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
