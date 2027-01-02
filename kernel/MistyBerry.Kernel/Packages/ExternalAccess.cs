using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Gateway;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 仅在途发布者能管理外部链接, 后台只能核销本应用绑定的单次访客票据
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 核销内核签发的匿名受限身份或执行当前发布者的链接管理操作
    /// </summary>
    /// <param name="ctx">已认证的套接字请求</param>
    /// <param name="app">当前软件实例标识</param>
    /// <param name="account">在途身份或零</param>
    /// <param name="parts">已分段的服务路径</param>
    /// <returns>受限的链接信息</returns>
    private async Task<IResult> ExternalAccessAsync(HttpContext ctx, string app, long account, string[] parts)
    {
        var ct = ctx.RequestAborted;
        var request = ctx.Request;
        ctx.Response.Headers.CacheControl = "no-store";
        var origin = ExternalTransfers.Origin(options);
        if (account == 0 && parts is ["links", "redeem"] && HttpMethods.IsPost(request.Method)
            && request.ContentLength is > 0 and <= 1024 && origin is not null)
        {
            var payload = await JsonSerializer.DeserializeAsync(request.Body, KernelJsonContext.Default.JsonObject, ct);
            if (!ticketStore.TryConsumeTicket(payload?["ticket"]?.ToString() ?? "", "external-transfer/" + app, out var id))
            {
                return Error(ctx, 403, "app_access_denied");
            }
            var bound = await coreDb.QuerySingleOrDefaultAsync("""
                SELECT id,source_id,fingerprint,account_id,expires,backup FROM active_external_transfers
                WHERE id=$id AND app_id=$app
                """, r => new JsonObject
            {
                ["id"] = r.GetString(0), ["source"] = r.GetString(1),
                ["key"] = r.IsNull(2) ? null : r.GetString(2), ["account"] = r.GetInt64(3), ["expires"] = r.GetInt64(4),
                ["backup"] = r.GetBoolean(5)
            }, p =>
            {
                p.AddWithValue("$id", id);
                p.AddWithValue("$app", app);
            }, ct);
            return bound is null ? Error(ctx, 403, "app_access_denied") : Results.Json(bound, KernelJsonContext.Default.JsonObject);
        }
        if (account <= 0)
        {
            return Error(ctx, 403, "app_access_denied");
        }
        if (parts.Length == 1 && HttpMethods.IsGet(request.Method))
        {
            var rows = await coreDb.QueryListAsync("""
                SELECT id,source_id,fingerprint,expires,backup FROM active_external_transfers
                WHERE account_id=$account AND app_id=$app ORDER BY created DESC
                """, r => new JsonObject
            {
                ["id"] = r.GetString(0), ["source"] = r.GetString(1),
                ["key"] = r.IsNull(2) ? null : r.GetString(2), ["expires"] = r.GetInt64(3),
                ["backup"] = r.GetBoolean(4)
            }, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$app", app);
            }, ct);
            return Results.Json(new JsonObject { ["enabled"] = origin is not null, ["items"] = new JsonArray([.. rows]) },
                KernelJsonContext.Default.JsonObject);
        }
        if (parts.Length == 2 && HttpMethods.IsDelete(request.Method) && Guid.TryParseExact(parts[1], "N", out _))
        {
            var removed = await coreDb.ExecuteWriteAsync("""
                DELETE FROM external_transfers WHERE id=$id AND source_id IN
                (SELECT id FROM source_grants WHERE account_id=$account AND app_id=$app)
                """, p =>
            {
                p.AddWithValue("$id", parts[1]);
                p.AddWithValue("$account", account);
                p.AddWithValue("$app", app);
            }, ct);
            if (removed != 1)
            {
                return Error(ctx, 403, "app_access_denied");
            }
            await auditStore.RecordAsync("sources", "external.revoke", $"app:{app}", account, parts[1],
                "success", ctx.TraceIdentifier, "unix", ct: ct);
            return Results.NoContent();
        }
        if (origin is null || parts.Length != 1 || !HttpMethods.IsPost(request.Method) || request.ContentLength is not (> 0 and <= 2048))
        {
            return Error(ctx, 403, "app_access_denied");
        }
        var input = await JsonSerializer.DeserializeAsync(request.Body, KernelJsonContext.Default.JsonObject, ct);
        var key = input?["key"]?.ToString();
        var source = input?["source"]?.ToString();
        var kind = input?["kind"]?.ToString();
        if (!Guid.TryParseExact(source, "N", out _) || input?["days"] is not JsonValue days ||
            !days.TryGetValue<int>(out var duration) || duration is not (1 or 7 or 30) ||
            (kind is "drop" or "backup" ? key is not null : kind != "view" || key is not { Length: 64 } || !key.All(char.IsAsciiHexDigit)))
        {
            return Error(ctx, 400, "invalid_request");
        }
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        if (input["code"] is not JsonValue flag || !flag.TryGetValue<bool>(out var pin) || kind == "backup" && !pin)
        {
            return Error(ctx, 400, "invalid_request");
        }
        var code = pin ? Convert.ToHexString(RandomNumberGenerator.GetBytes(6)) : "";
        var link = Guid.NewGuid().ToString("N");
        var created = await coreDb.ExecuteWriteAsync("""
            INSERT INTO external_transfers(id,digest,source_id,fingerprint,expires,created,backup)
            SELECT $id,$digest,g.id,$key,min(g.expires_at_ms,$expires),unixepoch('subsec')*1000,$backup
            FROM active_source_grants g WHERE g.account_id=$account AND g.app_id=$app AND g.id=$source
              AND g.derive=1 AND g.allow_publish=1 AND g.allow_media=1 AND g.allow_preview=1
              AND g.expires_at_ms>unixepoch('subsec')*1000
              AND (SELECT count(*) FROM active_external_transfers WHERE app_id=$app AND account_id=$account)<128
            """, p =>
        {
            p.AddWithValue("$id", link);
            p.AddWithValue("$digest", ExternalTransfers.Digest(token + code));
            p.AddWithValue("$backup", kind == "backup" ? 1 : 0);
            p.AddWithValue("$source", source);
            p.AddWithValue("$key", (object?)key ?? DBNull.Value);
            p.AddWithValue("$account", account);
            p.AddWithValue("$app", app);
            p.AddWithValue("$expires", DateTimeOffset.UtcNow.AddDays(duration).ToUnixTimeMilliseconds());
        }, ct);
        if (created != 1)
        {
            return Error(ctx, 403, "app_access_denied");
        }
        await auditStore.RecordAsync("sources", "external." + kind, $"app:{app}", account, link,
            "success", ctx.TraceIdentifier, "unix", ct: ct);
        var suffix = code.Length == 0 ? "" : "/code";
        if (kind == "backup")
        {
            // 同一代目录授权的手机客户端可在换发链接后复用本地回执, 不暴露账号和目录标识
            suffix += "/" + ExternalTransfers.Digest(source!)[..32];
        }
        return Results.Json(new JsonObject { ["id"] = link, ["url"] = $"{origin}/public-transfer#{kind}/{token}{suffix}", ["code"] = code },
            KernelJsonContext.Default.JsonObject);
    }
}

