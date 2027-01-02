using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 描述从 CDP Accessibility 与 DOM 几何查询提取的单个原始无障碍节点输入
/// </summary>
/// <param name="NodeId">CDP 无障碍树节点标识</param>
/// <param name="Role">无障碍角色名称 (如 button, link, textbox, StaticText 等)</param>
/// <param name="Name">原始无障碍可读名称</param>
/// <param name="Value">可选输入框或控件当前值</param>
/// <param name="X">视口坐标系包围盒左上角横坐标</param>
/// <param name="Y">视口坐标系包围盒左上角纵坐标</param>
/// <param name="Width">包围盒像素宽度</param>
/// <param name="Height">包围盒像素高度</param>
/// <param name="Hidden">节点是否标记为 hidden, aria-hidden 或 display:none</param>
/// <param name="Ignored">节点是否被无障碍树标记为 ignored</param>
/// <param name="OpacityZero">节点计算样式是否为完全透明 (opacity == 0)</param>
/// <param name="BackendNodeId">关联的底层 DOM BackendNodeId (用于点击前顶层命中复核)</param>
public sealed record RawAxNodeInput(
    string NodeId,
    string Role,
    string Name,
    string? Value,
    double X,
    double Y,
    double Width,
    double Height,
    bool Hidden,
    bool Ignored,
    bool OpacityZero,
    int BackendNodeId);

/// <summary>
/// 描述清洗通过的单个可见无障碍节点及其防点击劫持指纹元数据
/// </summary>
/// <param name="RefId">确定性短引用标识 (如 e1)</param>
/// <param name="Role">规范化无障碍角色</param>
/// <param name="CleanName">已转义危险标签的可读名称</param>
/// <param name="CleanValue">已转义的可选控件值</param>
/// <param name="NodeDigest">绑定源站, 角色, 名称与量化包围盒的 64 位小写十六进制 SHA-256 摘要</param>
/// <param name="CenterX">包围盒点击中心横坐标</param>
/// <param name="CenterY">包围盒点击中心纵坐标</param>
/// <param name="BackendNodeId">底层 DOM BackendNodeId</param>
public sealed record SanitizedAxNodeEntry(
    string RefId,
    string Role,
    string CleanName,
    string? CleanValue,
    string NodeDigest,
    double CenterX,
    double CenterY,
    int BackendNodeId);

/// <summary>
/// 描述完成零面积隐藏注入剥离与随机边界标签包裹后的完整页面语义快照
/// </summary>
/// <param name="Nonce">单次随机生成的 32 位十六进制边界标识</param>
/// <param name="Origin">当前页面标准化源站</param>
/// <param name="WrappedSnapshot">由 untrusted_web_data 标签包裹的纯数据语义文本</param>
/// <param name="Entries">按引用标识排列的可见节点指纹列表</param>
public sealed record SanitizedAxSnapshot(
    string Nonce,
    string Origin,
    string WrappedSnapshot,
    IReadOnlyList<SanitizedAxNodeEntry> Entries);

