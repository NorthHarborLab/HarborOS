using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 复用运行内核按已发布策略返回的地址, 同时独立记录可见的原生缓存命中, 不更改系统解析路径
/// </summary>
/// <param name="core">固定连接本机内核控制套接字的客户端</param>
/// <param name="session">内核实例标记, 零表示当前不可用, 隔离测试可省略</param>
/// <param name="time">用于计算剩余寿命及解析本机日志时间的时钟</param>
internal sealed class LadderDnsCache(HttpClient core, Func<long>? session = null, TimeProvider? time = null) : IDisposable
{
    /// <summary>
    /// 两类记录各自的最大条数, 仅保存在应用进程内
    /// </summary>
    private const int Capacity = 512;

    /// <summary>
    /// 限制本地复用时间至一天, 上游更短的有效期始终优先
    /// </summary>
    private const int MaxTtl = 86400;

    /// <summary>
    /// 仅接受内核明确标记为缓存命中的地址日志, 不接收其他请求详情
    /// </summary>
    private static readonly Regex Hit = new(
        @"^\[DNS\] cache hit (\S+) --> \[([0-9a-fA-F:. ]+)\] (AAAA|A), expire at ([\d: -]+)$",
        RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    /// <summary>
    /// 用同一时钟读取剩余寿命和事件时间
    /// </summary>
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>
    /// 串行化字典与内核会话状态, 网络读写在锁外进行
    /// </summary>
    private readonly Lock _gate = new();

    /// <summary>
    /// 固定数量的并发门控, 同一地址的并发查询只向内核请求一次
    /// </summary>
    private readonly SemaphoreSlim[] _lanes = Enumerable.Range(0, 16).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    /// <summary>
    /// 仅供运行中查询和节点归属共享的地址, 禁止用日志记录填充此表
    /// </summary>
    private readonly Dictionary<(string Host, string Type), Entry> _answers = [];

    /// <summary>
    /// 从日志被动观察的原生命中, 永远不作为查询答案
    /// </summary>
    private readonly Dictionary<(string Host, string Type), Entry> _observed = [];

    /// <summary>
    /// 上次检查时的内核实例, 发布或重启会使两类记录同时失效
    /// </summary>
    private long _session;

    /// <summary>
    /// 供节点归属快照识别过期与主动删除
    /// </summary>
    private long _revision;

    /// <summary>
    /// 防止手动清理或切换内核之前发出的请求再次填回缓存
    /// </summary>
    private long _generation;

    /// <summary>
    /// 原生日志游标, 只在用户查看内核命中列表时推进
    /// </summary>
    private (string Stream, long Cursor, long Since) _cursor = ("", 0, 0);

    /// <summary>
    /// 内存地址条目, 以单调时钟计算寿命, 避免手动调时延长 DNS 应答
    /// </summary>
    /// <param name="Addresses">同一域名和类型的有效地址</param>
    /// <param name="Ttl">写入时可用的秒数</param>
    /// <param name="Created">单调时钟起点</param>
    /// <param name="Last">最后写入或命中的单调时间</param>
    /// <param name="Hits">本应用实际复用次数或观察到的原生命中次数</param>
    private sealed record Entry(string[] Addresses, int Ttl, long Created, long Last, long Hits);

    /// <summary>
    /// 应用退出时释放查询门控, 控制客户端仍由宿主管理
    /// </summary>
    public void Dispose()
    {
        foreach (var lane in _lanes)
        {
            lane.Dispose();
        }
    }

    /// <summary>
    /// 从运行中的控制套接字识别内核重建, 不依赖未发布的草稿选项
    /// </summary>
    /// <returns>当前支持原生查询的实例时间戳, 不支持或已停止时为零</returns>
    internal static long ActiveSession()
    {
        const string socket = "/run/mistyberry-ladder/control.sock";
        return File.Exists(socket) && LadderEngine.Current() == "mihomo" ? File.GetLastWriteTimeUtc(socket).Ticks : 0;
    }

    /// <summary>
    /// 在读取节点地址快照前检查有效期及内核状态
    /// </summary>
    /// <returns>供关联快照使用的失效序号</returns>
    internal long Revision()
    {
        lock (_gate)
        {
            Prune();
            return _revision;
        }
    }

    /// <summary>
    /// 计算条目的剩余有效秒数, 不使用墙上时钟延长已缓存结果
    /// </summary>
    /// <param name="entry">待显示的地址条目</param>
    /// <returns>倒计时秒数, 零表示过期</returns>
    private int Remaining(Entry entry) => (int)Math.Max(0,
        Math.Ceiling(entry.Ttl - _time.GetElapsedTime(entry.Created).TotalSeconds));

    /// <summary>
    /// 在持锁状态清理已过期条目并隔离不同内核实例
    /// </summary>
    private void Prune()
    {
        var active = session?.Invoke() ?? 1;
        if (active != _session)
        {
            _session = active;
            Reset(true);
        }

        foreach (var (key, entry) in _answers)
        {
            if (Remaining(entry) == 0)
            {
                _answers.Remove(key);
                _revision++;
            }
        }

        foreach (var (key, entry) in _observed)
        {
            if (Remaining(entry) == 0)
            {
                _observed.Remove(key);
            }
        }
    }

    /// <summary>
    /// 接受普通多标签域名, 单标签主机和本地保留后缀不得发往上游
    /// </summary>
    /// <param name="host">待验证的域名</param>
    /// <returns>是否允许通过运行内核发起查询</returns>
    internal static bool CanQuery(string host) =>
        host is { Length: <= 253 } && host.Contains('.') &&
        host.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.') &&
        Uri.CheckHostName(host) == UriHostNameType.Dns &&
        host[(host.LastIndexOf('.') + 1)..].ToLowerInvariant() is not
            ("" or "localhost" or "local" or "lan" or "localdomain" or "internal" or "arpa" or "home" or "onion");

    /// <summary>
    /// 只提取对应地址族的有效记录, 不接受附带接口标识的地址
    /// </summary>
    /// <param name="value">单个地址值</param>
    /// <param name="type">地址查询类型</param>
    /// <returns>归一化的地址, 类型不匹配时为空</returns>
    private static string? Address(string? value, string type) =>
        IPAddress.TryParse(value?.Trim(), out var ip) && !value!.Contains('%') &&
        (ip.AddressFamily == AddressFamily.InterNetwork) == (type == "A") ? ip.ToString() : null;

    /// <summary>
    /// 读取运行内核的真实回答, 按包含别名链在内的最短有效期决定本地可复用秒数
    /// </summary>
    /// <param name="host">已检查的域名</param>
    /// <param name="type">仅限 A 或 AAAA</param>
    /// <param name="ct">用户取消或节点批次到期信号</param>
    /// <returns>上游有效地址与寿命, 缺失有效期时仍可显示但不得缓存</returns>
    private async Task<(string[] Addresses, int Ttl)> FetchAsync(string host, string type, CancellationToken ct)
    {
        var path = $"http://localhost/dns/query?name={Uri.EscapeDataString(host)}&type={type}";
        using var response = await core.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(65536, ct);
        using var message = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        var root = message.RootElement;
        if (!root.TryGetProperty("Status", out var status) || status.GetInt32() != 0 ||
            root.TryGetProperty("TC", out var truncated) && truncated.GetBoolean() ||
            !root.TryGetProperty("Answer", out var answers))
        {
            return ([], 0);
        }

        var ips = new HashSet<string>();
        var ttl = MaxTtl;
        foreach (var record in answers.EnumerateArray())
        {
            ttl = record.TryGetProperty("TTL", out var life) && life.TryGetInt32(out var seconds)
                ? Math.Clamp(seconds, 0, ttl) : 0;
            if (record.TryGetProperty("type", out var kind) && kind.GetInt32() == (type == "A" ? 1 : 28) &&
                record.TryGetProperty("data", out var data) && Address(data.GetString(), type) is { } ip)
            {
                ips.Add(ip);
            }
        }

        return (ips.Take(32).ToArray(), ips.Count > 0 ? ttl : 0);
    }

    /// <summary>
    /// 在容量上限内写入最近结果, 仅淘汰最久未用的一项
    /// </summary>
    /// <param name="table">本地回答或独立的命中视图</param>
    /// <param name="key">域名与地址类型</param>
    /// <param name="entry">已检查的最新值</param>
    private static void Put(Dictionary<(string Host, string Type), Entry> table, (string Host, string Type) key, Entry entry)
    {
        if (table.Count == Capacity && !table.ContainsKey(key))
        {
            table.Remove(table.MinBy(x => x.Value.Last).Key);
        }

        table[key] = entry;
    }

    /// <summary>
    /// 按域名和类型共享节点归属及用户查询结果, 未命中仅询问当前内核
    /// </summary>
    /// <param name="host">用户或节点提供的多标签域名</param>
    /// <param name="type">地址查询类型</param>
    /// <param name="ct">查询取消信号</param>
    /// <returns>有效地址, 剩余寿命与是否由本应用缓存回答</returns>
    internal async Task<LadderDnsAnswer> ResolveAsync(string host, string type, CancellationToken ct)
    {
        if (!CanQuery(host) || type is not ("A" or "AAAA"))
        {
            throw new ArgumentException("无效的查询域名或类型");
        }

        host = host.ToLowerInvariant();
        var key = (host, type);
        var lane = _lanes[(key.GetHashCode() & int.MaxValue) % _lanes.Length];
        await lane.WaitAsync(ct);
        try
        {
            long generation;
            lock (_gate)
            {
                Prune();
                if (_session == 0)
                {
                    return new LadderDnsAnswer([], 0, false);
                }

                if (_answers.TryGetValue(key, out var found))
                {
                    _answers[key] = found with { Hits = found.Hits + 1, Last = _time.GetTimestamp() };
                    return new LadderDnsAnswer(found.Addresses, Remaining(found), true);
                }

                generation = _generation;
            }

            var (ips, ttl) = await FetchAsync(host, type, ct);
            lock (_gate)
            {
                Prune();
                if (generation != _generation)
                {
                    return new LadderDnsAnswer([], 0, false);
                }

                if (ttl > 0)
                {
                    var stamp = _time.GetTimestamp();
                    Put(_answers, key, new Entry(ips, ttl, stamp, stamp, 0));
                }

                return new LadderDnsAnswer(ips, ttl, false);
            }
        }
        finally
        {
            lane.Release();
        }
    }

    /// <summary>
    /// 提取一条已脱敏的原生命中事件, 不发起外部访问, 不替代真实的解析结果
    /// </summary>
    /// <param name="message">本机核心的调试事件</param>
    private void Observe(string message)
    {
        var match = Hit.Match(message);
        if (!match.Success || !CanQuery(match.Groups[1].Value) ||
            !DateTime.TryParseExact(match.Groups[4].Value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var expires) || _time.LocalTimeZone.IsInvalidTime(expires) ||
            _time.LocalTimeZone.IsAmbiguousTime(expires))
        {
            return;
        }

        var ttl = (int)Math.Clamp((TimeZoneInfo.ConvertTimeToUtc(expires, _time.LocalTimeZone) -
            _time.GetUtcNow().UtcDateTime).TotalSeconds, 0, MaxTtl);
        var host = match.Groups[1].Value.ToLowerInvariant();
        var type = match.Groups[3].Value;
        var ips = match.Groups[2].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => Address(x, type)).OfType<string>().Distinct().Take(32).ToArray();
        if (ttl > 0 && ips.Length > 0)
        {
            var stamp = _time.GetTimestamp();
            var hits = _observed.GetValueOrDefault((host, type))?.Hits ?? 0;
            Put(_observed, (host, type), new Entry(ips, ttl, stamp, stamp, hits + 1));
        }
    }

