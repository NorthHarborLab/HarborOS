using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using MistyBerry.AppSdk;
using MistyBerry.Sqlite;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 生成相册接口所需的无反射序列化元数据
/// </summary>
[JsonSerializable(typeof(JsonArray))]
[JsonSerializable(typeof(JsonObject))]
internal sealed partial class PhotoJson : JsonSerializerContext;

/// <summary>
/// 绑定相册后台和目录控制接口
/// </summary>
internal static class Program
{
    /// <summary>
    /// 在应用私有数据目录初始化相册服务
    /// </summary>
    /// <param name="args">启动参数</param>
    /// <returns>服务运行任务</returns>
    public static async Task Main(string[] args)
    {
        var builder = MistyBerryAppHost.CreateAppBuilder(args);
        var data = Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvAppDataDir) ?? throw new InvalidOperationException();
        using var db = new SqliteDatabase(Path.Combine(data, "photos.db"));
        var store = new PhotoStore(db);
        await store.InitializeAsync();
        using var sdk = MistyBerryKernelSdkClient.CreateFromEnvironment();
        IMistyBerryKernelSdkClient sdkClient = sdk;
        var sources = new SourceClient(sdkClient);
        builder.Services.AddSingleton(store);
        builder.Services.AddSingleton(_ => PhotoModelWorkers.CreatePool());
        builder.Services.AddSingleton(sp => new ClipModel(data, sp.GetRequiredService<MistyBerry.Inference.CpuInferencePool>()));
        builder.Services.AddSingleton(sp => new PhotoModelWorkers(shared: sp.GetRequiredService<MistyBerry.Inference.CpuInferencePool>()));
        builder.Services.AddSingleton(sdk);
        builder.Services.AddSingleton<IMistyBerryKernelSdkClient>(sdkClient);
        builder.Services.AddSingleton(sources);
        builder.AddMistyBerryApp(PhotoJson.Default);
        builder.Services.AddHostedService<PhotoWorker>();
        builder.Services.AddSingleton<LiveCollections>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<LiveCollections>());
        builder.Services.AddSingleton<MediaEngine>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<MediaEngine>());
        var app = builder.Build();
        new ImportQueue(data, store, sdk).Map(app);
        GalleryApi.MapSemantic(app, store, sdk, sources, app.Services.GetRequiredService<ClipModel>());
        GalleryApi.MapModels(app, store, app.Services.GetRequiredService<ClipModel>());
        using var updates = new SemaphoreSlim(1);
        app.Use(async (ctx, next) =>
        {
            if (HttpMethods.IsPost(ctx.Request.Method) && (ctx.Request.Path == "/albums" || ctx.Request.Path == "/collections"))
            {
                await updates.WaitAsync(ctx.RequestAborted);
                try
                {
                    await next(ctx);
                }
                finally
                {
                    updates.Release();
                }
                return;
            }
            await next(ctx);
        });
        app.Use(async (ctx, next) =>
        {
            try
            {
                if (ctx.Request.Path == "/_public-transfer")
                {
                    var result = await GalleryApi.ReceiveTransferAsync(ctx, store, sdk);
                    await result.ExecuteAsync(ctx);
                    return;
                }
                ctx.Features.Set(MistyBerryAppHost.RequireCaller(ctx));
                if (!ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderTraceId))
                {
                    throw new UnauthorizedAccessException();
                }
                ctx.Response.Headers.CacheControl = "no-store";
                await next(ctx);
            }
            catch (Exception) when (ctx.Response.HasStarted)
            {
                ctx.Abort();
            }
            catch (InvalidDataException)
            {
                ctx.Response.StatusCode = 422;
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException or FormatException)
            {
                ctx.Response.StatusCode = 400;
            }
            catch (UnauthorizedAccessException)
            {
                ctx.Response.StatusCode = 403;
            }
            catch (MistyBerrySdkException ex)
            {
                ctx.Response.StatusCode = ex.StatusCode;
            }
        });
        app.MapGet("/libraries/photos/roots", async (HttpContext ctx, CancellationToken ct) =>
        {
            var account = ctx.GetMistyBerryCaller().AccountId;
            if (account <= 0)
            {
                return Results.StatusCode(403);
            }
            var roots = new JsonArray();
            foreach (var grant in await sources.ListAsync(ct))
            {
                if (grant!["account"]!.GetValue<long>() == account)
                {
                    roots.Add((JsonNode)new JsonObject
                    {
                        ["id"] = grant["id"]!.GetValue<string>(),
                        ["root"] = grant["root"]!.GetValue<string>(),
                        ["expires"] = grant["expires"]!.GetValue<long>()
                    });
                }
            }
            return Results.Json(roots, PhotoJson.Default.JsonArray);
        });
        app.MapGet("/sources", async (HttpContext ctx, CancellationToken ct) =>
        {
            var account = ctx.GetMistyBerryCaller().AccountId;
            var grants = await sources.ListAsync(ct);
            var result = await store.StatusAsync(account, grants, ct);
            return Results.Json(result, PhotoJson.Default.JsonArray);
        });
        app.MapGet("/sources/{id}/search", async (HttpContext ctx, string id, string q) =>
        {
            if (!Guid.TryParseExact(id, "N", out _) || string.IsNullOrWhiteSpace(q) || q.Length > 120)
            {
                return Results.BadRequest();
            }
            var account = ctx.GetMistyBerryCaller().AccountId;
            var visible = await sources.SnapshotAsync(id, ctx.RequestAborted);
            var results = await store.FindAsync(account, id, q.Trim(), visible.Files, ctx.RequestAborted);
            var grants = await sources.ListAsync(ctx.RequestAborted);
            if (!grants.Any(g => g!["id"]!.GetValue<string>() == id && g["account"]!.GetValue<long>() == account))
            {
                return Results.StatusCode(403);
            }
            return Results.Json(results, PhotoJson.Default.JsonArray);
        });
        app.MapGet("/sources/{id}/preview", async (HttpContext ctx, string id, string path) =>
        {
            var account = ctx.GetMistyBerryCaller().AccountId;
            var key = await store.PreviewKeyAsync(id, account, path, ctx.RequestAborted);
            if (key is null || !Guid.TryParseExact(id, "N", out _))
            {
                return Results.StatusCode(403);
            }
            using var response = await sdkClient.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get,
                $"preview/{id}/{key}", ct: ctx.RequestAborted);
            var bytes = await response.Content.ReadAsByteArrayAsync(ctx.RequestAborted);
            return Results.Text(Convert.ToBase64String(bytes));
        });
        app.MapMethods("/sources/{id}", ["DELETE", "POST"], async (HttpContext ctx, string id) =>
        {
            if (!Guid.TryParseExact(id, "N", out _))
            {
                return Results.BadRequest();
            }
            var account = ctx.GetMistyBerryCaller().AccountId;
            var remove = HttpMethods.IsDelete(ctx.Request.Method);
            if (remove)
            {
                using var response = await sdkClient.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Delete,
                    $"grants/{id}", ct: ctx.RequestAborted);
            }
            await store.ChangeAsync(id, account, remove, ctx.RequestAborted);
            return Results.NoContent();
        });
        GalleryApi.Map(app, store, sources, sdk);
        await app.RunAsync();
    }
}

