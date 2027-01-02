using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 仅在内核转发期间有效的目录读取委托, 替换文件另需一次性单文件写授权
/// </summary>
/// <param name="Root">授权根目录</param>
/// <param name="Id">授权代次</param>
/// <param name="Cursor">上次已应用的文件游标</param>
/// <param name="Preview">前台预览的原件指纹</param>
/// <param name="Validate">交付前重新核验委托</param>
internal sealed record SourceScope(string Root, string Id, string? Cursor, string? Preview, Func<Task<bool>> Validate);

/// <summary>
/// 校验目录委托和后台只读元数据请求
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 对无人值守的目录读取执行负载让位和在途取消
    /// </summary>
    private readonly MistyBerry.HostBridge.ITidalExecutionGate tidalGate;

    /// <summary>
    /// 统一内核服务和直接构造的采样策略, 并发续期在短窗口内共享传感器读取
    /// </summary>
    /// <returns>后台微批使用的硬件门控</returns>
    internal static MistyBerry.HostBridge.ITidalExecutionGate CreateBatchGate() =>
        new MistyBerry.HostBridge.TidalExecutionGate(new MistyBerry.HostBridge.TidalGateOptions { ShareThermalSample = true });

    /// <summary>
    /// 轮转微批许可与无人值守读取的采样机会
    /// </summary>
    private readonly BatchPermitQueue permitQueue = new();

    /// <summary>
    /// 串行发布门控变更, 失败允许后续重新投递
    /// </summary>
    private readonly SemaphoreSlim pressureGate = new(1, 1);

    /// <summary>
    /// 最近一次已发布的暂停原因, 恢复后为运行状态
    /// </summary>
    private string? pressureReason;

    /// <summary>
    /// 当前暂停原因开始的单调时刻
    /// </summary>
    private long pressureSince;

    /// <summary>
    /// 每个目录代次只允许一项正在交换的请求, 撤权时尽快中止候选写入
    /// </summary>
    private readonly Dictionary<string, CancellationTokenSource> sourceReplacements = new(StringComparer.Ordinal);

    /// <summary>
    /// 仅公开暂停入口的原因类别, 不向订阅者泄露传感器值或请求数据
    /// </summary>
    /// <param name="paused">是否暂停派发</param>
    /// <param name="reason">门控首个触发原因, 未知原因按抢占处理</param>
    /// <returns>保持原布尔字段的压力事件正文</returns>
    internal static string PressurePayload(bool paused, string? reason)
    {
        if (!paused)
        {
            return """{"version":1,"paused":false}""";
        }
        var category = PressureCategory(reason);
        return $$"""{"version":1,"paused":true,"reason":"{{category}}"}""";
    }

    /// <summary>
    /// 将外部实现返回的信号约束到可记录的类别
    /// </summary>
    /// <param name="reason">采样返回的原因</param>
    /// <returns>可向订阅方披露的原因类别</returns>
    private static string PressureCategory(string? reason) =>
        reason is "foreground" or "cpu_high" or "thermal_high" or "low_power" or "sensor_fault" or "cooldown"
            or "memory_high" or "io_high" ? reason : "preempted";

    /// <summary>
    /// 按暂停状态去重, 同一暂停期间的冷却不覆盖触发原因, 投递失败允许下次重报
    /// </summary>
    /// <param name="paused">是否暂停派发</param>
    /// <param name="reason">暂停原因, 恢复时为空</param>
    /// <param name="ct">取消信号</param>
    /// <returns>通知任务</returns>
    private async Task ReportPressureAsync(bool paused, string? reason, CancellationToken ct)
    {
        await pressureGate.WaitAsync(ct);
        try
        {
            var state = paused ? PressureCategory(reason) : "running";
            if (state == pressureReason || pressureReason is not (null or "running" or "foreground") &&
                state is "foreground" or "cooldown")
            {
                return;
            }
            await bus.PublishInternalAsync("kernel", "os.resources.pressure", PressurePayload(paused, state), ct: ct);
            var now = Environment.TickCount64;
            if (pressureReason is not (null or "running"))
            {
                logger.LogInformation("后台派发让位 {Reason} 持续 {DurationMs} 毫秒", pressureReason, now - pressureSince);
            }
            pressureReason = state;
            pressureSince = now;
        }
        finally
        {
            pressureGate.Release();
        }
    }

    /// <summary>
    /// 为已验签的运行实例签发一次微批时限, 不下发传感器明细
    /// </summary>
    /// <param name="ctx">当前请求</param>
    /// <param name="identity">内核验证过的实例</param>
    /// <returns>微批派发状态</returns>
    private async Task<IResult> BatchPermitAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        var sample = await permitQueue.SampleAsync(identity.AppId, tidalGate, ctx.RequestAborted);
        if (sample == null)
        {
            return Results.Json(new MistyBerrySdkBatchPermit(false, 0), Sdk.MistyBerrySdkBatchPermit);
        }
        await ReportPressureAsync(sample.Inhibited, sample.Reason, ctx.RequestAborted);
        return Results.Json(new MistyBerrySdkBatchPermit(!sample.Inhibited && !tidalGate.IsInhibited,
            sample.SampledAtUtc.ToUnixTimeMilliseconds() + 800),
            Sdk.MistyBerrySdkBatchPermit);
    }

    /// <summary>
    /// 仅允许当前账号撤权, 允许已授权应用在无人值守时对账
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <param name="app">经过认证的软件标识</param>
    /// <param name="user">在途用户身份</param>
    /// <param name="path">请求操作和授权代次</param>
    /// <returns>委托响应</returns>
    private async Task<IResult> SourceGrantAsync(HttpContext ctx, string app, MistyBerryCallerIdentity? user, string path)
    {
        var ct = ctx.RequestAborted;
        var request = ctx.Request;
        if (request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken) ||
            request.Headers.ContainsKey(MistyBerryAppHost.HeaderTraceId) && user is not { AccountId: > 0 } ||
            supervisor.DevSessions.ContainsKey(app) || supervisor.DevSessions.ContainsKey("local-files") ||
            request.QueryString.HasValue || ctx.WebSockets.IsWebSocketRequest)
        {
            return Error(ctx, 403, "app_access_denied");
        }
        var account = user?.AccountId ?? 0;
        if (HttpMethods.IsPost(request.Method) && path.StartsWith("media-result/", StringComparison.Ordinal))
        {
            var mediaId = path["media-result/".Length..];
            return account > 0 && Guid.TryParseExact(mediaId, "N", out _) && await ConfirmMediaAsync(account, app, mediaId, ct)
                ? Results.NoContent() : Error(ctx, 403, "app_access_denied");
        }
        if (HttpMethods.IsGet(request.Method) && path is "grants" or "state")
        {
            var position = path == "state" ? await opsDb.QuerySingleOrDefaultAsync("""
                SELECT coalesce(min(sequence),0),coalesce(max(sequence),0) FROM os_event_log
                """, r => new JsonObject { ["first"] = r.GetInt64(0), ["last"] = r.GetInt64(1) }, cancellationToken: ct) : null;
            var items = await coreDb.QueryListAsync("""
                SELECT id,account_id,root,expires_at_ms,allow_preview,allow_media,derive,large_video,lineage,allow_publish
                FROM active_source_grants JOIN source_continuity ON grant_id=id
                WHERE app_id=$app AND ($account=0 OR account_id=$account) AND expires_at_ms>$now
                ORDER BY id
                """, row => new JsonObject
            {
                ["id"] = row.GetString(0),
                ["account"] = row.GetInt64(1),
                ["root"] = row.GetString(2),
                ["expires"] = row.GetInt64(3),
                ["preview"] = row.GetBoolean(4),
                ["media"] = row.GetBoolean(5),
                ["derive"] = row.GetBoolean(6),
                ["largeVideo"] = row.GetBoolean(7),
                ["lineage"] = row.GetString(8),
                ["allowPublish"] = row.GetBoolean(9)
            }, p =>
            {
                p.AddWithValue("$app", app);
                p.AddWithValue("$account", account);
                p.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            }, ct);
            if (position is not null)
            {
                position["grants"] = new JsonArray([.. items]);
                return Results.Json(position, KernelJsonContext.Default.JsonObject);
            }
            return Results.Json(new JsonArray([.. items]), KernelJsonContext.Default.JsonArray);
        }

        var parts = path.Split('/');
        if (parts[0] is "shared" or "shares" or "collections" or "links" && !await HasCapabilityAsync(app, "service.local-files.share", ct))
        {
            return Error(ctx, 403, "app_access_denied");
        }
        if (parts[0] == "links")
        {
            return await ExternalAccessAsync(ctx, app, account, parts);
        }
        if (parts[0] == "shares")
        {
            return await SharesAsync(ctx, app, account, parts);
        }
        if (parts[0] == "collections")
        {
            return await CollectionsAsync(ctx, app, account, parts);
        }
        string? receipt = null;
        var owner = account;
        var original = false;
        if (parts is ["shared", _, _] or ["shared", _, "render", _] && account > 0 && Guid.TryParseExact(parts[1], "N", out _))
        {
            var token = parts[1];
            var part = parts[^1];
            original = parts.Length == 3 && part != "info";
            var shared = await coreDb.QuerySingleOrDefaultAsync("""
                SELECT source_id,fingerprint,account_id FROM active_source_shares
                WHERE id=$token AND app_id=$app AND (account_id=$account OR recipient=$account) AND ($original=0 OR download=1)
                """, r => new { Id = r.GetString(0), Key = r.GetString(1), Owner = r.GetInt64(2) }, p =>
            {
                p.AddWithValue("$original", original);
                p.AddWithValue("$token", token);
                p.AddWithValue("$app", app);
                p.AddWithValue("$account", account);
            }, ct);
            if (shared is null)
            {
                return Error(ctx, 403, "app_access_denied");
            }
            receipt = token;
            owner = shared.Owner;
            parts = ["media", shared.Id, shared.Key + "-" + part];
        }
        var replace = parts is ["replace", _, { Length: 64 }] && parts[2].All(char.IsAsciiHexDigit) &&
            account > 0 && HttpMethods.IsPost(request.Method) && request.ContentLength is > 0 and <= 131072;
        var media = replace || parts.Length == 3 && parts[0] == "media";
        var detail = media && !replace ? parts[2].Split('-') : [];
        var preview = parts.Length == 3 && (account > 0 || media) &&
            (replace || parts[0] == "preview" && parts[2].Length == 64 && parts[2].All(char.IsAsciiHexDigit) ||
            media && detail is [var hash, var chunk] && hash.Length == 64 && hash.All(char.IsAsciiHexDigit) &&
            (chunk == "info" || uint.TryParse(chunk, out var number) && number <= int.MaxValue));
        if (parts.Length is < 2 or > 3 || !Guid.TryParseExact(parts[1], "N", out _) ||
            parts.Length == 3 && !preview && (parts[0] != "changes" || parts[2] != "start" &&
                !Guid.TryParseExact(parts[2], "N", out _) &&
                !(parts[2] is { Length: 33 } page && page[0] == 'p' && Guid.TryParseExact(page.AsSpan(1), "N", out _))))
        {
            return Error(ctx, 400, "invalid_request");
        }
        var id = parts[1];
        if (HttpMethods.IsDelete(request.Method) && account > 0 && parts[0] == "grants")
        {
            var deleted = await coreDb.ExecuteWriteAsync(
                "DELETE FROM source_grants WHERE id=$id AND app_id=$app AND account_id=$account", p =>
                {
                    p.AddWithValue("$id", id);
                    p.AddWithValue("$app", app);
                    p.AddWithValue("$account", account);
                }, ct);
            if (deleted > 0)
            {
                lock (sourceReplacements)
                {
                    if (sourceReplacements.TryGetValue(id, out var pending))
                    {
                        pending.Cancel();
                    }
                }
                await auditStore.RecordAsync("sources", "sources.revoke", $"app:{app}", account,
                    id, "success", "metadata", "unix", ct: ct);
                await bus.PublishInternalAsync("kernel", "os.sources.changed",
                    $$"""{"id":"{{id}}","version":1,"action":"revoked"}""", account, ct);
            }
            return Results.NoContent();
        }
        var check = parts is ["check", _] && HttpMethods.IsPost(request.Method) && request.ContentLength is > 0 and <= 32768;
        if (!replace && !check && (!HttpMethods.IsGet(request.Method) || !preview && parts[0] != "snapshot" && (parts[0] != "changes" || parts.Length != 3)))
        {
            return Error(ctx, 403, "app_access_denied");
        }
        var grant = await coreDb.QuerySingleOrDefaultAsync("""
            SELECT root,account_id,username,linux_uid,large_video,expires_at_ms FROM active_source_grants
            WHERE id=$id AND app_id=$app AND expires_at_ms>$now AND ($account=0 OR account_id=$account)
              AND ($account>0 OR $media=0 OR derive=1) AND ($preview=0 OR allow_preview=1) AND ($media=0 OR allow_media=1)
            """, row => new
        {
            Root = row.GetString(0),
            Expires = row.GetInt64(5),
            Large = row.GetBoolean(4),
            Caller = new MistyBerryCallerIdentity(row.GetInt64(1), row.GetString(2), checked((uint)row.GetInt64(3)),
                false, false, ctx.TraceIdentifier)
        }, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$app", app);
            p.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            p.AddWithValue("$account", owner);
            p.AddWithValue("$media", media);
            p.AddWithValue("$preview", preview);
        }, ct);
        if (grant is null)
        {
            return Error(ctx, 403, "app_access_denied");
        }
        var expires = grant.Expires;
        if (replace)
        {
            var input = await System.Text.Json.JsonSerializer.DeserializeAsync(request.Body, KernelJsonContext.Default.JsonObject, ct);
            if (input?["grantToken"]?.GetValue<string>() is not { Length: 64 } writeToken ||
                grant.Caller.LinuxUid is not { } uid || user?.LinuxUid is { } current && uid != current ||
                fileGrants.ConsumeWrite(writeToken, app, account, uid, grant.Root) is not { } write)
            {
                return Error(ctx, 403, "app_access_denied");
            }
            expires = Math.Min(expires, write.Expires);
            // 重新构造请求, 调用方无法指定路径或将文件选择器凭据带给另一个应用
            var forwarded = new JsonObject { ["target"] = write.Target, ["expires"] = expires, ["patch"] = input["patch"]?.DeepClone() };
            var bytes = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(forwarded, KernelJsonContext.Default.JsonObject);
            request.Body = new MemoryStream(bytes, writable: false);
            request.ContentLength = bytes.Length;
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(Math.Clamp(expires - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), 0, 15000)));
        ctx.RequestAborted = timeout.Token;
        ctx.Features.Set(new SourceScope(grant.Root, id, !preview && parts.Length == 3 ? parts[2] : null,
            preview ? parts[2] + (media && !replace && grant.Large ? "-extended" : "") : null, async () => (user is null || supervisor.ResolveCaller(app, request.Headers) == user) &&
            await coreDb.QuerySingleOrDefaultAsync(
            """
            SELECT 1 FROM active_source_grants WHERE id=$id AND app_id=$app AND expires_at_ms>$now
            AND ($receipt IS NULL OR EXISTS(SELECT 1 FROM active_source_shares
              WHERE id=$receipt AND source_id=$id AND app_id=$app AND (recipient=$viewer OR account_id=$viewer)
                AND ($original=0 OR download=1)))
            """,
            row => row.GetBoolean(0), p =>
            {
                p.AddWithValue("$id", id);
                p.AddWithValue("$viewer", account);
                p.AddWithValue("$original", original);
                p.AddWithValue("$receipt", (object?)receipt ?? DBNull.Value);
                p.AddWithValue("$app", app);
                p.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            }, timeout.Token)));
        try
        {
            if (account > 0)
            {
                tidalGate.PrioritizeForeground();
                await ReportPressureAsync(true, "foreground", ct);
                if (replace)
                {
                    lock (sourceReplacements)
                    {
                        if (!sourceReplacements.TryAdd(id, timeout))
                        {
                            return Error(ctx, 409, "file_changed");
                        }
                    }
                    if (!await ctx.Features.Get<SourceScope>()!.Validate())
                    {
                        return Error(ctx, 403, "app_access_denied");
                    }
                }
                await supervisor.ProxyHttpAsync(ctx, "local-files", "sources/snapshot", grant.Caller);
                if (replace && ctx.Response.StatusCode == StatusCodes.Status200OK)
                {
                    await RestrictVersionAsync(app, account, id, parts[2], ct);
                }
                await auditStore.RecordAsync("sources", replace ? "sources.replace" : preview ? "sources.preview" : "sources.snapshot", $"app:{app}",
                    grant.Caller.AccountId, id, ctx.Response.StatusCode == 200 ? "success" : "denied", ctx.TraceIdentifier, "unix", ct: ct);
                return Results.Empty;
            }
            var sample = await permitQueue.SampleAsync(app, tidalGate, timeout.Token);
            if (sample == null)
            {
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }
            await ReportPressureAsync(sample.Inhibited, sample.Reason, ct);
            if (sample.Inhibited)
            {
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }
            var completed = await tidalGate.RunPreemptibleAsync(async token =>
            {
                ctx.RequestAborted = token;
                await supervisor.ProxyHttpAsync(ctx, "local-files", "sources/snapshot", grant.Caller);
            }, timeout.Token);
            await auditStore.RecordAsync("sources", preview ? "sources.preview" : "sources.snapshot", $"app:{app}", grant.Caller.AccountId,
                id, completed && ctx.Response.StatusCode == 200 ? "success" : "denied", ctx.TraceIdentifier, "unix", ct: ct);
            if (!completed)
            {
                await ReportPressureAsync(true, tidalGate.LastSample?.Reason, ct);
            }
            if (!completed && !ctx.Response.HasStarted)
            {
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }
            return Results.Empty;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && !ctx.Response.HasStarted)
        {
            return Results.StatusCode(StatusCodes.Status504GatewayTimeout);
        }
        finally
        {
            if (replace)
            {
                lock (sourceReplacements)
                {
                    if (sourceReplacements.GetValueOrDefault(id) == timeout)
                    {
                        sourceReplacements.Remove(id);
                    }
                }
            }
            ctx.RequestAborted = ct;
        }
    }
}
