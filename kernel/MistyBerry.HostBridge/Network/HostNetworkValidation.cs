using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace MistyBerry.HostBridge.Network;

/// <summary>
/// 提供宿主机网卡名, WireGuard 接口名, IP/CIDR 网段, 网关及 RFC 1123 域名的零注入校验与网络前缀匹配工具
/// </summary>
public static partial class HostNetworkValidation
{
    /// <summary>
    /// 校验普通 Linux 网络接口名称是否合法且无路径穿越或选项注入风险
    /// </summary>
    /// <param name="interfaceName">待校验接口名称</param>
    /// <returns>合法时返回去除空白后的接口名</returns>
    public static string ValidateInterfaceName(string? interfaceName)
    {
        if (string.IsNullOrWhiteSpace(interfaceName))
        {
            throw new HostBridgeException(400, "invalid_interface_name", "网络接口名称不能为空");
        }

        var trimmed = interfaceName.Trim();
        if (!GeneralInterfaceRegex().IsMatch(trimmed))
        {
            throw new HostBridgeException(
                400,
                "invalid_interface_name",
                $"非法的网络接口名称: {trimmed}");
        }

        return trimmed;
    }

    /// <summary>
    /// 严格按 ^wg[a-zA-Z0-9_-]{0,13}$ 规范校验受管 WireGuard 虚拟网卡名称
    /// </summary>
    /// <param name="interfaceName">待校验的 WireGuard 接口名</param>
    /// <returns>合法时返回去除空白后的 WireGuard 接口名</returns>
    public static string ValidateWireGuardInterfaceName(string? interfaceName)
    {
        if (string.IsNullOrWhiteSpace(interfaceName))
        {
            throw new HostBridgeException(400, "invalid_wireguard_interface", "WireGuard 接口名称不能为空");
        }

        var trimmed = interfaceName.Trim();
        if (!WireGuardInterfaceRegex().IsMatch(trimmed))
        {
            throw new HostBridgeException(
                400,
                "invalid_wireguard_interface",
                "WireGuard 接口名必须以 wg 开头且仅含字母数字下划线或连字符, 总长度不超过 15 字符");
        }

        return trimmed;
    }

    /// <summary>
    /// 校验并规范化单个 IPv4 或 IPv6 地址文本
    /// </summary>
    /// <param name="ipText">原始 IP 地址文本</param>
    /// <param name="expectedFamily">可选限定的地址族 InterNetwork 或 InterNetworkV6</param>
    /// <param name="errorCode">校验失败时抛出的稳定错误码</param>
    /// <returns>规范化后的标准 IP 字符串</returns>
    public static string ValidateIpAddress(
        string? ipText,
        AddressFamily? expectedFamily = null,
        string errorCode = "invalid_ip_address")
    {
        if (string.IsNullOrWhiteSpace(ipText))
        {
            throw new HostBridgeException(400, errorCode, "IP 地址不能为空");
        }

        var trimmed = ipText.Trim();
        if (trimmed.Contains('%', StringComparison.Ordinal) || !IPAddress.TryParse(trimmed, out var parsed))
        {
            throw new HostBridgeException(400, errorCode, $"非法的 IP 地址格式: {trimmed}");
        }

        if (parsed.AddressFamily is not (AddressFamily.InterNetwork or AddressFamily.InterNetworkV6))
        {
            throw new HostBridgeException(400, errorCode, $"不支持的 IP 地址族: {trimmed}");
        }

        if (expectedFamily.HasValue && parsed.AddressFamily != expectedFamily.Value)
        {
            var familyLabel = expectedFamily.Value == AddressFamily.InterNetwork ? "IPv4" : "IPv6";
            throw new HostBridgeException(400, errorCode, $"期望合法的 {familyLabel} 地址: {trimmed}");
        }

        return parsed.ToString();
    }

