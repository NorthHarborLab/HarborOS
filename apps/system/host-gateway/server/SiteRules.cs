using System.Net;

namespace MistyBerry.Gateway.Server;

/// <summary>
/// 统一校验桌面站点与兼容路由中的代理参数
/// </summary>
internal static class SiteRules
{
    /// <summary>
    /// 生成旧版路由摘要
    /// </summary>
    /// <param name="site">完整站点</param>
    /// <returns>路由摘要</returns>
    internal static GatewayRoute ToRoute(Site site) => new(site.Name, site.Domain, site.UpstreamUrl,
        site.Routes?.FirstOrDefault()?.PathPrefix ?? "/",
        !site.EnableTls ? "none" : site.CertificateId == null ? "auto" : "custom",
        site.CertificateId, site.PreserveHostHeader, site.EnableWebSocket, site.Enabled, site.Id,
        site.Version, site.LastHealthStatus, site.LastCheckedAtMs, site.UpdatedAtMs, site.ListenPort);

    /// <summary>
    /// 将路由变更叠加到已有站点并保留高级设置
    /// </summary>
    /// <param name="route">路由输入</param>
    /// <param name="current">已保存的配置</param>
    /// <returns>待校验的站点</returns>
    internal static Site FromRoute(GatewayRoute route, Site? current)
    {
        if (route.TlsMode is not ("auto" or "custom" or "none"))
        {
            throw GatewayError.Invalid();
        }
        var tls = route.TlsMode != "none";
        var port = route.ListenPort ?? (current != null && current.EnableTls == tls ? current.ListenPort : tls ? 443 : 80);
        var site = current ?? new Site(route.Name, route.Domain, port, route.UpstreamUrl);
        var paths = site.Routes?.ToList() ?? [];
        var prefix = string.IsNullOrWhiteSpace(route.PathPrefix) ? "/" : route.PathPrefix;
        if (paths.Count == 0 && (current == null || prefix != "/"))
        {
            paths.Add(new ProxyRoute(prefix, [route.UpstreamUrl], EnableWebSocket: route.WebsocketEnabled));
        }
        else if (paths.Count > 0)
        {
            paths[0] = paths[0] with
            {
                PathPrefix = prefix,
                Upstreams = paths[0].Upstreams.Select(u => u == site.UpstreamUrl ? route.UpstreamUrl : u).ToArray(),
                EnableWebSocket = route.WebsocketEnabled
            };
        }
        return site with
        {
            Name = route.Name, Domain = route.Domain, ListenPort = port, UpstreamUrl = route.UpstreamUrl,
            EnableTls = tls, CertificateId = route.TlsMode == "custom" ? route.CertSecretRef : null,
            PreserveHostHeader = route.PreserveHost, EnableWebSocket = route.WebsocketEnabled,
            Enabled = route.Enabled, Routes = paths.ToArray(), Version = route.Version ?? site.Version,
            RoutesOnly = current?.RoutesOnly ?? true
        };
    }