/// <summary>
/// 使用受控应用服务取得权威清单
/// </summary>
/// <param name="sdk">内核系统能力网关客户端抽象</param>
internal sealed class SourceClient(IMistyBerryKernelSdkClient sdk)
{
    /// <summary>
    /// 获取当前调用范围的全部有效许可
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>许可清单</returns>
    internal async Task<JsonArray> ListAsync(CancellationToken ct) =>
        (await ReadAsync("grants", ct)).AsArray();

    /// <summary>
    /// 在后台处理前后同步授权及事件进度
    /// </summary>
    /// <param name="store">相册存储</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>对账任务</returns>
    internal async Task SynchronizeAsync(PhotoStore store, CancellationToken ct)
    {
        var state = await ReadAsync("state", ct);
        await store.ReconcileAsync(state["grants"]!.AsArray(), ct, state["first"]!.GetValue<long>(), state["last"]!.GetValue<long>());
    }

    /// <summary>
    /// 按委托代次筛选支持的图片原件
    /// </summary>
    /// <param name="id">授权代次</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="cursor">非空时请求增量或首次对账</param>
    /// <returns>完整媒体清单或增量, 最后一页的检查点与目录物理标识</returns>
    internal async Task<(JsonArray Files, string? Cursor, JsonArray? Removed, string? Volume)> SnapshotAsync(
        string id, CancellationToken ct, string? cursor = null)
    {
        var response = await ReadAsync(cursor is null ? $"snapshot/{id}" : $"changes/{id}/{cursor}", ct);
        var volume = response["volume"]?.GetValue<string>();
        var files = new JsonArray();
        JsonArray? removed = response["removed"] is null ? null : [];
        while (true)
        {
            if (volume != response["volume"]?.GetValue<string>() || (removed is null) != (response["removed"] is null))
            {
                throw new InvalidDataException();
            }
            foreach (var file in response["files"]!.AsArray())
            {
                ct.ThrowIfCancellationRequested();
                if (Path.GetExtension(file!["path"]!.GetValue<string>()).ToLowerInvariant()
                    is ".jpg" or ".jpeg" or ".png" or ".webp" or ".heic" or ".heif" or ".avif" or ".gif" or ".tiff"
                    or ".tif" or ".dng" or ".nef" or ".arw" or ".cr2" or ".mp4" or ".m4v" or ".mov" or ".webm" or ".mkv" or ".avi")
                {
                    files.Add(file.DeepClone());
                }
            }
            if (response["removed"] is JsonArray deleted)
            {
                foreach (var key in deleted)
                {
                    removed!.Add(key!.DeepClone());
                }
            }
            if (response["nextPage"]?.GetValue<string>() is not { } ticket)
            {
                return (files, response["cursor"]?.GetValue<string>(), removed, volume);
            }
            if (ticket.Length != 33 || ticket[0] != 'p' || !Guid.TryParseExact(ticket.AsSpan(1), "N", out _))
            {
                throw new InvalidDataException();
            }
            response = await ReadAsync($"changes/{id}/{ticket}", ct);
        }
    }

