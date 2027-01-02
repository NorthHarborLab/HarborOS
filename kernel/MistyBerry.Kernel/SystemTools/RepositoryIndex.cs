using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using MistyBerry.Crypto;
using Microsoft.Extensions.Caching.Memory;
using System.Text.Json;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 读取内置目录, 本地 JSON 和远程 JSON, 只接受指定仓库范围内的资源
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 本地与远程索引共用的原始字节上限
    /// </summary>
    private const int RepositoryIndexLimit = 4 * 1024 * 1024;

    /// <summary>
    /// 从配置推导本地仓库根目录, 显式指定 JSON 时以该文件所在目录为准
    /// </summary>
    /// <param name="source">管理员选定的本地源</param>
    /// <returns>仓库根目录</returns>
    private string SourceRoot(PackageSourceDto source) => source.Url == "local://package-repo"
        ? options.PackagesCatalogDirectory
        : source.Url.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(source.Url)! : source.Url;

    /// <summary>
    /// 逐段解析本地资源, 拒绝绝对路径, 目录穿越和符号链接
    /// </summary>
    /// <param name="source">本地源</param>
    /// <param name="link">相对索引的资源地址</param>
    /// <returns>仓库内的资源路径</returns>
    private string SourcePath(PackageSourceDto source, string link)
    {
        if (link.Length > 2048 || link.IndexOfAny(['?', '#']) >= 0)
        {
            throw new InvalidDataException();
        }

        var path = SourceRoot(source);
        foreach (var segment in link.Split('/'))
        {
            var name = Uri.UnescapeDataString(segment);
            if (name is "" or "." or ".." || name.IndexOfAny(['/', '\\', ':']) >= 0 || name.Any(char.IsControl))
            {
                throw new InvalidDataException();
            }

            path = Path.Combine(path, name);
            if (new FileInfo(path).LinkTarget != null)
            {
                throw new InvalidDataException();
            }
        }

        return path;
    }

    /// <summary>
    /// 解析相对或绝对 HTTP 地址, 图标和归档不得改变管理员选定的协议, 主机或端口
    /// </summary>
    /// <param name="source">远程源配置</param>
    /// <param name="link">索引中的地址</param>
    /// <returns>限定在源站上的绝对地址</returns>
    private static Uri SourceUri(PackageSourceDto source, string link)
    {
        var origin = new Uri(source.Url);
        if (link.Length > 2048 || link.Contains('\\') || link.Any(char.IsControl) ||
            !Uri.TryCreate(origin, link, out var url) || !WebUrl(url.AbsoluteUri) || url.Fragment.Length != 0 ||
            origin.Scheme != url.Scheme || origin.IdnHost != url.IdnHost || origin.Port != url.Port)
        {
            throw new InvalidDataException();
        }

        return url;
    }

    /// <summary>
    /// 仅允许本机管理员信任的密钥为索引背书
    /// </summary>
    /// <param name="keyId">绑定到源的密钥标识</param>
    /// <returns>可信公钥或空值</returns>
    private Task<string?> RepositoryPublicKey(string keyId) => db.QuerySingleOrDefaultAsync(
        "SELECT public_key_pem FROM trusted_publishers WHERE key_id=$id", r => r.GetString(0),
        p => p.AddWithValue("$id", keyId), Ct);

    /// <summary>
    /// 刷新源并用本机记录的密钥和上一次快照验证身份及新鲜度
    /// </summary>
    /// <param name="source">软件源配置</param>
    /// <param name="previous">同一地址和密钥的上次快照</param>
    /// <returns>校验和规范化后的快照</returns>
    private async Task<MistyBerryRepositoryIndexDto> ReadSourceIndex(PackageSourceDto source, MistyBerryRepositoryIndexDto? previous = null)
    {
        byte[] bytes;
        string? entityTag = null;
        string? path = null;
        var publicKey = source.IndexKeyId == null ? null :
            await RepositoryPublicKey(source.IndexKeyId) ?? throw new InvalidDataException();
        if (source.Kind == "http")
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            using var request = new HttpRequestMessage(HttpMethod.Get, source.Url);
            if ((publicKey == null || source.IndexVerified) &&
                EntityTagHeaderValue.TryParse(previous?.EntityTag, out var tag) && tag.Tag != "*")
            {
                request.Headers.IfNoneMatch.Add(tag);
            }

            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode == HttpStatusCode.NotModified && request.Headers.IfNoneMatch.Count > 0 &&
                previous != null && (publicKey == null || previous.ExpiresAtMs > Now))
            {
                return previous;
            }

            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(RepositoryIndexLimit, timeout.Token);
            bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token);
            entityTag = response.Headers.ETag?.ToString();
        }
        else if (source.Url == "local://package-repo" && publicKey == null)
        {
            return (await Installer.ScanCatalogPackagesAsync(null, null, Ct, force: true)).Index;
        }
        else
        {
            var explicitFile = source.Url.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
            path = explicitFile ? source.Url : Path.Combine(source.Url, "index.json");
            if (publicKey == null && !explicitFile && !File.Exists(path) && new FileInfo(path).LinkTarget == null)
            {
                return (await Installer.ScanCatalogPackagesAsync(source.Url, null, Ct)).Index;
            }

            bytes = await LocalBytes(path, RepositoryIndexLimit);
        }

        var digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (publicKey != null)
        {
            var signature = path != null ? await LocalBytes(path + ".sig", 1024) :
                await DownloadBytes(new UriBuilder(source.Url) { Path = new Uri(source.Url).AbsolutePath + ".sig" }.Uri, 1024);
            if (!PackageSigner.VerifyDetached(PackageSigner.RepositoryPayload(bytes), Encoding.ASCII.GetString(signature).Trim(), publicKey))
            {
                throw new InvalidDataException();
            }
        }

        var index = JsonSerializer.Deserialize(bytes, KernelJsonContext.Default.MistyBerryRepositoryIndexDto);
        if (index is not { SchemaVersion: 1, Packages: not null })
        {
            throw new InvalidDataException();
        }

        if (publicKey != null && (index.UpdatedAtMs <= 0 || index.UpdatedAtMs > Now + 300_000 ||
            index.ExpiresAtMs is not long expiry || expiry <= Now || expiry <= index.UpdatedAtMs ||
            expiry - index.UpdatedAtMs > 90L * 86_400_000 ||
            previous != null && (previous.UpdatedAtMs > index.UpdatedAtMs ||
                previous.UpdatedAtMs == index.UpdatedAtMs && previous.IndexDigest != digest)))
        {
            throw new InvalidDataException();
        }

        var ids = new HashSet<(string, string)>();
        for (var i = 0; i < index.Packages.Length; i++)
        {
            var item = index.Packages[i];
            if (item == null || !MbpkgPackageInstaller.ValidCatalogId(item.AppId) ||
                string.IsNullOrWhiteSpace(item.Version) || !ids.Add((item.AppId, item.Version)) ||
                string.IsNullOrWhiteSpace(item.Name) || string.IsNullOrWhiteSpace(item.PublisherKeyId) ||
                item.SizeBytes is <= 0 or > PackageLimit || item.Sha256 is not { Length: 64 } hash ||
                !hash.All(char.IsAsciiHexDigit) || item.Capabilities?.Any(string.IsNullOrWhiteSpace) == true ||
                item.AptDependencies?.Any(d => d == null || !HostAptDependencyProbe.IsValidSpec(d.Package, d.MinVersion)) == true ||
                !MbpkgPackageInstaller.ValidExtensions(item.Widgets, item.FileHandlers))
            {
                throw new InvalidDataException();
            }

            var link = string.IsNullOrWhiteSpace(item.DownloadUrl)
                ? Uri.EscapeDataString(item.FileName ?? "") : item.DownloadUrl;
            var url = source.Kind == "http" ? SourceUri(source, link) : null;
            var file = url == null ? Path.GetFileName(SourcePath(source, link))
                : Uri.UnescapeDataString(Path.GetFileName(url.AbsolutePath));
            var name = item.FileName ?? file;
            if (!MbpkgPackageInstaller.ValidPackageName(name) || (url == null && file != name))
            {
                throw new InvalidDataException();
            }

            string? icon = null;
            if (!string.IsNullOrWhiteSpace(item.IconUrl))
            {
                var remote = source.Kind == "http" ? SourceUri(source, item.IconUrl) : null;
                _ = IconContentType(remote?.AbsolutePath ?? SourcePath(source, item.IconUrl));
                icon = remote?.AbsoluteUri ?? item.IconUrl;
            }

            index.Packages[i] = item with
            {
                FileName = name, DownloadUrl = url?.AbsoluteUri ?? link, Description = item.Description ?? "",
                IconUrl = icon, Icon = item.Icon ?? "lucide:package", Capabilities = item.Capabilities ?? [],
                AptDependencies = item.AptDependencies ?? [], Widgets = item.Widgets ?? [], FileHandlers = item.FileHandlers ?? []
            };
        }

        return index with { EntityTag = entityTag, IndexDigest = digest };
    }

    /// <summary>
    /// 只将内置静态资源或按源和版本绑定的图标入口交给桌面
    /// </summary>
    /// <param name="source">已启用的软件源</param>
    /// <param name="item">当前仓库条目</param>
    /// <returns>同源地址或空值</returns>
    private static string? CatalogIcon(PackageSourceDto source, MistyBerryRepositoryPackageItemDto item) =>
        item.IconUrl == null ? null : source.IsBuiltin ? item.IconUrl :
        $"/api/system/apps/sources/{source.Id}/icon/{item.AppId}?version={Uri.EscapeDataString(item.Version)}";

    /// <summary>
    /// 只允许通过独立图片类型返回仓库图标
    /// </summary>
    /// <param name="path">已解析的文件路径</param>
    /// <returns>图片类型</returns>
    private static string IconContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".svg" => "image/svg+xml",
        _ => throw new InvalidDataException()
    };

    /// <summary>
    /// 仅缓存已经过源边界检查的图标字节, 总量不超过 16 MiB
    /// </summary>
    private static readonly MemoryCache SourceIcons = new(new MemoryCacheOptions { SizeLimit = 16 * 1024 * 1024 });

    /// <summary>
    /// 从已启用的索引按版本读取图标, 禁止浏览器指定任意下载目标
    /// </summary>
    /// <returns>受限图片或失败状态, 由桌面显示默认图标</returns>
    private async Task<IResult> SourceIcon()
    {
        var (source, index) = (await LoadSources(SourceId)).SingleOrDefault();
        var version = context.Request.Query["version"].ToString();
        var item = index?.Packages.FirstOrDefault(p => p.AppId == RouteAppId && p.Version == version);
        if (source is not { Enabled: true, IsBuiltin: false } || source.IndexKeyId != null && !source.IndexVerified ||
            item?.IconUrl is not { Length: > 0 } link)
        {
            return Error(404, "not_found");
        }

        try
        {
            const int limit = 256 * 1024;
            var remote = source.Kind == "http" ? SourceUri(source, link) : null;
            var path = remote?.AbsolutePath ?? SourcePath(source, link);
            var contentType = IconContentType(path);
            var key = (source.Id, source.Url, source.IndexKeyId, index!.IndexDigest, path, item.Sha256, link);
            if (!SourceIcons.TryGetValue(key, out byte[]? bytes) || bytes == null)
            {
                bytes = remote == null ? await LocalBytes(path, limit) : await DownloadBytes(remote, limit);
                SourceIcons.Set(key, bytes, new MemoryCacheEntryOptions().SetSize(bytes.Length + 1024)
                    .SetAbsoluteExpiration(TimeSpan.FromMinutes(10)));
            }
            var headers = context.Response.Headers;
            headers.CacheControl = "private, no-cache";
            headers.ETag = $"\"{Convert.ToHexStringLower(SHA256.HashData(bytes))}\"";
            headers.ContentSecurityPolicy = "default-src 'none'; sandbox; frame-ancestors 'none'";
            headers.XContentTypeOptions = "nosniff";
            headers["Cross-Origin-Resource-Policy"] = "same-origin";
            return context.Request.Headers.IfNoneMatch.Contains(headers.ETag.ToString())
                ? Results.StatusCode(304) : Results.File(bytes, contentType);
        }
        catch (Exception ex) when (SourceFailure(ex))
        {
            return Error(404, "not_found");
        }
    }
}
