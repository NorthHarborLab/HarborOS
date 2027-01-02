using System.IO.Compression;
using System.Net;
using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.Crypto;
using MistyBerry.HostAgent;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Gateway;
using MistyBerry.Packager;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证微内核三源动态 IP 派生, HTTP 非安全上下文 Cookie 自适应, .mbpkg 前后端物理分流与 HostAgent UDS 通信
/// </summary>
public sealed class KernelOriginAndBridgeTests
{
    /// <summary>
    /// 验证空 Host 不会生成指向客户端本机的桌面地址, 由请求管道拒绝无效输入
    /// </summary>
    [Fact]
    public void MissingHostCannotProduceDesktopOrigins()
    {
        var context = new DefaultHttpContext();
        Assert.Throws<Microsoft.AspNetCore.Http.BadHttpRequestException>(
            () => ThreeOriginResolver.BuildDesktopConfig(context, new KernelOptions(), "test"));
    }

    /// <summary>
    /// 验证同一微内核实例同时支持本机 127.0.0.1 开机桌面与局域网 IP 远程调试并动态派生匹配三源地址
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task DesktopConfigDynamicallyDerivesLoopbackAndLanIpOrigins()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            await using var app = await KernelApplication.BuildInitializedAsync(
                [],
                opts =>
                {
                    opts.DataDirectory = tempDir;
                },
                bindKestrelPorts: false,
                configureBuilder: b => b.WebHost.UseTestServer());
            await app.StartAsync();

            using var client = app.GetTestClient();

            using var readyResp = await client.GetAsync("http://127.0.0.1:81/health/ready");
            Assert.Equal(HttpStatusCode.OK, readyResp.StatusCode);
            var ready = JsonSerializer.Deserialize(
                await readyResp.Content.ReadAsStringAsync(),
                KernelJsonContext.Default.HealthResponse);
            Assert.NotNull(ready);
            Assert.True(ready.CoreDatabaseReady);

            using var kioskResp = await client.GetAsync("http://127.0.0.1:81/desktop-config.json");
            Assert.Equal(HttpStatusCode.OK, kioskResp.StatusCode);
            var kioskCfg = JsonSerializer.Deserialize(
                await kioskResp.Content.ReadAsStringAsync(),
                KernelJsonContext.Default.DesktopConfigResponse);
            Assert.NotNull(kioskCfg);
            Assert.Equal("http://127.0.0.1:81", kioskCfg.ShellOrigin);
            Assert.Equal("http://127.0.0.1:82", kioskCfg.PackageOrigin);
            Assert.Equal("http://127.0.0.1:83", kioskCfg.DevPreviewOrigin);
            Assert.False(kioskCfg.IsHttps);

            using var lanResp = await client.GetAsync("http://192.168.31.88:81/desktop-config.json");
            Assert.Equal(HttpStatusCode.OK, lanResp.StatusCode);
            var lanCfg = JsonSerializer.Deserialize(
                await lanResp.Content.ReadAsStringAsync(),
                KernelJsonContext.Default.DesktopConfigResponse);
            Assert.NotNull(lanCfg);
            Assert.Equal("http://192.168.31.88:81", lanCfg.ShellOrigin);
            Assert.Equal("http://192.168.31.88:82", lanCfg.PackageOrigin);
            Assert.Equal("http://192.168.31.88:83", lanCfg.DevPreviewOrigin);
            Assert.False(lanCfg.IsHttps);
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// 验证 .mbpkg 签名打包与物理分流解包后 :82 仅提供前端静态资产且物理隔离后端可执行程序
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task MbpkgPhysicalSplitServesFrontendOn82AndIsolatesBackendBinary()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var srcDir = Path.Combine(tempDir, "pkg-src");
            Directory.CreateDirectory(Path.Combine(srcDir, "web"));
            Directory.CreateDirectory(Path.Combine(srcDir, "server", "linux-x64"));

            var manifest = new MistyBerryPackageManifest(
                SchemaVersion: 1,
                Id: "mistyberry-apiman",
                Name: "MistyBerry ApiMan",
                Description: "全栈接口调试软件",
                Version: "1.0.0",
                Icon: "mistyberry:api-client",
                WebEntry: "index.html",
                DefaultSize: new MistyBerryWindowSize(1200, 760),
                MinSize: new MistyBerryWindowSize(800, 520),
                Capabilities: ["secrets.read"],
                Backend: new MistyBerryAppBackendSpec("mistyberry-apiman", 300));