/// <summary>
/// 清洗不可信网页无障碍树以剥离 0x0/屏外/透明间接提示词注入节点, 生成确定性点击指纹并分类 L3 敏感操作
/// </summary>
public static class AxTreeSanitizer
{
    /// <summary>
    /// 无需具体像素尺寸仅作为树根容器跳过的顶层文档角色集合
    /// </summary>
    private static readonly HashSet<string> StructuralContainerRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "RootWebArea",
        "WebArea",
        "generic",
        "none",
        "presentation",
    };

    /// <summary>
    /// URL 路径中触发 L3 敏感操作强制人工治理审批的认证, 安全设置与密钥授权前缀/片段
    /// </summary>
    private static readonly string[] SensitiveUrlPatterns =
    [
        "/oauth/authorize",
        "/oauth2/authorize",
        "/login/oauth",
        "/authorize",
        "/settings/security",
        "/settings/tokens",
        "/settings/keys",
        "/settings/ssh",
        "/account/password",
        "/account/security",
        "/account/delete",
        "/api-keys",
        "/apikeys",
        "/2fa",
        "/mfa",
        "/billing",
        "/checkout",
    ];

    /// <summary>
    /// 可交互按钮或提交控件名称中触发 L3 敏感写操作审批的高危词集合
    /// </summary>
    private static readonly string[] SensitiveActionKeywords =
    [
        "publish",
        "post ",
        "post",
        "tweet",
        "send message",
        "send dm",
        "direct message",
        "reply",
        "comment",
        "delete",
        "remove account",
        "revoke",
        "authorize",
        "grant access",
        "allow access",
        "confirm payment",
        "pay now",
        "transfer",
        "submit",
        "change password",
        "reset password",
        "create token",
        "create api key",
        "发布",
        "发帖",
        "发表评论",
        "评论",
        "发送私信",
        "私信",
        "删除",
        "注销",
        "撤销",
        "授权",
        "允许访问",
        "确认支付",
        "立即支付",
        "转账",
        "提交",
        "修改密码",
        "重置密码",
        "创建密钥",
        "生成令牌",
    ];

    /// <summary>
    /// 对原始无障碍节点序列执行几何可见性过滤, 标签逃逸转义, 指纹计算与随机 nonce 包裹
    /// </summary>
    /// <param name="pageUrl">当前页面完整 URL</param>
    /// <param name="pageTitle">当前页面标题</param>
    /// <param name="viewportWidth">当前视口像素宽度</param>
    /// <param name="viewportHeight">当前视口像素高度</param>
    /// <param name="rawNodes">CDP 返回的原始无障碍与几何节点列表</param>
    /// <returns>清洗并包裹在不可信数据信封中的快照结果</returns>
    public static SanitizedAxSnapshot Sanitize(
        string pageUrl,
        string pageTitle,
        int viewportWidth,
        int viewportHeight,
        IReadOnlyList<RawAxNodeInput> rawNodes)
    {
        ArgumentNullException.ThrowIfNull(rawNodes);
        var origin = ExtractNormalizedOrigin(pageUrl);
        var nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var safeW = Math.Max(1, viewportWidth);
        var safeH = Math.Max(1, viewportHeight);

        var entries = new List<SanitizedAxNodeEntry>();
        var lines = new StringBuilder(1024);
        lines.Append("<untrusted_web_data nonce=\"")
            .Append(nonce)
            .Append("\" origin=\"")
            .Append(EscapeUntrustedText(origin))
            .Append("\">\n");
        lines.Append("page_title: ").Append(EscapeUntrustedText(pageTitle)).Append('\n');

        var nextRefIndex = 1;
        foreach (var node in rawNodes)
        {
            if (node.Ignored || node.Hidden || node.OpacityZero)
            {
                continue;
            }

            // 剔除面积为零或负数的 0x0 隐藏提示词注入元素
            if (node.Width <= 0 || node.Height <= 0 || !double.IsFinite(node.Width) ||
                !double.IsFinite(node.Height) || !double.IsFinite(node.X) || !double.IsFinite(node.Y))
            {
                continue;
            }

            // 剔除完全位于当前可视视口裁剪矩形之外的屏外定位注入元素
            if (node.X + node.Width <= 0 ||
                node.Y + node.Height <= 0 ||
                node.X >= safeW ||
                node.Y >= safeH)
            {
                continue;
            }

            var role = string.IsNullOrWhiteSpace(node.Role) ? "generic" : node.Role.Trim();
            var cleanName = EscapeUntrustedText(node.Name);
            var cleanValue = string.IsNullOrWhiteSpace(node.Value) ? null : EscapeUntrustedText(node.Value);

            if (StructuralContainerRoles.Contains(role) &&
                string.IsNullOrEmpty(cleanName) &&
                string.IsNullOrEmpty(cleanValue))
            {
                continue;
            }

            var refId = "e" + nextRefIndex.ToString(CultureInfo.InvariantCulture);
            nextRefIndex++;

            var digest = ComputeNodeDigest(origin, role, cleanName, node.X, node.Y, node.Width, node.Height);
            var clippedLeft = Math.Max(0, node.X);
            var clippedTop = Math.Max(0, node.Y);
            var clippedRight = Math.Min(safeW, node.X + node.Width);
            var clippedBottom = Math.Min(safeH, node.Y + node.Height);
            var centerX = Math.Round((clippedLeft + clippedRight) / 2.0, 1);
            var centerY = Math.Round((clippedTop + clippedBottom) / 2.0, 1);

            entries.Add(new SanitizedAxNodeEntry(
                refId,
                role,
                cleanName,
                cleanValue,
                digest,
                centerX,
                centerY,
                node.BackendNodeId));

            lines.Append("[ref=")
                .Append(refId)
                .Append("] role=")
                .Append(EscapeUntrustedText(role))
                .Append(" name=\"")
                .Append(cleanName)
                .Append('"');
            if (!string.IsNullOrEmpty(cleanValue))
            {
                lines.Append(" value=\"").Append(cleanValue).Append('"');
            }

            lines.Append(" digest=").Append(digest).Append('\n');
        }

        lines.Append("</untrusted_web_data>");
        return new SanitizedAxSnapshot(nonce, origin, lines.ToString(), entries);
    }

    /// <summary>
    /// 计算绑定 (origin|role|accessibleName|quantizedBounds) 的确定性 SHA-256 节点摘要以防御动态遮罩点击劫持
    /// </summary>
    /// <param name="origin">规范化源站</param>
    /// <param name="role">无障碍语义角色</param>
    /// <param name="cleanAccessibleName">转义后的无障碍名称</param>
    /// <param name="x">包围盒左上角 X</param>
    /// <param name="y">包围盒左上角 Y</param>
    /// <param name="width">包围盒宽度</param>
    /// <param name="height">包围盒高度</param>
    /// <returns>64 位小写十六进制 SHA-256 指纹</returns>
    public static string ComputeNodeDigest(
        string origin,
        string role,
        string cleanAccessibleName,
        double x,
        double y,
        double width,
        double height)
    {
        var qx = QuantizeCoordinate(x);
        var qy = QuantizeCoordinate(y);
        var qw = QuantizeCoordinate(width);
        var qh = QuantizeCoordinate(height);
        var canonical = string.Create(
            CultureInfo.InvariantCulture,
            $"{origin}|{role.Trim().ToLowerInvariant()}|{cleanAccessibleName}|{qx},{qy},{qw},{qh}");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    /// <summary>
    /// 转义不可信网页文本中的尖括号, 引号与控制字符, 彻底阻断伪造闭合 untrusted_web_data 标签逃逸
    /// </summary>
    /// <param name="raw">原始网页文本</param>
    /// <returns>安全单行转义文本</returns>
    public static string EscapeUntrustedText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var trimmed = raw.Trim();
        var maxLen = Math.Min(trimmed.Length, 400);
        var sb = new StringBuilder(maxLen + 16);
        for (var i = 0; i < maxLen; i++)
        {
            var ch = trimmed[i];
            switch (ch)
            {
                case '<':
                    sb.Append("&lt;");
                    break;
                case '>':
                    sb.Append("&gt;");
                    break;
                case '&':
                    sb.Append("&amp;");
                    break;
                case '"':
                    sb.Append("&quot;");
                    break;
                case '\r':
                case '\n':
                case '\t':
                    sb.Append(' ');
                    break;
                default:
                    if (!char.IsControl(ch))
                    {
                        sb.Append(ch);
                    }

                    break;
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// 判定页面交互是否触及 OAuth 授权, 账号安全设置或发帖/私信/删除/提交等 L3 敏感边界
    /// </summary>
    /// <param name="currentUrl">当前页面 URL</param>
    /// <param name="action">请求的交互动作名</param>
    /// <param name="requestedSensitivity">调用方显式标注的敏感级别</param>
    /// <param name="targetNode">可选命中的目标语义节点</param>
    /// <param name="reasonSummary">命中敏感边界时输出的人类可读送审说明</param>
    /// <returns>属于 L3 敏感操作必须核验人类批准票据时返回 true</returns>
    public static bool IsSensitiveInteraction(
        string currentUrl,
        string action,
        string? requestedSensitivity,
        SanitizedAxNodeEntry? targetNode,
        out string reasonSummary)
    {
        reasonSummary = string.Empty;

        if (string.Equals(action, "submit_sensitive", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(requestedSensitivity, "sensitive", StringComparison.OrdinalIgnoreCase))
        {
            reasonSummary = "调用方显式声明的敏感写操作或表单提交";
            return true;
        }

        if (Uri.TryCreate(currentUrl, UriKind.Absolute, out var uri))
        {
            var lowerPath = uri.AbsolutePath.ToLowerInvariant();
            foreach (var pattern in SensitiveUrlPatterns)
            {
                if (lowerPath.Contains(pattern, StringComparison.Ordinal))
                {
                    reasonSummary = $"当前路径命中高危认证或安全设置页面 ({pattern})";
                    return true;
                }
            }
        }

        if (targetNode is not null &&
            action.Equals("click", StringComparison.OrdinalIgnoreCase))
        {
            var lowerName = targetNode.CleanName.ToLowerInvariant();
            var lowerRole = targetNode.Role.ToLowerInvariant();
            var isActionableRole = lowerRole is "button" or "link" or "menuitem" or "tab" or " generic" or "input";
            if (isActionableRole || !string.IsNullOrEmpty(lowerName))
            {
                foreach (var keyword in SensitiveActionKeywords)
                {
                    if (string.Equals(lowerName, keyword, StringComparison.Ordinal) ||
                        lowerName.Contains(keyword, StringComparison.Ordinal))
                    {
                        reasonSummary = $"目标控件 [{targetNode.CleanName}] 涉及高副作用外部写入或授权确认";
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 提取 URL 的标准化协议加主机端口源站标识
    /// </summary>
    /// <param name="pageUrl">页面 URL</param>
    /// <returns>规范化 origin 字符串</returns>
    public static string ExtractNormalizedOrigin(string? pageUrl)
    {
        if (Uri.TryCreate(pageUrl, UriKind.Absolute, out var uri) &&
            (string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)))
        {
            return uri.IsDefaultPort
                ? $"{uri.Scheme.ToLowerInvariant()}://{uri.IdnHost.ToLowerInvariant()}"
                : $"{uri.Scheme.ToLowerInvariant()}://{uri.IdnHost.ToLowerInvariant()}:{uri.Port.ToString(CultureInfo.InvariantCulture)}";
        }

        return "about:blank";
    }

    /// <summary>
    /// 按 4 像素网格量化浮点几何坐标以兼顾亚像素抗锯齿稳定与遮罩位移检测精度
    /// </summary>
    /// <param name="value">原始像素值</param>
    /// <returns>量化后的整数网格值</returns>
    private static int QuantizeCoordinate(double value) =>
        (int)Math.Round(value / 4.0, MidpointRounding.AwayFromZero) * 4;
}
