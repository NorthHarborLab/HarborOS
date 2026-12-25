using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Harbor.HostAgent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Xunit;

namespace Harbor.Kernel.Tests;

/// <summary>
/// 验证 M2-B 宿主机文件工作区, 对象存储挂载, /proc 资源采样, HostAgent RPC 与 :83 本地开发预览反向代理
/// </summary>
public sealed class M2HostAndFileToolsTests : IAsyncDisposable
{
    /// <summary>
    /// 隔离测试数据目录路径
    /// </summary>
    private readonly string _tempDir = Directory.CreateTempSubdirectory("harbor-m2b-").FullName;

    /// <summary>
    /// 内嵌宿主机特权守护服务实例
    /// </summary>
    private HostAgentServer? _hostAgent;

    /// <summary>
    /// 测试微内核 WebApplication 实例
    /// </summary>
    private WebApplication? _app;

    /// <summary>
    /// 携带管理员会话的测试 HTTP 客户端
    /// </summary>
    private HttpClient? _client;

    /// <summary>
    /// 释放内嵌微内核, 守护进程与临时测试目录
    /// </summary>
    /// <returns>异步清理任务</returns>
    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        if (_hostAgent is not null)
        {
            await _hostAgent.DisposeAsync();
        }

        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// 验证 Harbor File 在线目录创建, 文本读写, 上传下载, ZIP 压缩解压, 对象存储挂载及路径穿越与符号链接拦截
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task WorkspaceFilesZipBucketsAndPathContainmentWorkEndToEnd()
    {
        await StartClusterAsync();

        var mkRes = await SendJsonAsync("system/files/mkdir", """{"relativePath":"projects/demo"}""", 201);
        Assert.Equal("demo", mkRes.GetProperty("name").GetString());
        Assert.True(mkRes.GetProperty("isDirectory").GetBoolean());

        var saveRes = await SendJsonAsync(
            "system/files/text",
            """{"relativePath":"projects/demo/readme.md","content":"# HarborOS M2-B"}""",
            200,
            "PUT");
        Assert.Equal(".md", saveRes.GetProperty("extension").GetString());

        var readRes = await SendJsonAsync("system/files/text?path=projects/demo/readme.md");
        Assert.Equal("# HarborOS M2-B", readRes.GetProperty("content").GetString());

        var payloadBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("binary-blob-123"));
        await SendJsonAsync(
            "system/files/upload",
            $$"""{"directoryPath":"projects/demo","fileName":"blob.bin","contentBase64":"{{payloadBase64}}"}""",
            201);

        using var dlResp = await _client!.GetAsync("system/files/download?path=projects/demo/blob.bin");
        Assert.Equal(HttpStatusCode.OK, dlResp.StatusCode);
        Assert.Equal("binary-blob-123", await dlResp.Content.ReadAsStringAsync());

        await SendJsonAsync(
            "system/files/zip",
            """{"sourcePath":"projects/demo","targetPath":"projects/demo-bundle.zip"}""",
            201);
        var unzipList = await SendJsonAsync(
            "system/files/unzip",
            """{"sourcePath":"projects/demo-bundle.zip","targetPath":"projects/restored"}""");
        Assert.True(unzipList.GetProperty("items").GetArrayLength() >= 2);

        await SendJsonAsync("system/files/text?path=../../etc/passwd", status: 403);
        var outsideFile = Path.Combine(_tempDir, "outside-secret.txt");
        await File.WriteAllTextAsync(outsideFile, "top-secret");
        var symlinkPath = Path.Combine(_tempDir, "workspace", "escape-link.txt");
        File.CreateSymbolicLink(symlinkPath, outsideFile);
        await SendJsonAsync("system/files/text?path=escape-link.txt", status: 403);

