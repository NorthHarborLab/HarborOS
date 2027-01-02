using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using MistyBerry.Crypto;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Packages;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Gateway;

/// <summary>
/// 将独立 HTTPS 域名限制在单次移交操作内, 禁止桌面会话, 跨域请求和原件外发
/// </summary>
internal static class ExternalTransfers
{
    /// <summary>
    /// 同时最多处理两份匿名正文, 防止慢上传占满服务
    /// </summary>
    private static readonly SemaphoreSlim Slots = new(2, 2);

    /// <summary>
    /// 无效令牌同样计入全局限额, 不按未认证的代理头分配内存
    /// </summary>
    private static readonly FixedWindowRateLimiter Rate = new(new FixedWindowRateLimiterOptions
    {
        PermitLimit = 60, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
    });

    /// <summary>
    /// 只允许显式配置的独立 HTTPS 主机, 禁止路径, 参数, 账号和非标准端口
    /// </summary>
    /// <param name="options">主机配置</param>
    /// <returns>受信入口或空值</returns>
    internal static string? Origin(KernelOptions options)
    {
        if (!Uri.TryCreate(options.ExternalShareOrigin, UriKind.Absolute, out var uri) ||
            uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.PathAndQuery != "/" ||
            uri.Fragment.Length != 0 || uri.HostNameType != UriHostNameType.Dns || uri.IsLoopback ||
            new[] { options.PublicPackageOrigin, options.PublicDevPreviewOrigin }.Any(s =>
                Uri.TryCreate(s, UriKind.Absolute, out var other) && other.Host == uri.Host))
        {
            return null;
        }
        return uri.GetLeftPart(UriPartial.Authority);
    }