/// <summary>
/// 对匿名移交仅提供固定的后端路径, 不建立用户会话或转发桌面授权
/// </summary>
public sealed partial class AppProcessSupervisor
{
    /// <summary>
    /// 向正在运行的正式实例发出单次, 无身份头的匿名委托
    /// </summary>
    /// <param name="app">已签名的目标应用</param>
    /// <param name="ticket">仅供目标实例经本地套接字核销的一次性票据</param>
    /// <param name="body">已限制大小的来件或空正文</param>
    /// <param name="ct">超时及中止信号</param>
    /// <returns>由调用方负责释放的受限后端响应</returns>
    internal async Task<HttpResponseMessage?> TransferAsync(string app, string ticket, byte[] body, CancellationToken ct)
    {
        Instance? entry;
        lock (registry)
        {
            if (DevSessions.ContainsKey(app) || !instances.TryGetValue(app, out entry) ||
                entry.Child.HasExited || entry.Policy?.Lifecycle != "daemon")
            {
                return null;
            }
            Interlocked.Increment(ref entry.Active);
        }
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, "http://mistyberry-app.local/_public-transfer");
            message.Headers.Add("X-MistyBerry-Transfer", ticket);
            message.Content = new ByteArrayContent(body);
            return await entry.Client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        finally
        {
            Interlocked.Decrement(ref entry.Active);
        }
    }
}
