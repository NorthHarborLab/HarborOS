using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 将文件发现和任务管理路由到经过前台单次授权的处理器
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 将短期引用绑定到原应用, 账号, 目录授权和物理文件版本
    /// </summary>
    /// <param name="Account">签发引用的账号</param>
    /// <param name="App">获得只读授权的应用</param>
    /// <param name="Token">文件选择器签发的原目录授权</param>
    /// <param name="Key">服务返回的版本指纹</param>
    /// <param name="Until">不得超过原授权期限的过期毫秒时间</param>
    private sealed record DiscoveredFile(long Account, string App, string Token, string Key, long Until);

    /// <summary>
    /// 待查询的有限期结果, 随内核重启清空
    /// </summary>
    private readonly Dictionary<string, DiscoveredFile> discoveries = [];

    /// <summary>
    /// 只接受已绑定到本次前台调用的工具和账号
    /// </summary>
    /// <param name="ctx">前台工具请求</param>
    /// <param name="identity">认证的应用</param>
    /// <param name="call">已校验参数摘要的单次工具票</param>
    /// <param name="ct">调用撤销或超时信号</param>
    /// <returns>可公开的任务摘要, 文件名或限时引用</returns>
    private async Task<string> McpFilesTasksAsync(HttpContext ctx, MistyBerrySdkContextResponse identity, McpToolCall call, CancellationToken ct)
    {
        var app = identity.AppId;
        if (call.Account <= 0 || supervisor.DevSessions.ContainsKey(app) ||
            supervisor.ResolveCaller(app, ctx.Request.Headers) is not { } caller || caller.AccountId != call.Account)
        {
            throw new UnauthorizedAccessException();
        }
        if (call.Name is "tasks.get" or "tasks.cancel" or "tasks.retry")
        {
            return await McpTaskAsync(ctx, app, call, ct);
        }
        if (caller.LinuxUid is not { } uid || supervisor.DevSessions.ContainsKey("local-files") ||
            call.Name is not ("files.search" or "files.stat" or "files.locate"))
        {
            throw new UnauthorizedAccessException();
        }
        var args = call.Arguments;
        var body = new JsonObject { ["action"] = call.Name };
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var until = now + 120000;
        string token;
        if (call.Name == "files.search")
        {
            token = args["grantToken"]!.GetValue<string>();
            body["query"] = args["query"]!.GetValue<string>();
            body["limit"] = args["limit"]?.GetValue<int>() ?? 10;
        }
        else
        {
            lock (discoveries)
            {
                if (!discoveries.TryGetValue(args["reference"]!.GetValue<string>(), out var item) ||
                    item.Account != call.Account || item.App != app || item.Until <= now)
                {
                    throw new UnauthorizedAccessException();
                }
                token = item.Token;
                body["key"] = item.Key;
                until = item.Until;
            }
        }
        var grant = ResolveDiscoveryGrant(fileGrants, token, app, call.Account, uid);
        until = Math.Min(until, grant.ExpiresAtMs);
        body["until"] = until;
        async Task<bool> ValidateAsync() => until > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() &&
            supervisor.ResolveCaller(app, ctx.Request.Headers) == caller && fileGrants.Resolve(token, app) == grant &&
            await coreDb.QueryScalarInt64Async("""
                SELECT count(*) FROM installed_apps i JOIN accounts a ON a.id=$account AND a.status='active' AND a.linux_uid=$uid
                JOIN app_capability_grants g ON g.app_id=$app AND g.capability='service.local-files.discovery'
                WHERE i.app_id IN ($app,'local-files') AND i.enabled=1 AND
                 (a.is_admin=1 OR EXISTS(SELECT 1 FROM user_app_grants u WHERE u.account_id=a.id AND u.app_id=i.app_id))
                """, p =>
            {
                p.AddWithValue("$account", call.Account);
                p.AddWithValue("$app", app);
                p.AddWithValue("$uid", (long)uid);
            }, ct) == 2;
        if (!await ValidateAsync())
        {
            throw new UnauthorizedAccessException();
        }
        var bytes = Encoding.UTF8.GetBytes(body.ToJsonString());
        using var payload = new MemoryStream(bytes, false);
        using var reply = new MemoryStream(new byte[49152], true);
        reply.SetLength(0);
        var proxy = new DefaultHttpContext { RequestServices = ctx.RequestServices, RequestAborted = ct };
        proxy.Features.Set(new SourceScope(grant.TargetPath, Guid.NewGuid().ToString("N"), null, null, ValidateAsync));
        proxy.Request.Method = "POST";
        proxy.Request.ContentType = "application/json";
        proxy.Request.ContentLength = bytes.Length;
        proxy.Request.Body = payload;
        proxy.Request.Headers[MistyBerryAppHost.HeaderTraceId] = ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId];
        proxy.Request.RouteValues["targetAppId"] = "local-files";
        proxy.Request.RouteValues["serviceId"] = "discovery";
        proxy.Request.RouteValues["subPath"] = "query";
        proxy.Response.Body = reply;
        await ProxyAppServiceAsync(proxy, identity);
        if (proxy.Response.StatusCode != 200 || reply.Length == 0 || !await ValidateAsync() ||
            JsonNode.Parse(reply.ToArray()) is not JsonObject result)
        {
            throw new UnauthorizedAccessException();
        }
        return ProjectDiscovery(app, call, token, until, result).ToJsonString();
    }

    /// <summary>
    /// 仅允许选择器给本账号应用签发的既有只读目录, 拒绝跨宿主身份和写令牌
    /// </summary>
    /// <param name="store">当前内核的授权表</param>
    /// <param name="token">待核对令牌</param>
    /// <param name="app">调用应用</param>
    /// <param name="account">调用账号</param>
    /// <param name="uid">本次请求的宿主用户</param>
    /// <returns>核对通过的目录授权</returns>
    internal static FileGrantStore.Grant ResolveDiscoveryGrant(FileGrantStore store, string token, string app, long account, uint uid)
    {
        if (account <= 0 || store.Resolve(token, app) is not { Writable: false, IsDirectory: true, NewFile: false } grant ||
            grant.AccountId != account.ToString(CultureInfo.InvariantCulture) || grant.LinuxUid != uid)
        {
            throw new UnauthorizedAccessException();
        }
        return grant;
    }

    /// <summary>
    /// 校验后端返回的文件名是单个安全路径段
    /// </summary>
    /// <param name="item">文件管理的受限输出</param>
    /// <returns>不带目录的文件名</returns>
    private static string DiscoveryName(JsonNode item) =>
        item["name"]?.GetValue<string>() is { Length: > 0 and <= 255 } name && !name.StartsWith('.') &&
        !name.Contains('/') && !name.Contains('\\') && !name.Any(char.IsControl) ? name : throw new InvalidDataException();

    /// <summary>
    /// 只交付约定字段, 不把原授权或内部标识带出内核
    /// </summary>
    /// <param name="app">调用应用</param>
    /// <param name="call">本次工具和账号</param>
    /// <param name="token">不对外返回的目录授权</param>
    /// <param name="until">结果有效截止时间</param>
    /// <param name="result">文件管理提供方应答</param>
    /// <returns>过滤后的工具结果</returns>
    private JsonObject ProjectDiscovery(string app, McpToolCall call, string token, long until, JsonObject result)
    {
        if (call.Name == "files.stat")
        {
            return new JsonObject
            {
                ["name"] = DiscoveryName(result), ["size"] = result["size"]!.GetValue<long>(),
                ["modifiedAtMs"] = result["modifiedAtMs"]!.GetValue<long>()
            };
        }
        if (call.Name == "files.locate" && Guid.TryParseExact(result["reference"]?.GetValue<string>(), "N", out var reference))
        {
            return new JsonObject
            {
                ["appId"] = "local-files", ["intent"] = "reveal-path",
                ["payload"] = new JsonObject { ["reference"] = reference.ToString("N") }, ["expiresAtMs"] = until
            };
        }
        if (call.Name != "files.search" || result["items"] is not JsonArray items ||
            items.Count > (call.Arguments["limit"]?.GetValue<int>() ?? 10))
        {
            throw new InvalidDataException();
        }
        var rows = new JsonArray();
        foreach (var item in items)
        {
            if (item?["key"]?.GetValue<string>() is not { Length: 64 } key || !key.All(char.IsAsciiHexDigit))
            {
                throw new InvalidDataException();
            }
            var id = Guid.NewGuid().ToString("N");
            rows.Add((JsonNode)new JsonObject { ["name"] = DiscoveryName(item), ["reference"] = id });
            lock (discoveries)
            {
                if (discoveries.Count >= 512)
                {
                    discoveries.Remove(discoveries.MinBy(pair => pair.Value.Until).Key);
                }
                discoveries[id] = new DiscoveredFile(call.Account, app, token, key, until);
            }
        }
        return new JsonObject { ["items"] = rows, ["expiresAtMs"] = until };
    }
}