    /// <summary>
    /// 专用域名上的所有路径都由外链网关处理, 不允许回退桌面路由
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <param name="options">主机配置</param>
    /// <returns>请求是否属于已配置的专用域名</returns>
    internal static bool MatchesHost(HttpContext ctx, KernelOptions options) =>
        Origin(options) is { } expected &&
        string.Equals(ctx.Request.Host.Host.TrimEnd('.'), new Uri(expected).Host, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 只持久化高熵凭据的摘要, 链接内容不进入地址路径或日志
    /// </summary>
    /// <param name="text">访问令牌和可选附加口令</param>
    /// <returns>可用于精确查找的摘要</returns>
    internal static string Digest(string text) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(text)));

    /// <summary>
    /// 只接收专用源的页面与同源请求, 仅由回环反向代理声明外部传输协议
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <param name="options">受信主机配置</param>
    /// <returns>受控移交任务</returns>
    internal static async Task HandleAsync(HttpContext ctx, KernelOptions options)
    {
        var req = ctx.Request;
        var res = ctx.Response;
        res.Headers.CacheControl = "no-store";
        res.Headers["Referrer-Policy"] = "no-referrer";
        res.Headers["X-Content-Type-Options"] = "nosniff";
        res.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
        res.StatusCode = 404;
        if (!MatchesHost(ctx, options) || req.Host.Port is not (null or 443) || ctx.Connection.LocalPort != options.ShellPort ||
            req.Path != "/public-transfer" || req.QueryString.HasValue || ctx.WebSockets.IsWebSocketRequest ||
            !(req.IsHttps || ctx.Connection.RemoteIpAddress is { } remote && IPAddress.IsLoopback(remote) &&
              req.Headers["X-Forwarded-Proto"].ToString() == "https"))
        {
            return;
        }
        if (HttpMethods.IsGet(req.Method))
        {
            var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(20));
            res.Headers.ContentSecurityPolicy = $"default-src 'none'; connect-src 'self'; img-src blob:; script-src 'nonce-{nonce}'; style-src 'nonce-{nonce}'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
            res.ContentType = "text/html; charset=utf-8";
            res.StatusCode = 200;
            await res.WriteAsync(Landing.Replace("__NONCE__", nonce, StringComparison.Ordinal), ctx.RequestAborted);
            return;
        }
        if (!HttpMethods.IsPost(req.Method) || req.Headers.Origin.ToString() != Origin(options) ||
            req.Headers.ContainsKey("Authorization") || req.Headers.ContainsKey("Cookie") ||
            req.ContentLength is not (>= 0 and <= 8388608))
        {
            return;
        }
        using var lease = Rate.AttemptAcquire();
        if (!lease.IsAcquired || !Slots.Wait(0))
        {
            res.StatusCode = 429;
            return;
        }
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            await ExchangeAsync(ctx, timeout.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or HttpRequestException or ObjectDisposedException)
        {
            if (res.HasStarted)
            {
                ctx.Abort();
            }
            else
            {
                res.StatusCode = 503;
            }
        }
        finally
        {
            Slots.Release();
        }
    }

    /// <summary>
    /// 解出唯一方向和应用, 签发独立访客票据, 转发完成后再核对有效来源与撤回状态
    /// </summary>
    /// <param name="ctx">经过专用域名校验的请求</param>
    /// <param name="ct">受限请求期限</param>
    /// <returns>异步传输任务</returns>
    private static async Task ExchangeAsync(HttpContext ctx, CancellationToken ct)
    {
        var key = ctx.Request.Headers["X-Transfer-Key"].ToString();
        if (key.Length is not (64 or 76) || !key.All(char.IsAsciiHexDigit))
        {
            return;
        }
        var db = ctx.RequestServices.GetRequiredService<SqliteDatabase>();
        var grant = await db.QuerySingleOrDefaultAsync("""
            SELECT id,app_id,fingerprint IS NULL,backup FROM active_external_transfers WHERE digest=$digest
            """, r => new { Id = r.GetString(0), App = r.GetString(1), Upload = r.GetBoolean(2), Backup = r.GetBoolean(3) },
            p => p.AddWithValue("$digest", Digest(key)), ct);
        if (grant is null || grant.Upload != (ctx.Request.ContentLength > 0))
        {
            return;
        }
        var data = new byte[(int)ctx.Request.ContentLength!.Value];
        await ctx.Request.Body.ReadExactlyAsync(data, ct);
        var tickets = ctx.RequestServices.GetRequiredService<OneTimeTicketStore>();
        var ticket = tickets.IssueTicket("external-transfer/" + grant.App, grant.Id, TimeSpan.FromSeconds(10));
        var proxy = ctx.RequestServices.GetRequiredService<AppProcessSupervisor>();
        using var response = await proxy.TransferAsync(grant.App, ticket, data, ct);
        if (grant.Backup && response?.StatusCode != HttpStatusCode.NoContent)
        {
            // 仅传递可重试状态或无效载荷, 不转发错误正文, 进度及重定向地址
            ctx.Response.StatusCode = response?.StatusCode switch
            {
                HttpStatusCode.Conflict => 409,
                HttpStatusCode.UnprocessableEntity => 422,
                HttpStatusCode.TooManyRequests => 429,
                HttpStatusCode.Forbidden => 404,
                _ => 503
            };
            return;
        }
        if (response is null || !response.IsSuccessStatusCode)
        {
            return;
        }
        var preview = Array.Empty<byte>();
        if (!grant.Upload)
        {
            if (response.Content.Headers.ContentType?.MediaType != "image/jpeg" ||
                response.Content.Headers.ContentLength is not (> 0 and <= 16777216))
            {
                return;
            }
            preview = await response.Content.ReadAsByteArrayAsync(ct);
        }
        if (await db.QueryScalarInt64Async("SELECT count(*) FROM active_external_transfers WHERE id=$id",
            p => p.AddWithValue("$id", grant.Id), ct) != 1)
        {
            return;
        }
        var res = ctx.Response;
        if (grant.Upload)
        {
            res.StatusCode = 204;
            return;
        }
        res.ContentType = "image/jpeg";
        res.StatusCode = 200;
        await res.Body.WriteAsync(preview, ct);
    }

    /// <summary>
    /// 不引入外部资源的固定移交页, 仅在内存中使用片段口令, 收件方向没有查询入口
    /// </summary>
    private const string Landing = """
        <!doctype html><html lang="zh"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
        <title>MistyBerry · 共享</title>
        <style nonce="__NONCE__">
        :root{font:15px/1.6 system-ui;color-scheme:light dark}body{margin:4vh auto;max-width:80rem;padding:1rem;text-align:center}
        input,button{font:inherit;padding:.5rem;border-radius:.4rem;max-width:90%;margin:.5rem}img{max-height:75vh;max-width:100%}
        </style><main><h1 id="heading">MistyBerry</h1><p id="notice" role="status"></p>
        <input hidden id="file" type="file" accept="image/jpeg,image/png,image/webp" aria-label="照片">
        <input hidden id="code" aria-label="访问码" placeholder="访问码" maxlength="12" autocomplete="off">
        <button id="go" hidden></button><div><img id="view" alt="" hidden></div></main>
        <script nonce="__NONCE__">
        const [mode,token,protect]=location.hash.slice(1).split('/'),el=id=>document.getElementById(id);
        history.replaceState(null,'',location.pathname);
        const drop=mode==='drop',go=el('go'),code=el('code'),notice=el('notice'),file=el('file');
        if((drop||mode==='view')&&/^[A-F0-9]{64}$/.test(token)){
          el('heading').textContent=drop?'提交照片':'查看共享预览';
          notice.textContent=drop?'支持 JPEG、PNG 和 WebP，每张不超过 8 MiB。上传后交给接收者审核。':'该预览不含原图定位信息。';
          go.hidden=false;go.textContent=drop?'提交':'打开';code.hidden=protect!=='code';file.hidden=!drop;
          go.onclick=async()=>{
            const item=file.files[0];
            if(drop&&(!item||item.size===0||item.size>8388608)){notice.textContent='请选择大小合适的照片。';return}
            if(!code.hidden&&!/^[a-fA-F0-9]{12}$/.test(code.value)){notice.textContent='请输入 12 位访问码。';return}
            go.disabled=true;
            try{
              const res=await fetch(location.pathname,{method:'POST',headers:{'X-Transfer-Key':token+code.value.toUpperCase()},
                body:drop?item:null,cache:'no-store',credentials:'omit',redirect:'error'});
              if(!res.ok)throw Error();
              if(drop){file.value='';notice.textContent='已提交。'}
              else{const img=el('view');img.src=URL.createObjectURL(await res.blob());img.hidden=false;go.hidden=true;code.hidden=true;}
            }catch{notice.textContent='访问失败，请检查链接、访问码或文件，稍后重试。'}
            finally{go.disabled=false}
          }
        }else notice.textContent='链接不可用。';
        </script></html>
        """;
}