    /// <summary>
    /// 校验保留主机位的网卡绑定或路由 CIDR 表达式如 192.168.1.10/24 或 10.66.66.0/24
    /// </summary>
    /// <param name="cidrText">原始 CIDR 文本</param>
    /// <param name="expectedFamily">可选限定的地址族</param>
    /// <param name="errorCode">失败时的稳定错误码</param>
    /// <returns>解析后的规范化主机 IP, 前缀长度与标准 addr/prefix 文本元组</returns>
    public static (IPAddress Address, int PrefixLength, string NormalizedCidr) ValidateCidr(
        string? cidrText,
        AddressFamily? expectedFamily = null,
        string errorCode = "invalid_cidr")
    {
        if (string.IsNullOrWhiteSpace(cidrText))
        {
            throw new HostBridgeException(400, errorCode, "CIDR 地址不能为空");
        }

        var trimmed = cidrText.Trim();
        var slashIdx = trimmed.IndexOf('/', StringComparison.Ordinal);
        if (slashIdx <= 0 || slashIdx == trimmed.Length - 1)
        {
            throw new HostBridgeException(400, errorCode, $"CIDR 必须包含子网前缀长度: {trimmed}");
        }

        var ipPart = trimmed[..slashIdx];
        var prefixPart = trimmed[(slashIdx + 1)..];
        if (ipPart.Contains('%', StringComparison.Ordinal) || !IPAddress.TryParse(ipPart, out var ip))
        {
            throw new HostBridgeException(400, errorCode, $"CIDR 中的 IP 地址非法: {trimmed}");
        }

        if (ip.AddressFamily is not (AddressFamily.InterNetwork or AddressFamily.InterNetworkV6))
        {
            throw new HostBridgeException(400, errorCode, $"不支持的 CIDR 地址族: {trimmed}");
        }

        if (expectedFamily.HasValue && ip.AddressFamily != expectedFamily.Value)
        {
            var label = expectedFamily.Value == AddressFamily.InterNetwork ? "IPv4" : "IPv6";
            throw new HostBridgeException(400, errorCode, $"期望合法的 {label} CIDR: {trimmed}");
        }

        var maxPrefix = ip.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        if (!int.TryParse(prefixPart, NumberStyles.None, CultureInfo.InvariantCulture, out var prefix)
            || prefix < 0
            || prefix > maxPrefix)
        {
            throw new HostBridgeException(400, errorCode, $"CIDR 前缀长度超出 0..{maxPrefix} 范围: {trimmed}");
        }

        var normalized = $"{ip}/{prefix.ToString(CultureInfo.InvariantCulture)}";
        return (ip, prefix, normalized);
    }

