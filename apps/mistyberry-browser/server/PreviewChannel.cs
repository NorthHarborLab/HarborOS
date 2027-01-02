using System.Net;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 将浏览器的合成源只读请求映射到一次性票据固定的开发服务, 从不转发网页提供的请求头
/// </summary>
/// <param name="client">仅本次验证使用的预览会话</param>
internal sealed class PreviewChannel(HttpClient client) : IDisposable
{
    /// <summary>
    /// 仅在隔离页面内出现的虚拟源, 不参与名称解析
    /// </summary>
    internal const string Origin = "http://workspace.invalid";

    /// <summary>
    /// 已接收的页面请求总数
    /// </summary>
    private int _requests;

    /// <summary>
    /// 越界和超过资源配额的请求数
    /// </summary>
    private int _blocked;

    /// <summary>
    /// 预览服务返回错误的次数
    /// </summary>
    private int _errors;

    /// <summary>
    /// 已处理的资源字节总数
    /// </summary>
    private int _bytes;

    /// <summary>
    /// 限制开发服务在途读取数, 不排队积压响应
    /// </summary>
    private int _pending;

    /// <summary>
    /// 最近一次主文档请求是否成功
    /// </summary>
    internal bool Loaded => Volatile.Read(ref _loaded);

    /// <summary>
    /// 只有成功返回完整文档才予以放行
    /// </summary>
    private bool _loaded;

    /// <summary>
    /// 生成不含网址, 页面内容和凭据的网络摘要
    /// </summary>
    internal JsonObject Metrics => new()
    {
        ["requests"] = _requests, ["blocked"] = _blocked, ["errors"] = _errors, ["bytes"] = _bytes
    };

    /// <summary>
    /// 只接受绝对站内路径, 排除跳转形式与内核票据兑换端点
    /// </summary>
    /// <param name="path">待检查的路径和可选查询串</param>
    /// <returns>是否允许请求此路径</returns>
    internal static bool AllowedPath(string? path)
    {
        if (path is not { Length: > 0 and <= 2048 } || path[0] != '/' || path.StartsWith("//", StringComparison.Ordinal) ||
            path.Contains('\\') || path.Contains('#') || path.Any(char.IsControl) || path.Trim() != path)
        {
            return false;
        }
        var decoded = Uri.UnescapeDataString(path.Split('?')[0]);
        return !decoded.Contains('%') && !decoded.Contains('\\') && !decoded.Contains("//", StringComparison.Ordinal) &&
            !decoded.Any(char.IsControl) && !decoded.Split('/').Any(part => part is "." or "..") &&
            !decoded.StartsWith("/_mistyberry", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 使用内核返回的预览源兑换一次性票据, 只保留兑换阶段产生的受保护会话
    /// </summary>
    /// <param name="sdk">当前前台调用的内核客户端</param>
    /// <param name="port">用户确认的目标端口</param>
    /// <param name="ct">验证时限</param>
    /// <returns>不跟随重定向且不使用环境代理的独立读取通道</returns>
    internal static async Task<PreviewChannel> OpenAsync(IMistyBerryKernelSdkClient sdk, int port, CancellationToken ct)
    {
        var ticket = await sdk.IssuePreviewTicketAsync(new(port, "/", IPAddress.Loopback.ToString(), "http"), ct);
        var origin = new Uri(ticket.PreviewOrigin);
        if (ticket.Port != port || !origin.IsLoopback && origin.Scheme != Uri.UriSchemeHttps ||
            origin.UserInfo.Length != 0 || origin.PathAndQuery != "/" || string.IsNullOrEmpty(ticket.Ticket))
        {
            throw new InvalidDataException();
        }
        using var bootstrap = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseProxy = false, UseCookies = false
        }) { BaseAddress = origin };
        using var response = await bootstrap.GetAsync("/_mistyberry/preview/bootstrap?ticket=" + Uri.EscapeDataString(ticket.Ticket),
            HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode != HttpStatusCode.NoContent || !response.Headers.TryGetValues("Set-Cookie", out var headers))
        {
            throw new InvalidDataException();
        }
        var cookies = new CookieContainer();
        foreach (var header in headers)
        {
            cookies.SetCookies(origin, header);
        }
        if (cookies.GetCookies(origin)["__mistyberry_preview"] is not { Value.Length: > 0 } cookie)
        {
            throw new InvalidDataException();
        }
        var http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseProxy = false, MaxConnectionsPerServer = 8
        }) { BaseAddress = origin, Timeout = TimeSpan.FromSeconds(8) };
        http.DefaultRequestHeaders.Add("Cookie", cookie.ToString());
        return new PreviewChannel(http);
    }

    /// <summary>
    /// 按请求类型, 虚拟源和流量预算决定拒绝或合成响应
    /// </summary>
    /// <param name="request">浏览器挂起的原始请求</param>
    /// <param name="ct">验证时限</param>
    /// <returns>供管道返回给网页的只读响应, 空值表示拒绝</returns>
    internal async Task<JsonObject?> ReadAsync(JsonObject request, CancellationToken ct)
    {
        var document = request["resourceType"]?.ToString() == "Document";
        if (document)
        {
            Volatile.Write(ref _loaded, false);
        }
        var url = request["request"]?["url"]?.ToString();
        if (Interlocked.Increment(ref _requests) > 256 || request["request"]?["method"]?.ToString() != "GET" ||
            url is null || !url.StartsWith(Origin + "/", StringComparison.Ordinal) ||
            !AllowedPath(url[Origin.Length..]) || _bytes >= 16 * 1024 * 1024)
        {
            Interlocked.Increment(ref _blocked);
            return null;
        }
        try
        {
            if (Interlocked.Increment(ref _pending) > 32)
            {
                Interlocked.Increment(ref _blocked);
                return null;
            }
            using var response = await client.GetAsync(url[Origin.Length..], HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentDisposition is not null)
            {
                Interlocked.Increment(ref _errors);
                return null;
            }
            await response.Content.LoadIntoBufferAsync(4 * 1024 * 1024, ct);
            var data = await response.Content.ReadAsByteArrayAsync(ct);
            if (Interlocked.Add(ref _bytes, data.Length) > 16 * 1024 * 1024)
            {
                Interlocked.Increment(ref _blocked);
                return null;
            }
            if (document)
            {
                Volatile.Write(ref _loaded, data.Length > 0);
            }
            return new JsonObject
            {
                ["responseCode"] = (int)response.StatusCode,
                ["responseHeaders"] = new JsonArray(
                    new JsonObject { ["name"] = "Content-Type", ["value"] = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream" },
                    new JsonObject { ["name"] = "Content-Security-Policy", ["value"] = "frame-src 'none'; object-src 'none'; worker-src 'none'; form-action 'none'; base-uri 'self'; connect-src 'self'" }),
                ["body"] = Convert.ToBase64String(data)
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            Interlocked.Increment(ref _errors);
            return null;
        }
        finally
        {
            Interlocked.Decrement(ref _pending);
        }
    }

    /// <summary>
    /// 关闭未完成请求并释放本轮客户端
    /// </summary>
    public void Dispose() => client.Dispose();
}