            await File.WriteAllBytesAsync(
                Path.Combine(srcDir, "manifest.json"),
                JsonSerializer.SerializeToUtf8Bytes(manifest, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest));
            await File.WriteAllTextAsync(
                Path.Combine(srcDir, "web", "index.html"),
                "<!doctype html><title>MistyBerry ApiMan</title>");
            await File.WriteAllTextAsync(
                Path.Combine(srcDir, "server", "linux-x64", "mistyberry-apiman"),
                "ELF-FAKE-NATIVE-AOT-BINARY");

            var (pubPem, privPem) = PackageSigner.GenerateKeyPair();
            using var mbpkgStream = new MemoryStream();
            MbpkgArchiveBuilder.PackDirectory(srcDir, mbpkgStream, privPem, pubPem);
            mbpkgStream.Position = 0;

            var dataDir = Path.Combine(tempDir, "kernel-data");
            var verified = MbpkgArchiveBuilder.VerifyAndExtractSplit(
                mbpkgStream,
                pubPem,
                Path.Combine(dataDir, "public-packages", "mistyberry-apiman", "1.0.0"),
                Path.Combine(dataDir, "private-apps", "mistyberry-apiman", "1.0.0"));
            Assert.Equal("mistyberry-apiman", verified.Id);

            await using var app = await KernelApplication.BuildInitializedAsync(
                [],
                opts =>
                {
                    opts.DataDirectory = dataDir;
                },
                bindKestrelPorts: false,
                configureBuilder: b => b.WebHost.UseTestServer());
            await app.StartAsync();

            using var client = app.GetTestClient();

            using var shellBlocked = await client.GetAsync("http://192.168.31.88:81/packages/mistyberry-apiman/1.0.0/index.html");
            Assert.Equal(HttpStatusCode.NotFound, shellBlocked.StatusCode);

