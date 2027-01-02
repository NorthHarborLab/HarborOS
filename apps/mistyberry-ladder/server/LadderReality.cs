using System.Text.Json.Nodes;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 仅向导入端返回固定的 REALITY 参数诊断
/// </summary>
/// <param name="reason">不含节点凭据的错误原因</param>
public sealed class LadderRealityException(string reason) : ArgumentException(reason);

/// <summary>
/// 在草稿预检与特权端分别验证 REALITY 参数, 仅将受支持的字段交给内核
/// </summary>
internal static class LadderReality
{
    /// <summary>
    /// 校验并规范化内核所需的 Base64URL 公钥
    /// </summary>
    /// <param name="value">订阅给出的公钥</param>
    /// <returns>不带填充位的 URL 安全编码</returns>
    private static string PublicKey(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            throw new LadderRealityException("Reality 缺少公钥 pbk");
        }

        Span<byte> bytes = stackalloc byte[32];
        if (value.Length is not (43 or 44) || value.Any(char.IsWhiteSpace) ||
            !Convert.TryFromBase64String(value.Replace('-', '+').Replace('_', '/').PadRight(44, '='),
                bytes, out var size) || size != 32 || !bytes.ContainsAnyExcept((byte)0))
        {
            throw new LadderRealityException("Reality 公钥格式无效");
        }

        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>
    /// 构造 VLESS 的受限 TLS 配置, 保留 Short ID 的前导零
    /// </summary>
    /// <param name="node">已归一化的代理节点</param>
    /// <param name="proxy">仅在服务器内部使用的内核出站配置</param>
    internal static void Configure(LadderNode node, JsonObject proxy)
    {
        var options = node.Options;
        if (node.Protocol != "vless" || !bool.TryParse(options.GetValueOrDefault("tls"), out var tls) || !tls)
        {
            throw new LadderRealityException("Reality 需要启用 TLS 的 VLESS 节点");
        }

        var key = PublicKey(options.GetValueOrDefault("reality-public-key"));
        var shortId = options.GetValueOrDefault("reality-short-id", "");
        if (shortId.Length > 16 || shortId.Length % 2 != 0 || !shortId.All(char.IsAsciiHexDigit))
        {
            throw new LadderRealityException("Reality Short ID 应为空或最多 16 位的偶数长度十六进制文本");
        }

        if (!Guid.TryParse(options.GetValueOrDefault("uuid"), out var uuid) || uuid == Guid.Empty)
        {
            throw new LadderRealityException("Reality 的 VLESS UUID 无效");
        }

        var network = options.GetValueOrDefault("network", "tcp");
        var flow = options.GetValueOrDefault("flow", "");
        if (network is not ("tcp" or "grpc") || flow != "" && (flow != "xtls-rprx-vision" || network != "tcp"))
        {
            throw new LadderRealityException("Reality 支持 TCP 和 gRPC, Vision 仅支持 TCP");
        }

        var serverName = options.GetValueOrDefault("servername", node.Server);
        if (Uri.CheckHostName(serverName) != UriHostNameType.Dns)
        {
            throw new LadderRealityException("Reality 需要有效的 SNI 域名");
        }

        var fingerprint = options.GetValueOrDefault("client-fingerprint", "chrome").ToLowerInvariant();
        if (fingerprint is not ("chrome" or "firefox" or "safari" or "ios" or "android" or "edge" or "360"
            or "qq" or "random"))
        {
            throw new LadderRealityException("Reality 客户端指纹不受支持");
        }

        var reality = new JsonObject { ["public-key"] = key, ["short-id"] = shortId };
        if (options.TryGetValue("reality-support-x25519mlkem768", out var hybrid))
        {
            if (!bool.TryParse(hybrid, out var enabled))
            {
                throw new LadderRealityException("Reality 的 support-x25519mlkem768 应为 true 或 false");
            }

            reality["support-x25519mlkem768"] = enabled;
        }

        if (options.TryGetValue("alpn", out var alpn))
        {
            var protocols = alpn.Split(',', StringSplitOptions.TrimEntries);
            if (protocols.Length > 16 || protocols.Any(x => x.Length is 0 or > 255 || x.Any(char.IsControl)))
            {
                throw new LadderRealityException("Reality ALPN 列表格式无效");
            }

            proxy["alpn"] = new JsonArray(protocols.Select(x => (JsonNode?)x).ToArray());
        }

        proxy["servername"] = serverName;
        proxy["client-fingerprint"] = fingerprint;
        proxy["reality-opts"] = reality;
    }
}
