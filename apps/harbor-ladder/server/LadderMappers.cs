using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 负责在 HTTP 存储 DTO 与进程内分流引擎契约之间进行无反射转换
/// </summary>
internal static class LadderMappers
{
    /// <summary>
    /// 将策略 DTO 转换为分流引擎策略模型
    /// </summary>
    /// <param name="dto">HTTP 或持久化策略 DTO</param>
    /// <returns>引擎策略对象</returns>
    public static LadderPolicy ToEnginePolicy(LadderPolicyDto dto)
    {
        var settings = new LadderSettings(
            dto.Settings.Tun,
            dto.Settings.Ipv6,
            dto.Settings.Dns,
            dto.Settings.FakeIp,
            dto.Settings.MixedPort,
            dto.Settings.Outbound,
            dto.Settings.Resolver,
            dto.Settings.Exclusions,
            dto.Settings.LanCidr,
            dto.Settings.DesktopProxy,
            dto.Settings.AllFailed);
        var bindings = dto.Bindings.Select(b => new LadderAppBinding(
            b.Name, b.Path, b.Outbound, b.Forced, b.Fallback, b.AllFailed)).ToArray();
        var groups = dto.Groups.Select(g => new LadderGroup(g.Name, g.Mode, g.Members)).ToArray();
        var rules = dto.Rules.Select(r => new LadderRule(
            r.Name,
            r.Enabled,
            r.MatchAll,
            r.Conditions.Select(c => new LadderCondition(c.Kind, c.Value, c.Negate)).ToArray(),
            r.Outbound,
            r.Id,
            r.General)).ToArray();
        var sets = dto.Sets?.Select(s => new LadderRuleSet(
            s.Id,
            s.Name,
            s.Kind,
            s.Entries,
            s.Remote,
            s.Interval,
            s.Updated,
            s.Added,
            s.Removed)).ToArray();
        var dnsPolicy = dto.DnsPolicy is null
            ? null
            : new LadderDnsPolicy(
                dto.DnsPolicy.Servers,
                dto.DnsPolicy.Bootstrap,
                dto.DnsPolicy.Rules.Select(r => new LadderDnsRule(r.Kind, r.Value, r.Servers, r.Outbound)).ToArray(), dto.DnsPolicy.Options);
        return new LadderPolicy(settings, bindings, groups, rules, sets, dnsPolicy, dto.Engine);
    }

    /// <summary>
    /// 将节点 DTO 转换为包含协议选项的分流引擎节点模型
    /// </summary>
    /// <param name="dto">节点 DTO</param>
    /// <returns>引擎节点对象</returns>
    public static LadderNode ToEngineNode(LadderNodeDto dto)
    {
        var protocol = string.Equals(dto.Protocol, "hy2", StringComparison.OrdinalIgnoreCase)
            ? "hysteria2"
            : dto.Protocol.ToLowerInvariant();
        var options = ParseNodeOptions(dto.RawUri, protocol);
        return new LadderNode(
            dto.Id,
            dto.Name,
            protocol,
            dto.Server,
            dto.Port,
            dto.Subscription,
            dto.Available,
            options,
            dto.Reality || options.ContainsKey("reality-public-key"));
    }

    /// <summary>
    /// 将探针 DTO 转换为分流引擎探针模型
    /// </summary>
    /// <param name="dto">探针 DTO</param>
    /// <returns>引擎探针对象</returns>
    public static LadderProbe ToEngineProbe(LadderProbeDto dto) =>
        new(dto.Path, dto.Host, dto.Ip, dto.Source, dto.Port, dto.Network, dto.Uid);

