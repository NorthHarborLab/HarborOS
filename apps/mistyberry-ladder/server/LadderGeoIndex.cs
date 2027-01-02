using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 从两个 V2Ray protobuf 文件索引实际分类和属性, 保留原始数据以支持离线试算
/// </summary>
internal sealed class LadderGeoIndex
{
    /// <summary>
    /// 只向界面返回已分配的 ISO 3166-1 二字码, 不将私用代码或运营商分类误认为国家
    /// </summary>
    private const string Countries =
        " AD AE AF AG AI AL AM AO AQ AR AS AT AU AW AX AZ BA BB BD BE BF BG BH BI BJ BL BM BN BO BQ BR BS BT BV BW BY BZ" +
        " CA CC CD CF CG CH CI CK CL CM CN CO CR CU CV CW CX CY CZ DE DJ DK DM DO DZ EC EE EG EH ER ES ET FI FJ FK FM FO FR" +
        " GA GB GD GE GF GG GH GI GL GM GN GP GQ GR GS GT GU GW GY HK HM HN HR HT HU ID IE IL IM IN IO IQ IR IS IT JE JM JO JP" +
        " KE KG KH KI KM KN KP KR KW KY KZ LA LB LC LI LK LR LS LT LU LV LY MA MC MD ME MF MG MH MK ML MM MN MO MP MQ MR MS" +
        " MT MU MV MW MX MY MZ NA NC NE NF NG NI NL NO NP NR NU NZ OM PA PE PF PG PH PK PL PM PN PR PS PT PW PY QA RE RO RS" +
        " RU RW SA SB SC SD SE SG SH SI SJ SK SL SM SN SO SR SS ST SV SX SY SZ TC TD TF TG TH TJ TK TL TM TN TO TR TT TV TW TZ" +
        " UA UG UM US UY UZ VA VC VE VG VI VN VU WF WS YE YT ZA ZM ZW ";

    /// <summary>
    /// 当前版本首次查询归属地时建立分区, 同一块内的连续记录复用原始文件切片
    /// </summary>
    private readonly Lazy<Dictionary<int, List<(ReadOnlyMemory<byte> Data, string Code)>>> _regions;

