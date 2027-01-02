using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 仅向明确授权的公网来源读取一次有界响应, 不跟随跳转或解析页面脚本
/// </summary>
internal static class ScoutReader
{
    /// <summary>
    /// 单次读取上限, 不启用自动解压
    /// </summary>
    private const int MaxBytes = 256 * 1024;

    /// <summary>
    /// 统一拒绝无效的授权范围和不支持的操作
    /// </summary>
    /// <returns>本地化的输入错误</returns>
    internal static BrowserApiException Invalid() =>
        new(400, "scout_invalid", "请检查来源、限额或分享内容", "Check the source, limits or shared content");

    /// <summary>
    /// 只接受无需登录凭据的标准端口公开地址, 公网地址另在实际连接时核对
    /// </summary>
    /// <param name="url">用户提供的目标</param>
    /// <returns>规范化的完整地址</returns>
    internal static Uri Validate(string? url)
    {
        if (url is null || url.Length > 1024 || url.Any(char.IsControl) || url.Contains('\\') ||
            !IpSecurityGuard.TryValidateHttpUrl(url, out var uri) || uri.Scheme != "https" || uri.Port != 443 ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.HostNameType != UriHostNameType.Dns ||
            !uri.IdnHost.Contains('.') || uri.IdnHost.EndsWith('.') || uri.IdnHost.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
            uri.IdnHost.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
        {
            throw Invalid();
        }
        return uri;
    }

    /// <summary>
    /// 检查全部解析结果并锁定地址, 不复用内网授权, 代理或浏览器凭据
    /// </summary>
    /// <param name="connector">负责一次解析和按指定地址建连的传输实现</param>
    /// <param name="host">已核对的来源域名</param>
    /// <param name="ct">取消信号</param>
    /// <returns>供标准传输层安全协议执行主机名校验的连接</returns>
    internal static async ValueTask<Stream> ConnectAsync(IEgressUpstreamConnector connector, string host, CancellationToken ct)
    {
        var addresses = await connector.ResolveHostOnceAsync(host, ct);
        if (addresses.Count == 0 || addresses.Any(ip => !IpSecurityGuard.EvaluateEndpoint(ip, 443).Allowed))
        {
            throw new IOException("来源没有通过公网地址检查");
        }
        return await connector.ConnectValidatedAsync(addresses[0], 443, null, ct);
    }

    /// <summary>
    /// 每次访问新建无状态传输, 包括再次核对指向的实际主机
    /// </summary>
    /// <param name="uri">授权目标</param>
    /// <returns>无状态传输处理器</returns>
    private static SocketsHttpHandler CreateTransport(Uri uri) => new()
    {
        UseCookies = false,
        AllowAutoRedirect = false,
        UseProxy = false,
        MaxResponseHeadersLength = 16,
        ConnectCallback = (context, token) =>
            context.DnsEndPoint.Port == 443 && context.DnsEndPoint.Host.Equals(uri.IdnHost, StringComparison.OrdinalIgnoreCase)
                ? ConnectAsync(new SocketEgressUpstreamConnector(), uri.IdnHost, token)
                : throw new IOException("来源已变更"),
    };

    /// <summary>
    /// 按确定的格式读取一次公开响应, 将错误转换为不含正文或地址的提示
    /// </summary>
    /// <param name="source">已经预扣额度的来源</param>
    /// <param name="clock">记录完成时间的系统时钟</param>
    /// <param name="testHandler">仅由测试宿主提供的离线传输</param>
    /// <param name="ct">受撤权, 到期和请求中断控制的取消信号</param>
    /// <returns>可与基准比对的证据</returns>
    internal static async Task<ScoutEvidence> ReadAsync(ScoutSource source, Func<long> clock,
        Func<HttpMessageHandler>? testHandler, CancellationToken ct)
    {
        var uri = Validate(source.Url);
        try
        {
            using var client = new HttpClient(testHandler?.Invoke() ?? CreateTransport(uri))
            {
                MaxResponseContentBufferSize = MaxBytes,
                Timeout = TimeSpan.FromSeconds(12),
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("MistyBerryScout/1.0");
            using var response = await client.GetAsync(uri, ct);
            if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentEncoding.Count != 0)
            {
                throw new InvalidDataException();
            }
            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            var type = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant();
            var text = source.Kind switch
            {
                "api" when type == "application/json" => ReadJson(bytes),
                "feed" when type is "application/rss+xml" or "application/atom+xml" or "application/xml" or "text/xml"
                    => ReadFeed(bytes),
                _ => throw new InvalidDataException(),
            };
            return Evidence(text, bytes, clock());
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or XmlException or
            JsonException or SocketException or ArgumentException or OperationCanceledException)
        {
            throw new BrowserApiException(502, "scout_unavailable", "未取得有效内容，请检查公开来源、响应格式和授权",
                "No valid content. Check the public source, response type and authorization");
        }
    }

    /// <summary>
    /// 只接受有界的结构化公开接口响应
    /// </summary>
    /// <param name="bytes">完整响应</param>
    /// <returns>保持原有字段顺序的非执行文本</returns>
    private static string ReadJson(byte[] bytes)
    {
        using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 24 });
        return document.RootElement.ValueKind is JsonValueKind.Object or JsonValueKind.Array
            ? document.RootElement.GetRawText()
            : throw new InvalidDataException();
    }

    /// <summary>
    /// 顺序读取订阅标题, 不处理外部实体, 附件或条目链接
    /// </summary>
    /// <param name="bytes">完整订阅响应</param>
    /// <returns>供人核对的纯文本标题列表</returns>
    private static string ReadFeed(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxBytes,
        });
        if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName is not ("rss" or "feed"))
        {
            throw new InvalidDataException();
        }
        var output = new StringBuilder();
        var titleDepth = -1;
        while (reader.Read())
        {
            if (reader.Depth > 24)
            {
                throw new InvalidDataException();
            }
            if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "title" && !reader.IsEmptyElement)
            {
                titleDepth = reader.Depth;
            }
            else if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == titleDepth)
            {
                output.AppendLine();
                titleDepth = -1;
            }
            else if (titleDepth >= 0 && reader.NodeType is XmlNodeType.Text or XmlNodeType.CDATA)
            {
                output.Append(reader.Value);
            }
        }
        return output.Length > 0 ? output.ToString() : throw new InvalidDataException();
    }

    /// <summary>
    /// 对原始内容取摘要并仅保留有限文字, 避免截断代理项
    /// </summary>
    /// <param name="text">抽取出的正文</param>
    /// <param name="bytes">用于计算摘要的完整内容</param>
    /// <param name="time">取证完成时间戳</param>
    /// <returns>可追溯的核对资料</returns>
    internal static ScoutEvidence Evidence(string text, byte[] bytes, long time)
    {
        text = text.Trim();
        if (text.Length == 0)
        {
            throw new InvalidDataException();
        }
        var excerpt = text.Length <= 4000 ? text : text[..(char.IsHighSurrogate(text[3999]) ? 3999 : 4000)] + "…";
        return new ScoutEvidence(time, Convert.ToHexStringLower(SHA256.HashData(bytes)), excerpt);
    }
}
