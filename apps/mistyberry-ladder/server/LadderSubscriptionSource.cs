using System.Net;
using System.Net.Sockets;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 仅通过经验证的公网 IPv4 地址请求 HTTPS 订阅, 禁止自动跟随重定向或转发本机凭据
/// </summary>
internal static class LadderSubscriptionSource
{
    /// <summary>
    /// 限制每次下载为两兆字节并将等待上限设为十秒, 多窗口复用受限连接池
    /// </summary>
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectCallback = ConnectAsync,
        PooledConnectionLifetime = TimeSpan.FromMinutes(1),
        MaxConnectionsPerServer = 3
    }) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 2 * 1024 * 1024 };

    /// <summary>
    /// 排除内网, 链路本地, 保留及组播地址, 仅在本机接管期间允许域名经由核心虚拟映射
    /// </summary>
    /// <param name="address">解析得到的候选地址</param>
    /// <param name="mapped">是否为运行中梯子解析的域名请求</param>
    /// <returns>地址是否允许用于此次连接</returns>
    internal static bool Allowed(IPAddress address, bool mapped)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        var b = address.GetAddressBytes();
        return b[0] switch
        {
            0 or 10 or 127 or >= 224 => false,
            100 when b[1] is >= 64 and < 128 => false,
            169 when b[1] == 254 => false,
            172 when b[1] is >= 16 and <= 31 => false,
            192 when b[1] == 168 || b[1] == 0 && b[2] is 0 or 2 || b[1] == 88 && b[2] == 99 => false,
            198 when b[1] is 18 or 19 => mapped,
            198 when b[1] == 51 && b[2] == 100 => false,
            203 when b[1] == 0 && b[2] == 113 => false,
            _ => true
        };
    }

    /// <summary>
    /// 对实际连接地址进行校验并直接连接该地址, 避免校验后的二次解析
    /// </summary>
    /// <param name="context">待建立 TLS 通道的订阅端点</param>
    /// <param name="ct">下载取消信号</param>
    /// <returns>由 HTTPS 处理器接管的连接</returns>
    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var host = context.DnsEndPoint.Host;
        var mapped = !IPAddress.TryParse(host, out _) && Directory.Exists("/sys/class/net/ladder0");
        var addresses = await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, ct);
        var candidates = addresses.Where(ip => Allowed(ip, mapped)).ToArray();
        if (candidates.Length == 0)
        {
            throw new HttpRequestException();
        }

        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(candidates, context.DnsEndPoint.Port, ct);
            return new NetworkStream(socket, true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 下载订阅文本, 调用失败不返回含敏感地址的网络异常
    /// </summary>
    /// <param name="url">仅在服务端保存的订阅地址</param>
    /// <param name="ct">调用方中断请求时取消</param>
    /// <returns>经过大小限制的订阅内容</returns>
    internal static async Task<string> DownloadAsync(string? url, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.IsLoopback || uri.UserInfo.Length != 0 || uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4) ||
            IPAddress.TryParse(uri.Host, out var ip) && !Allowed(ip, false))
        {
            throw new ArgumentException("仅支持公网 HTTPS 订阅");
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("MistyBerry-Ladder/1.3");
            using var response = await Client.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is HttpRequestException or IOException or OperationCanceledException or InvalidOperationException)
        {
            throw new LadderException(502, "ladder_subscription_download", "无法下载订阅");
        }
    }
}
