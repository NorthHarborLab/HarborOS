namespace MistyBerry.Ladder.Server;

/// <summary>
/// 列出宿主管理员安装的受控内核, 只允许策略传入标识
/// </summary>
/// <param name="Id">内核注册标识</param>
/// <param name="Installed">适配器和对应程序是否就绪</param>
/// <param name="Active">是否为当前服务使用的内核</param>
public sealed record LadderEngine(string Id, bool Installed, bool Active)
{
    /// <summary>
    /// 管理员维护的注册目录
    /// </summary>
    private const string Registry = "/usr/local/libexec/mistyberry-ladder-engines";

    /// <summary>
    /// 限制路径段为小写 ASCII 标识
    /// </summary>
    /// <param name="id">草稿的内核标识</param>
    /// <returns>已验证的标识</returns>
    internal static string Identifier(string id)
    {
        if (id is not { Length: > 0 and <= 32 } || !char.IsAsciiLetterLower(id[0]) ||
            id.Any(c => !char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c) && c != '-'))
        {
            throw new ArgumentException("无效的内核标识");
        }

        return id;
    }

    /// <summary>
    /// 从独立进程的运行目录读取实际使用的内核
    /// </summary>
    /// <returns>兼容旧服务的内核标识</returns>
    internal static string Current()
    {
        try
        {
            return Identifier(File.ReadAllText("/run/mistyberry-ladder/engine").Trim());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return "mihomo";
        }
    }

    /// <summary>
    /// 枚举内置内核与固定目录下的扩展
    /// </summary>
    /// <returns>可供设置页选择的内核清单</returns>
    internal static LadderEngine[] List()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal) { "mihomo", "sing-box", "xray" };
        if (Directory.Exists(Registry))
        {
            foreach (var dir in Directory.EnumerateDirectories(Registry).Take(64))
            {
                try
                {
                    ids.Add(Identifier(Path.GetFileName(dir)));
                }
                catch (ArgumentException)
                {
                    continue;
                }
            }
        }

        var current = File.Exists("/run/mistyberry-ladder/control.sock") ? Current() : "";
        return ids.Select(id => new LadderEngine(id, id == "mihomo"
            ? File.Exists("/opt/mistyberry/ladder/mihomo")
            : File.Exists($"{Registry}/{id}/adapter") &&
              (id is not ("sing-box" or "xray") || File.Exists("/usr/local/bin/" + id)), id == current)).ToArray();
    }

    /// <summary>
    /// 发布前检查安装状态及内置适配器已支持的入口能力
    /// </summary>
    /// <param name="policy">待发布配置</param>
    internal static void Require(LadderPolicy policy)
    {
        var id = Identifier(policy.Engine);
        if (!List().Any(x => x.Id == id && x.Installed))
        {
            throw new LadderException(409, "engine_missing", "该内核或适配器尚未安装");
        }

        if (id is "sing-box" or "xray" && (policy.Settings.Tun || !string.IsNullOrEmpty(policy.Settings.LanCidr) ||
            policy.Rules.Where(x => x.Enabled).SelectMany(x => x.Conditions)
                .Any(x => x.Kind is "GEOSITE" or "GEOIP" or "RULE-SET") ||
            policy.DnsPolicy?.Rules.Length > 0))
        {
            throw new LadderException(409, "engine_unsupported", "该适配器不支持透明代理、局域网共享、地理分流或域名解析规则");
        }
    }
}
