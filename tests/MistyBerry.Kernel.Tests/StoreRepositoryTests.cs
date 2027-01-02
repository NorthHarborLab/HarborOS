using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.Crypto;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using MistyBerry.Packager;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证 JSON 仓库刷新, 受控图标读取和签名归档安装
/// </summary>
public sealed partial class DesktopOverhaulApiTests
{
    /// <summary>
    /// 仓库图标测试内容
    /// </summary>
    private const string DemoSvg = """<svg xmlns="http://www.w3.org/2000/svg"><circle r="5"/></svg>""";

    /// <summary>
    /// 构造不访问网络的远程仓库, 记录客户端实际请求的地址
    /// </summary>
    private sealed class RepositoryHandler : HttpMessageHandler
    {
        /// <summary>
        /// 本次测试允许读取的资源
        /// </summary>
        internal Dictionary<string, byte[]> Files { get; } = [];

        /// <summary>
        /// 当前测试中发生的请求
        /// </summary>
        internal List<string> Requests { get; } = [];

        /// <summary>
        /// 启用条件查询与分片传输
        /// </summary>
        internal bool Incremental { get; set; }

        /// <summary>
        /// 记录实际恢复的传输起点
        /// </summary>
        internal List<long> Offsets { get; } = [];

        /// <summary>
        /// 返回内存中的静态资源, 缺失时返回未找到
        /// </summary>
        /// <param name="request">仓库客户端发出的请求</param>
        /// <param name="cancellationToken">调用方的取消令牌</param>
        /// <returns>模拟响应</returns>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            Requests.Add(url);
            if (Incremental && Files.TryGetValue(url, out var data))
            {
                if (request.Headers.Range?.Ranges.Single() is { From: long start, To: long end })
                {
                    Offsets.Add(start);
                    if (end >= data.Length)
                    {
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.RequestedRangeNotSatisfiable));
                    }

