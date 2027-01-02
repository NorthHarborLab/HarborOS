using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace MistyBerry.Network.Server;

/// <summary>
/// 表示从标准 WireGuard .conf 解析出的单个对端配置草稿
/// </summary>
/// <param name="Name">从注释推导或按序号生成的对端名称</param>
/// <param name="PublicKey">对端 X25519 公钥 Base64</param>
/// <param name="PresharedKey">可选预共享密钥 Base64</param>
/// <param name="AllowedIps">规范化后的允许路由 CIDR 列表</param>
/// <param name="Endpoint">可选对端公网接入地址</param>
/// <param name="PersistentKeepaliveSec">可选保活秒数</param>
internal sealed record ParsedWireGuardPeerSpec(
    string Name,
    string PublicKey,
    string? PresharedKey,
    string[] AllowedIps,
    string? Endpoint,
    int? PersistentKeepaliveSec);

/// <summary>
/// 表示从标准 WireGuard .conf 安全解析并剥离脚本钩子后的接口与对端完整结果
/// </summary>
/// <param name="PrivateKey">可选接口私钥 Base64</param>
/// <param name="Addresses">接口绑定的 CIDR 地址列表</param>
/// <param name="ListenPort">可选 UDP 监听端口</param>
/// <param name="DnsServers">解析出的合法 DNS IP 列表</param>
/// <param name="Mtu">可选接口 MTU</param>
/// <param name="TableMode">路由表模式 (auto, off, custom)</param>
/// <param name="CustomTable">自定义路由表编号</param>
/// <param name="Peers">解析出的对端集合</param>
/// <param name="Warnings">剥离高危钩子或忽略未知项产生的双语告警列表</param>
internal sealed record ParsedWireGuardConfig(
    string? PrivateKey,
    string[] Addresses,
    int? ListenPort,
    string[] DnsServers,
    int? Mtu,
    string TableMode,
    int? CustomTable,
    ParsedWireGuardPeerSpec[] Peers,
    string[] Warnings);