    /// <summary>
    /// 校验域名标签与可选的首级通配符
    /// </summary>
    /// <param name="raw">原始域名</param>
    /// <returns>小写域名</returns>
    internal static string Domain(string raw)
    {
        var value = raw?.Trim().ToLowerInvariant() ?? "";
        var wildcard = value.StartsWith("*.", StringComparison.Ordinal);
        var labels = (wildcard ? value[2..] : value).Split('.');
        if (value.Length > 253 || wildcard && labels.Length < 2 ||
            labels.Any(s => s.Length is 0 or > 63 || s[0] == '-' || s[^1] == '-' ||
                s.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')))
        {
            throw GatewayError.Invalid();
        }
        return value;
    }

    /// <summary>
    /// 限制源站为无凭据和路径的网络地址
    /// </summary>
    /// <param name="raw">源站地址</param>
    /// <returns>规范化源站</returns>
    private static string Origin(string raw)
    {
        if (!Uri.TryCreate(raw?.Trim(), UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https") ||
            url.Port < 1 || url.UserInfo != "" || url.PathAndQuery != "/" || url.Fragment != "" ||
            url.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6) ||
            url.OriginalString.Any(c => !char.IsAsciiLetterOrDigit(c) && !".-:/[]".Contains(c)))
        {
            throw GatewayError.Invalid();
        }
        return url.GetLeftPart(UriPartial.Authority);
    }

    /// <summary>
    /// 校验代理请求与响应头以阻止配置指令注入
    /// </summary>
    /// <param name="headers">原始标头</param>
    /// <returns>安全的标头列表</returns>
    private static HeaderRule[] Headers(HeaderRule[]? headers)
    {
        foreach (var h in headers ?? [])
        {
            if (h == null || !Token(h.Name) || h.Name.ToLowerInvariant() is "connection" or "keep-alive" or
                "proxy-authenticate" or "proxy-authorization" or "te" or "trailer" or "transfer-encoding" or
                "upgrade" or "content-length" or "host" || string.IsNullOrWhiteSpace(h.Value) ||
                h.Value.Any(c => char.IsControl(c) || "\"';{}$\u0060\\".Contains(c)))
            {
                throw GatewayError.Invalid();
            }
        }
        return headers ?? [];
    }

    /// <summary>
    /// 判断方法或标头名称是否有效
    /// </summary>
    /// <param name="value">待验证名称</param>
    /// <returns>是否有效</returns>
    private static bool Token(string value) =>
        !string.IsNullOrEmpty(value) && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    /// <summary>
    /// 将单个地址或网段转换为标准格式
    /// </summary>
    /// <param name="value">原始地址</param>
    /// <returns>地址或网段</returns>
    private static string Network(string value)
    {
        if (IPAddress.TryParse(value, out var address))
        {
            return address.ToString();
        }
        return System.Net.IPNetwork.TryParse(value, out var network) ? network.ToString() : throw GatewayError.Invalid();
    }

    /// <summary>
    /// 规范化路径前缀与上游集合
    /// </summary>
    /// <param name="route">用户子路由</param>
    /// <returns>可渲染子路由</returns>
    private static ProxyRoute PathRule(ProxyRoute route)
    {
        var prefix = route?.PathPrefix?.Trim();
        if (route == null || string.IsNullOrEmpty(prefix) || !prefix.StartsWith('/') || prefix.Contains("..") ||
            prefix.Contains("//") || prefix.Any(c => !char.IsAsciiLetterOrDigit(c) && !"/-._~".Contains(c)) ||
            route.Upstreams is not { Length: > 0 })
        {
            throw GatewayError.Invalid();
        }
        return route with
        {
            PathPrefix = prefix == "/" ? "/" : prefix.TrimEnd('/'),
            Upstreams = route.Upstreams.Select(Origin).Distinct().ToArray()
        };
    }

    /// <summary>
    /// 校验站点参数并由服务端分配标识和版本
    /// </summary>
    /// <param name="input">用户输入</param>
    /// <param name="current">更新前状态</param>
    /// <returns>规范化站点</returns>
    internal static Site Normalize(Site input, Site? current)
    {
        if (input.ListenPort is 8080 or 8081 or 8082)
        {
            throw new GatewayError(400, "gateway_reserved_port", "监听端口已由宿主保留", "Reserved MistyBerry port");
        }
        var cors = input.Cors ?? new CorsPolicy();
        var routes = (input.Routes ?? []).Select(PathRule).ToArray();
        if (string.IsNullOrWhiteSpace(input.Name) || input.ListenPort is < 1 or > 65535 ||
            input.MaxBodySizeMb is < 0 or > 65536 || input.ConnectTimeoutSeconds is < 1 or > 300 ||
            input.ReadWriteTimeoutSeconds is < 1 or > 3600 || input.ForceHttps && input.EnableTls && input.ListenPort == 80 ||
            input.LoadBalancingPolicy is not ("round_robin" or "least_conn" or "ip_hash") ||
            routes.DistinctBy(r => r.PathPrefix).Count() != routes.Length ||
            (cors.AllowMethods ?? []).Concat(cors.AllowHeaders ?? []).Any(s => s != "*" && !Token(s)))
        {
            throw GatewayError.Invalid();
        }
        var origins = (cors.AllowOrigins ?? []).Select(s => s == "*" ? "*" : Origin(s)).Distinct().ToArray();
        if (cors.Enabled && cors.AllowCredentials && origins.Contains("*"))
        {
            throw GatewayError.Invalid();
        }
        var domain = Domain(input.Domain);
        var upstream = Origin(input.UpstreamUrl);
        var now = DateTimeOffset.UtcNow;
        return input with
        {
            Id = current?.Id ?? Guid.NewGuid().ToString("N"), Name = input.Name.Trim(), Domain = domain,
            DomainAliases = (input.DomainAliases ?? []).Select(Domain).Except([domain]).ToArray(),
            UpstreamUrl = upstream, ExtraUpstreams = (input.ExtraUpstreams ?? []).Select(Origin).Except([upstream]).ToArray(),
            CertificateId = input.EnableTls && !string.IsNullOrWhiteSpace(input.CertificateId) ? input.CertificateId : null,
            ForceHttps = input.EnableTls && input.ForceHttps, EnableHsts = input.EnableTls && input.EnableHsts,
            EnableHttp3 = input.EnableTls && input.EnableHttp3, Routes = routes,
            RoutesOnly = routes.Length > 0 && (current?.RoutesOnly ?? input.RoutesOnly),
            AllowCidrs = (input.AllowCidrs ?? []).Select(Network).Distinct().ToArray(),
            DenyCidrs = (input.DenyCidrs ?? []).Select(Network).Distinct().ToArray(),
            RequestHeaders = Headers(input.RequestHeaders), ResponseHeaders = Headers(input.ResponseHeaders),
            Cors = cors with { AllowOrigins = origins, AllowMethods = cors.AllowMethods ?? [], AllowHeaders = cors.AllowHeaders ?? [] },
            Version = (current?.Version ?? 0) + 1, UpdatedAtMs = now.ToUnixTimeMilliseconds(), UpdatedAt = now,
            LastHealthStatus = current?.UpstreamUrl == upstream ? current.LastHealthStatus : null,
            LastCheckedAtMs = current?.UpstreamUrl == upstream ? current.LastCheckedAtMs : null
        };
    }

    /// <summary>
    /// 检测主域名, 别名和跳转端口上的协议冲突
    /// </summary>
    /// <param name="site">待写入站点</param>
    /// <param name="other">已保存站点</param>
    internal static void CheckConflict(Site site, Site other)
    {
        if (site.ListenPort != other.ListenPort && !(site.ForceHttps && other.ListenPort == 80) &&
            !(other.ForceHttps && site.ListenPort == 80) && !(site.ForceHttps && other.ForceHttps))
        {
            return;
        }
        if (site.ListenPort == other.ListenPort && site.EnableTls != other.EnableTls ||
            site.ForceHttps && other.ListenPort == 80 && other.EnableTls ||
            other.ForceHttps && site.ListenPort == 80 && site.EnableTls)
        {
            throw new GatewayError(409, "gateway_port_protocol_conflict", "同一端口不能混用协议", "Conflicting listener protocols");
        }
        if (site.DomainAliases!.Append(site.Domain).Intersect(other.DomainAliases!.Append(other.Domain)).Any())
        {
            throw new GatewayError(409, "gateway_site_exists", "域名或别名与端口已占用", "Domain or alias already in use on this port");
        }
    }
}
