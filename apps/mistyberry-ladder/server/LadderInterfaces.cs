using MistyBerry.AppSdk;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 描述宿主虚拟网卡与草稿排除范围的交集
/// </summary>
/// <param name="Name">接口名称</param>
/// <param name="Kind">链路类型</param>
/// <param name="Up">是否已启用</param>
/// <param name="DefaultRoute">是否持有默认或半网路由</param>
/// <param name="Networks">接口路由网段</param>
/// <param name="Missing">草稿尚未完整排除的网段</param>
/// <param name="Peers">具有地址的对端和精确规则匹配状态</param>
internal sealed record LadderInterface(string Name, string Kind, bool Up, bool DefaultRoute, string[] Networks, string[] Missing, LadderPeer[] Peers);

/// <summary>
/// 仅返回对端套接字, 握手时间和对应的策略, 不返回对端密钥
/// </summary>
/// <param name="Address">对端地址</param>
/// <param name="Port">对端端口</param>
/// <param name="Outbound">精确规则的出口或排除状态</param>
/// <param name="Handshake">最近握手的 Unix 秒数</param>
internal sealed record LadderPeer(string Address, int Port, string Outbound, long Handshake);

/// <summary>
/// 通过内核 host.network 网关读取在途调用者的网络快照
/// </summary>
internal static class LadderInterfaces
{
    /// <summary>
    /// 使用应用实例凭据连接本机 SDK, 禁止重定向和环境代理
    /// </summary>
    /// <param name="runtime">应用运行环境</param>
    /// <returns>仅限网络快照的客户端, 本地独立调试时为空</returns>
    internal static HttpClient? CreateClient(MistyBerryAppRuntime runtime)
    {
        var path = Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvKernelSdkSocket);
        var token = Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvInstanceToken);
        if (!runtime.IsKernelHosted || string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var endpoint = new UnixDomainSocketEndPoint(Path.GetFullPath(path));
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ConnectCallback = async (_, ct) =>
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(endpoint, ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        };
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://mistyberry-kernel-sdk.local"),
            Timeout = TimeSpan.FromSeconds(8)
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>
    /// 只转发当前真实请求的追踪标识, 不缓存任何用户的网卡信息
    /// </summary>
    /// <param name="client">内核网络快照客户端</param>
    /// <param name="caller">在途调用方</param>
    /// <param name="policy">当前草稿</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>虚拟网卡清单</returns>
    internal static async Task<LadderInterface[]> ScanAsync(HttpClient? client, MistyBerryCallerIdentity caller, LadderPolicyDto policy, CancellationToken ct)
    {
        if (client == null || string.IsNullOrWhiteSpace(caller.TraceId))
        {
            throw new LadderException(503, "interface_scan", "网络网关不可用");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, "/sdk/v1/host/net/snapshot");
        request.Headers.Add(MistyBerryAppHost.HeaderTraceId, caller.TraceId);
        try
        {
            using var response = await client.SendAsync(request, ct);
            response.EnsureSuccessStatusCode();
            using var snapshot = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            return Parse(policy, snapshot.RootElement);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException ||
            ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new LadderException(502, "interface_scan", "无法读取网卡", ex);
        }
    }

    /// <summary>
    /// 从双栈单播路由提取可保护网段并单独标出默认路由
    /// </summary>
    /// <param name="policy">当前草稿</param>
    /// <param name="snapshot">内核网络快照</param>
    /// <returns>已去重的可选网段和冲突标识</returns>
    internal static LadderInterface[] Parse(LadderPolicyDto policy, JsonElement snapshot)
    {
        IPNetwork[] tailnet = [IPNetwork.Parse("100.64.0.0/10"), IPNetwork.Parse("fd7a:115c:a1e0::/48")];
        var routes = snapshot.GetProperty("routes").EnumerateArray().ToLookup(
            x => x.GetProperty("interfaceName").GetString(), x => x.GetProperty("destination").GetString());
        var exclusions = LadderInterfacePlan.Exclusions(policy.Settings);
        var result = new List<LadderInterface>();
        foreach (var row in snapshot.GetProperty("interfaces").EnumerateArray())
        {
            var name = row.GetProperty("name").GetString() ?? "";
            var kind = row.GetProperty("kind").GetString() ?? "";
            if (name is "" or "ladder0" or "lo" || kind is "" or "physical" or "loopback" or "veth")
            {
                continue;
            }

            var tailscale = name == "tailscale0" && kind == "tun";
            HashSet<IPNetwork> ranges = tailscale ? [.. tailnet] : [];
            var hasDefault = false;
            foreach (var dst in routes[name])
            {
                if (dst == "default")
                {
                    hasDefault = true;
                    continue;
                }

                var text = IPAddress.TryParse(dst, out var host) ? LadderPolicyPlan.Cidr(host.ToString()) : dst;
                if (!IPNetwork.TryParse(text, out var net) || net.BaseAddress.IsIPv6LinkLocal || net.BaseAddress.IsIPv6Multicast)
                {
                    continue;
                }

                if (net.PrefixLength <= 1)
                {
                    hasDefault = true;
                }
                else if (!tailscale || !LadderInterfacePlan.Covered(tailnet, net))
                {
                    ranges.Add(net);
                }
            }

            var visible = ranges.OrderBy(x => x.ToString(), StringComparer.Ordinal).ToArray();
            result.Add(new(name, tailscale ? "tailscale" : kind, row.GetProperty("isUp").GetBoolean(), hasDefault,
                visible.Select(x => x.ToString()).ToArray(),
                visible.Where(x => !LadderInterfacePlan.Covered(exclusions, x)).Select(x => x.ToString()).ToArray(),
                Peers(policy, row, exclusions)));
        }

        return result.OrderByDescending(x => x.DefaultRoute || x.Kind == "tun")
            .ThenByDescending(x => x.Kind is "wireguard" or "tailscale").ThenBy(x => x.Name, StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// 过滤无地址对端并按目标套接字匹配精确规则
    /// </summary>
    /// <param name="policy">当前草稿</param>
    /// <param name="row">单个接口快照</param>
    /// <param name="exclusions">静态保护网段</param>
    /// <returns>可配置的目标列表</returns>
    private static LadderPeer[] Peers(LadderPolicyDto policy, JsonElement row, IPNetwork[] exclusions)
    {
        if (!row.TryGetProperty("wireGuard", out var wg) || wg.ValueKind != JsonValueKind.Object ||
            !wg.TryGetProperty("peers", out var peers))
        {
            return [];
        }

        var result = new List<LadderPeer>();
        foreach (var peer in peers.EnumerateArray())
        {
            if (!peer.TryGetProperty("endpoint", out var address) || !IPEndPoint.TryParse(address.GetString() ?? "", out var ep) || ep.Port == 0)
            {
                continue;
            }

            var cidr = LadderPolicyPlan.Cidr(ep.Address.ToString());
            var outbound = exclusions.Any(x => x.Contains(ep.Address)) ? "excluded" :
                LadderInterfacePlan.Matches(policy, cidr, ep.Port).FirstOrDefault()?.Outbound ?? "";
            result.Add(new(ep.Address.ToString(), ep.Port, outbound,
                peer.TryGetProperty("latestHandshakeUnixSec", out var time) ? time.GetInt64() : 0));
        }

        return result.ToArray();
    }
}
