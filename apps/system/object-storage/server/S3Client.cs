using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using MistyBerry.AppSdk;

namespace MistyBerry.Storage.Server;

/// <summary>
/// 使用一次请求内借取的凭据签署远端对象操作
/// </summary>
internal sealed class S3Client
{
    /// <summary>
    /// 禁止自动跳转和共享会话信息
    /// </summary>
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(10)
    }) { Timeout = TimeSpan.FromMinutes(10) };

    /// <summary>
    /// 用于向上游发起请求的实际存储桶地址
    /// </summary>
    private readonly string address;

    /// <summary>
    /// 计算 S3 请求签名时使用的服务区域
    /// </summary>
    private readonly string region;

    /// <summary>
    /// 标识签名所用的 S3 访问密钥
    /// </summary>
    private readonly string access;

    /// <summary>
    /// 仅用于计算 S3 签名的敏感密钥, 禁止输出到日志
    /// </summary>
    private readonly string secret;

    /// <summary>
    /// 逻辑桶根前缀
    /// </summary>
    private readonly string prefix;

    /// <summary>
    /// 校验远端配置并推导桶地址
    /// </summary>
    /// <param name="provider">供应商配置</param>
    /// <returns>桶地址</returns>
    internal static string Endpoint(Provider provider)
    {
        var bucket = provider.Bucket;
        var region = provider.Region;
        if (string.IsNullOrWhiteSpace(bucket) || bucket is "." or ".." || bucket.Length > 100 ||
            bucket.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_')) ||
            string.IsNullOrWhiteSpace(region) || region.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
        {
            throw new ArgumentException();
        }
        var endpoint = provider.Endpoint?.Trim();
        if (string.IsNullOrEmpty(endpoint) && provider.Kind == "alibaba-oss")
        {
            endpoint = $"https://{(region.StartsWith("oss-", StringComparison.Ordinal) ? region : "oss-" + region)}.aliyuncs.com";
        }
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") ||
            uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "")
        {
            throw new ArgumentException();
        }
        if (provider.ForcePathStyle)
        {
            return uri.AbsoluteUri.TrimEnd('/') + "/" + bucket + "/";
        }
        return new UriBuilder(uri) { Host = bucket + "." + uri.Host }.Uri.AbsoluteUri.TrimEnd('/') + "/";
    }

    /// <summary>
    /// 绑定物理桶和逻辑前缀
    /// </summary>
    /// <param name="provider">存储配置</param>
    /// <param name="key">逻辑桶代码</param>
    /// <param name="accessId">访问键</param>
    /// <param name="signingSecret">私密签名值</param>
    private S3Client(Provider provider, string key, string accessId, string signingSecret)
    {
        address = Endpoint(provider);
        region = provider.Region!;
        access = accessId;
        secret = signingSecret;
        prefix = Paths.Join(provider.RootPath, key) + "/";
    }

    /// <summary>
    /// 按引用获取密钥, 原始字符串使用供应商代码作为访问键
    /// </summary>
    /// <param name="sdk">系统能力客户端</param>
    /// <param name="provider">存储配置</param>
    /// <param name="key">桶代码</param>
    /// <param name="ct">取消信号</param>
    /// <returns>短期签名客户端</returns>
    internal static async Task<S3Client> Open(IMistyBerryKernelSdkClient sdk, Provider provider, string key, CancellationToken ct)
    {
        var raw = (await sdk.GetSecretAsync(provider.SecretReference!, ct)).Plaintext;
        var access = provider.Key;
        string? secret = raw;
        if (raw.TrimStart().StartsWith('{'))
        {
            var credentials = JsonSerializer.Deserialize(raw, StorageJson.Default.Credentials);
            access = credentials?.AccessKeyId ?? credentials?.AccessKey;
            secret = credentials?.SecretAccessKey ?? credentials?.SecretKey;
        }
        if (string.IsNullOrWhiteSpace(access) || string.IsNullOrWhiteSpace(secret) ||
            access.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_')))
        {
            throw new StorageError(400, "invalid_credentials");
        }
        return new S3Client(provider, key, access, secret);
    }

    /// <summary>
    /// 对签名范围的单个分量计算摘要
    /// </summary>
    /// <param name="key">上一级密钥</param>
    /// <param name="value">当前分量</param>
    /// <returns>派生密钥</returns>
    private static byte[] Mac(byte[] key, string value) => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(value));

    /// <summary>
    /// 按实际发送的路径和排序查询串计算 AWS SigV4
    /// </summary>
    /// <param name="request">待签名请求</param>
    /// <param name="hash">请求体摘要</param>
    private void Sign(HttpRequestMessage request, string hash)
    {
        var uri = request.RequestUri!;
        var timestamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var date = timestamp[..8];
        var scope = $"{date}/{region}/s3/aws4_request";
        var names = "host;x-amz-content-sha256;x-amz-date";
        var headers = $"host:{uri.Authority}\nx-amz-content-sha256:{hash}\nx-amz-date:{timestamp}\n";
        var canonical = $"{request.Method.Method}\n{uri.AbsolutePath}\n{uri.Query.TrimStart('?')}\n{headers}\n{names}\n{hash}";
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        var key = Mac(Mac(Mac(Mac(Encoding.UTF8.GetBytes("AWS4" + secret), date), region), "s3"), "aws4_request");
        var signature = Convert.ToHexStringLower(Mac(key, $"AWS4-HMAC-SHA256\n{timestamp}\n{scope}\n{digest}"));
        request.Headers.Host = uri.Authority;
        request.Headers.Add("x-amz-date", timestamp);
        request.Headers.Add("x-amz-content-sha256", hash);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "AWS4-HMAC-SHA256", $"Credential={access}/{scope}, SignedHeaders={names}, Signature={signature}");
    }

    /// <summary>
    /// 发送签名请求, 失败时不透传远端敏感信息
    /// </summary>
    /// <param name="method">请求方法</param>
    /// <param name="path">相对路径或桶级空值</param>
    /// <param name="query">已排序查询串</param>
    /// <param name="data">可回绕内容</param>
    /// <param name="ct">取消信号</param>
    /// <returns>成功响应</returns>
    private async Task<HttpResponseMessage> Send(HttpMethod method, string? path, string query, Stream? data, CancellationToken ct)
    {
        var key = path == null ? "" : string.Join('/', (prefix + path).Split('/').Select(Uri.EscapeDataString));
        using (var request = new HttpRequestMessage(method, address + key + query))
        {
            var hash = data == null ? SHA256.HashData(Array.Empty<byte>()) : await SHA256.HashDataAsync(data, ct);
            if (data != null)
            {
                data.Position = 0;
                request.Content = new StreamContent(data);
            }
            Sign(request, Convert.ToHexStringLower(hash));
            var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                response.Dispose();
                throw status == 404 ? new StorageError(404, "remote_missing") : new StorageError(502, "remote_failed");
            }
            return response;
        }
    }

    /// <summary>
    /// 通过列举单条记录测试访问
    /// </summary>
    /// <param name="ct">取消信号</param>
    /// <returns>连通性任务</returns>
    internal async Task Test(CancellationToken ct)
    {
        using (var response = await Send(HttpMethod.Get, null, "?list-type=2&max-keys=1", null, ct))
        {
            await response.Content.CopyToAsync(Stream.Null, ct);
        }
    }

    /// <summary>
    /// 按分隔符列出一级对象与虚拟目录
    /// </summary>
    /// <param name="bucket">逻辑桶</param>
    /// <param name="parent">父路径</param>
    /// <param name="ct">取消信号</param>
    /// <returns>直接子项</returns>
    internal async Task<Entry[]> List(Bucket bucket, string parent, CancellationToken ct)
    {
        var directory = prefix + (parent.Length == 0 ? "" : parent + "/");
        var query = "delimiter=%2F&list-type=2&prefix=" + Uri.EscapeDataString(directory);
        var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        string? token = null;
        do
        {
            var next = token == null ? "" : "continuation-token=" + Uri.EscapeDataString(token) + "&";
            using (var response = await Send(HttpMethod.Get, null, "?" + next + query, null, ct))
            {
                using (var stream = await response.Content.ReadAsStreamAsync(ct))
                {
                    using (var reader = XmlReader.Create(stream, new XmlReaderSettings
                    {
                        Async = true, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 8388608
                    }))
                    {
                        var root = (await XDocument.LoadAsync(reader, LoadOptions.None, ct)).Root!;
                        var ns = root.Name.Namespace;
                        foreach (var node in root.Elements())
                        {
                            var folder = node.Name.LocalName == "CommonPrefixes";
                            if (!folder && node.Name.LocalName != "Contents")
                            {
                                continue;
                            }
                            var key = (string?)node.Element(ns + (folder ? "Prefix" : "Key"));
                            if (key == null || !key.StartsWith(directory, StringComparison.Ordinal) || key == directory)
                            {
                                continue;
                            }
                            var leaf = key[directory.Length..].TrimEnd('/');
                            folder |= key.EndsWith('/') || leaf.Contains('/');
                            var path = Paths.Join(parent, Paths.Leaf(leaf.Split('/')[0]));
                            var size = folder ? 0 : (long?)node.Element(ns + "Size") ?? 0;
                            if (size < 0)
                            {
                                throw new StorageError(502, "remote_failed");
                            }
                            var modified = (DateTimeOffset?)node.Element(ns + "LastModified") ?? DateTimeOffset.UnixEpoch;
                            var version = (string?)node.Element(ns + "ETag") ?? modified.UtcTicks.ToString();
                            entries[path] = new Entry(path, bucket.Id, bucket.Key, folder, size, modified, version);
                        }
                        var continuation = (string?)root.Element(ns + "NextContinuationToken");
                        if (continuation != null && continuation == token)
                        {
                            throw new StorageError(502, "remote_failed");
                        }
                        token = continuation;
                    }
                }
            }
        }
        while (!string.IsNullOrEmpty(token));
        return entries.Values.ToArray();
    }

    /// <summary>
    /// 上传文件或目录占位对象
    /// </summary>
    /// <param name="path">相对对象名</param>
    /// <param name="data">文件流</param>
    /// <param name="ct">取消信号</param>
    /// <returns>上传任务</returns>
    internal async Task Put(string path, Stream data, CancellationToken ct)
    {
        using (var response = await Send(HttpMethod.Put, path, "", data, ct))
        {
            await response.Content.CopyToAsync(Stream.Null, ct);
        }
    }

    /// <summary>
    /// 流式下载远端内容
    /// </summary>
    /// <param name="entry">对象快照</param>
    /// <param name="destination">目标流</param>
    /// <param name="ct">取消信号</param>
    /// <returns>下载任务</returns>
    internal async Task Read(Entry entry, Stream destination, CancellationToken ct)
    {
        using (var response = await Send(HttpMethod.Get, entry.Path, "", null, ct))
        {
            if ((response.Content.Headers.ContentLength is long length && length != entry.SizeBytes) ||
                (response.Headers.ETag != null && entry.Version.StartsWith('"') && response.Headers.ETag.Tag != entry.Version))
            {
                throw new StorageError(409, "version_conflict");
            }
            await response.Content.CopyToAsync(destination, ct);
        }
    }

    /// <summary>
    /// 删除单个远端对象
    /// </summary>
    /// <param name="path">对象名</param>
    /// <param name="ct">取消信号</param>
    /// <returns>删除任务</returns>
    internal async Task Delete(string path, CancellationToken ct)
    {
        using (var response = await Send(HttpMethod.Delete, path, "", null, ct))
        {
            await response.Content.CopyToAsync(Stream.Null, ct);
        }
    }
}