    /// <summary>
    /// 将原生分类映射到它在完整文件中的消息片段
    /// </summary>
    private readonly Dictionary<string, ReadOnlyMemory<byte>> _groups = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 返回各分类及属性筛选器的实际条目数量
    /// </summary>
    public Dictionary<string, int> Counts { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 读取两个经过摘要验证的完整文件, 拒绝空文件和损坏的消息
    /// </summary>
    /// <param name="ip">全球网段数据</param>
    /// <param name="site">站点分类数据</param>
    public LadderGeoIndex(byte[] ip, byte[] site)
    {
        Index(ip, false);
        Index(site, true);
        _regions = new(BuildRegions);
    }

    /// <summary>
    /// 读取长度或标量字段, 防止畸形变长整数越界
    /// </summary>
    /// <param name="data">待消费的有界消息</param>
    /// <returns>非负整数</returns>
    private static int Number(ref ReadOnlySpan<byte> data)
    {
        var result = 0;
        for (var shift = 0; shift <= 28 && !data.IsEmpty; shift += 7)
        {
            var b = data[0];
            data = data[1..];
            if (shift == 28 && b > 7)
            {
                throw new InvalidDataException();
            }

            result |= (b & 127) << shift;
            if (b < 128)
            {
                return result;
            }
        }

        throw new InvalidDataException();
    }

    /// <summary>
    /// 从外层消息取出一个标量或字节串, 仅接受数据集实际使用的线类型
    /// </summary>
    /// <param name="data">剩余输入</param>
    /// <param name="key">字段号与线类型组合</param>
    /// <param name="value">标量或字节串长度</param>
    /// <returns>当前字段的字节视图</returns>
    private static ReadOnlySpan<byte> Read(scoped ref ReadOnlySpan<byte> data, out int key, out int value)
    {
        key = Number(ref data);
        value = Number(ref data);
        if ((key & 7) == 0)
        {
            return [];
        }

        if ((key & 7) != 2 || value > data.Length)
        {
            throw new InvalidDataException();
        }

        var bytes = data[..value];
        data = data[value..];
        return bytes;
    }

    /// <summary>
    /// 规范化数据集内部标识并限制可进入规则语法的字符
    /// </summary>
    /// <param name="bytes">分类名称或域名属性</param>
    /// <returns>小写标识</returns>
    private static string Name(ReadOnlySpan<byte> bytes)
    {
        var name = Encoding.UTF8.GetString(bytes).ToLowerInvariant();
        if (name.Length is 0 or > 128 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.' or '!')))
        {
            throw new InvalidDataException();
        }

        return name;
    }

    /// <summary>
    /// 索引网段或站点分类, 同时统计站点属性的独立匹配范围
    /// </summary>
    /// <param name="file">完整文件字节</param>
    /// <param name="site">是否为站点数据</param>
    private void Index(ReadOnlyMemory<byte> file, bool site)
    {
        var data = file.Span;
        var before = Counts.Count;
        while (!data.IsEmpty)
        {
            var record = Read(ref data, out var key, out _);
            if (key != 10)
            {
                continue;
            }

            var group = file.Slice(file.Length - data.Length - record.Length, record.Length);
            var label = "";
            var count = 0;
            var attributes = new Dictionary<string, int>();
            while (!record.IsEmpty)
            {
                var entry = Read(ref record, out var field, out _);
                if (field == 10)
                {
                    label = Name(entry);
                }
                else if (field == 18)
                {
                    count++;
                    if (site)
                    {
                        Domain(entry, attributes, "", out _, out _);
                    }
                    else
                    {
                        Address(entry, out _);
                    }
                }
            }

            var id = (site ? "GEOSITE," : "GEOIP,") + label;
            if (label.Length == 0 || count == 0 || !_groups.TryAdd(id, group))
            {
                throw new InvalidDataException();
            }

            Counts.Add(id, count);
            foreach (var (attribute, total) in attributes)
            {
                Counts.Add(id + "@" + attribute, total);
            }
        }

        if (Counts.Count == before)
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>
    /// 提取域名的匹配类型和属性, 索引阶段只累计数量
    /// </summary>
    /// <param name="entry">单条域名消息</param>
    /// <param name="attributes">索引计数器, 试算时为空</param>
    /// <param name="filter">可选属性名称</param>
    /// <param name="kind">域名匹配类型</param>
    /// <param name="text">域名表达式</param>
    /// <returns>是否满足属性过滤条件</returns>
    private static bool Domain(ReadOnlySpan<byte> entry, Dictionary<string, int>? attributes, string filter,
        out int kind, out string text)
    {
        kind = 0;
        text = "";
        var accepted = filter.Length == 0;
        var valid = false;
        while (!entry.IsEmpty)
        {
            var data = Read(ref entry, out var field, out var number);
            if (field == 8)
            {
                kind = number;
            }
            else if (field == 18)
            {
                valid = data.Length > 0;
                if (attributes == null)
                {
                    text = Encoding.UTF8.GetString(data);
                }
            }
            else if (field == 26)
            {
                while (!data.IsEmpty)
                {
                    var bytes = Read(ref data, out var key, out _);
                    if (key != 10)
                    {
                        continue;
                    }

                    var name = Name(bytes);
                    accepted |= name == filter;
                    if (attributes != null)
                    {
                        attributes[name] = attributes.GetValueOrDefault(name) + 1;
                    }
                }
            }
        }

        if (!valid || kind > 3)
        {
            throw new InvalidDataException();
        }

        return accepted;
    }

    /// <summary>
    /// 解析 IPv4 或 IPv6 网段并检查前缀长度, 不为每条记录分配地址对象
    /// </summary>
    /// <param name="entry">单条网段记录</param>
    /// <param name="prefix">前缀位数</param>
    /// <returns>原始地址的网络序字节</returns>
    private static ReadOnlySpan<byte> Address(ReadOnlySpan<byte> entry, out int prefix)
    {
        ReadOnlySpan<byte> address = default;
        prefix = 0;
        while (!entry.IsEmpty)
        {
            var data = Read(ref entry, out var field, out var number);
            if (field == 10 && data.Length is 4 or 16)
            {
                address = data;
            }
            else if (field == 16)
            {
                prefix = number;
            }
        }

        if (address.IsEmpty || prefix > address.Length * 8)
        {
            throw new InvalidDataException();
        }

        return address;
    }

    /// <summary>
    /// 对同地址族执行逐位前缀比较, 支持非整字节网段
    /// </summary>
    /// <param name="network">规则中的地址字节</param>
    /// <param name="prefix">已检查的网段位数</param>
    /// <param name="ip">待查询地址字节</param>
    /// <returns>地址是否位于该前缀中</returns>
    private static bool Contains(ReadOnlySpan<byte> network, int prefix, ReadOnlySpan<byte> ip)
    {
        var bytes = prefix / 8;
        var bits = prefix % 8;
        return network.Length == ip.Length && network[..bytes].SequenceEqual(ip[..bytes]) &&
            (bits == 0 || (network[bytes] ^ ip[bytes]) >> (8 - bits) == 0);
    }

    /// <summary>
    /// IPv4 按高十二位分区, IPv6 按高二十四位分区, 更短前缀放入各自的公共区
    /// </summary>
    /// <param name="ip">网络序地址</param>
    /// <param name="prefix">有效位数</param>
    /// <returns>地址族互不重叠的分区编号</returns>
    private static int RegionKey(ReadOnlySpan<byte> ip, int prefix) => ip.Length == 4
        ? prefix < 12 ? -4 : (ip[0] << 4) | (ip[1] >> 4)
        : prefix < 24 ? -16 : (1 << 24) | (ip[0] << 16) | (ip[1] << 8) | ip[2];

    /// <summary>
    /// 对国家分类建立只读分区索引, 不要求上游网段排序或互斥
    /// </summary>
    /// <returns>按前缀分区的文件切片和国家二字码</returns>
    private Dictionary<int, List<(ReadOnlyMemory<byte> Data, string Code)>> BuildRegions()
    {
        var blocks = new Dictionary<int, List<(ReadOnlyMemory<byte>, string)>>();
        foreach (var (name, group) in _groups)
        {
            if (name.Length != 8 || !name.StartsWith("GEOIP,", StringComparison.Ordinal))
            {
                continue;
            }

            var code = name[6..].ToUpperInvariant();
            if (!Countries.Contains(" " + code + " ", StringComparison.Ordinal))
            {
                continue;
            }

            var data = group.Span;
            var previous = int.MinValue;
            var start = 0;
            while (!data.IsEmpty)
            {
                var offset = group.Length - data.Length;
                var entry = Read(ref data, out var field, out _);
                if (field != 18)
                {
                    continue;
                }

                var ip = Address(entry, out var prefix);
                var key = RegionKey(ip, prefix);
                if (key != previous)
                {
                    if (previous != int.MinValue)
                    {
                        blocks[previous].Add((group[start..offset], code));
                    }

                    if (!blocks.ContainsKey(key))
                    {
                        blocks.Add(key, []);
                    }
                    start = offset;
                    previous = key;
                }
            }

            if (previous != int.MinValue)
            {
                blocks[previous].Add((group[start..], code));
            }
        }

        return blocks;
    }

    /// <summary>
    /// 选择最长匹配网段的国家, 同长度存在冲突时不推测归属
    /// </summary>
    /// <param name="ip">节点真实地址</param>
    /// <returns>大写二字码, 未命中或冲突时返回空串</returns>
    internal string Country(IPAddress ip)
    {
        var bytes = (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).GetAddressBytes();
        var best = -1;
        var code = "";
        foreach (var key in new[] { RegionKey(bytes, bytes.Length * 8), -bytes.Length })
        {
            if (!_regions.Value.TryGetValue(key, out var blocks))
            {
                continue;
            }

            foreach (var block in blocks)
            {
                var data = block.Data.Span;
                while (!data.IsEmpty)
                {
                    var entry = Read(ref data, out var field, out _);
                    if (field != 18)
                    {
                        continue;
                    }

                    var network = Address(entry, out var prefix);
                    if (prefix >= best && Contains(network, prefix, bytes))
                    {
                        code = prefix == best && code != block.Code ? "" : block.Code;
                        best = prefix;
                    }
                }
            }
        }

        return code;
    }

    /// <summary>
    /// 使用本地数据模拟选定的 GEOIP 或 GEOSITE 条件, 不触发 DNS 查询
    /// </summary>
    /// <param name="term">已归一化的单个地理条件</param>
    /// <param name="probe">离线目标信息</param>
    /// <returns>条件是否成立, 缺少上下文或不支持的表达式返回未知</returns>
    public bool? Match(LadderCondition term, LadderProbe probe)
    {
        var site = term.Kind == "GEOSITE";
        var parts = term.Value.ToLowerInvariant().Split('@', 2);
        IPAddress.TryParse(probe.Ip, out var ip);
        if ((site ? probe.Host.Length == 0 : ip == null) || !_groups.TryGetValue(term.Kind + "," + parts[0], out var group))
        {
            return null;
        }

        var host = probe.Host;
        var address = ip?.GetAddressBytes() ?? [];
        var data = group.Span;
        var unknown = false;
        while (!data.IsEmpty)
        {
            var entry = Read(ref data, out var field, out _);
            if (field != 18)
            {
                continue;
            }

            if (!site)
            {
                if (Contains(Address(entry, out var prefix), prefix, address))
                {
                    return true;
                }

                continue;
            }

            if (!Domain(entry, null, parts.Length == 2 ? parts[1] : "", out var kind, out var text))
            {
                continue;
            }

            try
            {
                if (kind switch
                    {
                        0 => host.Contains(text, StringComparison.OrdinalIgnoreCase),
                        1 => Regex.IsMatch(host, text, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant,
                            TimeSpan.FromMilliseconds(25)),
                        2 => host == text || host.EndsWith("." + text, StringComparison.OrdinalIgnoreCase),
                        3 => host == text,
                        _ => false
                    })
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or RegexMatchTimeoutException)
            {
                unknown = true;
            }
        }

        return unknown ? null : false;
    }
}