    /// <summary>
    /// 读取受内核监管的元数据响应
    /// </summary>
    /// <param name="path">只读子路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>解析后的响应</returns>
    private async Task<JsonNode> ReadAsync(string path, CancellationToken ct)
    {
        using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, path, ct: ct);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) ?? throw new JsonException();
    }
}

/// <summary>
/// 关窗后仍按租约对账的相册工作器
/// </summary>
/// <param name="store">相册私库</param>
/// <param name="sources">委托来源服务</param>
/// <param name="logger">脱敏日志</param>
/// <param name="sdk">内核算力和任务接口客户端抽象</param>
internal sealed class PhotoWorker(PhotoStore store, SourceClient sources, ILogger<PhotoWorker> logger, IMistyBerryKernelSdkClient sdk) : BackgroundService
{
    /// <summary>
    /// 获取统一的毫秒时钟
    /// </summary>
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>
    /// 将全应用的脱敏任务状态同步到任务中心, 展示通道故障不改变作业结果
    /// </summary>
    /// <param name="status">当前状态</param>
    /// <param name="ct">停止信号</param>
    /// <returns>上报任务</returns>
    private async Task ReportAsync(string status, CancellationToken ct)
    {
        try
        {
            await sdk.UpsertTaskAsync(new MistyBerrySdkTaskUpsertRequest("library-scan", "MistyBerry Photos", status,
                status == "completed" ? 100 : 0), ct);
        }
        catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or OperationCanceledException)
        {
            logger.LogDebug("任务状态暂时无法送达");
        }
    }

    /// <summary>
    /// 挂载根身份变更视为原卷离线, 不按空目录删除已有整理
    /// </summary>
    /// <param name="lease">当前授权任务</param>
    /// <param name="ct">任务取消信号</param>
    /// <returns>原卷清单或经过隐私排除的空清单</returns>
    private async Task<ScanResult> ReadScanAsync(ScanLease lease, CancellationToken ct)
    {
        var photos = await sources.SnapshotAsync(lease.Id, ct, lease.Cursor);
        if (lease.Volume is not null && photos.Volume is not null && lease.Volume != photos.Volume)
        {
            throw new IOException("原目录卷不可用");
        }
        return new ScanResult(lease, photos.Files, photos.Cursor, photos.Removed, photos.Volume);
    }

    /// <summary>
    /// 按账号上限并行读取各目录的完整快照, 离线目录独立退避, 限流和取消中止整个批次
    /// </summary>
    /// <param name="store">保存失败租约与重试时间的私库</param>
    /// <param name="leases">本批同账号已领取的目录</param>
    /// <param name="limit">可同时读取的目录数, 每个目录内部仍顺序分页</param>
    /// <param name="read">读取并核验单一目录所有页面的操作</param>
    /// <param name="ct">本轮超时或关停信号</param>
    /// <returns>按领取顺序返回的有效快照, 失败项不参与合并</returns>
    internal static async Task<List<ScanResult>> ReadBatchAsync(PhotoStore store, IReadOnlyList<ScanLease> leases,
        int limit, Func<ScanLease, CancellationToken, Task<ScanResult>> read, CancellationToken ct)
    {
        var results = new ScanResult?[leases.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = limit, CancellationToken = ct };
        await Parallel.ForEachAsync(Enumerable.Range(0, leases.Count), options, async (index, token) =>
        {
            var current = leases[index];
            try
            {
                results[index] = await read(current, token);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException or MistyBerrySdkException { StatusCode: not 429 })
            {
                await store.FailAsync(current, Now, token);
            }
        });
        return results.OfType<ScanResult>().ToList();
    }

    /// <summary>
    /// 每轮只处理同一账号的有界目录任务, 部分目录离线时仍允许其他目录完成
    /// </summary>
    /// <param name="stoppingToken">停止信号</param>
    /// <returns>持续运行任务</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        long nextBackupCleanup = 0;
        do
        {
            ScanLease? lease = null;
            var due = new List<ScanLease>();
            var limit = 1;
            using var batch = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            batch.CancelAfter(TimeSpan.FromSeconds(25));
            try
            {
                if (Now >= nextBackupCleanup)
                {
                    await store.ExpireBackupsAsync(batch.Token);
                    nextBackupCleanup = Now + 300000;
                }
                await sources.SynchronizeAsync(store, batch.Token);
                if (!await sdk.RunLowPriorityBatchAsync(async token =>
                {
                    lease = await store.ClaimAsync(Now, token);
                    if (lease is not null)
                    {
                        due.Add(lease);
                        var configured = (await store.ReadConcurrencyAsync(lease.Account, token)).Scan;
                        limit = MediaSchedule.Apply(configured, store.Metrics.Schedule.Limit);
                        if (limit > 1)
                        {
                            due.AddRange(await store.ClaimPeersAsync(lease, Now, token, limit - 1));
                        }
                    }
                }, batch.Token))
                {
                    store.Metrics.Schedule.Observe(false);
                    continue;
                }
                store.Metrics.Schedule.Observe(true);
                if (lease is not null)
                {
                    await ReportAsync("running", batch.Token);
                    var scans = await ReadBatchAsync(store, due, limit, ReadScanAsync, batch.Token);
                    if (scans.Count == 0)
                    {
                        await ReportAsync("failed", batch.Token);
                        continue;
                    }
                    if (scans.Any(scan => scan.Files.Count > 0 || scan.Removed is not { Count: 0 }))
                    {
                        // 完整合并之前补查其余目录, 不把用户跨根移动误判为删除后重新添加。
                        List<ScanLease> peers = [];
                        if (!await sdk.RunLowPriorityBatchAsync(async token =>
                        {
                            peers = await store.ClaimPeersAsync(lease, Now, token);
                        }, batch.Token))
                        {
                            store.Metrics.Schedule.Observe(false);
                            await ReportAsync("cancelled", batch.Token);
                            continue;
                        }
                        scans.AddRange(await ReadBatchAsync(store, peers, limit, ReadScanAsync, batch.Token));
                    }
                    await sources.SynchronizeAsync(store, batch.Token);
                    var completed = await store.CommitScansAsync(scans, Now, batch.Token, sdk);
                    await ReportAsync(completed ? "completed" : "cancelled", batch.Token);
                }
            }
            catch (MistyBerrySdkException ex) when (ex.StatusCode == 429)
            {
                store.Metrics.Schedule.Observe(false);
                await ReportAsync("cancelled", stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("相册对账失败 {Reason}", ex.GetType().Name);
                if (lease is not null)
                {
                    await ReportAsync("failed", stoppingToken);
                    try
                    {
                        await store.FailAsync(lease, Now, stoppingToken);
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException)
                    {
                        // 存储暂时不可写时保留租约, 恢复后由下一轮接管
                    }
                }
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