            using var pkgReq = new HttpRequestMessage(
                HttpMethod.Get,
                "http://192.168.31.88:82/packages/mistyberry-apiman/1.0.0/index.html");
            pkgReq.Headers.Add("Cookie", "mistyberry_session=secret");
            pkgReq.Headers.Add("Authorization", "Bearer top-secret");
            using var pkgResp = await client.SendAsync(pkgReq);
            Assert.Equal(HttpStatusCode.OK, pkgResp.StatusCode);
            Assert.False(pkgResp.Headers.Contains("Set-Cookie"));
            Assert.Contains("MistyBerry ApiMan", await pkgResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

            using var backendAttempt = await client.GetAsync(
                "http://192.168.31.88:82/packages/mistyberry-apiman/1.0.0/linux-x64/mistyberry-apiman");
            Assert.Equal(HttpStatusCode.NotFound, backendAttempt.StatusCode);

            using var apiOnPackageOrigin = await client.GetAsync("http://192.168.31.88:82/desktop-config.json");
            Assert.Equal(HttpStatusCode.NotFound, apiOnPackageOrigin.StatusCode);
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// 验证 :82 软件包沙箱源对大型 WebAssembly 静态资产按 Accept-Encoding 启用 GZip 与 Brotli 流式压缩并保持字节无损还原
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task PackageOriginCompressesLargeWasmAssetsWithGzipAndBrotli()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var dataDir = Path.Combine(tempDir, "kernel-data");
            var assetsDir = Path.Combine(dataDir, "public-packages", "mistyberry-code", "1.1.0", "assets", "csharp");
            Directory.CreateDirectory(assetsDir);

            var payload = new byte[64 * 1024];
            for (var i = 0; i < payload.Length; i++)
            {
                payload[i] = (byte)(i % 64);
            }

            var wasmPath = Path.Combine(assetsDir, "sample.wasm");
            await File.WriteAllBytesAsync(wasmPath, payload);

            await using var app = await KernelApplication.BuildInitializedAsync(
                [],
                opts =>
                {
                    opts.DataDirectory = dataDir;
                },
                bindKestrelPorts: false,
                configureBuilder: b => b.WebHost.UseTestServer());
            await app.StartAsync();

            using var client = app.GetTestClient();
            const string url = "http://192.168.31.88:82/packages/mistyberry-code/1.1.0/assets/csharp/sample.wasm";

            using var gzipReq = new HttpRequestMessage(HttpMethod.Get, url);
            gzipReq.Headers.Add("Accept-Encoding", "gzip, deflate");
            using var gzipResp = await client.SendAsync(gzipReq);
            Assert.Equal(HttpStatusCode.OK, gzipResp.StatusCode);
            Assert.Equal("application/wasm", gzipResp.Content.Headers.ContentType?.MediaType);
            Assert.Contains("gzip", gzipResp.Content.Headers.ContentEncoding);
            Assert.Contains("Accept-Encoding", gzipResp.Headers.Vary);
            var gzipWire = await gzipResp.Content.ReadAsByteArrayAsync();
            Assert.True(gzipWire.Length < payload.Length / 4);
            using (var gzipStream = new GZipStream(new MemoryStream(gzipWire), CompressionMode.Decompress))
            {
                using (var decoded = new MemoryStream())
                {
                    await gzipStream.CopyToAsync(decoded);
                    Assert.Equal(payload, decoded.ToArray());
                }
            }

            using var brReq = new HttpRequestMessage(HttpMethod.Get, url);
            brReq.Headers.Add("Accept-Encoding", "gzip, deflate, br");
            using var brResp = await client.SendAsync(brReq);
            Assert.Equal(HttpStatusCode.OK, brResp.StatusCode);
            Assert.Contains("br", brResp.Content.Headers.ContentEncoding);
            var brWire = await brResp.Content.ReadAsByteArrayAsync();
            Assert.True(brWire.Length < payload.Length / 4);
            using (var brStream = new BrotliStream(new MemoryStream(brWire), CompressionMode.Decompress))
            {
                using (var decoded = new MemoryStream())
                {
                    await brStream.CopyToAsync(decoded);
                    Assert.Equal(payload, decoded.ToArray());
                }
            }

            using var plainReq = new HttpRequestMessage(HttpMethod.Get, url);
            plainReq.Headers.Add("Accept-Encoding", "br;q=0, gzip;q=0");
            using var plainResp = await client.SendAsync(plainReq);
            Assert.Equal(HttpStatusCode.OK, plainResp.StatusCode);
            Assert.Empty(plainResp.Content.Headers.ContentEncoding);
            Assert.Equal(payload, await plainResp.Content.ReadAsByteArrayAsync());
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// 验证 :83 开发预览单次票据在纯 HTTP 局域网 IP 下签发不带 Secure 标记的 HttpOnly Cookie 且拒绝二次重放
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task DevPreviewBootstrapAdaptsCookieForPlainHttpLanIpAndRejectsReplay()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            await using var app = await KernelApplication.BuildInitializedAsync(
                [],
                opts =>
                {
                    opts.DataDirectory = tempDir;
                },
                bindKestrelPorts: false,
                configureBuilder: b => b.WebHost.UseTestServer());
            await app.StartAsync();

            var ticketStore = app.Services.GetRequiredService<OneTimeTicketStore>();
            var ticket = ticketStore.IssueTicket(
                KernelApplication.DevPreviewTicketPurpose,
                "port=5173",
                TimeSpan.FromSeconds(60));

            using var client = app.GetTestClient();
            using var first = await client.GetAsync(
                $"http://192.168.31.88:83/_mistyberry/preview/bootstrap?ticket={Uri.EscapeDataString(ticket)}");
            Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
            Assert.True(first.Headers.TryGetValues("Set-Cookie", out var cookies));
            var cookieHeader = string.Join(";", cookies);
            Assert.Contains("__mistyberry_preview=", cookieHeader, StringComparison.Ordinal);
            Assert.Contains("httponly", cookieHeader, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("secure", cookieHeader, StringComparison.OrdinalIgnoreCase);

            using var replay = await client.GetAsync(
                $"http://192.168.31.88:83/_mistyberry/preview/bootstrap?ticket={Uri.EscapeDataString(ticket)}");
            Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// 验证宿主机特权守护进程在 Unix 域套接字上完成 SO_PEERCRED 对端 UID 核验与状态查询
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task HostAgentUnixSocketVerifiesPeerUidAndReturnsStatus()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var socketPath = Path.Combine(tempDir, "host-agent.sock");
            await using var server = new HostAgentServer(socketPath, authTokenFile: socketPath + ".token");
            await server.StartAsync();

            var client = UnixSocketHostClient.CreateFromTokenFile(socketPath, server.AuthTokenFile);
            var status = await client.GetStatusAsync();
            Assert.Equal(HostAgentServer.AgentVersion, status.Version);
            Assert.Equal(Environment.ProcessId, status.Pid);
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    /// <summary>
    /// 创建独立测试临时目录
    /// </summary>
    /// <returns>临时目录完整路径</returns>
    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "mb-os-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// 递归清理测试临时目录
    /// </summary>
    /// <param name="path">临时目录路径</param>
    private static void DeleteTempDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
