using System.Text.Json.Nodes;
using Harbor.AppSdk;
using Harbor.Kernel.Contracts;

namespace Harbor.Kernel.Packages;

/// <summary>
/// 仅在内核转发期间有效的只读目录委托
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
    private readonly Harbor.HostBridge.ITidalExecutionGate tidalGate = new Harbor.HostBridge.TidalExecutionGate();

    /// <summary>
    /// 记录已发布的负载状态, 监控期间的抢占也须通知订阅者
    /// </summary>
    private int pressure = -1;

    /// <summary>
    /// 汇总压力变化并且仅在切换时投递
    /// </summary>
    /// <param name="paused">是否暂停派发</param>
    /// <param name="ct">取消信号</param>
    /// <returns>通知任务</returns>
    private async Task ReportPressureAsync(bool paused, CancellationToken ct)
    {
        var state = paused ? 1 : 0;
        if (Interlocked.Exchange(ref pressure, state) != state)
        {
            await bus.PublishInternalAsync("kernel", "os.resources.pressure",
                paused ? """{"version":1,"paused":true}""" : """{"version":1,"paused":false}""", ct: ct);
        }
    }

    /// <summary>
    /// 为已验签的运行实例签发一次微批时限, 不下发传感器明细
    /// </summary>
    /// <param name="ctx">当前请求</param>
    /// <param name="identity">内核验证过的实例</param>
    /// <returns>微批派发状态</returns>
    private async Task<IResult> BatchPermitAsync(HttpContext ctx, HarborSdkContextResponse identity)
    {
        var sample = tidalGate.SampleNow();
        await ReportPressureAsync(sample.Inhibited, ctx.RequestAborted);
        ctx.Response.Headers.CacheControl = "no-store";
        return Results.Json(new HarborSdkBatchPermit(!sample.Inhibited, sample.SampledAtUtc.ToUnixTimeMilliseconds() + 800),
            Sdk.HarborSdkBatchPermit);
    }

    /// <summary>
    /// 仅允许当前账号撤权, 允许已授权应用在无人值守时对账
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <param name="app">经过认证的软件标识</param>
    /// <param name="user">在途用户身份</param>
    /// <param name="path">请求操作和授权代次</param>
    /// <returns>委托响应</returns>
    private async Task<IResult> SourceGrantAsync(HttpContext ctx, string app, HarborCallerIdentity? user, string path)
    {
        var ct = ctx.RequestAborted;
        var request = ctx.Request;
        if (request.Headers.ContainsKey(HarborAppHost.HeaderDelegatedTaskToken) ||
            request.Headers.ContainsKey(HarborAppHost.HeaderTraceId) && user is not { AccountId: > 0 } ||
            supervisor.DevSessions.ContainsKey(app) || supervisor.DevSessions.ContainsKey("local-files") ||
            request.QueryString.HasValue || ctx.WebSockets.IsWebSocketRequest)
        {
            return Error(ctx, 403, "app_access_denied");
        }
        var account = user?.AccountId ?? 0;
        if (HttpMethods.IsGet(request.Method) && path is "grants" or "state")
        {
            var position = path == "state" ? await opsDb.QuerySingleOrDefaultAsync("""
                SELECT coalesce(min(sequence),0),coalesce(max(sequence),0) FROM os_event_log
                """, r => new JsonObject { ["first"] = r.GetInt64(0), ["last"] = r.GetInt64(1) }, cancellationToken: ct) : null;
            var items = await coreDb.QueryListAsync("""
                SELECT id,account_id,root,expires_at_ms,allow_preview,allow_media,derive,large_video FROM active_source_grants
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
                ["largeVideo"] = row.GetBoolean(7)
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
        if (parts[0] is "shared" or "shares" or "collections" && !await HasCapabilityAsync(app, "service.local-files.share", ct))
        {
            return Error(ctx, 403, "app_access_denied");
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
        if (parts is ["shared", var token, var part] && account > 0 && Guid.TryParseExact(token, "N", out _))
        {
            var shared = await coreDb.QuerySingleOrDefaultAsync("""
                SELECT source_id,fingerprint,account_id FROM active_source_shares
                WHERE id=$token AND app_id=$app AND (account_id=$account OR recipient=$account)
                """, r => new { Id = r.GetString(0), Key = r.GetString(1), Owner = r.GetInt64(2) }, p =>
            {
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
        var media = parts.Length == 3 && parts[0] == "media";
        var detail = media ? parts[2].Split('-') : [];
        var preview = parts.Length == 3 && (account > 0 || media) &&
            (parts[0] == "preview" && parts[2].Length == 64 && parts[2].All(char.IsAsciiHexDigit) ||
            media && detail is [var hash, var chunk] && hash.Length == 64 && hash.All(char.IsAsciiHexDigit) &&
            (chunk == "info" || uint.TryParse(chunk, out var number) && number <= int.MaxValue));
        if (parts.Length is < 2 or > 3 || !Guid.TryParseExact(parts[1], "N", out _) ||
            parts.Length == 3 && !preview && (parts[0] != "changes" || parts[2] != "start" && !Guid.TryParseExact(parts[2], "N", out _)))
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
                await auditStore.RecordAsync("sources", "sources.revoke", $"app:{app}", account,
                    id, "success", "metadata", "unix", ct: ct);
                await bus.PublishInternalAsync("kernel", "os.sources.changed",
                    $$"""{"id":"{{id}}","version":1,"action":"revoked"}""", account, ct);
            }
            return Results.NoContent();
        }
        var check = parts is ["check", _] && HttpMethods.IsPost(request.Method) && request.ContentLength is > 0 and <= 32768;
        if (!check && (!HttpMethods.IsGet(request.Method) || !preview && parts[0] != "snapshot" && (parts[0] != "changes" || parts.Length != 3)))
        {
            return Error(ctx, 403, "app_access_denied");
        }
        var grant = await coreDb.QuerySingleOrDefaultAsync("""
            SELECT root,account_id,username,linux_uid,large_video FROM active_source_grants
            WHERE id=$id AND app_id=$app AND expires_at_ms>$now AND ($account=0 OR account_id=$account)
              AND ($account>0 OR $media=0 OR derive=1) AND ($preview=0 OR allow_preview=1) AND ($media=0 OR allow_media=1)
            """, row => new
        {
            Root = row.GetString(0),
            Large = row.GetBoolean(4),
            Caller = new HarborCallerIdentity(row.GetInt64(1), row.GetString(2), checked((uint)row.GetInt64(3)),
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
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        ctx.RequestAborted = timeout.Token;
        ctx.Features.Set(new SourceScope(grant.Root, id, !preview && parts.Length == 3 ? parts[2] : null,
            preview ? parts[2] + (media && grant.Large ? "-extended" : "") : null, async () => (user is null || supervisor.ResolveCaller(app, request.Headers) == user) &&
            await coreDb.QuerySingleOrDefaultAsync(
            """
            SELECT 1 FROM active_source_grants WHERE id=$id AND app_id=$app AND expires_at_ms>$now
            AND ($receipt IS NULL OR EXISTS(SELECT 1 FROM active_source_shares
              WHERE id=$receipt AND source_id=$id AND app_id=$app AND (recipient=$viewer OR account_id=$viewer)))
            """,
            row => row.GetBoolean(0), p =>
            {
                p.AddWithValue("$id", id);
                p.AddWithValue("$viewer", account);
                p.AddWithValue("$receipt", (object?)receipt ?? DBNull.Value);
                p.AddWithValue("$app", app);
                p.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            }, timeout.Token)));
        try
        {
            if (account > 0)
            {
                tidalGate.PrioritizeForeground();
                await ReportPressureAsync(true, ct);
                await supervisor.ProxyHttpAsync(ctx, "local-files", "sources/snapshot", grant.Caller);
                await auditStore.RecordAsync("sources", preview ? "sources.preview" : "sources.snapshot", $"app:{app}",
                    grant.Caller.AccountId, id, ctx.Response.StatusCode == 200 ? "success" : "denied", ctx.TraceIdentifier, "unix", ct: ct);
                return Results.Empty;
            }
            var sample = tidalGate.SampleNow();
            await ReportPressureAsync(sample.Inhibited, ct);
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
                await ReportPressureAsync(true, ct);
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
            ctx.RequestAborted = ct;
        }
    }
}
