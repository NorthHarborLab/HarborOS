using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 表示出站目标 IP 地址经多层隧道解包后的安全分类级别
/// </summary>
public enum IpAccessClassification
{
    /// <summary>
    /// 公网常规单播地址, 默认允许通过 HTTP 或 HTTPS 访问标准 Web 端口
    /// </summary>
    PublicAllowed = 0,

    /// <summary>
    /// 局域网, IPv6 ULA 或 CGNAT/Tailscale 组网地址, 默认拒绝, 仅匹配未过期 Sudo 授权单时放行
    /// </summary>
    IntranetRestricted = 1,

    /// <summary>
    /// 回环, 未指定, 云元数据, 链路本地, 组播或保留广播段, 永久无条件阻断且禁止签发内网豁免
    /// </summary>
    UnconditionallyBlocked = 2,
}

/// <summary>
/// 描述单次目标地址与端口安全判定结果
/// </summary>
/// <param name="Allowed">是否允许建立上游连接</param>
/// <param name="Classification">IP 地址分类级别</param>
/// <param name="NormalizedIp">归一化后的展示 IP 文本</param>
/// <param name="ReasonCode">拒绝或放行的机器可读原因码</param>
public sealed record IpGuardDecision(
    bool Allowed,
    IpAccessClassification Classification,
    string NormalizedIp,
    string ReasonCode);

/// <summary>
/// 执行零 TOCTOU 出站 IP 归一化, IPv6 过渡隧道解包, SSRF 元数据硬阻断与内网 CIDR 匹配
/// </summary>
public static class IpSecurityGuard
{
    /// <summary>
    /// 公网默认允许出站访问的 HTTP/HTTPS/WS/WSS Web 端口集合
    /// </summary>
    private static readonly HashSet<int> DefaultPublicWebPorts =
    [
        80,
        443,
        8080,
        8443,
    ];

    /// <summary>
    /// 即使在内网授权场景下也默认拦截的典型高危非 HTTP 基础协议端口 (除非管理员在 allowedPorts 显式逐端口指定, 仍禁止 0 端口)
    /// </summary>
    private static readonly HashSet<int> NonHttpHazardousPorts =
    [
        7, 9, 11, 13, 15, 17, 19, 20, 21, 22, 23, 25, 37, 42, 43, 53,
        69, 77, 79, 87, 95, 101, 102, 103, 104, 109, 110, 111, 113, 115,
        117, 119, 123, 135, 137, 139, 143, 161, 179, 389, 427, 445, 465,
        512, 513, 514, 515, 526, 530, 531, 532, 540, 548, 554, 556, 563,
        587, 601, 636, 989, 990, 993, 995, 1433, 1521, 2049, 3306, 3389,
        5432, 5900, 6000, 6379, 11211, 27017,
    ];

    /// <summary>
    /// 校验导航或代理 URL 是否为合法的绝对 HTTP 或 HTTPS 地址并返回标准化 Uri
    /// </summary>
    /// <param name="rawUrl">待校验的原始 URL 字符串</param>
    /// <param name="validatedUri">校验通过时输出的绝对 Uri</param>
    /// <returns>协议为 http 或 https 且主机合法时返回 true</returns>
    public static bool TryValidateHttpUrl(string? rawUrl, out Uri validatedUri)
    {
        validatedUri = null!;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return false;
        }