    /// <summary>
    /// 将分流引擎运行态快照转换为 HTTP 响应 DTO
    /// </summary>
    /// <param name="runtime">引擎运行态快照</param>
    /// <returns>运行态 DTO</returns>
    public static LadderRuntimeDto ToRuntimeDto(LadderRuntime runtime) =>
        new(
            runtime.Installed,
            runtime.Running,
            runtime.Tun,
            runtime.Conflict,
            runtime.Pending,
            runtime.ActiveVersion,
            runtime.Upload,
            runtime.Download,
            runtime.Connections.Select(c => new LadderConnectionDto(
                c.Id, c.Path, c.Target, c.Network, c.Outbound, c.Rule, c.Upload, c.Download, c.Started)).ToArray(),
            runtime.Apps.Select(a => new LadderAppDto(a.Name, a.Path, a.Processes, a.Icon)).ToArray(),
            runtime.Delays,
            runtime.Message);

    /// <summary>
    /// 将分流引擎评估结果转换为 HTTP 响应 DTO
    /// </summary>
    /// <param name="evaluation">引擎评估结果</param>
    /// <returns>评估结果 DTO</returns>
    public static LadderEvaluationDto ToEvaluationDto(LadderEvaluation evaluation) =>
        new(
            evaluation.Outbound,
            evaluation.Dns,
            evaluation.Steps.Select(s => new LadderTraceDto(s.Id, s.Name, s.Layer, s.Status, s.Detail, s.Outbound)).ToArray(),
            evaluation.Warnings);