        var bucket = await SendJsonAsync(
            "system/files/buckets",
            """{"name":"R2 Archive","provider":"r2","endpoint":"https://example.r2.cloudflarestorage.com","bucketName":"harbor","region":"auto","accessKeyId":"AKIA123","secretKeyRef":null,"prefix":"os","enabled":true}""",
            201);
        var bucketId = bucket.GetProperty("id").GetString()!;
        var bucketList = await SendJsonAsync("system/files/buckets");
        var bucketNames = bucketList.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("bucketName").GetString() ?? string.Empty)
            .ToArray();
        Assert.Equal(2, bucketNames.Length);
        Assert.Contains("local-oss", bucketNames);
        Assert.Contains("harbor", bucketNames);
        await SendRawAsync($"system/files/buckets/{bucketId}", null, 204, "DELETE");
        var remainingBuckets = await SendJsonAsync("system/files/buckets");
        var remainingItem = Assert.Single(remainingBuckets.GetProperty("items").EnumerateArray());
        Assert.Equal("local-oss", remainingItem.GetProperty("bucketName").GetString());
    }

    /// <summary>
    /// 验证 /proc 实时资源监控, HostAgent 工具链探测以及高危操作的 Sudo 短时提权与核心 PID 保护
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task HostResourcesToolchainAndSudoProtectedPidGuardsEnforceSecurity()
    {
        await StartClusterAsync();

        var resources = await SendJsonAsync("system/host/resources");
        Assert.True(resources.GetProperty("logicalCores").GetInt32() >= 1);
        Assert.True(resources.GetProperty("memTotalBytes").GetInt64() > 0);
        Assert.True(resources.GetProperty("processes").GetArrayLength() > 0);

        var toolchain = await SendJsonAsync("system/host/toolchain");
        Assert.Equal(15, toolchain.GetProperty("items").GetArrayLength());

        var services = await SendJsonAsync("system/host/services");
        Assert.True(services.GetProperty("agentConnected").GetBoolean());

        var unauthenticatedSudo = await SendJsonAsync(
            "system/host/processes/1/signal",
            """{"signal":"SIGTERM"}""",
            403);
        Assert.Equal("sudo_elevation_required", unauthenticatedSudo.GetProperty("code").GetString());

        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        var protectedPid = await SendJsonAsync(
            "system/host/processes/1/signal",
            """{"signal":"SIGKILL"}""",
            403);
        Assert.Equal("protected_pid", protectedPid.GetProperty("code").GetString());
    }

    /// <summary>
    /// 验证 Harbor Network 签发的 :83 单次票据按局域网 IP 动态对齐且真实反向代理本地回环开发端口并拒绝伪造 Cookie
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task DevPreviewTicketAlignsToLanIpAndProxiesLoopbackServerSecurely()
    {
        await StartClusterAsync();

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var localDevPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        var dummyServerTask = Task.Run(async () =>
        {
            using var tcp = await listener.AcceptTcpClientAsync();
            await using var stream = tcp.GetStream();
            var buf = new byte[1024];
            _ = await stream.ReadAsync(buf);
            const string body = "hello-from-loopback-vite";
            var resp = $"HTTP/1.1 200 OK\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
            await stream.WriteAsync(Encoding.UTF8.GetBytes(resp));
        });

        using var ticketReq = new HttpRequestMessage(
            HttpMethod.Post,
            "http://192.168.31.88:81/api/system/host/network/preview-ticket")
        {
            Content = new StringContent(
                $$"""{"port":{{localDevPort}},"redirectPath":"/app?hot=1"}""",
                Encoding.UTF8,
                "application/json"),
        };
        if (_client!.DefaultRequestHeaders.TryGetValues("Cookie", out var sessionCookies))
        {
            ticketReq.Headers.Add("Cookie", sessionCookies);
        }

        using var ticketResp = await _client.SendAsync(ticketReq);
        Assert.Equal(HttpStatusCode.OK, ticketResp.StatusCode);
        using var ticketDoc = JsonDocument.Parse(await ticketResp.Content.ReadAsStringAsync());
        var bootstrapUrl = ticketDoc.RootElement.GetProperty("bootstrapUrl").GetString()!;
        Assert.StartsWith("http://192.168.31.88:83/_harbor/preview/bootstrap?ticket=", bootstrapUrl, StringComparison.Ordinal);

        using var rawClient = _app!.GetTestClient();
        using var bootstrapResp = await rawClient.GetAsync(bootstrapUrl);
        Assert.Equal(HttpStatusCode.Found, bootstrapResp.StatusCode);
        Assert.Equal("/app?hot=1", bootstrapResp.Headers.Location?.OriginalString);
        var setCookie = Assert.Single(bootstrapResp.Headers.GetValues("Set-Cookie")).Split(';')[0];

        using var forgedReq = new HttpRequestMessage(HttpMethod.Get, "http://192.168.31.88:83/app?hot=1");
        forgedReq.Headers.Add("Cookie", $"__harbor_preview=port={localDevPort}");
        using var forgedResp = await rawClient.SendAsync(forgedReq);
        Assert.Equal(HttpStatusCode.Unauthorized, forgedResp.StatusCode);

        using var proxyReq = new HttpRequestMessage(HttpMethod.Get, "http://192.168.31.88:83/app?hot=1");
        proxyReq.Headers.Add("Cookie", setCookie);
        using var proxyResp = await rawClient.SendAsync(proxyReq);
        Assert.Equal(HttpStatusCode.OK, proxyResp.StatusCode);
        Assert.Equal("hello-from-loopback-vite", await proxyResp.Content.ReadAsStringAsync());
        await dummyServerTask;
    }

    /// <summary>
    /// 启动连接真实 Unix 域套接字 HostAgent 的测试微内核并完成初始管理员引导
    /// </summary>
    /// <returns>异步启动任务</returns>
    private async Task StartClusterAsync()
    {
        var socketPath = Path.Combine(_tempDir, "host-agent.sock");
        _hostAgent = new HostAgentServer(socketPath);
        await _hostAgent.StartAsync();

        _app = await KernelApplication.BuildInitializedAsync(
            [],
            opts =>
            {
                opts.DataDirectory = _tempDir;
                opts.HostAgentSocketPath = socketPath;
            },
            bindKestrelPorts: false,
            configureBuilder: b => b.WebHost.UseTestServer());
        await _app.StartAsync();
        _client = _app.GetTestClient();
        _client.BaseAddress = new Uri("http://localhost:81/api/");
        await SendJsonAsync(
            "auth/bootstrap",
            """{"username":"admin","displayName":"OS Admin","password":"password123"}""");
    }

    /// <summary>
    /// 发送 JSON 请求并断言响应状态码及解析返回 JSON
    /// </summary>
    /// <param name="path">相对 API 路径</param>
    /// <param name="body">可选 JSON 请求体</param>
    /// <param name="status">期望 HTTP 状态码</param>
    /// <param name="method">显式 HTTP 方法</param>
    /// <returns>解析后的 JsonElement 克隆</returns>
    private async Task<JsonElement> SendJsonAsync(string path, string? body = null, int status = 200, string? method = null)
    {
        using var response = await SendRawAsync(path, body, status, method);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    /// <summary>
    /// 发送原始 HTTP 请求并自动维护测试会话 Cookie
    /// </summary>
    /// <param name="path">相对 API 路径</param>
    /// <param name="body">可选 JSON 请求体</param>
    /// <param name="status">期望 HTTP 状态码</param>
    /// <param name="method">显式 HTTP 方法</param>
    /// <returns>HTTP 响应消息</returns>
    private async Task<HttpResponseMessage> SendRawAsync(string path, string? body = null, int status = 200, string? method = null)
    {
        var request = new HttpRequestMessage(new HttpMethod(method ?? (body is null ? "GET" : "POST")), path);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        var response = await _client!.SendAsync(request);
        Assert.Equal(status, (int)response.StatusCode);
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            _client.DefaultRequestHeaders.Remove("Cookie");
            _client.DefaultRequestHeaders.Add("Cookie", Assert.Single(cookies).Split(';')[0]);
        }

        return response;
    }
}