        var trimmed = rawUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var parsed))
        {
            return false;
        }

        var isHttp = string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        if (!isHttp || string.IsNullOrWhiteSpace(parsed.Host) || !string.IsNullOrEmpty(parsed.UserInfo))
        {
            return false;
        }

        if (parsed.Port is <= 0 or > 65535)
        {
            return false;
        }

        validatedUri = parsed;
        return true;
    }

    /// <summary>
    /// 剥离 URL 中的凭据, 查询参数与锚点片段以生成可安全写入审计日志的目标文本
    /// </summary>
    /// <param name="rawUrlOrHost">原始 URL 或 host:port 字符串</param>
    /// <returns>不包含任何 Query 令牌与私密参数的脱敏目标摘要</returns>
    public static string SanitizeUrlForAudit(string? rawUrlOrHost)
    {
        if (string.IsNullOrWhiteSpace(rawUrlOrHost))
        {
            return "unknown";
        }

        var trimmed = rawUrlOrHost.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            var defaultPort = (string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase) && uri.Port == 80) ||
                              (string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase) && uri.Port == 443);
            var authority = defaultPort
                ? uri.IdnHost.ToLowerInvariant()
                : $"{uri.IdnHost.ToLowerInvariant()}:{uri.Port.ToString(CultureInfo.InvariantCulture)}";
            var path = string.IsNullOrEmpty(uri.AbsolutePath) ? "/" : uri.AbsolutePath;
            if (path.Length > 160)
            {
                path = path[..160];
            }

            return $"{uri.Scheme.ToLowerInvariant()}://{authority}{path}";
        }

        var queryIdx = trimmed.IndexOfAny(['?', '#', '@']);
        var clean = queryIdx >= 0 ? trimmed[..queryIdx] : trimmed;
        return clean.Length > 160 ? clean[..160] : clean;
    }

    /// <summary>
    /// 对任意 IPv4 或 IPv6 地址执行过渡协议解包并返回最严格的安全分类级别
    /// </summary>
    /// <param name="address">待判定的已解析 IPAddress</param>
    /// <param name="normalizedDisplay">输出归一化后的目标地址表示</param>
    /// <returns>该地址命中的最严格访问分类</returns>
    public static IpAccessClassification ClassifyAddress(IPAddress address, out string normalizedDisplay)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            normalizedDisplay = address.ToString();
            return ClassifyIpv4Bytes(address.GetAddressBytes());
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            normalizedDisplay = address.ToString();
            return IpAccessClassification.UnconditionallyBlocked;
        }

        if (TryExtractEmbeddedIpv4(address, out var embeddedV4))
        {
            var innerBytes = embeddedV4.GetAddressBytes();
            normalizedDisplay = embeddedV4.ToString();
            var innerClass = ClassifyIpv4Bytes(innerBytes);
            var outerClass = ClassifyPureIpv6Bytes(address.GetAddressBytes());
            return (IpAccessClassification)Math.Max((int)innerClass, (int)outerClass);
        }

        normalizedDisplay = address.ToString();
        return ClassifyPureIpv6Bytes(address.GetAddressBytes());
    }

    /// <summary>
    /// 结合 IP 安全分类, Web 端口约束与内网授权回调判定单次出站连接是否放行
    /// </summary>
    /// <param name="address">单次解析得到的目标 IPAddress</param>
    /// <param name="port">目标 TCP 端口</param>
    /// <param name="hasIntranetGrant">当地址属于受限内网段时核验是否存在匹配未过期授权的委托</param>
    /// <returns>连接放行或拒绝的完整判定结果</returns>
    public static IpGuardDecision EvaluateEndpoint(
        IPAddress address,
        int port,
        Func<IPAddress, int, bool>? hasIntranetGrant = null)
    {
        ArgumentNullException.ThrowIfNull(address);
        var classification = ClassifyAddress(address, out var normalizedIp);
        if (port is <= 0 or > 65535)
        {
            return new IpGuardDecision(false, classification, normalizedIp, "invalid_port");
        }

        if (classification == IpAccessClassification.UnconditionallyBlocked)
        {
            return new IpGuardDecision(false, classification, normalizedIp, "ssrf_blocked_address");
        }

        if (classification == IpAccessClassification.IntranetRestricted)
        {
            if (NonHttpHazardousPorts.Contains(port))
            {
                return new IpGuardDecision(false, classification, normalizedIp, "blocked_non_http_port");
            }

            var effectiveIp = TryExtractEmbeddedIpv4(address, out var embedded) ? embedded : address;
            var granted = hasIntranetGrant is not null && hasIntranetGrant(effectiveIp, port);
            return granted
                ? new IpGuardDecision(true, classification, normalizedIp, "intranet_grant_allowed")
                : new IpGuardDecision(false, classification, normalizedIp, "intranet_grant_required");
        }

        if (!DefaultPublicWebPorts.Contains(port) || NonHttpHazardousPorts.Contains(port))
        {
            return new IpGuardDecision(false, classification, normalizedIp, "public_port_not_allowed");
        }

        return new IpGuardDecision(true, classification, normalizedIp, "public_web_allowed");
    }

    /// <summary>
    /// 校验管理员申请签发内网授权的 hostOrCidr 与端口集合是否合法且未触碰永久禁区
    /// </summary>
    /// <param name="hostOrCidr">待授权的主机名, 单 IP 或 CIDR 网段</param>
    /// <param name="allowedPorts">允许的目标端口集合</param>
    /// <param name="normalizedHostOrCidr">输出规范化后的主机或 CIDR 文本</param>
    /// <param name="errorReason">校验失败时的原因说明</param>
    /// <returns>目标属于合法内网主机或网段且端口安全时返回 true</returns>
    public static bool TryValidateIntranetGrantTarget(
        string? hostOrCidr,
        IReadOnlyList<int>? allowedPorts,
        out string normalizedHostOrCidr,
        out string errorReason)
    {
        normalizedHostOrCidr = string.Empty;
        errorReason = string.Empty;

        if (string.IsNullOrWhiteSpace(hostOrCidr))
        {
            errorReason = "hostOrCidr 不能为空";
            return false;
        }

        if (allowedPorts is null || allowedPorts.Count == 0 || allowedPorts.Count > 32)
        {
            errorReason = "allowedPorts 必须包含 1 到 32 个目标端口";
            return false;
        }

        foreach (var port in allowedPorts)
        {
            if (port is <= 0 or > 65535 || NonHttpHazardousPorts.Contains(port))
            {
                errorReason = $"端口 {port.ToString(CultureInfo.InvariantCulture)} 非法或属于禁止暴露的非 HTTP 高危服务端口";
                return false;
            }
        }

        var trimmed = hostOrCidr.Trim().ToLowerInvariant();
        if (trimmed.Contains('/', StringComparison.Ordinal))
        {
            if (!TryParseCidr(trimmed, out var networkIp, out var prefixLength))
            {
                errorReason = "CIDR 网段语法无效";
                return false;
            }

            // 私网内的单个起始地址不能代表覆盖公网的更大网段
            var minimum = networkIp.AddressFamily == AddressFamily.InterNetworkV6
                ? 7 : RestrictedIpv4Prefix(networkIp.GetAddressBytes());
            if (prefixLength < minimum)
            {
                errorReason = "禁止签发过宽的通配网段授权";
                return false;
            }

            var cidrClass = ClassifyAddress(networkIp, out _);
            if (cidrClass != IpAccessClassification.IntranetRestricted)
            {
                errorReason = "内网授权 CIDR 仅允许覆盖受控私网段, 严禁覆盖回环, 云元数据或公网段";
                return false;
            }

            normalizedHostOrCidr = $"{networkIp}/{prefixLength.ToString(CultureInfo.InvariantCulture)}";
            return true;
        }

        if (IPAddress.TryParse(trimmed, out var singleIp))
        {
            var ipClass = ClassifyAddress(singleIp, out var normIp);
            if (ipClass != IpAccessClassification.IntranetRestricted)
            {
                errorReason = "内网授权 IP 仅允许指定私网地址, 严禁指定回环或云元数据地址";
                return false;
            }

            normalizedHostOrCidr = normIp;
            return true;
        }

        trimmed = trimmed.TrimEnd('.');
        if (Uri.CheckHostName(trimmed) != UriHostNameType.Dns ||
            trimmed is "localhost" ||
            trimmed.EndsWith(".localhost", StringComparison.Ordinal))
        {
            errorReason = "内网授权主机名无效或指向禁止放行的本机回环";
            return false;
        }

        normalizedHostOrCidr = trimmed;
        return true;
    }

    /// <summary>
    /// 判断目标请求主机与已解析 IP 是否命中单条内网授权规则的 hostOrCidr 范围
    /// </summary>
    /// <param name="grantHostOrCidr">授权记录保存的规范化主机, IP 或 CIDR</param>
    /// <param name="requestHost">当前请求的原始主机名或字面量 IP</param>
    /// <param name="resolvedIp">单次解析并归一化后的目标 IP</param>
    /// <returns>命中授权范围时返回 true</returns>
    public static bool MatchesHostOrCidr(string grantHostOrCidr, string requestHost, IPAddress resolvedIp)
    {
        ArgumentNullException.ThrowIfNull(resolvedIp);
        if (string.IsNullOrWhiteSpace(grantHostOrCidr))
        {
            return false;
        }

        var rule = grantHostOrCidr.Trim().ToLowerInvariant();
        var effectiveIp = TryExtractEmbeddedIpv4(resolvedIp, out var embedded) ? embedded : resolvedIp;

        if (rule.Contains('/', StringComparison.Ordinal))
        {
            return TryParseCidr(rule, out var networkIp, out var prefixLength) &&
                   IsIpInCidr(effectiveIp, networkIp, prefixLength);
        }

        if (IPAddress.TryParse(rule, out var ruleIp))
        {
            var normalizedRuleIp = TryExtractEmbeddedIpv4(ruleIp, out var ruleEmbedded) ? ruleEmbedded : ruleIp;
            return effectiveIp.Equals(normalizedRuleIp);
        }

        var cleanHost = requestHost.Trim().Trim('[', ']').TrimEnd('.').ToLowerInvariant();
        return string.Equals(rule, cleanHost, StringComparison.Ordinal);
    }

    /// <summary>
    /// 尝试从 IPv4-mapped, IPv4-compatible, NAT64, 6to4, Teredo 或 ISATAP IPv6 地址中还原内嵌 IPv4 地址
    /// </summary>
    /// <param name="ipv6">待解包的 IPv6 地址</param>
    /// <param name="embeddedIpv4">成功解包时输出的内嵌 IPv4 地址</param>
    /// <returns>存在内嵌 IPv4 编码时返回 true</returns>
    public static bool TryExtractEmbeddedIpv4(IPAddress ipv6, out IPAddress embeddedIpv4)
    {
        embeddedIpv4 = IPAddress.None;
        if (ipv6.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return false;
        }

        if (ipv6.IsIPv4MappedToIPv6)
        {
            embeddedIpv4 = ipv6.MapToIPv4();
            return true;
        }

        var b = ipv6.GetAddressBytes();

        // 1. 已废弃的 IPv4-compatible IPv6 (::w.x.y.z, 排除 :: 与 ::1)
        var first12Zero = true;
        for (var i = 0; i < 12; i++)
        {
            if (b[i] != 0)
            {
                first12Zero = false;
                break;
            }
        }

        if (first12Zero)
        {
            var tail = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(12, 4));
            if (tail > 1)
            {
                embeddedIpv4 = new IPAddress(b.AsSpan(12, 4));
                return true;
            }

            return false;
        }

        // 2. NAT64 知名前缀 64:ff9b::/96 (RFC 6052) 与本地 NAT64 64:ff9b:1::/48 (RFC 8215)
        if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b)
        {
            var isWellKnown96 = b[4] == 0 && b[5] == 0 && b[6] == 0 && b[7] == 0 &&
                                b[8] == 0 && b[9] == 0 && b[10] == 0 && b[11] == 0;
            var isLocal48 = b[4] == 0x00 && b[5] == 0x01;
            if (isWellKnown96 || isLocal48)
            {
                embeddedIpv4 = new IPAddress(b.AsSpan(12, 4));
                return true;
            }
        }

        // 3. 6to4 过渡地址 2002::/16 (RFC 3056), IPv4 位于字节 2..5
        if (b[0] == 0x20 && b[1] == 0x02)
        {
            embeddedIpv4 = new IPAddress(b.AsSpan(2, 4));
            return true;
        }

        // 4. Teredo 隧道地址 2001:0000::/32 (RFC 4380), 客户端 IPv4 为最后 4 字节按位取反
        if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00 && b[3] == 0x00)
        {
            Span<byte> unmasked =
            [
                (byte)(b[12] ^ 0xFF),
                (byte)(b[13] ^ 0xFF),
                (byte)(b[14] ^ 0xFF),
                (byte)(b[15] ^ 0xFF),
            ];
            embeddedIpv4 = new IPAddress(unmasked);
            return true;
        }

        // 5. ISATAP 接口标识符 (*:0000:5efe:w.x.y.z 或 *:0200:5efe:w.x.y.z)
        if ((b[8] & 0xFD) == 0x00 && b[9] == 0x00 && b[10] == 0x5e && b[11] == 0xfe)
        {
            embeddedIpv4 = new IPAddress(b.AsSpan(12, 4));
            return true;
        }

        return false;
    }

    /// <summary>
    /// 按字节分类纯 IPv4 地址的永久阻断段, 默认阻断私网段与允许公网段
    /// </summary>
    /// <param name="b">长度为 4 的 IPv4 地址字节数组</param>
    /// <returns>IPv4 安全分类级别</returns>
    private static IpAccessClassification ClassifyIpv4Bytes(byte[] b)
    {
        // 0.0.0.0/8 未指定网段与 127.0.0.0/8 回环网段
        if (b[0] == 0 || b[0] == 127)
        {
            return IpAccessClassification.UnconditionallyBlocked;
        }

        // 169.254.0.0/16 链路本地与 AWS/GCP/Azure/OpenStack 云元数据服务
        if (b[0] == 169 && b[1] == 254)
        {
            return IpAccessClassification.UnconditionallyBlocked;
        }

        // 100.100.100.200/32 阿里云 ECS 元数据服务端点 (必须在 100.64.0.0/10 之前无条件拦截)
        if (b[0] == 100 && b[1] == 100 && b[2] == 100 && b[3] == 200)
        {
            return IpAccessClassification.UnconditionallyBlocked;
        }

        // 224.0.0.0/4 组播与 240.0.0.0/4 保留及受限广播 (含 255.255.255.255)
        if (b[0] >= 224)
        {
            return IpAccessClassification.UnconditionallyBlocked;
        }

        return RestrictedIpv4Prefix(b) > 0
            ? IpAccessClassification.IntranetRestricted : IpAccessClassification.PublicAllowed;
    }

    /// <summary>
    /// 为地址分类和授权边界共用 RFC 1918, 组网及保留地址段的最短前缀表
    /// </summary>
    /// <param name="bytes">按网络字节序排列的 IPv4 地址</param>
    /// <returns>所在受限段的前缀位数, 不属于这些网段时返回零</returns>
    private static int RestrictedIpv4Prefix(byte[] bytes) => bytes switch
    {
        [10, ..] => 8,
        [100, >= 64 and <= 127, ..] => 10,
        [172, >= 16 and <= 31, ..] => 12,
        [192, 168, ..] => 16,
        [192, 0, 0, _] => 24,
        [198, 18 or 19, ..] => 15,
        _ => 0,
    };

    /// <summary>
    /// 按字节分类纯 IPv6 地址的永久阻断段, ULA 私网段与公网单播段
    /// </summary>
    /// <param name="b">长度为 16 的 IPv6 地址字节数组</param>
    /// <returns>IPv6 安全分类级别</returns>
    private static IpAccessClassification ClassifyPureIpv6Bytes(byte[] b)
    {
        var ip = new IPAddress(b);
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.IPv6None))
        {
            return IpAccessClassification.UnconditionallyBlocked;
        }

        // fe80::/10 链路本地段与 ff00::/8 组播段
        if ((b[0] == 0xfe && (b[1] & 0xc0) == 0x80) || b[0] == 0xff)
        {
            return IpAccessClassification.UnconditionallyBlocked;
        }

        // AWS EC2 IPv6 元数据端点 fd00:ec2::254 (必须在 fc00::/7 ULA 之前永久阻断)
        var isAwsImdsV6 = b[0] == 0xfd && b[1] == 0x00 && b[2] == 0x0e && b[3] == 0xc2 &&
                          b[4] == 0 && b[5] == 0 && b[6] == 0 && b[7] == 0 &&
                          b[8] == 0 && b[9] == 0 && b[10] == 0 && b[11] == 0 &&
                          b[12] == 0 && b[13] == 0 && b[14] == 0x02 && b[15] == 0x54;
        if (isAwsImdsV6)
        {
            return IpAccessClassification.UnconditionallyBlocked;
        }

        // 100::/64 丢弃黑洞前缀与 2001:db8::/32 文档示例前缀
        if ((b[0] == 0x01 && b[1] == 0x00 && b[2] == 0 && b[3] == 0 && b[4] == 0 && b[5] == 0 && b[6] == 0 && b[7] == 0) ||
            (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8))
        {
            return IpAccessClassification.UnconditionallyBlocked;
        }

        // fc00::/7 IPv6 唯一本地私网地址 (ULA)
        if ((b[0] & 0xfe) == 0xfc)
        {
            return IpAccessClassification.IntranetRestricted;
        }

        return IpAccessClassification.PublicAllowed;
    }

    /// <summary>
    /// 解析 IPv4 与 IPv6 网段, 将映射和标准 NAT64 前缀换算为等价的 IPv4 位数
    /// </summary>
    /// <param name="cidrText">CIDR 文本</param>
    /// <param name="networkIp">解析得到的基准网络 IP</param>
    /// <param name="prefixLength">前缀比特长度</param>
    /// <returns>格式与前缀长度合法时返回 true</returns>
    public static bool TryParseCidr(string cidrText, out IPAddress networkIp, out int prefixLength)
    {
        networkIp = IPAddress.None;
        prefixLength = 0;
        var slash = cidrText.IndexOf('/');
        if (slash <= 0 || slash == cidrText.Length - 1 || cidrText.IndexOf('/', slash + 1) >= 0)
        {
            return false;
        }

        var ipPart = cidrText[..slash].Trim();
        var prefixPart = cidrText[(slash + 1)..].Trim();
        if (!IPAddress.TryParse(ipPart, out var parsedIp) ||
            !int.TryParse(prefixPart, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedPrefix))
        {
            return false;
        }

        if (parsedIp.AddressFamily == AddressFamily.InterNetworkV6 && TryExtractEmbeddedIpv4(parsedIp, out var v4))
        {
            // 仅对最后 32 位明确承载 IPv4 的映射地址和标准 NAT64 地址换算前缀
            if (!parsedIp.IsIPv4MappedToIPv6 && !IPNetwork.Parse("64:ff9b::/96").Contains(parsedIp))
            {
                return false;
            }
            parsedPrefix -= 96;
            parsedIp = v4;
        }

        var maxBits = parsedIp.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        if (parsedPrefix < 0 || parsedPrefix > maxBits)
        {
            return false;
        }

        networkIp = parsedIp;
        prefixLength = parsedPrefix;
        return true;
    }

    /// <summary>
    /// 按位比较目标 IP 地址是否落在指定网络前缀 CIDR 范围内
    /// </summary>
    /// <param name="candidate">待检查的目标 IP</param>
    /// <param name="network">CIDR 基准网络地址</param>
    /// <param name="prefixLength">前缀位数</param>
    /// <returns>地址族一致且前 prefixLength 比特完全相同时返回 true</returns>
    public static bool IsIpInCidr(IPAddress candidate, IPAddress network, int prefixLength)
    {
        if (candidate.AddressFamily != network.AddressFamily || prefixLength < 0 ||
            prefixLength > (candidate.AddressFamily == AddressFamily.InterNetwork ? 32 : 128))
        {
            return false;
        }

        var candBytes = candidate.GetAddressBytes();
        var netBytes = network.GetAddressBytes();
        var fullBytes = prefixLength / 8;
        var remBits = prefixLength % 8;

        for (var i = 0; i < fullBytes; i++)
        {
            if (candBytes[i] != netBytes[i])
            {
                return false;
            }
        }

        if (remBits > 0)
        {
            var mask = (byte)(0xFF << (8 - remBits));
            if ((candBytes[fullBytes] & mask) != (netBytes[fullBytes] & mask))
            {
                return false;
            }
        }

        return true;
    }
}