/// <summary>
/// 提供纯 C# RFC 7748 X25519 密钥推导, CIDR/IPAM 地址池分配以及标准 WireGuard .conf 安全解析与渲染
/// </summary>
internal static class WireGuardCryptoAndIpam
{
    /// <summary>
    /// 合法 Linux WireGuard 接口名正则约束 (wg 开头, 最长 15 字符)
    /// </summary>
    private static readonly Regex WireGuardInterfaceNamePattern = new(
        @"^wg[a-zA-Z0-9_-]{0,13}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// 合法通用宿主机网络接口名正则约束 (1 到 15 个安全 ASCII 字符)
    /// </summary>
    private static readonly Regex SafeHostInterfaceNamePattern = new(
        @"^[a-zA-Z0-9_.:-]{1,15}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// 合法 RFC 主机名或域名标签正则约束
    /// </summary>
    private static readonly Regex SafeHostnamePattern = new(
        @"^(?=.{1,253}$)[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?)*$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>
    /// Curve25519 素数域模数 2^255 - 19
    /// </summary>
    private static readonly BigInteger CurvePrime = (BigInteger.One << 255) - new BigInteger(19);

    /// <summary>
    /// Curve25519 蒙哥马利阶梯常数 a24 = (486662 - 2) / 4 = 121665
    /// </summary>
    private static readonly BigInteger CurveA24 = new(121665);

    /// <summary>
    /// Hub 模式未指定网段时的默认客户端地址池 CIDR
    /// </summary>
    public const string DefaultHubPoolCidr = "10.66.66.0/24";

    /// <summary>
    /// Hub 模式未指定网段时的默认本机网关接口 CIDR
    /// </summary>
    public const string DefaultHubGatewayCidr = "10.66.66.1/24";

    /// <summary>
    /// 使用纯 C# RFC 7748 X25519 生成全新 WireGuard 密钥对与 32 字节预共享密钥
    /// </summary>
    /// <returns>包含私钥, 公钥与预共享密钥的 Base64 三元组</returns>
    public static KernelWireGuardKeyPair GenerateKeyPairLocal()
    {
        var priv = RandomNumberGenerator.GetBytes(32);
        ClampScalar(priv);
        var pub = ScalarMultBasePoint(priv);
        var psk = RandomNumberGenerator.GetBytes(32);
        try
        {
            return new KernelWireGuardKeyPair(
                Convert.ToBase64String(priv),
                Convert.ToBase64String(pub),
                Convert.ToBase64String(psk));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(priv);
            CryptographicOperations.ZeroMemory(psk);
        }
    }

    /// <summary>
    /// 从给定 32 字节 Base64 X25519 私钥按 RFC 7748 推导对应的 WireGuard 公钥
    /// </summary>
    /// <param name="privateKeyBase64">待推导的 X25519 私钥 Base64</param>
    /// <returns>对应的 X25519 公钥 Base64</returns>
    public static string DerivePublicKeyLocal(string privateKeyBase64)
    {
        var priv = DecodeAndValidateWireGuardKey(privateKeyBase64, "invalid_private_key", "WireGuard 私钥格式无效, 必须为 32 字节 Base64", "Invalid WireGuard private key; expected 32-byte Base64");
        try
        {
            ClampScalar(priv);
            var pub = ScalarMultBasePoint(priv);
            return Convert.ToBase64String(pub);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(priv);
        }
    }

    /// <summary>
    /// 校验并规范化 32 字节 WireGuard Base64 密钥文本
    /// </summary>
    /// <param name="rawKey">输入 Base64 密钥文本</param>
    /// <param name="errorCode">校验失败时返回的错误码</param>
    /// <param name="zhMessage">简体中文错误说明</param>
    /// <param name="enMessage">英文错误说明</param>
    /// <returns>规范化后的 44 字符 Base64 密钥字符串</returns>
    public static string NormalizeWireGuardKey(string? rawKey, string errorCode, string zhMessage, string enMessage)
    {
        var bytes = DecodeAndValidateWireGuardKey(rawKey, errorCode, zhMessage, enMessage);
        try
        {
            return Convert.ToBase64String(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>
    /// 校验 WireGuard 虚拟网卡名称必须符合 ^wg[a-zA-Z0-9_-]{0,13}$ 规则
    /// </summary>
    /// <param name="interfaceName">输入的接口名</param>
    /// <returns>去除首尾空白后的合法接口名</returns>
    public static string ValidateWireGuardInterfaceName(string? interfaceName)
    {
        var trimmed = interfaceName?.Trim() ?? string.Empty;
        if (!WireGuardInterfaceNamePattern.IsMatch(trimmed))
        {
            throw NetworkError.Invalid(
                "invalid_interface_name",
                "WireGuard 接口名称必须以 wg 开头且仅含字母, 数字, 下划线或连字符 (最长 15 字符)",
                "WireGuard interface name must start with 'wg' and contain only letters, digits, '_' or '-' (max 15 chars)");
        }

        return trimmed;
    }

    /// <summary>
    /// 校验通用宿主机网卡名称不包含空白, 路径分隔符或非法长度且不为回环接口
    /// </summary>
    /// <param name="interfaceName">网卡名称</param>
    /// <param name="allowLoopback">是否允许 lo 回环网卡</param>
    /// <returns>合法网卡名称</returns>
    public static string ValidateHostInterfaceName(string? interfaceName, bool allowLoopback = false)
    {
        var trimmed = interfaceName?.Trim() ?? string.Empty;
        if (!SafeHostInterfaceNamePattern.IsMatch(trimmed))
        {
            throw NetworkError.Invalid(
                "invalid_interface_name",
                "网卡名称格式无效",
                "Invalid network interface name");
        }

        if (!allowLoopback && string.Equals(trimmed, "lo", StringComparison.OrdinalIgnoreCase))
        {
            throw NetworkError.Invalid(
                "loopback_immutable",
                "禁止修改系统回环网卡 lo",
                "Loopback interface 'lo' cannot be modified");
        }

        return trimmed;
    }

    /// <summary>
    /// 校验并规范化单个 IPv4 或 IPv6 CIDR 字符串 (如 10.66.66.1/24 或 fd00::1/64)
    /// </summary>
    /// <param name="rawCidr">输入的 CIDR 或裸 IP 文本</param>
    /// <param name="allowSingleHostWithoutSlash">是否允许省略主机前缀并自动补齐 /32 或 /128</param>
    /// <param name="expectedFamily">可选强制要求的地址族 (IPv4 或 IPv6)</param>
    /// <returns>规范化后的 IP/Prefix 字符串</returns>
    public static string NormalizeCidr(
        string? rawCidr,
        bool allowSingleHostWithoutSlash = false,
        AddressFamily? expectedFamily = null)
    {
        var trimmed = rawCidr?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            throw NetworkError.Invalid("invalid_cidr", "CIDR 地址不能为空", "CIDR address is required");
        }

        string ipPart;
        int prefixLength;
        var slashIdx = trimmed.IndexOf('/');
        if (slashIdx < 0)
        {
            if (!allowSingleHostWithoutSlash)
            {
                throw NetworkError.Invalid(
                    "invalid_cidr",
                    $"地址 '{trimmed}' 缺少子网掩码前缀 (例如 /24 或 /32)",
                    $"Address '{trimmed}' must include a prefix length (e.g. /24 or /32)");
            }

            ipPart = trimmed;
            prefixLength = -1;
        }
        else
        {
            ipPart = trimmed[..slashIdx].Trim();
            var prefixText = trimmed[(slashIdx + 1)..].Trim();
            if (!int.TryParse(prefixText, NumberStyles.None, CultureInfo.InvariantCulture, out prefixLength))
            {
                throw NetworkError.Invalid(
                    "invalid_cidr",
                    $"CIDR '{trimmed}' 的前缀长度无效",
                    $"Invalid prefix length in CIDR '{trimmed}'");
            }
        }

        if (!IPAddress.TryParse(ipPart, out var ip) ||
            (ip.AddressFamily != AddressFamily.InterNetwork && ip.AddressFamily != AddressFamily.InterNetworkV6))
        {
            throw NetworkError.Invalid(
                "invalid_ip_address",
                $"IP 地址 '{ipPart}' 格式无效",
                $"Invalid IP address '{ipPart}'");
        }

        if (expectedFamily.HasValue && ip.AddressFamily != expectedFamily.Value)
        {
            var familyLabel = expectedFamily.Value == AddressFamily.InterNetwork ? "IPv4" : "IPv6";
            throw NetworkError.Invalid(
                "ip_family_mismatch",
                $"地址 '{trimmed}' 必须为 {familyLabel} 地址",
                $"Address '{trimmed}' must be a valid {familyLabel} address");
        }

        var maxPrefix = ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        if (prefixLength < 0)
        {
            prefixLength = maxPrefix;
        }

        if (prefixLength < 0 || prefixLength > maxPrefix)
        {
            throw NetworkError.Invalid(
                "invalid_cidr",
                $"CIDR '{trimmed}' 的前缀长度必须在 0 到 {maxPrefix} 之间",
                $"CIDR '{trimmed}' prefix length must be between 0 and {maxPrefix}");
        }

        return $"{ip}/{prefixLength.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// 校验并规范化纯 IP 地址字符串
    /// </summary>
    /// <param name="rawIp">输入 IP 字符串</param>
    /// <param name="expectedFamily">可选限制的地址族</param>
    /// <returns>规范化 IP 字符串</returns>
    public static string NormalizeIpAddress(string? rawIp, AddressFamily? expectedFamily = null)
    {
        var trimmed = rawIp?.Trim() ?? string.Empty;
        if (!IPAddress.TryParse(trimmed, out var ip) ||
            (ip.AddressFamily != AddressFamily.InterNetwork && ip.AddressFamily != AddressFamily.InterNetworkV6))
        {
            throw NetworkError.Invalid(
                "invalid_ip_address",
                $"IP 地址 '{trimmed}' 格式无效",
                $"Invalid IP address '{trimmed}'");
        }

        if (expectedFamily.HasValue && ip.AddressFamily != expectedFamily.Value)
        {
            var label = expectedFamily.Value == AddressFamily.InterNetwork ? "IPv4" : "IPv6";
            throw NetworkError.Invalid(
                "ip_family_mismatch",
                $"网关或地址 '{trimmed}' 必须为 {label} 格式",
                $"Address '{trimmed}' must be a valid {label} address");
        }

        return ip.ToString();
    }

    /// <summary>
    /// 校验诊断探测目标必须为合法 IPv4/IPv6 地址或标准 RFC 域名以杜绝任何命令注入
    /// </summary>
    /// <param name="rawTarget">输入的目标主机或 IP</param>
    /// <returns>校验通过的目标文本</returns>
    public static string ValidateDiagnoseTarget(string? rawTarget)
    {
        var trimmed = rawTarget?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > 253)
        {
            throw NetworkError.Invalid(
                "invalid_diagnose_target",
                "请输入合法的目标 IP 地址或域名",
                "Enter a valid target IP address or domain name");
        }

        if (IPAddress.TryParse(trimmed, out var ip) &&
            (ip.AddressFamily == AddressFamily.InterNetwork || ip.AddressFamily == AddressFamily.InterNetworkV6))
        {
            return ip.ToString();
        }

        if (SafeHostnamePattern.IsMatch(trimmed))
        {
            return trimmed;
        }

        throw NetworkError.Invalid(
            "invalid_diagnose_target",
            "目标地址仅允许合法 IPv4, IPv6 或标准域名",
            "Target must be a valid IPv4, IPv6 address or RFC hostname");
    }

    /// <summary>
    /// 校验可选 WireGuard Endpoint (host:port 或 [ipv6]:port) 格式安全性
    /// </summary>
    /// <param name="rawEndpoint">输入的接入点文本</param>
    /// <param name="allowHostWithoutPort">是否允许仅填写公网域名或 IP 而不带端口 (用于 Hub publicEndpoint)</param>
    /// <returns>去除空白后的安全接入点或 null</returns>
    public static string? NormalizeEndpoint(string? rawEndpoint, bool allowHostWithoutPort = false)
    {
        var trimmed = rawEndpoint?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (trimmed.Any(ch => char.IsWhiteSpace(ch) || char.IsControl(ch)))
        {
            throw NetworkError.Invalid(
                "invalid_endpoint",
                "Endpoint 地址不得包含空白或控制字符",
                "Endpoint must not contain whitespace or control characters");
        }

        if (trimmed.StartsWith('['))
        {
            var closeIdx = trimmed.IndexOf(']');
            if (closeIdx <= 1)
            {
                throw NetworkError.Invalid("invalid_endpoint", "IPv6 Endpoint 括号格式无效", "Invalid bracketed IPv6 endpoint");
            }

            var ipv6Text = trimmed[1..closeIdx];
            if (!IPAddress.TryParse(ipv6Text, out var v6) || v6.AddressFamily != AddressFamily.InterNetworkV6)
            {
                throw NetworkError.Invalid("invalid_endpoint", "Endpoint 中的 IPv6 地址无效", "Invalid IPv6 address in endpoint");
            }

            if (closeIdx == trimmed.Length - 1)
            {
                if (allowHostWithoutPort)
                {
                    return v6.ToString();
                }

                throw NetworkError.Invalid("invalid_endpoint", "Endpoint 必须包含端口号 (如 [2001:db8::1]:51820)", "Endpoint must include a port");
            }

            if (trimmed[closeIdx + 1] != ':' || !TryParsePort(trimmed[(closeIdx + 2)..], out var v6Port))
            {
                throw NetworkError.Invalid("invalid_endpoint", "Endpoint 端口号必须在 1 到 65535 之间", "Endpoint port must be between 1 and 65535");
            }

            return $"[{v6}]:{v6Port.ToString(CultureInfo.InvariantCulture)}";
        }

        // 无括号裸 IPv6 (仅在 allowHostWithoutPort 为 true 时合法)
        if (trimmed.Count(ch => ch == ':') > 1)
        {
            if (allowHostWithoutPort && IPAddress.TryParse(trimmed, out var bareV6) && bareV6.AddressFamily == AddressFamily.InterNetworkV6)
            {
                return bareV6.ToString();
            }

            throw NetworkError.Invalid(
                "invalid_endpoint",
                "IPv6 Endpoint 带端口时请使用方括号格式 [IPv6]:Port",
                "Use bracketed format [IPv6]:Port for IPv6 endpoints");
        }

        var colonIdx = trimmed.LastIndexOf(':');
        if (colonIdx < 0)
        {
            if (!allowHostWithoutPort)
            {
                throw NetworkError.Invalid(
                    "invalid_endpoint",
                    "对端 Endpoint 必须包含端口号 (如 vpn.example.com:51820)",
                    "Peer endpoint must include a UDP port (e.g. vpn.example.com:51820)");
            }

            _ = ValidateDiagnoseTarget(trimmed);
            return trimmed;
        }

        var hostPart = trimmed[..colonIdx];
        var portPart = trimmed[(colonIdx + 1)..];
        _ = ValidateDiagnoseTarget(hostPart);
        if (!TryParsePort(portPart, out var port))
        {
            throw NetworkError.Invalid(
                "invalid_endpoint",
                "Endpoint 端口号必须在 1 到 65535 之间",
                "Endpoint port must be between 1 and 65535");
        }

        return $"{hostPart}:{port.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// 为 Hub 模式推导或校验本机隧道网关 CIDR 与客户端分配池 CIDR 的一致性
    /// </summary>
    /// <param name="rawAddresses">用户输入的接口 CIDR 列表</param>
    /// <param name="rawClientPoolCidr">用户输入的客户端地址池 CIDR</param>
    /// <returns>规范化后的接口地址数组与规范网络前缀形式的 clientPoolCidr</returns>
    public static (string[] Addresses, string ClientPoolCidr) ResolveHubNetwork(
        string[]? rawAddresses,
        string? rawClientPoolCidr)
    {
        var cleanAddresses = (rawAddresses ?? [])
            .Where(static item => !string.IsNullOrWhiteSpace(item))
            .Select(static item => NormalizeCidr(item))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var poolText = string.IsNullOrWhiteSpace(rawClientPoolCidr)
            ? null
            : NormalizeCidr(rawClientPoolCidr, allowSingleHostWithoutSlash: false, AddressFamily.InterNetwork);

        if (cleanAddresses.Length == 0 && poolText is null)
        {
            return ([DefaultHubGatewayCidr], DefaultHubPoolCidr);
        }

        if (cleanAddresses.Length == 0 && poolText is not null)
        {
            var (networkUInt, prefix) = ParseIpv4Cidr(poolText);
            if (prefix > 30 || prefix < 8)
            {
                throw NetworkError.Invalid(
                    "invalid_client_pool",
                    "Hub 客户端 IPv4 地址池掩码前缀必须在 /8 到 /30 之间",
                    "Hub client IPv4 pool prefix must be between /8 and /30");
            }

            var canonicalPool = $"{FormatIpv4(networkUInt)}/{prefix.ToString(CultureInfo.InvariantCulture)}";
            var gatewayHost = $"{FormatIpv4(networkUInt + 1u)}/{prefix.ToString(CultureInfo.InvariantCulture)}";
            return ([gatewayHost], canonicalPool);
        }

        if (poolText is null)
        {
            var firstIpv4 = cleanAddresses.FirstOrDefault(static cidr => !cidr.Contains(':', StringComparison.Ordinal));
            if (firstIpv4 is null)
            {
                throw NetworkError.Invalid(
                    "hub_ipv4_required",
                    "Hub 模式必须至少配置一个 IPv4 隧道网段或客户端地址池",
                    "Hub mode requires at least one IPv4 interface CIDR or clientPoolCidr");
            }

            var (networkUInt, prefix) = ParseIpv4Cidr(firstIpv4);
            if (prefix > 30 || prefix < 8)
            {
                throw NetworkError.Invalid(
                    "invalid_client_pool",
                    "Hub 模式 IPv4 隧道网段前缀必须在 /8 到 /30 之间以容纳客户端分配",
                    "Hub mode IPv4 prefix must be between /8 and /30 to allocate client IPs");
            }

            var canonicalPool = $"{FormatIpv4(networkUInt)}/{prefix.ToString(CultureInfo.InvariantCulture)}";
            var normalizedAddresses = EnsureGatewayHostNotNetworkZero(cleanAddresses);
            return (normalizedAddresses, canonicalPool);
        }
        else
        {
            var (networkUInt, prefix) = ParseIpv4Cidr(poolText);
            if (prefix > 30 || prefix < 8)
            {
                throw NetworkError.Invalid(
                    "invalid_client_pool",
                    "Hub 客户端 IPv4 地址池掩码前缀必须在 /8 到 /30 之间",
                    "Hub client IPv4 pool prefix must be between /8 and /30");
            }

            var canonicalPool = $"{FormatIpv4(networkUInt)}/{prefix.ToString(CultureInfo.InvariantCulture)}";
            var normalizedAddresses = EnsureGatewayHostNotNetworkZero(cleanAddresses);
            return (normalizedAddresses, canonicalPool);
        }
    }

    /// <summary>
    /// 从 Hub 地址池或接口 IPv4 网段中自动分配下一个未占用的 /32 客户端内网 IP
    /// </summary>
    /// <param name="clientPoolCidr">接口保存的客户端地址池 CIDR</param>
    /// <param name="interfaceAddresses">接口自身绑定的 CIDR 列表 (排除本机网关 IP)</param>
    /// <param name="occupiedPeerCidrs">当前接口下既有对端已占用的 assignedIp 与 allowedIps 集合</param>
    /// <returns>新分配的 IPv4 /32 CIDR 字符串 (如 10.66.66.2/32)</returns>
    public static string AllocateNextClientIpv4(
        string? clientPoolCidr,
        IReadOnlyList<string> interfaceAddresses,
        IEnumerable<string> occupiedPeerCidrs)
    {
        var poolSource = !string.IsNullOrWhiteSpace(clientPoolCidr)
            ? clientPoolCidr
            : interfaceAddresses.FirstOrDefault(static c => !c.Contains(':', StringComparison.Ordinal));
        if (string.IsNullOrWhiteSpace(poolSource))
        {
            throw NetworkError.Invalid(
                "ipam_pool_missing",
                "当前接口未配置可用的 IPv4 客户端地址池",
                "No IPv4 client address pool is configured on this interface");
        }

        var (networkUInt, prefix) = ParseIpv4Cidr(poolSource);
        if (prefix > 30 || prefix < 8)
        {
            throw NetworkError.Invalid(
                "invalid_client_pool",
                "客户端地址池前缀必须在 /8 到 /30 之间",
                "Client address pool prefix must be between /8 and /30");
        }

        var hostCount = 1uL << (32 - prefix);
        var firstHost = networkUInt + 1u;
        var lastHost = (uint)(networkUInt + hostCount - 2uL);

        var usedHosts = new HashSet<uint> { networkUInt, (uint)(networkUInt + hostCount - 1uL) };
        foreach (var addr in interfaceAddresses)
        {
            if (TryExtractIpv4UInt(addr, out var ifaceHost))
            {
                usedHosts.Add(ifaceHost);
            }
        }

        // 默认保留 .1 作为网关地址, 优先从 .2 起分配
        usedHosts.Add(firstHost);

        foreach (var peerCidr in occupiedPeerCidrs)
        {
            if (TryExtractIpv4UInt(peerCidr, out var peerHost))
            {
                usedHosts.Add(peerHost);
            }
        }

        var maxScan = Math.Min(hostCount - 2uL, 65536uL);
        for (var offset = 0uL; offset < maxScan; offset++)
        {
            var candidate = (uint)(firstHost + offset);
            if (candidate > lastHost)
            {
                break;
            }

            if (!usedHosts.Contains(candidate))
            {
                return $"{FormatIpv4(candidate)}/32";
            }
        }

        // 若 .2..lastHost 全满且 .1 未被接口本身占用, 检查 firstHost
        var ifaceUsesFirst = interfaceAddresses.Any(a => TryExtractIpv4UInt(a, out var u) && u == firstHost);
        var peerUsesFirst = occupiedPeerCidrs.Any(a => TryExtractIpv4UInt(a, out var u) && u == firstHost);
        if (!ifaceUsesFirst && !peerUsesFirst && firstHost <= lastHost)
        {
            return $"{FormatIpv4(firstHost)}/32";
        }

        throw NetworkError.Invalid(
            "ipam_pool_exhausted",
            $"客户端地址池 {poolSource} 已无可用空闲 IP",
            $"No free IP addresses left in client pool {poolSource}");
    }

    /// <summary>
    /// 安全解析标准 WireGuard .conf 配置文本并强制拦截剥离 PreUp/PostUp/PreDown/PostDown 任意命令钩子
    /// </summary>
    /// <param name="configText">用户粘贴或上传的 .conf 原文</param>
    /// <param name="english">是否按英文生成安全告警消息</param>
    /// <returns>结构化解析结果与安全告警列表</returns>
    public static ParsedWireGuardConfig ParseStandardConfig(string? configText, bool english)
    {
        if (string.IsNullOrWhiteSpace(configText))
        {
            throw NetworkError.Invalid(
                "empty_config",
                "WireGuard .conf 配置内容不能为空",
                "WireGuard .conf content cannot be empty");
        }

        if (configText.Length > 262144)
        {
            throw NetworkError.Invalid(
                "config_too_large",
                "WireGuard 配置文件大小超出 256 KB 限制",
                "WireGuard configuration exceeds the 256 KB size limit");
        }

        string? privateKey = null;
        var addresses = new List<string>();
        int? listenPort = null;
        var dnsServers = new List<string>();
        int? mtu = null;
        var tableMode = "auto";
        int? customTable = null;
        var warnings = new List<string>();
        var peers = new List<ParsedWireGuardPeerSpec>();

        var section = string.Empty;
        var sawInterface = false;
        string? pendingCommentName = null;

        string? peerName = null;
        string? peerPublicKey = null;
        string? peerPresharedKey = null;
        var peerAllowedIps = new List<string>();
        string? peerEndpoint = null;
        int? peerKeepalive = null;

        void FlushCurrentPeer()
        {
            if (!string.Equals(section, "peer", StringComparison.Ordinal))
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(peerPublicKey))
            {
                throw NetworkError.Invalid(
                    "invalid_peer_public_key",
                    "导入的 [Peer] 段落缺少 PublicKey 字段",
                    "Imported [Peer] section is missing a PublicKey");
            }

            if (peerAllowedIps.Count == 0)
            {
                peerAllowedIps.Add("0.0.0.0/0");
            }

            var effectiveName = !string.IsNullOrWhiteSpace(peerName)
                ? peerName.Trim()
                : $"Peer {(peers.Count + 1).ToString(CultureInfo.InvariantCulture)}";

            peers.Add(new ParsedWireGuardPeerSpec(
                effectiveName,
                peerPublicKey,
                peerPresharedKey,
                peerAllowedIps.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                peerEndpoint,
                peerKeepalive));

            peerName = null;
            peerPublicKey = null;
            peerPresharedKey = null;
            peerAllowedIps = [];
            peerEndpoint = null;
            peerKeepalive = null;
        }

        var lines = configText.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        for (var idx = 0; idx < lines.Length; idx++)
        {
            var lineNo = idx + 1;
            var rawLine = lines[idx].Trim();
            if (string.IsNullOrEmpty(rawLine))
            {
                continue;
            }

            if (rawLine.StartsWith('#') || rawLine.StartsWith(';'))
            {
                var commentBody = rawLine[1..].Trim();
                if (TryExtractCommentPeerName(commentBody, out var extractedName))
                {
                    if (string.Equals(section, "peer", StringComparison.Ordinal) && string.IsNullOrWhiteSpace(peerName))
                    {
                        peerName = extractedName;
                    }
                    else
                    {
                        pendingCommentName = extractedName;
                    }
                }

                continue;
            }

            if (rawLine.StartsWith('[') && rawLine.EndsWith(']'))
            {
                FlushCurrentPeer();
                var header = rawLine[1..^1].Trim();
                if (header.Equals("Interface", StringComparison.OrdinalIgnoreCase))
                {
                    section = "interface";
                    sawInterface = true;
                    pendingCommentName = null;
                }
                else if (header.Equals("Peer", StringComparison.OrdinalIgnoreCase))
                {
                    section = "peer";
                    peerName = pendingCommentName;
                    pendingCommentName = null;
                }
                else
                {
                    throw NetworkError.Invalid(
                        "invalid_config_section",
                        $"第 {lineNo.ToString(CultureInfo.InvariantCulture)} 行包含未知配置段落 [{header}]",
                        $"Unknown configuration section [{header}] on line {lineNo.ToString(CultureInfo.InvariantCulture)}");
                }

                continue;
            }

            var eqIdx = rawLine.IndexOf('=');
            if (eqIdx <= 0)
            {
                throw NetworkError.Invalid(
                    "invalid_config_line",
                    $"第 {lineNo.ToString(CultureInfo.InvariantCulture)} 行语法无效, 缺少 '=' 分隔符",
                    $"Invalid syntax on line {lineNo.ToString(CultureInfo.InvariantCulture)}: missing '='");
            }

            var key = rawLine[..eqIdx].Trim();
            var val = StripInlineComment(rawLine[(eqIdx + 1)..]).Trim();

            // 安全红线: 严禁保存或执行 PreUp / PostUp / PreDown / PostDown 任意 Shell 脚本钩子
            if (key.Equals("PreUp", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("PostUp", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("PreDown", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("PostDown", StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add(english
                    ? $"Line {lineNo.ToString(CultureInfo.InvariantCulture)}: Stripped unsafe shell hook '{key}'. Arbitrary shell commands are prohibited in MistyBerry; enable 'enableNatMasquerade' or 'allowLanForwarding' switches instead."
                    : $"第 {lineNo.ToString(CultureInfo.InvariantCulture)} 行: 已安全拦截并剥离脚本钩子 '{key}'。MistyBerry 严禁执行任意 Shell 命令, 请改用界面内置的 NAT 伪装出网 (enableNatMasquerade) 或允许局域网转发 (allowLanForwarding) 受控开关。");
                continue;
            }

            if (string.Equals(section, "interface", StringComparison.Ordinal))
            {
                if (key.Equals("PrivateKey", StringComparison.OrdinalIgnoreCase))
                {
                    privateKey = NormalizeWireGuardKey(
                        val,
                        "invalid_private_key",
                        $"第 {lineNo.ToString(CultureInfo.InvariantCulture)} 行 PrivateKey 不是有效的 32 字节 Base64 密钥",
                        $"Invalid 32-byte Base64 PrivateKey on line {lineNo.ToString(CultureInfo.InvariantCulture)}");
                }
                else if (key.Equals("Address", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var item in SplitCommaValues(val))
                    {
                        addresses.Add(NormalizeCidr(item, allowSingleHostWithoutSlash: true));
                    }
                }
                else if (key.Equals("ListenPort", StringComparison.OrdinalIgnoreCase))
                {
                    if (!TryParsePort(val, out var port))
                    {
                        throw NetworkError.Invalid(
                            "invalid_listen_port",
                            $"第 {lineNo.ToString(CultureInfo.InvariantCulture)} 行 ListenPort 必须在 1 到 65535 之间",
                            $"Invalid ListenPort on line {lineNo.ToString(CultureInfo.InvariantCulture)} (1..65535)");
                    }

                    listenPort = port;
                }
                else if (key.Equals("DNS", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var token in SplitCommaValues(val))
                    {
                        if (IPAddress.TryParse(token, out var dnsIp) &&
                            (dnsIp.AddressFamily == AddressFamily.InterNetwork || dnsIp.AddressFamily == AddressFamily.InterNetworkV6))
                        {
                            dnsServers.Add(dnsIp.ToString());
                        }
                        else
                        {
                            warnings.Add(english
                                ? $"Line {lineNo.ToString(CultureInfo.InvariantCulture)}: Ignored non-IP DNS search domain '{token}'."
                                : $"第 {lineNo.ToString(CultureInfo.InvariantCulture)} 行: 已忽略非 IP 格式的 DNS 搜索域条目 '{token}'。");
                        }
                    }
                }
                else if (key.Equals("MTU", StringComparison.OrdinalIgnoreCase))
                {
                    if (!int.TryParse(val, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedMtu) ||
                        parsedMtu < 1280 || parsedMtu > 9000)
                    {
                        throw NetworkError.Invalid(
                            "invalid_mtu",
                            $"第 {lineNo.ToString(CultureInfo.InvariantCulture)} 行 WireGuard MTU 必须在 1280 到 9000 之间",
                            $"Invalid WireGuard MTU on line {lineNo.ToString(CultureInfo.InvariantCulture)} (1280..9000)");
                    }

                    mtu = parsedMtu;
                }
                else if (key.Equals("Table", StringComparison.OrdinalIgnoreCase))
                {
                    if (val.Equals("off", StringComparison.OrdinalIgnoreCase))
                    {
                        tableMode = "off";
                        customTable = null;
                    }
                    else if (val.Equals("auto", StringComparison.OrdinalIgnoreCase) || val.Equals("main", StringComparison.OrdinalIgnoreCase))
                    {
                        tableMode = "auto";
                        customTable = null;
                    }
                    else if (int.TryParse(val, NumberStyles.None, CultureInfo.InvariantCulture, out var tbl) && tbl is >= 1 and <= 65535)
                    {
                        tableMode = "custom";
                        customTable = tbl;
                    }
                    else
                    {
                        warnings.Add(english
                            ? $"Line {lineNo.ToString(CultureInfo.InvariantCulture)}: Unsupported Table value '{val}', defaulted to 'auto'."
                            : $"第 {lineNo.ToString(CultureInfo.InvariantCulture)} 行: 不支持的 Table 值 '{val}', 已回退为 auto。");
                    }
                }
                else if (key.Equals("SaveConfig", StringComparison.OrdinalIgnoreCase))
                {
                    warnings.Add(english
                        ? $"Line {lineNo.ToString(CultureInfo.InvariantCulture)}: Ignored 'SaveConfig'; MistyBerry persists encrypted state in its managed database."
                        : $"第 {lineNo.ToString(CultureInfo.InvariantCulture)} 行: 已忽略 'SaveConfig', MistyBerry 统一通过加密私库持久化状态。");
                }
                else if (key.Equals("FwMark", StringComparison.OrdinalIgnoreCase))
                {
                    warnings.Add(english
                        ? $"Line {lineNo.ToString(CultureInfo.InvariantCulture)}: Ignored custom 'FwMark'; MistyBerry manages policy routing FwMark automatically."
                        : $"第 {lineNo.ToString(CultureInfo.InvariantCulture)} 行: 已忽略自定义 'FwMark', MistyBerry 自动托管防失联策略路由标记。");
                }
                else
                {
                    warnings.Add(english
                        ? $"Line {lineNo.ToString(CultureInfo.InvariantCulture)}: Ignored unrecognized [Interface] key '{key}'."
                        : $"第 {lineNo.ToString(CultureInfo.InvariantCulture)} 行: 已忽略未识别的 [Interface] 字段 '{key}'。");
                }
            }
            else if (string.Equals(section, "peer", StringComparison.Ordinal))
            {
                if (key.Equals("PublicKey", StringComparison.OrdinalIgnoreCase))
                {
                    peerPublicKey = NormalizeWireGuardKey(
                        val,
                        "invalid_peer_public_key",
                        $"第 {lineNo.ToString(CultureInfo.InvariantCulture)} 行 Peer PublicKey 不是有效的 32 字节 Base64 公钥",
                        $"Invalid 32-byte Base64 Peer PublicKey on line {lineNo.ToString(CultureInfo.InvariantCulture)}");
                }
                else if (key.Equals("PresharedKey", StringComparison.OrdinalIgnoreCase))
                {
                    peerPresharedKey = NormalizeWireGuardKey(
                        val,
                        "invalid_preshared_key",
                        $"第 {lineNo.ToString(CultureInfo.InvariantCulture)} 行 PresharedKey 不是有效的 32 字节 Base64 密钥",
                        $"Invalid 32-byte Base64 PresharedKey on line {lineNo.ToString(CultureInfo.InvariantCulture)}");
                }
                else if (key.Equals("AllowedIPs", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var item in SplitCommaValues(val))
                    {
                        peerAllowedIps.Add(NormalizeCidr(item, allowSingleHostWithoutSlash: true));
                    }
                }
                else if (key.Equals("Endpoint", StringComparison.OrdinalIgnoreCase))
                {
                    peerEndpoint = NormalizeEndpoint(val, allowHostWithoutPort: false);
                }
                else if (key.Equals("PersistentKeepalive", StringComparison.OrdinalIgnoreCase))
                {
                    if (val.Equals("off", StringComparison.OrdinalIgnoreCase) || val == "0")
                    {
                        peerKeepalive = null;
                    }
                    else if (int.TryParse(val, NumberStyles.None, CultureInfo.InvariantCulture, out var ka) && ka is >= 1 and <= 65535)
                    {
                        peerKeepalive = ka;
                    }
                    else
                    {
                        throw NetworkError.Invalid(
                            "invalid_keepalive",
                            $"第 {lineNo.ToString(CultureInfo.InvariantCulture)} 行 PersistentKeepalive 必须在 0 到 65535 之间",
                            $"Invalid PersistentKeepalive on line {lineNo.ToString(CultureInfo.InvariantCulture)} (0..65535)");
                    }
                }
                else
                {
                    warnings.Add(english
                        ? $"Line {lineNo.ToString(CultureInfo.InvariantCulture)}: Ignored unrecognized [Peer] key '{key}'."
                        : $"第 {lineNo.ToString(CultureInfo.InvariantCulture)} 行: 已忽略未识别的 [Peer] 字段 '{key}'。");
                }
            }
            else
            {
                throw NetworkError.Invalid(
                    "missing_section_header",
                    $"第 {lineNo.ToString(CultureInfo.InvariantCulture)} 行配置项必须位于 [Interface] 或 [Peer] 段落内",
                    $"Line {lineNo.ToString(CultureInfo.InvariantCulture)} must appear inside an [Interface] or [Peer] section");
            }
        }

        FlushCurrentPeer();

        if (!sawInterface)
        {
            throw NetworkError.Invalid(
                "missing_interface_section",
                "WireGuard .conf 缺少必需的 [Interface] 段落",
                "WireGuard .conf is missing the required [Interface] section");
        }

        return new ParsedWireGuardConfig(
            privateKey,
            addresses.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            listenPort,
            dnsServers.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            mtu,
            tableMode,
            customTable,
            peers.ToArray(),
            warnings.ToArray());
    }

    /// <summary>
    /// 为保存了客户端私钥的对端组装标准客户端 WireGuard .conf 文本与安全下载文件名
    /// </summary>
    /// <param name="iface">所属服务端 WireGuard 接口记录</param>
    /// <param name="peer">目标对端记录</param>
    /// <param name="clientPrivateKey">已解密的客户端 X25519 私钥 Base64</param>
    /// <param name="presharedKey">可选已解密的预共享密钥 Base64</param>
    /// <param name="fullTunnelOverride">可选强制指定是否生成全局流量代理 AllowedIPs</param>
    /// <returns>安全文件名, 标准 .conf 配置全文以及二维码可渲染标志</returns>
    public static WireGuardClientConfigResponse RenderClientConfig(
        StoredWireGuardInterface iface,
        StoredWireGuardPeer peer,
        string clientPrivateKey,
        string? presharedKey,
        bool? fullTunnelOverride = null)
    {
        var clientAddress = !string.IsNullOrWhiteSpace(peer.AssignedIp)
            ? peer.AssignedIp
            : peer.AllowedIps.FirstOrDefault() ?? "10.66.66.2/32";

        var sb = new StringBuilder(512);
        sb.Append("[Interface]\n");
        sb.Append("PrivateKey = ").Append(clientPrivateKey).Append('\n');
        sb.Append("Address = ").Append(clientAddress).Append('\n');
        if (iface.DnsServers.Length > 0)
        {
            sb.Append("DNS = ").Append(string.Join(", ", iface.DnsServers)).Append('\n');
        }

        if (iface.Mtu.HasValue)
        {
            sb.Append("MTU = ").Append(iface.Mtu.Value.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        sb.Append("\n[Peer]\n");
        sb.Append("PublicKey = ").Append(iface.PublicKey).Append('\n');
        if (!string.IsNullOrWhiteSpace(presharedKey))
        {
            sb.Append("PresharedKey = ").Append(presharedKey).Append('\n');
        }

        var useFullTunnel = fullTunnelOverride ?? iface.EnableNatMasquerade;
        string clientAllowedIps;
        if (useFullTunnel)
        {
            var hasIpv6 = iface.Addresses.Any(static a => a.Contains(':', StringComparison.Ordinal));
            clientAllowedIps = hasIpv6 ? "0.0.0.0/0, ::/0" : "0.0.0.0/0";
        }
        else
        {
            var subnets = new List<string>();
            if (!string.IsNullOrWhiteSpace(iface.ClientPoolCidr))
            {
                subnets.Add(iface.ClientPoolCidr);
            }

            foreach (var addr in iface.Addresses)
            {
                if (!addr.Contains(':', StringComparison.Ordinal))
                {
                    var (net, prefix) = ParseIpv4Cidr(addr);
                    var canonical = $"{FormatIpv4(net)}/{prefix.ToString(CultureInfo.InvariantCulture)}";
                    if (!subnets.Contains(canonical, StringComparer.OrdinalIgnoreCase))
                    {
                        subnets.Add(canonical);
                    }
                }
                else if (!subnets.Contains(addr, StringComparer.OrdinalIgnoreCase))
                {
                    subnets.Add(addr);
                }
            }

            clientAllowedIps = subnets.Count > 0 ? string.Join(", ", subnets) : "0.0.0.0/0";
        }

        sb.Append("AllowedIPs = ").Append(clientAllowedIps).Append('\n');

        var endpointText = FormatServerPublicEndpoint(iface.PublicEndpoint, iface.ListenPort);
        if (!string.IsNullOrEmpty(endpointText))
        {
            sb.Append("Endpoint = ").Append(endpointText).Append('\n');
        }

        var keepalive = peer.PersistentKeepaliveSec is > 0 ? peer.PersistentKeepaliveSec.Value : 25;
        sb.Append("PersistentKeepalive = ").Append(keepalive.ToString(CultureInfo.InvariantCulture)).Append('\n');

        var configText = sb.ToString();
        var fileName = BuildSafeConfFileName(iface.InterfaceName, peer.Name);
        return new WireGuardClientConfigResponse(fileName, configText, configText.Length <= 2900);
    }

    /// <summary>
    /// 组装服务端公网 Endpoint 与监听端口, 自动识别已带端口或裸 IPv6 地址
    /// </summary>
    /// <param name="publicEndpoint">接口保存的公网域名或 IP</param>
    /// <param name="listenPort">接口 UDP 监听端口</param>
    /// <returns>格式化后的 host:port 字符串, 未配置公网地址时返回 null</returns>
    private static string? FormatServerPublicEndpoint(string? publicEndpoint, int? listenPort)
    {
        var trimmed = publicEndpoint?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        var port = listenPort is >= 1 and <= 65535 ? listenPort.Value : 51820;
        if (trimmed.StartsWith('['))
        {
            return trimmed.Contains("]:", StringComparison.Ordinal)
                ? trimmed
                : $"{trimmed}:{port.ToString(CultureInfo.InvariantCulture)}";
        }

        if (IPAddress.TryParse(trimmed, out var ip))
        {
            return ip.AddressFamily == AddressFamily.InterNetworkV6
                ? $"[{ip}]:{port.ToString(CultureInfo.InvariantCulture)}"
                : $"{ip}:{port.ToString(CultureInfo.InvariantCulture)}";
        }

        if (trimmed.Contains(':', StringComparison.Ordinal))
        {
            return trimmed;
        }

        return $"{trimmed}:{port.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// 将接口名与对端名清洗为安全的 ASCII .conf 下载文件名
    /// </summary>
    /// <param name="interfaceName">WireGuard 接口名称</param>
    /// <param name="peerName">对端显示名称</param>
    /// <returns>安全的 .conf 文件名</returns>
    public static string BuildSafeConfFileName(string interfaceName, string peerName)
    {
        var sb = new StringBuilder(32);
        foreach (var ch in peerName.Trim())
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (char.IsWhiteSpace(ch) && (sb.Length == 0 || sb[^1] != '-'))
            {
                sb.Append('-');
            }
        }

        var slug = sb.ToString().Trim('-', '_');
        if (string.IsNullOrEmpty(slug))
        {
            slug = "peer";
        }

        if (slug.Length > 24)
        {
            slug = slug[..24].TrimEnd('-', '_');
        }

        return $"{interfaceName}-{slug}.conf";
    }

    /// <summary>
    /// 解码并校验 32 字节 Base64 WireGuard 密钥
    /// </summary>
    /// <param name="rawKey">输入的 Base64 字符串</param>
    /// <param name="errorCode">错误码</param>
    /// <param name="zhMessage">中文错误说明</param>
    /// <param name="enMessage">英文错误说明</param>
    /// <returns>解码后的 32 字节数组</returns>
    private static byte[] DecodeAndValidateWireGuardKey(string? rawKey, string errorCode, string zhMessage, string enMessage)
    {
        var trimmed = rawKey?.Trim() ?? string.Empty;
        if (trimmed.Length != 44)
        {
            throw NetworkError.Invalid(errorCode, zhMessage, enMessage);
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(trimmed);
        }
        catch (FormatException)
        {
            throw NetworkError.Invalid(errorCode, zhMessage, enMessage);
        }

        if (bytes.Length != 32)
        {
            CryptographicOperations.ZeroMemory(bytes);
            throw NetworkError.Invalid(errorCode, zhMessage, enMessage);
        }

        return bytes;
    }

    /// <summary>
    /// 按 RFC 7748 对 32 字节 X25519 私钥执行位钳制
    /// </summary>
    /// <param name="scalar">长度为 32 字节的私钥缓冲区</param>
    private static void ClampScalar(Span<byte> scalar)
    {
        scalar[0] &= 248;
        scalar[31] &= 127;
        scalar[31] |= 64;
    }

    /// <summary>
    /// 按 RFC 7748 计算 Curve25519 基点 (u = 9) 的蒙哥马利阶梯标量乘法
    /// </summary>
    /// <param name="clampedPrivateKey">已完成位钳制的 32 字节小端序标量</param>
    /// <returns>32 字节小端序 X25519 公钥</returns>
    private static byte[] ScalarMultBasePoint(ReadOnlySpan<byte> clampedPrivateKey)
    {
        Span<byte> k = stackalloc byte[32];
        clampedPrivateKey.CopyTo(k);
        k[0] &= 248;
        k[31] &= 127;
        k[31] |= 64;

        BigInteger x1 = new(9);
        BigInteger x2 = BigInteger.One;
        BigInteger z2 = BigInteger.Zero;
        BigInteger x3 = new(9);
        BigInteger z3 = BigInteger.One;
        var swap = 0;

        for (var t = 254; t >= 0; t--)
        {
            var kt = (k[t >> 3] >> (t & 7)) & 1;
            swap ^= kt;
            if (swap != 0)
            {
                (x2, x3) = (x3, x2);
                (z2, z3) = (z3, z2);
            }

            swap = kt;

            var a = FieldMod(x2 + z2);
            var aa = FieldMod(a * a);
            var b = FieldMod(x2 - z2);
            var bb = FieldMod(b * b);
            var e = FieldMod(aa - bb);
            var c = FieldMod(x3 + z3);
            var d = FieldMod(x3 - z3);
            var da = FieldMod(d * a);
            var cb = FieldMod(c * b);

            var sumDaCb = FieldMod(da + cb);
            x3 = FieldMod(sumDaCb * sumDaCb);
            var diffDaCb = FieldMod(da - cb);
            z3 = FieldMod(x1 * FieldMod(diffDaCb * diffDaCb));
            x2 = FieldMod(aa * bb);
            z2 = FieldMod(e * FieldMod(aa + FieldMod(CurveA24 * e)));
        }

        if (swap != 0)
        {
            (x2, x3) = (x3, x2);
            (z2, z3) = (z3, z2);
        }

        var z2Inv = BigInteger.ModPow(z2, CurvePrime - new BigInteger(2), CurvePrime);
        var result = FieldMod(x2 * z2Inv);
        var raw = result.ToByteArray(isUnsigned: true, isBigEndian: false);
        var output = new byte[32];
        Buffer.BlockCopy(raw, 0, output, 0, Math.Min(raw.Length, 32));
        return output;
    }

    /// <summary>
    /// 在 Curve25519 素数域内归一化为非负余数
    /// </summary>
    /// <param name="value">任意大整数中间值</param>
    /// <returns>落入 [0, 2^255 - 19) 的非负域元素</returns>
    private static BigInteger FieldMod(BigInteger value)
    {
        var rem = value % CurvePrime;
        if (rem.Sign < 0)
        {
            rem += CurvePrime;
        }

        return rem;
    }

    /// <summary>
    /// 解析 IPv4 CIDR 的网络起始地址 32 位无符号整数与掩码位数
    /// </summary>
    /// <param name="ipv4Cidr">合法的 IPv4 CIDR 文本</param>
    /// <returns>按掩码对齐后的网络号与前缀长度</returns>
    private static (uint NetworkUInt, int PrefixLength) ParseIpv4Cidr(string ipv4Cidr)
    {
        var normalized = NormalizeCidr(ipv4Cidr, allowSingleHostWithoutSlash: false, AddressFamily.InterNetwork);
        var slashIdx = normalized.IndexOf('/');
        var ip = IPAddress.Parse(normalized[..slashIdx]);
        var prefix = int.Parse(normalized[(slashIdx + 1)..], CultureInfo.InvariantCulture);
        var ipUInt = BinaryPrimitives.ReadUInt32BigEndian(ip.GetAddressBytes());
        var mask = prefix == 0 ? 0u : uint.MaxValue << (32 - prefix);
        return (ipUInt & mask, prefix);
    }

    /// <summary>
    /// 若用户在接口地址中误填了 .0/24 网络基地址, 自动修正为首个主机网关地址 .1/24
    /// </summary>
    /// <param name="addresses">已规范化的接口地址数组</param>
    /// <returns>修正零主机号后的地址数组</returns>
    private static string[] EnsureGatewayHostNotNetworkZero(string[] addresses)
    {
        var output = new string[addresses.Length];
        for (var i = 0; i < addresses.Length; i++)
        {
            var addr = addresses[i];
            if (!addr.Contains(':', StringComparison.Ordinal))
            {
                var slash = addr.IndexOf('/');
                var ip = IPAddress.Parse(addr[..slash]);
                var prefix = int.Parse(addr[(slash + 1)..], CultureInfo.InvariantCulture);
                if (prefix is >= 8 and <= 30)
                {
                    var ipUInt = BinaryPrimitives.ReadUInt32BigEndian(ip.GetAddressBytes());
                    var mask = uint.MaxValue << (32 - prefix);
                    if ((ipUInt & ~mask) == 0u)
                    {
                        output[i] = $"{FormatIpv4(ipUInt + 1u)}/{prefix.ToString(CultureInfo.InvariantCulture)}";
                        continue;
                    }
                }
            }

            output[i] = addr;
        }

        return output;
    }

    /// <summary>
    /// 从 IPv4 或 IPv4 CIDR 中提取 32 位大端序主机值
    /// </summary>
    /// <param name="cidrOrIp">待解析字符串</param>
    /// <param name="hostUInt">成功时输出对应的 32 位无符号 IP 值</param>
    /// <returns>属于有效 IPv4 时返回 true</returns>
    private static bool TryExtractIpv4UInt(string? cidrOrIp, out uint hostUInt)
    {
        hostUInt = 0;
        if (string.IsNullOrWhiteSpace(cidrOrIp))
        {
            return false;
        }

        var trimmed = cidrOrIp.Trim();
        var slash = trimmed.IndexOf('/');
        var ipText = slash >= 0 ? trimmed[..slash] : trimmed;
        if (!IPAddress.TryParse(ipText, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        hostUInt = BinaryPrimitives.ReadUInt32BigEndian(ip.GetAddressBytes());
        return true;
    }

    /// <summary>
    /// 将 32 位无符号整数格式化为点分十进制 IPv4 字符串
    /// </summary>
    /// <param name="ipv4UInt">32 位无符号 IPv4 数值</param>
    /// <returns>点分十进制 IPv4 字符串</returns>
    private static string FormatIpv4(uint ipv4UInt)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, ipv4UInt);
        return new IPAddress(bytes).ToString();
    }

    /// <summary>
    /// 校验端口号位于 1..65535 区间
    /// </summary>
    /// <param name="text">端口文本</param>
    /// <param name="port">解析出的端口号</param>
    /// <returns>合法时返回 true</returns>
    private static bool TryParsePort(string text, out int port) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1 and <= 65535;

    /// <summary>
    /// 按逗号拆分非空配置值条目
    /// </summary>
    /// <param name="raw">逗号分隔的配置值</param>
    /// <returns>去除空白后的非空片段序列</returns>
    private static IEnumerable<string> SplitCommaValues(string raw) =>
        raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static s => s.Length > 0);

    /// <summary>
    /// 剥离配置值末尾的 # 或 ; 行内注释
    /// </summary>
    /// <param name="value">原始等号右侧文本</param>
    /// <returns>剥离行内注释后的文本</returns>
    private static string StripInlineComment(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if ((value[i] == '#' || value[i] == ';') && (i == 0 || char.IsWhiteSpace(value[i - 1])))
            {
                return value[..i];
            }
        }

        return value;
    }

    /// <summary>
    /// 从标准注释行 (如 # Name = Laptop 或 # FriendlyName: Phone) 提取可读对端名称
    /// </summary>
    /// <param name="commentBody">去掉前导 # 后的注释内容</param>
    /// <param name="name">成功时输出提取到的对端名</param>
    /// <returns>匹配命名注释约定且长度合理时返回 true</returns>
    private static bool TryExtractCommentPeerName(string commentBody, out string name)
    {
        name = string.Empty;
        string[] prefixes = ["Name", "FriendlyName", "Client", "Peer", "Device"];
        foreach (var prefix in prefixes)
        {
            if (commentBody.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var rest = commentBody[prefix.Length..].TrimStart();
                if (rest.StartsWith('=') || rest.StartsWith(':'))
                {
                    var candidate = rest[1..].Trim();
                    if (candidate.Length is >= 1 and <= 64)
                    {
                        name = candidate;
                        return true;
                    }
                }
            }
        }

        return false;
    }
}
