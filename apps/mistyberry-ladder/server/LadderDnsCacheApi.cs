using MistyBerry.AppSdk;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 以域名和地址类型定位一个应用缓存项, 不接收自定义上游
/// </summary>
/// <param name="Host">完整域名</param>
/// <param name="Type">地址类型 A 或 AAAA</param>
internal sealed record LadderDnsKey(string Host, string Type);

/// <summary>
/// 展示运行内核的实时查询结果
/// </summary>
/// <param name="Addresses">对应类型的有效地址</param>
/// <param name="Ttl">剩余秒数, 零表示不复用</param>
/// <param name="Cached">是否直接命中本地应用缓存</param>
internal sealed record LadderDnsAnswer(string[] Addresses, int Ttl, bool Cached);

/// <summary>
/// 描述一条当前仍有效的缓存或观测记录
/// </summary>
/// <param name="Host">规范化域名</param>
/// <param name="Type">地址类型</param>
/// <param name="Addresses">该类型的 DNS 地址</param>
/// <param name="Ttl">本次读取时的剩余秒数</param>
/// <param name="Hits">实际复用或已观察到的命中次数</param>
internal sealed record LadderDnsItem(string Host, string Type, string[] Addresses, int Ttl, long Hits);

/// <summary>
/// 返回单一缓存范围的脱敏记录
/// </summary>
/// <param name="Available">当前运行的内核是否支持缓存管理</param>
/// <param name="Connected">原生命中视图的事件流是否已连接</param>
/// <param name="Items">仅包含域名和地址的短期列表</param>
internal sealed record LadderDnsSnapshot(bool Available, bool Connected, LadderDnsItem[] Items);

/// <summary>
/// 用于 DNS 管理接口的原生编译序列化上下文
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LadderDnsKey))]
[JsonSerializable(typeof(LadderDnsAnswer))]
[JsonSerializable(typeof(LadderDnsSnapshot))]
internal sealed partial class LadderDnsCacheJson : JsonSerializerContext
{
}

/// <summary>
/// 将 DNS 缓存操作限制在已登录应用和运行中的固定控制通道内
/// </summary>
internal static class LadderDnsCacheApi
{
    /// <summary>
    /// 校验查询和删除使用的记录键, 空体不能变成清空请求
    /// </summary>
    /// <param name="ctx">已认证的桌面请求</param>
    /// <returns>待处理的单条记录键</returns>
    private static async Task<LadderDnsKey> KeyAsync(HttpContext ctx)
    {
        var key = await JsonSerializer.DeserializeAsync(ctx.Request.Body,
            LadderDnsCacheJson.Default.LadderDnsKey, ctx.RequestAborted);
        if (key == null || !LadderDnsCache.CanQuery(key.Host) || key.Type is not ("A" or "AAAA"))
        {
            throw new ArgumentException("无效的域名或查询类型");
        }

        return key;
    }

    /// <summary>
    /// 注册本地查询管理与独立的内核清空操作, 后者需当前用户提权并留下无域名的审计记录
    /// </summary>
    /// <param name="app">已启用用户身份中间件的应用</param>
    /// <param name="cache">与节点归属共享的内存缓存</param>
    /// <param name="feed">仅查看原生命中时复用的本地日志流</param>
    /// <param name="audit">内核确认清理后的应用审计操作</param>
    internal static void Map(WebApplication app, LadderDnsCache cache, LadderLogFeed feed, Func<CancellationToken, Task> audit)
    {
        var json = LadderDnsCacheJson.Default;
        app.MapGet("/dns/cache", (RequestDelegate)(async ctx =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            var snapshot = cache.Read(ctx.Request.Query["native"] == "1" ? feed : null);
            await Results.Json(snapshot, json.LadderDnsSnapshot).ExecuteAsync(ctx);
        }));
        app.MapPost("/dns/cache/query", (RequestDelegate)(async ctx =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            var key = await KeyAsync(ctx);
            try
            {
                var answer = await cache.ResolveAsync(key.Host, key.Type, ctx.RequestAborted);
                await Results.Json(answer, json.LadderDnsAnswer).ExecuteAsync(ctx);
            }
            catch (Exception ex) when (!ctx.RequestAborted.IsCancellationRequested &&
                ex is HttpRequestException or IOException or JsonException or InvalidOperationException or OperationCanceledException or FormatException)
            {
                throw new LadderException(502, "dns_cache_query", "内核查询失败", ex);
            }
        }));
        app.MapPost("/dns/cache/remove", (RequestDelegate)(async ctx =>
        {
            cache.Remove(await KeyAsync(ctx));
            ctx.Response.StatusCode = StatusCodes.Status204NoContent;
        }));
        app.MapPost("/dns/cache/clear", (RequestDelegate)(ctx =>
        {
            cache.Remove(null);
            ctx.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        }));
        app.MapPost("/dns/cache/flush", (RequestDelegate)(async ctx =>
        {
            if (!ctx.GetMistyBerryCaller().SudoActive)
            {
                throw new LadderException(403, "sudo_elevation_required", "需要提权才能清理内核缓存");
            }

            try
            {
                await cache.FlushAsync(ctx.RequestAborted);
            }
            catch (Exception ex) when (!ctx.RequestAborted.IsCancellationRequested &&
                ex is HttpRequestException or IOException or OperationCanceledException)
            {
                throw new LadderException(502, "dns_cache_flush", "内核未确认清空缓存", ex);
            }

            await audit(ctx.RequestAborted);
            ctx.Response.StatusCode = StatusCodes.Status204NoContent;
        }));
    }
}
