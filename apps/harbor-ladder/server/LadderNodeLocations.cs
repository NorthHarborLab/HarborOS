using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 仅展示节点入口的地址与网段归属, 不返回连接凭据和订阅来源
/// </summary>
/// <param name="Id">已保存的节点标识</param>
/// <param name="Ip">节点公网地址, 未能可靠解析时为空</param>
/// <param name="Country">匹配的国家或地区二字码, 未知时为空</param>
internal sealed record LadderNodeLocation(string Id, string Ip, string Country);

/// <summary>
/// 标记节点地址归属实际使用的离线规则版本
/// </summary>
/// <param name="Tag">已验证的数据版本, 无可用版本时为空</param>
/// <param name="Items">按草稿顺序排列的节点入口</param>
internal sealed record LadderLocationReply(string Tag, LadderNodeLocation[] Items);

/// <summary>
/// 为节点地址读取接口生成原生编译所需的序列化上下文
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LadderLocationReply))]
internal sealed partial class LadderLocationJson : JsonSerializerContext
{
}

/// <summary>
/// 仅查询已保存节点的入口归属, 不连接目标或向定位服务发送节点信息
/// </summary>
/// <param name="geo">应用持有的本地配对规则库</param>
/// <param name="core">固定连接本机内核控制套接字的客户端</param>
/// <param name="sharedDns">应用内共享的运行内核查询缓存, 独立调用时创建私有实例</param>
internal sealed class LadderNodeLocations(LadderGeoCatalog geo, HttpClient core, LadderDnsCache? sharedDns = null) : IDisposable
{
    /// <summary>
    /// 仅通过已发布策略解析入口域名, 与 DNS 管理共用失效机制
    /// </summary>
    private readonly LadderDnsCache _dns = sharedDns ?? new LadderDnsCache(core);