                    var part = new ByteArrayContent(data[(int)start..((int)end + 1)]);
                    part.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(start, end, data.Length);
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = part });
                }

                var tag = new System.Net.Http.Headers.EntityTagHeaderValue($"\"{Convert.ToHexString(SHA256.HashData(data))}\"");
                if (request.Headers.IfNoneMatch.Contains(tag))
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
                }

                var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
                response.Headers.ETag = tag;
                return Task.FromResult(response);
            }

            return Task.FromResult(Files.TryGetValue(url, out var bytes)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    /// <summary>
    /// 创建可真实验签的测试归档及只使用相对资源地址的仓库索引
    /// </summary>
    /// <param name="large">是否添加跨分片的文件</param>
    /// <returns>包含公开元数据的索引与签名包字节</returns>
    private async Task<(JsonObject Index, byte[] Archive)> CreateRepositoryAsync(bool large = false)
    {
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        var (pub, priv) = PackageSigner.GenerateKeyPair();
        await SendJsonAsync("system/apps/publishers", JsonSerializer.Serialize(
            new TrustPublisherInput("Index Test", pub), KernelJsonContext.Default.TrustPublisherInput), 201);

        var stage = Path.Combine(_directory, "stage");
        Directory.CreateDirectory(Path.Combine(stage, "web"));
        await File.WriteAllTextAsync(Path.Combine(stage, "web", "index.html"), "<title>Demo</title>");
        await File.WriteAllTextAsync(Path.Combine(stage, "manifest.json"), """
            {"schemaVersion":1,"id":"index-demo","name":"索引示例","description":"仓库安装","version":"1.2.3",
             "icon":"lucide:package","webEntry":"index.html","defaultSize":{"width":800,"height":560},
             "minSize":{"width":480,"height":360},"capabilities":[]}
            """);
        if (large)
        {
            await File.WriteAllBytesAsync(Path.Combine(stage, "web", "sample.bin"), RandomNumberGenerator.GetBytes(4_300_000));
        }

        using var stream = new MemoryStream();
        MbpkgArchiveBuilder.PackDirectory(stage, stream, priv, pub);
        var archive = stream.ToArray();
        var entry = new JsonObject
        {
            ["appId"] = "index-demo", ["name"] = "索引示例", ["description"] = "仓库安装", ["version"] = "1.2.3",
            ["publisherKeyId"] = PackageSigner.ComputeKeyId(pub), ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(archive)),
            ["sizeBytes"] = archive.Length, ["downloadUrl"] = "pool/demo.mbpkg", ["iconUrl"] = "icons/demo.svg",
            ["signatureVerified"] = true
        };
        return (new JsonObject { ["schemaVersion"] = 1, ["name"] = "Test", ["packages"] = new JsonArray(entry) }, archive);
    }

    /// <summary>
    /// 并发请求共用完整的已验签索引, 不复用不同公钥的信任结论, 不发布损坏条目
    /// </summary>
    /// <returns>本地源并发和校验回归任务</returns>
    [Fact]
    public async Task LocalCatalogCoalescesScansAndRejectsTamperedEntries()
    {
        await StartAsync();
        var (metadata, archive) = await CreateRepositoryAsync();
        var key = metadata["packages"]![0]!["publisherKeyId"]!.GetValue<string>();
        var root = Directory.CreateDirectory(Path.Combine(_directory, "package-repo")).FullName;
        foreach (var file in new[] { "z.mbpkg", "a.mbpkg", "bad.mbpkg" })
        {
            await File.WriteAllBytesAsync(Path.Combine(root, file), archive);
        }

        using (var edited = ZipFile.Open(Path.Combine(root, "bad.mbpkg"), ZipArchiveMode.Update))
        {
            var entry = edited.GetEntry("web/index.html")!;
            using var content = entry.Open();
            content.WriteByte((byte)'!');
        }

        var installer = _app!.Services.GetRequiredService<MbpkgPackageInstaller>();
        var scans = await Task.WhenAll(Enumerable.Range(0, 6)
            .Select(_ => installer.ScanCatalogPackagesAsync(null, null, default)));
        foreach (var scan in scans)
        {
            Assert.Same(scans[0].Index, scan.Index);
            Assert.Equal(["a.mbpkg", "z.mbpkg"], scan.Index.Packages.Select(item => item.FileName));
            Assert.True(scan.Trusted.SetEquals(["a.mbpkg", "z.mbpkg"]));
        }

        var (other, _) = PackageSigner.GenerateKeyPair();
        var changed = await installer.ScanCatalogPackagesAsync(null, new Dictionary<string, string> { [key] = other }, default);
        Assert.Empty(changed.Trusted);
        var original = await installer.ScanCatalogPackagesAsync(null, null, default);
        Assert.Equal(2, original.Trusted.Count);
        var forced = await installer.ScanCatalogPackagesAsync(null, null, default, force: true);
        Assert.NotSame(original.Index, forced.Index);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            installer.ScanCatalogPackagesAsync(null, null, cancelled.Token, force: true));
        Assert.Same(forced.Index, (await installer.ScanCatalogPackagesAsync(null, null, default)).Index);
        File.Delete(Path.Combine(root, "a.mbpkg"));
        Assert.Equal("z.mbpkg", Assert.Single((await installer.ScanCatalogPackagesAsync(null, null, default)).Index.Packages).FileName);
    }

    /// <summary>
    /// 保存软件源并请求首次同步
    /// </summary>
    /// <param name="url">源地址</param>
    /// <param name="kind">源类型</param>
    /// <returns>内核生成的源标识</returns>
    private async Task<string> RegisterSourceAsync(string url, string kind)
    {
        var saved = await SendJsonAsync("system/apps/sources", JsonSerializer.Serialize(
            new UpsertPackageSourceInput("Test", kind, url, true), KernelJsonContext.Default.UpsertPackageSourceInput), 201);
        var id = saved.GetProperty("id").GetString()!;
        await SendJsonAsync($"system/apps/sources/{id}/refresh", "{}");
        return id;
    }

    /// <summary>
    /// 绑定当前选中的版本和摘要提交安装, 拒绝由请求体重定向下载
    /// </summary>
    /// <param name="source">已同步的源标识</param>
    /// <param name="entry">选中的仓库条目</param>
    /// <returns>按版本安装的请求正文</returns>
    private static string InstallSelection(string source, JsonNode entry) => new JsonObject
    {
        ["sourceId"] = source, ["appId"] = "index-demo", ["version"] = "1.2.3",
        ["sha256"] = entry["sha256"]!.GetValue<string>(), ["publisherKeyId"] = entry["publisherKeyId"]!.GetValue<string>(),
        ["grantedCapabilities"] = new JsonArray(), ["downloadUrl"] = "https://ignored.example/demo.mbpkg"
    }.ToJsonString();

    /// <summary>
    /// 验证远端目录只读取索引, 图标延迟获取, 地址越界或摘要错误被拒绝且可继续安装原包
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task RemoteJsonIndexPinsOriginAndArchiveUntilInstall()
    {
        using var upstream = new RepositoryHandler();
        await StartAsync(upstream);
        var (index, archive) = await CreateRepositoryAsync();
        var item = index["packages"]![0]!;
        const string root = "https://repo.example/stable/";
        upstream.Files[root + "index.json"] = Encoding.UTF8.GetBytes(index.ToJsonString());
        upstream.Files[root + "icons/demo.svg"] = Encoding.UTF8.GetBytes(DemoSvg);
        var id = await RegisterSourceAsync(root + "index.json", "http");
        var overview = await SendJsonAsync("system/apps/overview");
        var card = overview.GetProperty("catalog")[0];
        Assert.Single(upstream.Requests);
        Assert.Equal("索引示例", card.GetProperty("name").GetString());
        Assert.Equal("仓库安装", card.GetProperty("description").GetString());
        Assert.Equal(root + "pool/demo.mbpkg", card.GetProperty("downloadUrl").GetString());
        Assert.True(card.GetProperty("signatureTrusted").GetBoolean());
        Assert.False(card.GetProperty("signatureVerified").GetBoolean());
        var icon = card.GetProperty("iconUrl").GetString()!;
        Assert.Equal($"/api/system/apps/sources/{id}/icon/index-demo?version=1.2.3", icon);
        using var image = await _client!.GetAsync(icon);
        Assert.Equal("image/svg+xml", image.Content.Headers.ContentType!.MediaType);
        Assert.Equal(DemoSvg, await image.Content.ReadAsStringAsync());
        Assert.Contains("sandbox", image.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        Assert.Equal(root + "icons/demo.svg", upstream.Requests.Last());
        using var cachedRequest = new HttpRequestMessage(HttpMethod.Get, icon);
        cachedRequest.Headers.IfNoneMatch.Add(image.Headers.ETag!);
        using var unchanged = await _client.SendAsync(cachedRequest);
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        Assert.Equal(2, upstream.Requests.Count);

        foreach (var key in new[] { "downloadUrl", "iconUrl" })
        {
            var bad = index.DeepClone();
            bad["packages"]![0]![key] = key == "downloadUrl" ? "//other.example/demo.mbpkg" : "http://repo.example/demo.svg";
            upstream.Files[root + "index.json"] = Encoding.UTF8.GetBytes(bad.ToJsonString());
            await SendJsonAsync($"system/apps/sources/{id}/refresh", "{}", 502);
        }

        var cached = await SendJsonAsync("system/apps/overview");
        Assert.Equal(card.GetRawText(), cached.GetProperty("catalog")[0].GetRawText());
        var selection = InstallSelection(id, item);
        var changed = archive.ToArray();
        changed[^1] ^= 1;
        upstream.Files[root + "pool/demo.mbpkg"] = changed;
        await SendJsonAsync("system/apps/install-source", selection, 400);
        upstream.Files[root + "pool/demo.mbpkg"] = archive;
        var altered = index.DeepClone();
        altered["packages"]![0]!["capabilities"] = new JsonArray("tasks.write");
        upstream.Files[root + "index.json"] = Encoding.UTF8.GetBytes(altered.ToJsonString());
        await SendJsonAsync($"system/apps/sources/{id}/refresh", "{}");
        await SendJsonAsync("system/apps/install-source", selection, 400);
        upstream.Files[root + "index.json"] = Encoding.UTF8.GetBytes(index.ToJsonString());
        await SendJsonAsync($"system/apps/sources/{id}/refresh", "{}");
        await SendJsonAsync("system/apps/install-source", selection, 201);
        var stale = JsonNode.Parse(selection)!;
        stale["expectedUpdatedAtMs"] = 0;
        await SendJsonAsync("system/apps/install-source", stale.ToJsonString(), 409);
        Assert.All(upstream.Requests, request => Assert.StartsWith(root, request, StringComparison.Ordinal));
    }

    /// <summary>
    /// 验证本地维护的索引决定可见包, 空间越界, 链接, 重复版本和过期选择均失败
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task LocalJsonIndexControlsCatalogAndRejectsStaleOrUnsafeEntries()
    {
        await StartAsync();
        var (index, archive) = await CreateRepositoryAsync();
        var dir = Path.Combine(_directory, "published");
        Directory.CreateDirectory(Path.Combine(dir, "pool"));
        Directory.CreateDirectory(Path.Combine(dir, "icons"));
        await File.WriteAllBytesAsync(Path.Combine(dir, "hidden.mbpkg"), archive);
        await File.WriteAllBytesAsync(Path.Combine(dir, "pool", "demo.mbpkg"), archive);
        await File.WriteAllTextAsync(Path.Combine(dir, "icons", "demo.svg"), DemoSvg);
        var file = Path.Combine(dir, "index.json");
        await File.WriteAllTextAsync(file, index.ToJsonString());
        var id = await RegisterSourceAsync(dir, "local");
        var cards = (await SendJsonAsync("system/apps/overview")).GetProperty("catalog");
        Assert.Equal("pool/demo.mbpkg", Assert.Single(cards.EnumerateArray()).GetProperty("downloadUrl").GetString());
        var icon = cards[0].GetProperty("iconUrl").GetString()!;
        Assert.Equal(DemoSvg, await _client!.GetStringAsync(icon));
        Directory.CreateSymbolicLink(Path.Combine(dir, "alias"), Path.Combine(dir, "pool"));
        foreach (var url in new[] { "%2e%2e/hidden.mbpkg", "/absolute.mbpkg", "alias/demo.mbpkg", "a%2fhidden.mbpkg" })
        {
            var bad = index.DeepClone();
            bad["packages"]![0]!["downloadUrl"] = url;
            await File.WriteAllTextAsync(file, bad.ToJsonString());
            await SendJsonAsync($"system/apps/sources/{id}/refresh", "{}", 502);
        }

        var packages = index["packages"]!.AsArray();
        packages.Add(packages[0]!.DeepClone());
        await File.WriteAllTextAsync(file, index.ToJsonString());
        await SendJsonAsync($"system/apps/sources/{id}/refresh", "{}", 502);
        var entry = packages[0]!;
        var selection = InstallSelection(id, entry);
        entry["sha256"] = new string('0', 64);
        await SendJsonAsync("system/apps/install-source", InstallSelection(id, entry), 404);
        await SendJsonAsync("system/apps/install-source", selection, 201);
        await SendRawAsync($"system/apps/sources/{id}", null, 204, "DELETE");
        await SendRawAsync(icon, null, 404, "GET");
    }

    /// <summary>
    /// 验证签名绑定, 条件刷新, 旧版回放, 篡改, 过期及撤信后的缓存访问
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task PinnedRepositoryRetainsOnlyFreshTrustedMetadata()
    {
        using var upstream = new RepositoryHandler { Incremental = true };
        await StartAsync(upstream);
        var (index, _) = await CreateRepositoryAsync();
        var (pub, priv) = PackageSigner.GenerateKeyPair();
        var pin = PackageSigner.ComputeKeyId(pub);
        const string url = "https://pinned.example/catalog.json";
        var body = JsonSerializer.Serialize(new UpsertPackageSourceInput("Signed", "http", url, true, pin),
            KernelJsonContext.Default.UpsertPackageSourceInput);
        await SendJsonAsync("system/apps/sources", body, 400);
        await SendJsonAsync("system/apps/publishers", JsonSerializer.Serialize(
            new TrustPublisherInput("Repository", pub), KernelJsonContext.Default.TrustPublisherInput), 201);
        var id = (await SendJsonAsync("system/apps/sources", body, 201)).GetProperty("id").GetString()!;
        var refresh = $"system/apps/sources/{id}/refresh";
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        index["updatedAtMs"] = now - 100;
        index["expiresAtMs"] = now + 900_000;
        upstream.Files[url] = Encoding.UTF8.GetBytes(index.ToJsonString());
        await SendJsonAsync(refresh, "{}", 502);
        upstream.Files[url + ".sig"] = Encoding.ASCII.GetBytes(PackageSigner.SignDetached(
            PackageSigner.RepositoryPayload(upstream.Files[url]), priv));
        Assert.True((await SendJsonAsync(refresh, "{}")).GetProperty("indexVerified").GetBoolean());
        var count = upstream.Requests.Count;
        await SendJsonAsync(refresh, "{}");
        Assert.Equal(count + 1, upstream.Requests.Count);
        index["name"] = "Modified";
        upstream.Files[url] = Encoding.UTF8.GetBytes(index.ToJsonString());
        await SendJsonAsync(refresh, "{}", 502);
        foreach (var (issued, expiry) in new[] { (now - 200, now + 600_000), (now - 100, now + 900_000), (now - 50, now - 1) })
        {
            index["updatedAtMs"] = issued;
            index["expiresAtMs"] = expiry;
            upstream.Files[url] = Encoding.UTF8.GetBytes(index.ToJsonString());
            upstream.Files[url + ".sig"] = Encoding.ASCII.GetBytes(PackageSigner.SignDetached(
                PackageSigner.RepositoryPayload(upstream.Files[url]), priv));
            await SendJsonAsync(refresh, "{}", 502);
        }

        Assert.Single((await SendJsonAsync("system/apps/overview")).GetProperty("catalog").EnumerateArray());
        await SendRawAsync($"system/apps/publishers/{pin}", null, 204, "DELETE");
        Assert.Empty((await SendJsonAsync("system/apps/overview")).GetProperty("catalog").EnumerateArray());
        await SendJsonAsync("system/apps/download-source", InstallSelection(id, index["packages"]![0]!), 404);
        await SendJsonAsync(refresh, "{}", 502);
    }

    /// <summary>
    /// 验证分片跨请求复用, 摘要变化丢弃旧分片, 中断后继续, 安装不再下载
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task RepositoryResumesOnlyMatchingArchiveAndChecksDigest()
    {
        using var upstream = new RepositoryHandler { Incremental = true };
        await StartAsync(upstream);
        var (index, archive) = await CreateRepositoryAsync(true);
        const string root = "https://resume.example/";
        const string package = root + "pool/demo.mbpkg";
        upstream.Files[root + "index.json"] = Encoding.UTF8.GetBytes(index.ToJsonString());
        upstream.Files[package] = archive;
        var id = await RegisterSourceAsync(root + "index.json", "http");
        var item = index["packages"]![0]!;
        var selection = InstallSelection(id, item);
        const string download = "system/apps/download-source";
        var first = await SendJsonAsync(download, selection);
        Assert.False(first.GetProperty("complete").GetBoolean());
        var changed = index.DeepClone();
        changed["packages"]![0]!["sha256"] = new string('1', 64);
        upstream.Files[root + "index.json"] = Encoding.UTF8.GetBytes(changed.ToJsonString());
        await SendJsonAsync($"system/apps/sources/{id}/refresh", "{}");
        await SendJsonAsync(download, selection, 404);
        var altered = InstallSelection(id, changed["packages"]![0]!);
        await SendJsonAsync(download, altered);
        await SendJsonAsync(download, altered, 400);
        upstream.Files[root + "index.json"] = Encoding.UTF8.GetBytes(index.ToJsonString());
        await SendJsonAsync($"system/apps/sources/{id}/refresh", "{}");
        await SendJsonAsync(download, selection);
        upstream.Files.Remove(package);
        await SendJsonAsync(download, selection, 502);
        upstream.Files[package] = archive;
        var last = await SendJsonAsync(download, selection);
        Assert.True(last.GetProperty("complete").GetBoolean());
        Assert.Equal(archive.Length, last.GetProperty("downloadedBytes").GetInt32());
        upstream.Files.Remove(package);
        await SendJsonAsync("system/apps/install-source", selection, 201);
        Assert.Equal(new long[] { 0, 0, 4194304, 0, 4194304 }, upstream.Offsets);
    }
}
