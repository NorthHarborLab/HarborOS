using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;

namespace MistyBerry.ApiMan.Server;

/// <summary>
/// 统一调试协议的网络边界和 HTTP 报文处理
/// </summary>
internal static class Transport
{
    /// <summary>
    /// 响应预览的字节上限
    /// </summary>
    private const int MaxBody = 2 * 1024 * 1024;

    /// <summary>
    /// 校验请求目标的协议和凭据
    /// </summary>
    /// <param name="input">已解析配置</param>
    /// <returns>包含查询参数的目标地址</returns>
    public static Uri Target(RequestSpec input)
    {
        var url = input.Url.Split('#')[0];
        if (input.QueryParams.Length > 0)
        {
            url += (url.Contains('?') ? "&" : "?") + string.Join("&", input.QueryParams.Select(p =>
                Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
        }
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 ||
            (input.Mode == "websocket" ? uri.Scheme is not ("ws" or "wss") : uri.Scheme is not ("http" or "https")))
        {
            throw ApiError.Invalid();
        }
        return uri;
    }

    /// <summary>
    /// 为每次连接和重定向解析并固定实际连接地址
    /// </summary>
    /// <param name="input">传输配置</param>
    /// <param name="protectOrigin">是否限制携带密钥的重定向</param>
    /// <param name="connected">记录连接用时</param>
    /// <returns>不共享凭证与代理的网络处理器</returns>
    public static SocketsHttpHandler Handler(RequestSpec input, bool protectOrigin = false, Action<long>? connected = null)
    {
        var origin = Target(input);
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            UseProxy = false,
            AllowAutoRedirect = input.FollowRedirects && input.Mode == null,
            MaxAutomaticRedirections = 8,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(input.TimeoutSeconds),
            ConnectCallback = async (context, ct) =>
            {
                var clock = Stopwatch.StartNew();
                var endpoint = context.DnsEndPoint;
                if (protectOrigin &&
                    (origin.Port != endpoint.Port || !string.Equals(origin.IdnHost, endpoint.Host, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new ApiError(403, "redirect_forbidden", "不允许跨主机重定向", "Cross-host redirect blocked");
                }
                var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, ct);
                if (addresses.Any(Forbidden))
                {
                    throw new ApiError(403, "target_forbidden", "禁止连接该地址", "Destination not allowed");
                }
                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(addresses, endpoint.Port, ct);
                    connected?.Invoke(clock.ElapsedMilliseconds);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        };
        if (!input.VerifyTls)
        {
            handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
        }
        return handler;
    }

    /// <summary>
    /// 拒绝未指定地址, 链路本地地址, 组播和云元数据地址
    /// </summary>
    /// <param name="address">实际目标地址</param>
    /// <returns>是否禁止连接</returns>
    private static bool Forbidden(IPAddress address)
    {
        var ip = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        var bytes = ip.GetAddressBytes();
        return bytes.Length == 4
            ? bytes[0] is 0 or >= 224 || bytes is [169, 254, ..]
            : ip.Equals(IPAddress.IPv6Any) || ip.IsIPv6LinkLocal || ip.IsIPv6Multicast || bytes is [0xfd, 0, 0xe, 0xc2, ..];
    }

    /// <summary>
    /// 构造表单或文字请求正文
    /// </summary>
    /// <param name="input">展开后的请求</param>
    /// <returns>请求正文或空值</returns>
    private static HttpContent? Body(RequestSpec input)
    {
        if (input.BodyMode == "none")
        {
            return null;
        }
        if (input.BodyMode == "multipart")
        {
            var form = new MultipartFormDataContent();
            foreach (var field in input.FormFields)
            {
                form.Add(new StringContent(field.Value), field.Key);
            }
            return form;
        }
        if (input.BodyMode == "form-urlencoded" && input.FormFields.Length > 0)
        {
            return new FormUrlEncodedContent(input.FormFields.Select(p => KeyValuePair.Create(p.Key, p.Value)));
        }
        return new StringContent(input.BodyText ?? "", Encoding.UTF8, input.BodyMode switch
        {
            "json" => "application/json",
            "xml" => "application/xml",
            "form-urlencoded" => "application/x-www-form-urlencoded",
            _ => "text/plain"
        });
    }

    /// <summary>
    /// 设置自定义请求头和认证参数
    /// </summary>
    /// <param name="message">上游请求</param>
    /// <param name="input">展开后的配置</param>
    /// <param name="templates">脱敏上下文</param>
    public static void Configure(HttpRequestMessage message, RequestSpec input, Templates templates)
    {
        foreach (var header in input.Headers)
        {
            if (header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                message.Content ??= new ByteArrayContent([]);
                message.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(header.Value);
            }
            else
            {
                message.Headers.Add(header.Key, header.Value);
            }
        }
        switch (input.AuthType)
        {
            case "basic":
                var token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{input.AuthUsername}:{input.AuthPassword}"));
                templates.Protect(token);
                message.Headers.Authorization = new("Basic", token);
                break;
            case "bearer":
                message.Headers.Authorization = new("Bearer", input.AuthToken);
                break;
            case "api-key":
                message.Headers.Add(input.AuthHeaderName ?? "X-Api-Key", input.AuthToken);
                break;
        }
    }

    /// <summary>
    /// 转义命令预览中的单引号
    /// </summary>
    /// <param name="value">参数值</param>
    /// <returns>安全引用的参数</returns>
    private static string Quote(string value) => "'" + value.Replace("'", "'\\''") + "'";

    /// <summary>
    /// 执行真实请求, 限量读取响应并过滤敏感数据
    /// </summary>
    /// <param name="original">原始模板</param>
    /// <param name="templates">模板上下文</param>
    /// <param name="ct">请求取消令牌</param>
    /// <returns>可持久化的请求和响应</returns>
    public static async Task<History> Send(RequestSpec original, Templates templates, CancellationToken ct)
    {
        var input = await templates.Resolve(original with { Mode = null }, ct);
        var uri = Target(input);
        long? connect = null;
        using (var client = new HttpClient(Handler(input, templates.HasSecrets, ms => connect = ms)) { Timeout = Timeout.InfiniteTimeSpan })
        {
            using (var request = new HttpRequestMessage(new HttpMethod(input.Method), uri) { Content = Body(input) })
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    Configure(request, input, templates);
                    timeout.CancelAfter(TimeSpan.FromSeconds(input.TimeoutSeconds));
                    var url = templates.Mask(uri.OriginalString);
                    var curl = $"curl -X {input.Method} {Quote(url)}";
                    foreach (var header in request.Headers.Concat(request.Content?.Headers.AsEnumerable() ?? []))
                    {
                        curl += " -H " + Quote(templates.Mask(header.Key + ": " + string.Join(", ", header.Value)));
                    }
                    if (request.Content != null)
                    {
                        curl += " --data-binary " + Quote(templates.Mask(await request.Content.ReadAsStringAsync(timeout.Token)));
                    }
                    var clock = Stopwatch.StartNew();
                    using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token))
                    {
                        var first = clock.ElapsedMilliseconds;
                        using (var stream = await response.Content.ReadAsStreamAsync(timeout.Token))
                        {
                            var bytes = new byte[MaxBody + 1];
                            var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, timeout.Token);
                            var size = Math.Min(count, MaxBody);
                            var type = response.Content.Headers.ContentType;
                            var mime = type?.MediaType?.ToLowerInvariant() ?? "text/plain";
                            var binary = !(mime.StartsWith("text/") || mime.Contains("json") || mime.Contains("xml") ||
                                mime.Contains("javascript") || mime.Contains("urlencoded"));
                            var hide = templates.HasSecrets && (binary || count > MaxBody);
                            var text = hide ? "••••" : binary ? null : templates.Mask(Encoding.UTF8.GetString(bytes, 0, size));
                            var headers = response.Headers.Concat(response.Content.Headers)
                                .Select(h => new Pair(templates.Mask(h.Key), Templates.IsCredential(h.Key)
                                    ? "••••" : templates.Mask(string.Join(", ", h.Value)))).ToArray();
                            var id = Guid.NewGuid().ToString("N");
                            var reply = new Reply(id, url, (int)response.StatusCode, templates.Mask(response.ReasonPhrase ?? ""),
                                $"HTTP/{response.Version}", templates.Mask(type?.ToString() ?? ""), size, count > MaxBody, binary,
                                text, binary && !hide ? Convert.ToBase64String(bytes, 0, size) : null, headers,
                                new(connect, first, clock.ElapsedMilliseconds), curl);
                            return new(id, templates.Snapshot(original), reply, DateTimeOffset.UtcNow);
                        }
                    }
                }
            }
        }
    }
}