    /// <summary>
    /// 返回一种视图的剩余寿命快照, 只有查看原生记录时才续订共享事件流
    /// </summary>
    /// <param name="feed">查看原生命中时提供已脱敏日志流, 本地查询列表传空</param>
    /// <returns>有界快照与内核可用性</returns>
    internal LadderDnsSnapshot Read(LadderLogFeed? feed = null)
    {
        lock (_gate)
        {
            Prune();
            var connected = false;
            if (feed != null && _session != 0)
            {
                for (var page = 0; page < 8; page++)
                {
                    var batch = feed.Read(_cursor.Stream, _cursor.Cursor, "debug");
                    _cursor = (batch.Stream, batch.Cursor, _cursor.Since);
                    connected = batch.Connected;
                    foreach (var item in batch.Entries)
                    {
                        if (item.Level == "debug" && item.TimeMs >= _cursor.Since &&
                            item.Message.StartsWith("[DNS] cache hit ", StringComparison.Ordinal))
                        {
                            Observe(item.Message);
                        }
                    }

                    if (!batch.More)
                    {
                        break;
                    }
                }
            }

            var table = feed == null ? _answers : _observed;
            var items = table.OrderByDescending(x => x.Value.Last).Select(x =>
                new LadderDnsItem(x.Key.Host, x.Key.Type, x.Value.Addresses, Remaining(x.Value), x.Value.Hits)).ToArray();
            return new LadderDnsSnapshot(_session != 0, connected, items);
        }
    }