    /// <summary>
    /// 从分享链接提取白名单参数, 旧 VLESS 链接默认启用 UDP 并为 Vision 补齐缺省封包格式
    /// </summary>
    /// <param name="rawUri">原始节点链接</param>
    /// <param name="protocol">归一化协议名</param>
    /// <returns>受支持的选项字典</returns>
    /// <exception cref="ArgumentException">VLESS 链接包含重复或非法的 UDP 开关</exception>
    private static Dictionary<string, string> ParseNodeOptions(string? rawUri, string protocol)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(rawUri))
        {
            return options;
        }

        if (protocol == "vmess" && rawUri.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase))
        {
            ParseVmessOptions(rawUri, options);
            return options;
        }

        if (!Uri.TryCreate(rawUri, UriKind.Absolute, out var uri))
        {
            return options;
        }

        var userInfo = Uri.UnescapeDataString(uri.UserInfo);
        if (protocol == "vless" && !string.IsNullOrEmpty(userInfo))
        {
            options["uuid"] = userInfo;
        }
        else if (protocol is "trojan" or "hysteria2" && !string.IsNullOrEmpty(userInfo))
        {
            options["password"] = userInfo;
        }
        else if (protocol == "ss" && !string.IsNullOrEmpty(userInfo))
        {
            ParseShadowsocksUserInfo(userInfo, options);
        }

        var query = uri.Query.TrimStart('?');
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var sep = pair.IndexOf('=');
            var key = sep >= 0 ? Uri.UnescapeDataString(pair[..sep]).ToLowerInvariant() : Uri.UnescapeDataString(pair).ToLowerInvariant();
            var val = sep >= 0 ? Uri.UnescapeDataString(pair[(sep + 1)..]) : string.Empty;
            switch (key)
            {
                case "security" when val.Equals("tls", StringComparison.OrdinalIgnoreCase) || val.Equals("reality", StringComparison.OrdinalIgnoreCase):
                    options["tls"] = "true";
                    break;
                case "pbk":
                    options["reality-public-key"] = val;
                    break;
                case "sid":
                    options["reality-short-id"] = val;
                    break;
                case "sni":
                    options[protocol == "vless" ? "servername" : "sni"] = val;
                    break;
                case "fp":
                    options["client-fingerprint"] = val;
                    break;
                case "flow":
                    options["flow"] = val;
                    break;
                case "type" when val is "tcp" or "ws" or "grpc":
                    options["network"] = val;
                    break;
                case "alpn":
                    options["alpn"] = val;
                    break;
                case "path":
                    options["path"] = val;
                    break;
                case "host":
                    options["host"] = val;
                    break;
                case "servicename":
                    options["serviceName"] = val;
                    break;
                case "obfs":
                    options["obfs"] = val;
                    break;
                case "obfs-password":
                    options["obfs-password"] = val;
                    break;
                case "udp" when protocol == "vless":
                    var enabled = val.ToLowerInvariant() switch
                    {
                        "true" or "1" => "true",
                        "false" or "0" => "false",
                        _ => throw new ArgumentException("VLESS 的 UDP 开关无效")
                    };
                    if (!options.TryAdd("udp", enabled))
                    {
                        throw new ArgumentException("VLESS 的 UDP 开关重复");
                    }

                    break;
                case "packet-encoding" when protocol == "vless":
                case "packetencoding":
                    options["packet-encoding"] = val;
                    break;
                case "support-x25519mlkem768":
                    options["reality-support-x25519mlkem768"] = val;
                    break;
            }
        }

        if (protocol == "vless" && options.ContainsKey("uuid"))
        {
            options.TryAdd("udp", "true");
            if (options["udp"] == "true" && options.GetValueOrDefault("flow") == "xtls-rprx-vision")
            {
                options.TryAdd("packet-encoding", "xudp");
            }
        }

        return options;
    }

    /// <summary>
    /// 从 VMess Base64 JSON 链接解析受支持的连接参数
    /// </summary>
    /// <param name="rawUri">VMess 分享链接</param>
    /// <param name="options">输出选项字典</param>
    private static void ParseVmessOptions(string rawUri, Dictionary<string, string> options)
    {
        try
        {
            var payload = rawUri[8..].Trim();
            while (payload.Length % 4 != 0)
            {
                payload += "=";
            }

            using var doc = JsonDocument.Parse(Convert.FromBase64String(payload));
            var root = doc.RootElement;
            if (root.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String)
            {
                options["uuid"] = idProp.GetString() ?? "";
            }

            if (root.TryGetProperty("aid", out var aidProp))
            {
                if (aidProp.ValueKind == JsonValueKind.Number)
                {
                    options["alterId"] = aidProp.GetInt32().ToString(CultureInfo.InvariantCulture);
                }
                else if (aidProp.ValueKind == JsonValueKind.String && int.TryParse(aidProp.GetString(), out var aid))
                {
                    options["alterId"] = aid.ToString(CultureInfo.InvariantCulture);
                }
            }

            if (root.TryGetProperty("net", out var netProp) && netProp.ValueKind == JsonValueKind.String)
            {
                var net = netProp.GetString() ?? "";
                if (net is "tcp" or "ws" or "grpc")
                {
                    options["network"] = net;
                }
            }

            if (root.TryGetProperty("tls", out var tlsProp) && tlsProp.ValueKind == JsonValueKind.String && tlsProp.GetString() == "tls")
            {
                options["tls"] = "true";
            }

            if (root.TryGetProperty("sni", out var sniProp) && sniProp.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(sniProp.GetString()))
            {
                options["servername"] = sniProp.GetString()!;
            }

            if (root.TryGetProperty("path", out var pathProp) && pathProp.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(pathProp.GetString()))
            {
                options["path"] = pathProp.GetString()!;
            }

            if (root.TryGetProperty("host", out var hostProp) && hostProp.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(hostProp.GetString()))
            {
                options["host"] = hostProp.GetString()!;
            }
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
        }
    }

    /// <summary>
    /// 从 Shadowsocks 用户信息字段解析加密算法与密码
    /// </summary>
    /// <param name="userInfo">URL 用户信息字段</param>
    /// <param name="options">输出选项字典</param>
    private static void ParseShadowsocksUserInfo(string userInfo, Dictionary<string, string> options)
    {
        var decoded = userInfo;
        if (!decoded.Contains(':', StringComparison.Ordinal))
        {
            try
            {
                var padded = decoded.Replace('-', '+').Replace('_', '/');
                while (padded.Length % 4 != 0)
                {
                    padded += "=";
                }

                decoded = Encoding.UTF8.GetString(Convert.FromBase64String(padded));
            }
            catch (FormatException)
            {
                return;
            }
        }

        var sep = decoded.IndexOf(':');
        if (sep > 0)
        {
            options["cipher"] = decoded[..sep];
            options["password"] = decoded[(sep + 1)..];
        }
    }
}