    /// <summary>
    /// 同一时间仅允许一个窗口发起一批解析, 其余窗口可复用短期结果
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1);

    /// <summary>
    /// 最近一份脱敏快照, 草稿或版本变化时重新查询
    /// </summary>
    private (int Version, LadderGeoRelease? Release, long At, long Revision, LadderLocationReply Reply)? _cache;

    /// <summary>
    /// 排除内网, 测试, TUN 虚拟地址和非单播网段, 不将这些地址送入归属查询
    /// </summary>
    private static readonly IPNetwork[] Excluded = new[]
    {
        "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12",
        "192.0.0.0/24", "192.0.2.0/24", "192.168.0.0/16", "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24",
        "224.0.0.0/3", "2001:2::/48", "2001:db8::/32", "3fff::/20"
    }.Select(IPNetwork.Parse).ToArray();

    /// <summary>
    /// 应用退出时释放并发门闩, 保留调用方持有的内核连接与规则库
    /// </summary>
    public void Dispose()
    {
        _gate.Dispose();
        if (sharedDns == null)
        {
            _dns.Dispose();
        }
    }

    /// <summary>
    /// 归一化映射地址并筛选适合展示的真实公网地址
    /// </summary>
    /// <param name="ip">已解析的节点入口</param>
    /// <returns>可查询的公网地址, 无效时返回空值</returns>
    private static IPAddress? PublicAddress(IPAddress ip)
    {
        ip = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 &&
            (ip.ScopeId != 0 || (ip.GetAddressBytes()[0] & 0xe0) != 0x20))
        {
            return null;
        }

        return Excluded.Any(range => range.Contains(ip)) ? null : ip;
    }

    /// <summary>
    /// 只使用运行中内核的 DNS 策略查询一个已导入的域名, 无系统或公共备用解析
    /// </summary>
    /// <param name="host">已检查的域名</param>
    /// <param name="ipv6">无有效 IPv4 答复时是否可尝试 IPv6</param>
    /// <param name="ct">当前批次的取消和时间预算</param>
    /// <returns>首个有效地址, 内核不可用或无法确认时返回空值</returns>
    private async Task<IPAddress?> ResolveAsync(string host, bool ipv6, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(900));
        try
        {
            foreach (var type in ipv6 ? new[] { "A", "AAAA" } : ["A"])
            {
                var answer = await _dns.ResolveAsync(host, type, timeout.Token);
                foreach (var value in answer.Addresses)
                {
                    if (IPAddress.TryParse(value, out var ip) && PublicAddress(ip) is { } address)
                    {
                        return address;
                    }
                }
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or IOException or JsonException
            or FormatException or InvalidOperationException or OperationCanceledException)
        {
            // 单个 DNS 请求失败不影响本地地址与其他已成功解析的节点
        }

        return null;
    }

    /// <summary>
    /// 有界并发查询不重复的域名, 超出整批预算时保留已成功的地址
    /// </summary>
    /// <param name="profile">只读的当前草稿</param>
    /// <param name="ct">调用方取消信号, 取消时停止解析并向上传播</param>
    /// <returns>按主机名索引的有效地址</returns>
    private async Task<ConcurrentDictionary<string, IPAddress>> AddressesAsync(LadderProfileDocument profile, CancellationToken ct)
    {
        var result = new ConcurrentDictionary<string, IPAddress>(StringComparer.OrdinalIgnoreCase);
        var domains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in profile.Nodes)
        {
            if (IPAddress.TryParse(node.Server, out var ip))
            {
                if (PublicAddress(ip) is { } address)
                {
                    result.TryAdd(node.Server, address);
                }
            }
            else if (node.Available && profile.Policy.Settings.Dns && LadderDnsCache.CanQuery(node.Server))
            {
                domains.Add(node.Server);
            }
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(2));
        var options = new ParallelOptions { CancellationToken = budget.Token, MaxDegreeOfParallelism = 6 };
        try
        {
            await Parallel.ForEachAsync(domains.Take(256), options, async (host, token) =>
            {
                if (await ResolveAsync(host, profile.Policy.Settings.Ipv6, token) is { } address)
                {
                    result.TryAdd(host, address);
                }
            });
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && budget.IsCancellationRequested)
        {
            // 不让离线或超大订阅阻塞页面上已知的入口地址
        }

        return result;
    }

    /// <summary>
    /// 基于已选版本或本地最新配对数据查询入口地址, 缺少已验证数据时仅返回地址
    /// </summary>
    /// <param name="profile">从私有库读取的当前草稿</param>
    /// <param name="ct">请求被取消时停止等待和解析</param>
    /// <returns>按草稿节点排列的脱敏快照</returns>
    internal async Task<LadderLocationReply> ReadAsync(LadderProfileDocument profile, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var release = profile.Geo ?? geo.Status(null).Local.FirstOrDefault();
            var tag = release?.Tag ?? "";
            var revision = _dns.Revision();
            if (_cache is { } cached && cached.Revision == revision && cached.Version == profile.Version && cached.Release == release &&
                Environment.TickCount64 - cached.At < 30000)
            {
                return cached.Reply;
            }

            LadderGeoIndex? index = null;
            if (release != null)
            {
                try
                {
                    index = geo.Index(release);
                }
                catch (LadderException ex) when (ex.ErrorCode == "geo_invalid")
                {
                    tag = "";
                }
            }

            var addresses = await AddressesAsync(profile, ct);
            ct.ThrowIfCancellationRequested();
            var countries = addresses.Values.Distinct().ToDictionary(ip => ip, ip => index?.Country(ip) ?? "");
            var items = profile.Nodes.Select(node => addresses.TryGetValue(node.Server, out var ip)
                ? new LadderNodeLocation(node.Id, ip.ToString(), countries[ip])
                : new LadderNodeLocation(node.Id, "", "")).ToArray();
            var reply = new LadderLocationReply(tag, items);
            _cache = (profile.Version, release, Environment.TickCount64, revision, reply);
            return reply;
        }
        finally
        {
            _gate.Release();
        }
    }
}
