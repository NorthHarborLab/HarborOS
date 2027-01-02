using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 将显式授权的媒体检索票据转交给当前账号可用的已安装应用服务
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 限定当前代理请求的账号, 外部请求头不能构造此标记
    /// </summary>
    /// <param name="Account">通过票据和在途身份双重校验的账号</param>
    /// <param name="Route">由票据处理器选择的固定服务子路径</param>
    private sealed record MediaRequest(long Account, string Route);

    /// <summary>
    /// 仅保存应用和票据绑定, 查询内容与命中文件始终留在相册
    /// </summary>
    private readonly Dictionary<string, (long Account, string Caller, string Provider, string Ticket, string Tool, long Until)> mediaReferences = new();

    /// <summary>
    /// 消费原受托账号的单次引用, 再次复核签发者权限和未撤销的原票据
    /// </summary>
    /// <param name="account">查看结果的账号</param>
    /// <param name="provider">请求交付的检索服务</param>
    /// <param name="id">一次性结果标识</param>
    /// <param name="ct">取消信号</param>
    /// <returns>票据和双方权限是否仍然有效</returns>
    private async Task<bool> ConfirmMediaAsync(long account, string provider, string id, CancellationToken ct)
    {
        string caller;
        string ticket;
        string tool;
        lock (mediaReferences)
        {
            if (!mediaReferences.TryGetValue(id, out var entry) || entry.Account != account || entry.Provider != provider ||
                entry.Until <= Environment.TickCount64)
            {
                return false;
            }
            mediaReferences.Remove(id);
            caller = entry.Caller;
            ticket = entry.Ticket;
            tool = entry.Tool;
        }
        var status = await mcpTickets.GetStatusAsync(ticket, caller, ct);
        return status is { Revoked: false } && status.AccountId == account &&
            status.ExpiresAtMs > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() &&
            status.AllowedTools.Contains(tool, StringComparer.Ordinal) &&
            !supervisor.DevSessions.ContainsKey(caller) && !supervisor.DevSessions.ContainsKey(provider) &&
            await CanSearchMediaAsync(account, caller, provider, ct);
    }

    /// <summary>
    /// 同时核验在途身份与两侧应用权限, 仅透传短时引用
    /// </summary>
    /// <param name="ctx">已认证的套接字请求</param>
    /// <param name="identity">调用方应用身份</param>
    /// <param name="account">票据限定账号</param>
    /// <param name="ticket">仅用于复核的原票据编号</param>
    /// <param name="args">提供服务的软件和查询, 不接受目标路径或用户身份</param>
    /// <param name="ct">查询取消信号</param>
    /// <param name="tool">已由前台单次票绑定的只读工具</param>
    /// <returns>不含媒体元数据的结果引用或白名单模型状态</returns>
    private async Task<string> SearchMediaAsync(HttpContext ctx, MistyBerrySdkContextResponse identity, long account,
        string ticket, JsonObject? args, CancellationToken ct, string tool)
    {
        const string provider = "mistyberry-photos";
        var input = PhotoToolInput(tool, args ?? throw new ArgumentException(), identity.AppId);
        var route = tool == "media.search" ? "search" : "query";
        if (account <= 0 || supervisor.ResolveCaller(identity.AppId, ctx.Request.Headers)?.AccountId != account ||
            supervisor.DevSessions.ContainsKey(provider) || supervisor.DevSessions.ContainsKey(identity.AppId) ||
            !await CanSearchMediaAsync(account, identity.AppId, provider, ct))
        {
            throw new UnauthorizedAccessException();
        }
        var bytes = System.Text.Encoding.UTF8.GetBytes(input.ToJsonString());
        using var body = new MemoryStream(bytes, false);
        using var reply = new MemoryStream(new byte[4096], true);
        reply.SetLength(0);
        var proxy = new DefaultHttpContext { RequestServices = ctx.RequestServices, RequestAborted = ct };
        proxy.Features.Set(new MediaRequest(account, route));
        proxy.Request.Method = "POST";
        proxy.Request.ContentType = "application/json";
        proxy.Request.ContentLength = bytes.Length;
        proxy.Request.Body = body;
        proxy.Request.Headers[MistyBerryAppHost.HeaderTraceId] = ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId];
        proxy.Request.RouteValues["targetAppId"] = provider;
        proxy.Request.RouteValues["serviceId"] = "media-search";
        proxy.Request.RouteValues["subPath"] = route;
        proxy.Response.Body = reply;
        await ProxyAppServiceAsync(proxy, identity);
        if (proxy.Response.StatusCode != 200 || reply.Length == 0 ||
            !await CanSearchMediaAsync(account, identity.AppId, provider, ct) ||
            supervisor.ResolveCaller(identity.AppId, ctx.Request.Headers)?.AccountId != account)
        {
            throw new UnauthorizedAccessException();
        }
        var result = JsonNode.Parse(reply.ToArray())?.AsObject() ?? throw new InvalidDataException();
        if (tool.StartsWith("models.", StringComparison.Ordinal))
        {
            return PhotoModelOutput(tool, input, result);
        }
        var token = result["reference"]?.GetValue<string>();
        if (!Guid.TryParseExact(token, "N", out _))
        {
            throw new InvalidDataException();
        }
        lock (mediaReferences)
        {
            if (mediaReferences.Count >= 256)
            {
                mediaReferences.Remove(mediaReferences.MinBy(x => x.Value.Until).Key);
            }
            mediaReferences.Add(token, (account, identity.AppId, provider, ticket, tool, Environment.TickCount64 + 120000));
        }
        return new JsonObject { ["reference"] = token }.ToJsonString();
    }

    /// <summary>
    /// 复核账号有效性, 两侧应用访问许可及检索能力
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="app">请求方</param>
    /// <param name="provider">提供方</param>
    /// <param name="ct">查询取消信号</param>
    /// <returns>是否允许本次检索</returns>
    private async Task<bool> CanSearchMediaAsync(long account, string app, string provider, CancellationToken ct) =>
        await coreDb.QueryScalarInt64Async("""
            SELECT count(*) FROM installed_apps i JOIN accounts a ON a.id=$account AND a.status='active'
            JOIN app_capability_grants g ON g.app_id=$app AND g.capability=$cap
            WHERE i.app_id IN ($app,$provider) AND i.enabled=1
            AND EXISTS(SELECT 1 FROM app_capability_grants WHERE app_id=$app AND capability='mcp.invoke')
            AND EXISTS(SELECT 1 FROM app_capability_grants WHERE app_id=$app AND capability='mcp.tickets')
            AND (a.is_admin=1 OR EXISTS(SELECT 1 FROM user_app_grants u WHERE u.account_id=a.id AND u.app_id=i.app_id))
            """, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$app", app);
            p.AddWithValue("$provider", provider);
            p.AddWithValue("$cap", $"service.{provider}.media-search");
        }, ct) == 2;
}