    /// <summary>
    /// 清理应用的全部结果, 同时切换内核时忽略之前的日志
    /// </summary>
    /// <param name="native">内核已重建或已确认原生清理成功</param>
    private void Reset(bool native)
    {
        _revision++;
        _generation++;
        _answers.Clear();
        if (native)
        {
            _observed.Clear();
            _cursor = ("", 0, _time.GetUtcNow().ToUnixTimeMilliseconds());
        }
    }

    /// <summary>
    /// 删除一项或清空本地缓存, 不隐式清理内核
    /// </summary>
    /// <param name="key">选择的记录, 仅明确清空操作传空</param>
    internal void Remove(LadderDnsKey? key)
    {
        lock (_gate)
        {
            if (key == null)
            {
                Reset(false);
            }
            else if (_answers.Remove((key.Host, key.Type)))
            {
                _generation++;
                _revision++;
            }
        }
    }

    /// <summary>
    /// 提权确认后请求内核清空 DNS, 保留 Fake-IP 映射, 失败时保留本地记录
    /// </summary>
    /// <param name="ct">管理员取消信号</param>
    /// <returns>内核确认清理且本地快照已失效时完成的任务</returns>
    internal async Task FlushAsync(CancellationToken ct)
    {
        if ((session?.Invoke() ?? 1) == 0)
        {
            throw new HttpRequestException();
        }

        using var response = await core.PostAsync("http://localhost/cache/dns/flush", null, ct);
        if (response.StatusCode != HttpStatusCode.NoContent)
        {
            throw new HttpRequestException();
        }

        lock (_gate)
        {
            Reset(true);
        }
    }
}