    /// <summary>
    /// 将带主机位的 CIDR 地址如 10.66.66.1/24 掩码归零为网络号 CIDR 如 10.66.66.0/24
    /// </summary>
    /// <param name="cidrText">合法的 IPv4 或 IPv6 CIDR 字符串</param>
    /// <returns>网络基地址形式的规范化 CIDR</returns>
    public static string ToNetworkCidr(string cidrText)
    {
        var (address, prefix, _) = ValidateCidr(cidrText);
        var bytes = address.GetAddressBytes();
        ApplyPrefixMask(bytes, prefix);
        var networkIp = new IPAddress(bytes);
        return $"{networkIp}/{prefix.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// 判断目标 IP 地址是否命中给定路由目的地的网段前缀并返回匹配前缀位数
    /// </summary>
    /// <param name="targetIp">待检测的目标 IP</param>
    /// <param name="routeDestination">路由目的地如 default, 0.0.0.0/0, ::/0, 192.168.1.0/24 或主机 IP</param>
    /// <param name="isIpv6Route">该路由条目是否为 IPv6 路由</param>
    /// <param name="matchedPrefixLength">命中时输出匹配的前缀长度 0..128</param>
    /// <returns>命中该路由网段时返回 true, 否则返回 false</returns>
    public static bool TryMatchRoutePrefix(
        IPAddress targetIp,
        string routeDestination,
        bool isIpv6Route,
        out int matchedPrefixLength)
    {
        matchedPrefixLength = -1;
        var expectedFamily = isIpv6Route ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork;
        if (targetIp.AddressFamily != expectedFamily || string.IsNullOrWhiteSpace(routeDestination))
        {
            return false;
        }

        var trimmed = routeDestination.Trim();
        if (string.Equals(trimmed, "default", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "0.0.0.0/0", StringComparison.Ordinal)
            || string.Equals(trimmed, "::/0", StringComparison.Ordinal))
        {
            matchedPrefixLength = 0;
            return true;
        }

        IPAddress? routeIp;
        int prefixLength;
        var slashIdx = trimmed.IndexOf('/', StringComparison.Ordinal);
        if (slashIdx > 0)
        {
            if (!IPAddress.TryParse(trimmed[..slashIdx], out routeIp)
                || routeIp.AddressFamily != expectedFamily
                || !int.TryParse(trimmed[(slashIdx + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out prefixLength))
            {
                return false;
            }
        }
        else
        {
            if (!IPAddress.TryParse(trimmed, out routeIp) || routeIp.AddressFamily != expectedFamily)
            {
                return false;
            }

            prefixLength = isIpv6Route ? 128 : 32;
        }

        var targetBytes = targetIp.GetAddressBytes();
        var routeBytes = routeIp.GetAddressBytes();
        var maxBits = targetBytes.Length * 8;
        if (prefixLength < 0 || prefixLength > maxBits)
        {
            return false;
        }

        ApplyPrefixMask(targetBytes, prefixLength);
        ApplyPrefixMask(routeBytes, prefixLength);
        if (!targetBytes.AsSpan().SequenceEqual(routeBytes))
        {
            return false;
        }

        matchedPrefixLength = prefixLength;
        return true;
    }

    /// <summary>
    /// 严格校验诊断目标是否为纯 IPv4/IPv6 字面量或符合 RFC 1123 的标准域名, 彻底阻断命令参数注入
    /// </summary>
    /// <param name="target">待探测的目标主机字符串</param>
    /// <returns>规范化后的安全目标字符串</returns>
    public static string ValidateDiagnoseTarget(string? target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            throw new HostBridgeException(400, "invalid_diagnose_target", "诊断目标地址不能为空");
        }

        var trimmed = target.Trim();
        if (trimmed.Length > 253 || trimmed[0] == '-' || trimmed.Contains('%', StringComparison.Ordinal))
        {
            throw new HostBridgeException(400, "invalid_diagnose_target", "诊断目标包含非法前缀或区域字符");
        }

        foreach (var ch in trimmed)
        {
            if (char.IsWhiteSpace(ch) || char.IsControl(ch))
            {
                throw new HostBridgeException(400, "invalid_diagnose_target", "诊断目标严禁包含空白或控制字符");
            }
        }

        if (IPAddress.TryParse(trimmed, out var ip)
            && ip.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6)
        {
            return ip.ToString();
        }

        if (Rfc1123HostnameRegex().IsMatch(trimmed))
        {
            return trimmed;
        }

        throw new HostBridgeException(
            400,
            "invalid_diagnose_target",
            "诊断目标必须为合法的 IPv4, IPv6 地址或标准 RFC 1123 域名");
    }

    /// <summary>
    /// 严格校验 WireGuard 对端 Endpoint 字符串是否符合 host:port 或 [ipv6]:port 格式
    /// </summary>
    /// <param name="endpoint">原始对端 Endpoint 文本</param>
    /// <returns>规范化后的安全 Endpoint 文本</returns>
    public static string ValidateWireGuardEndpoint(string endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            throw new HostBridgeException(400, "invalid_wireguard_endpoint", "WireGuard Endpoint 不能为空");
        }

        var trimmed = endpoint.Trim();
        string hostPart;
        string portPart;

        if (trimmed.StartsWith('['))
        {
            var closeBracket = trimmed.IndexOf(']', StringComparison.Ordinal);
            if (closeBracket <= 1 || closeBracket + 2 > trimmed.Length || trimmed[closeBracket + 1] != ':')
            {
                throw new HostBridgeException(400, "invalid_wireguard_endpoint", $"非法的 IPv6 Endpoint 格式: {trimmed}");
            }

            hostPart = trimmed[1..closeBracket];
            portPart = trimmed[(closeBracket + 2)..];
            var validIpv6 = ValidateIpAddress(hostPart, AddressFamily.InterNetworkV6, "invalid_wireguard_endpoint");
            var port = ValidatePort(portPart, "invalid_wireguard_endpoint");
            return $"[{validIpv6}]:{port.ToString(CultureInfo.InvariantCulture)}";
        }

        var lastColon = trimmed.LastIndexOf(':');
        if (lastColon <= 0 || lastColon == trimmed.Length - 1 || trimmed.IndexOf(':', StringComparison.Ordinal) != lastColon)
        {
            throw new HostBridgeException(400, "invalid_wireguard_endpoint", $"Endpoint 必须为 host:port 或 [ipv6]:port 格式: {trimmed}");
        }

        hostPart = trimmed[..lastColon];
        portPart = trimmed[(lastColon + 1)..];
        var validHost = ValidateDiagnoseTarget(hostPart);
        var validPort = ValidatePort(portPart, "invalid_wireguard_endpoint");
        return $"{validHost}:{validPort.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// 校验网络端口号字符串是否位于 1..65535 合法区间
    /// </summary>
    /// <param name="portText">端口字符串</param>
    /// <param name="errorCode">错误码</param>
    /// <returns>解析后的端口号整数</returns>
    private static int ValidatePort(string portText, string errorCode)
    {
        if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            || port is < 1 or > 65535)
        {
            throw new HostBridgeException(400, errorCode, $"端口号必须位于 1..65535 范围内: {portText}");
        }

        return port;
    }

    /// <summary>
    /// 按指定前缀位长度将 IP 地址字节数组的主机位原地清零
    /// </summary>
    /// <param name="bytes">大端序 IP 地址字节数组</param>
    /// <param name="prefixLength">保留的高位前缀比特数</param>
    private static void ApplyPrefixMask(byte[] bytes, int prefixLength)
    {
        var fullBytes = prefixLength / 8;
        var remainderBits = prefixLength % 8;
        if (fullBytes < bytes.Length && remainderBits > 0)
        {
            var mask = (byte)(0xff << (8 - remainderBits));
            bytes[fullBytes] &= mask;
            fullBytes++;
        }

        for (var i = fullBytes; i < bytes.Length; i++)
        {
            bytes[i] = 0;
        }
    }

    /// <summary>
    /// 获取匹配通用 Linux 网络接口名的编译期正则表达式
    /// </summary>
    /// <returns>匹配长度 1..15 且首字符非连字符的接口名正则实例</returns>
    [GeneratedRegex(@"^[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,14}$", RegexOptions.CultureInvariant)]
    private static partial Regex GeneralInterfaceRegex();

    /// <summary>
    /// 获取匹配受控 WireGuard 虚拟接口名的编译期正则表达式
    /// </summary>
    /// <returns>匹配 ^wg[a-zA-Z0-9_-]{0,13}$ 的正则实例</returns>
    [GeneratedRegex(@"^wg[a-zA-Z0-9_-]{0,13}$", RegexOptions.CultureInvariant)]
    private static partial Regex WireGuardInterfaceRegex();

    /// <summary>
    /// 获取匹配标准 RFC 1123 域名主机名的编译期正则表达式
    /// </summary>
    /// <returns>匹配标准分级域名的正则实例</returns>
    [GeneratedRegex(@"^(?=.{1,253}$)[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?)*$", RegexOptions.CultureInvariant)]
    private static partial Regex Rfc1123HostnameRegex();
}
