using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 仅在系统返回代理合成地址时获取实际候选地址, 交由同一出站策略逐项检查
/// </summary>
internal static class VirtualDns
{
    /// <summary>
    /// 固定公共解析端点, 禁止重定向和环境代理改变目标, 限制响应大小及等待时间
    /// </summary>
    private static readonly HttpClient Resolver = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        MaxConnectionsPerServer = 8,
    })
    {
        BaseAddress = new Uri("https://1.1.1.1/dns-query"),
        Timeout = TimeSpan.FromSeconds(5),
        MaxResponseContentBufferSize = 65536,
    };

    /// <summary>
    /// 仅替换纯虚拟地址结果, 不向公共解析器发送字面量, 单标签或常用私有后缀
    /// </summary>
    /// <param name="host">待连接域名</param>
    /// <param name="addresses">系统一次解析所得全部地址</param>
    /// <returns>应以加密解析替换虚拟地址时返回真</returns>
    internal static bool RequiresLookup(string host, IPAddress[] addresses)
    {
        var name = host.TrimEnd('.').ToLowerInvariant();
        return addresses.Length > 0 && addresses.All(ip => ip.GetAddressBytes() is [198, 18 or 19, _, _])
            && Uri.CheckHostName(name) == UriHostNameType.Dns && name.Contains('.')
            && name[(name.LastIndexOf('.') + 1)..] is not ("local" or "lan" or "localhost" or "internal" or "home" or "arpa" or "test" or "invalid" or "onion");
    }

    /// <summary>
    /// 并行核对两个地址族, 任意查询失败均拒绝使用部分结果或虚拟地址
    /// </summary>
    /// <param name="host">已排除本地名称的目标域名</param>
    /// <param name="ct">连接取消信号</param>
    /// <returns>优先使用 IPv4 的完整候选地址集</returns>
    internal static async Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct)
    {
        try
        {
            var results = await Task.WhenAll(QueryAsync(host, 1, ct), QueryAsync(host, 28, ct));
            return [.. results[0], .. results[1]];
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new SocketException((int)SocketError.HostNotFound);
        }
    }

    /// <summary>
    /// 读取指定地址族的完整答案, 跳过别名记录并拒绝截断或格式错误的响应
    /// </summary>
    /// <param name="host">目标域名, 不含路径与凭据</param>
    /// <param name="type">地址记录类型编号</param>
    /// <param name="ct">连接取消信号</param>
    /// <returns>尚未授权的候选 IP 地址</returns>
    private static async Task<IPAddress[]> QueryAsync(string host, int type, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"?name={Uri.EscapeDataString(host)}&type={type}");
        request.Headers.Accept.ParseAdd("application/dns-json");
        using var response = await Resolver.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        var root = doc.RootElement;
        if (root.GetProperty("Status").GetInt32() != 0 || root.GetProperty("TC").GetBoolean())
        {
            throw new JsonException();
        }
        if (!root.TryGetProperty("Answer", out var answers))
        {
            return [];
        }

        var result = new List<IPAddress>();
        foreach (var answer in answers.EnumerateArray())
        {
            if (answer.GetProperty("type").GetInt32() == type)
            {
                if (!IPAddress.TryParse(answer.GetProperty("data").GetString(), out var ip) ||
                    ip.AddressFamily != (type == 1 ? AddressFamily.InterNetwork : AddressFamily.InterNetworkV6))
                {
                    throw new JsonException();
                }
                result.Add(ip);
            }
        }
        return result.ToArray();
    }
}
