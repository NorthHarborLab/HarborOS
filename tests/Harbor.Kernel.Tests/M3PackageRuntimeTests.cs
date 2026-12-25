using System.Net;
using System.Text;
using System.Text.Json;
using Harbor.Crypto;
using Harbor.Packager;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Xunit;

namespace Harbor.Kernel.Tests;

/// <summary>
/// 验证 M3 .hpkg 签名校验安装, :82 静态沙箱隔离, 双 UDS 按需冷启动唤醒, 系统能力网关动态授权与卸载闭环
/// </summary>
public sealed class M3PackageRuntimeTests : IAsyncDisposable
{
    /// <summary>
    /// 隔离测试数据根目录
    /// </summary>
    private readonly string _tempDir = Directory.CreateTempSubdirectory("harbor-m3-").FullName;

    /// <summary>
    /// 测试微内核宿主实例
    /// </summary>
    private WebApplication? _app;

    /// <summary>
    /// 管理员测试 HTTP 客户端
    /// </summary>
    private HttpClient? _client;

    /// <summary>
    /// 停止测试宿主及全部按需唤醒的软件包进程并清理临时目录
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
    /// 验证未信任签名拦截, 信任发布者后安装全栈 .hpkg, 按需唤醒 UDS 后端, 借用 kernel-sdk.sock 能力与动态撤权/授权及干净卸载
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task FullStackHpkgInstallOnDemandWakeDualUdsCapabilitiesAndUninstallWorkEndToEnd()
    {
        await StartKernelAsync();
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");

        await SendJsonAsync(
            "system/secrets",
            """{"secretKey":"demo_db_pwd","name":"Demo DB Password","category":"database","description":"Test","plaintext":"s3cr3t-pg-pass","allowedAppIds":["hello-uds"]}""",
            201);

        var (pubPem, privPem) = PackageSigner.GenerateKeyPair();
        var hpkgBytes = BuildPythonUdsFullStackHpkg(privPem, pubPem);
        var base64Hpkg = Convert.ToBase64String(hpkgBytes);

        var untrusted = await SendJsonAsync(
            "system/apps/install",
            $$"""{"fileName":"hello-uds-1.0.0.hpkg","contentBase64":"{{base64Hpkg}}","grantedCapabilities":["notifications.send"]}""",
            403);
        Assert.Equal("hpkg_untrusted_publisher", untrusted.GetProperty("code").GetString());

        var trustedPub = await SendJsonAsync(
            "system/apps/publishers",
            JsonSerializer.Serialize(
                new Harbor.Kernel.Contracts.TrustPublisherInput("ThirdParty Lab", pubPem),
                Harbor.Kernel.Contracts.KernelJsonContext.Default.TrustPublisherInput),
            201);
        Assert.Equal(PackageSigner.ComputeKeyId(pubPem), trustedPub.GetProperty("keyId").GetString());

        var installed = await SendJsonAsync(
            "system/apps/install",
            $$"""{"fileName":"hello-uds-1.0.0.hpkg","contentBase64":"{{base64Hpkg}}","grantedCapabilities":["notifications.send"]}""",
            201);
        Assert.Equal("hello-uds", installed.GetProperty("appId").GetString());
        Assert.Equal("stopped", installed.GetProperty("runtimeState").GetString());

        var catalog = await SendJsonAsync("desktop/catalog");
        var appEntry = catalog.GetProperty("items").EnumerateArray()
            .First(i => i.GetProperty("id").GetString() == "hello-uds");
        Assert.Equal("http://192.168.1.232:82/packages/hello-uds/1.0.0/index.html", appEntry.GetProperty("entryUrl").GetString());

        using var rawClient = _app!.GetTestClient();
        using var webResp = await rawClient.GetAsync("http://192.168.1.232:82/packages/hello-uds/1.0.0/index.html");
        Assert.Equal(HttpStatusCode.OK, webResp.StatusCode);
        Assert.Contains("Hello UDS Sandbox", await webResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using var serverBlocked = await rawClient.GetAsync("http://192.168.1.232:82/packages/hello-uds/1.0.0/linux-x64/hello-server");
        Assert.Equal(HttpStatusCode.NotFound, serverBlocked.StatusCode);

        var coldWake = await SendJsonAsync("apps/hello-uds/echo");
        Assert.Equal("admin", coldWake.GetProperty("caller").GetString());
        Assert.Equal("hello-uds", coldWake.GetProperty("sdkContext").GetProperty("appId").GetString());
        Assert.True(coldWake.GetProperty("noticeSent").GetBoolean());

        var inbox = await SendJsonAsync("desktop/inbox");
        Assert.Contains(
            inbox.GetProperty("items").EnumerateArray(),
            m => m.GetProperty("source").GetString() == "hello-uds");

        var overviewRunning = await SendJsonAsync("system/apps/overview");
        var runningDto = overviewRunning.GetProperty("installed").EnumerateArray()
            .First(a => a.GetProperty("appId").GetString() == "hello-uds");
        Assert.Equal("running", runningDto.GetProperty("runtimeState").GetString());
        Assert.True(runningDto.GetProperty("pid").GetInt32() > 0);

        var deniedSecret = await SendJsonAsync("apps/hello-uds/read-secret", status: 403);
        Assert.Equal("capability_denied", deniedSecret.GetProperty("code").GetString());

        await SendJsonAsync(
            "system/apps/hello-uds",
            """{"enabled":true,"grantedCapabilities":["notifications.send","secrets.read"]}""",
            200,
            "PUT");

        var allowedSecret = await SendJsonAsync("apps/hello-uds/read-secret");
        Assert.Equal("s3cr3t-pg-pass", allowedSecret.GetProperty("plaintext").GetString());

        var stopped = await SendJsonAsync("system/apps/hello-uds/runtime", """{"action":"stop"}""");
        Assert.Equal("stopped", stopped.GetProperty("runtimeState").GetString());

        await SendRawAsync("system/apps/hello-uds", null, 204, "DELETE");
        using var afterUninstall = await rawClient.GetAsync("http://192.168.1.232:82/packages/hello-uds/1.0.0/index.html");
        Assert.Equal(HttpStatusCode.NotFound, afterUninstall.StatusCode);
    }

    /// <summary>
    /// 构建包含前端静态页与真实 Unix 域套接字双端通信后端脚本的签名 .hpkg 字节数组
    /// </summary>
    /// <param name="privateKeyPem">签名私钥</param>
    /// <param name="publicKeyPem">签名公钥</param>
    /// <returns>.hpkg 归档字节</returns>
    private byte[] BuildPythonUdsFullStackHpkg(string privateKeyPem, string publicKeyPem)
    {
        var pkgSrc = Path.Combine(_tempDir, "pkg-src");
        Directory.CreateDirectory(Path.Combine(pkgSrc, "web"));
        Directory.CreateDirectory(Path.Combine(pkgSrc, "server", "linux-x64"));

        File.WriteAllText(
            Path.Combine(pkgSrc, "manifest.json"),
            """
            {
              "schemaVersion": 1,
              "id": "hello-uds",
              "name": "Hello UDS",
              "description": "Dual-UDS integration test package",
              "version": "1.0.0",
              "icon": "lucide:blocks",
              "webEntry": "index.html",
              "defaultSize": { "width": 800, "height": 600 },
              "minSize": { "width": 480, "height": 360 },
              "capabilities": ["notifications.send", "secrets.read"],
              "backend": { "entrypoint": "hello-server", "idleTimeoutSeconds": 120 },
              "locales": {
                "zh-CN": { "name": "双套接字测试包", "description": "验证按需唤醒与能力借用" },
                "en-US": { "name": "Hello UDS", "description": "Verifies dual-UDS wake and SDK bridge" }
              }
            }
            """);

        File.WriteAllText(
            Path.Combine(pkgSrc, "web", "index.html"),
            "<!doctype html><html><body><h1>Hello UDS Sandbox</h1></body></html>");

        const string pyServer = """
            #!/usr/bin/env python3
            import http.client, json, os, socket, socketserver, http.server

            APP_SOCK = os.environ["HARBOR_APP_SOCKET"]
            SDK_SOCK = os.environ["HARBOR_KERNEL_SDK_SOCKET"]
            TOKEN = os.environ["HARBOR_APP_INSTANCE_TOKEN"]

            class UdsConn(http.client.HTTPConnection):
                def __init__(self, sock_path):
                    super().__init__("localhost")
                    self.sock_path = sock_path
                def connect(self):
                    self.sock = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
                    self.sock.connect(self.sock_path)

            def call_sdk(method, path, body=None):
                conn = UdsConn(SDK_SOCK)
                headers = {"Authorization": f"Bearer {TOKEN}"}
                payload = None
                if body is not None:
                    payload = json.dumps(body).encode("utf-8")
                    headers["Content-Type"] = "application/json"
                conn.request(method, path, body=payload, headers=headers)
                resp = conn.getresponse()
                data = resp.read().decode("utf-8")
                conn.close()
                return resp.status, (json.loads(data) if data else {})

            class Handler(http.server.BaseHTTPRequestHandler):
                def log_message(self, fmt, *args):
                    pass
                def do_GET(self):
                    caller = self.headers.get("X-Harbor-Username", "")
                    if self.path.startswith("/echo"):
                        _, ctx = call_sdk("GET", "/sdk/v1/context")
                        st, _ = call_sdk("POST", "/sdk/v1/notifications/send", {
                            "title": "Hello from .hpkg",
                            "body": f"Woken by {caller}",
                            "severity": "info"
                        })
                        out = json.dumps({"caller": caller, "sdkContext": ctx, "noticeSent": st < 300}).encode("utf-8")
                        self.send_response(200)
                        self.send_header("Content-Type", "application/json")
                        self.send_header("Content-Length", str(len(out)))
                        self.end_headers()
                        self.wfile.write(out)
                    elif self.path.startswith("/read-secret"):
                        st, body = call_sdk("GET", "/sdk/v1/secrets/demo_db_pwd")
                        out = json.dumps(body).encode("utf-8")
                        self.send_response(st)
                        self.send_header("Content-Type", "application/json")
                        self.send_header("Content-Length", str(len(out)))
                        self.end_headers()
                        self.wfile.write(out)
                    else:
                        self.send_response(404)
                        self.end_headers()

            if os.path.exists(APP_SOCK):
                os.unlink(APP_SOCK)

            class UnixHttpServer(socketserver.UnixStreamServer):
                allow_reuse_address = True

            with UnixHttpServer(APP_SOCK, Handler) as srv:
                srv.serve_forever()
            """;

        File.WriteAllText(
            Path.Combine(pkgSrc, "server", "linux-x64", "hello-server"),
            pyServer.Replace("\r\n", "\n", StringComparison.Ordinal));

        using var ms = new MemoryStream();
        HpkgArchiveBuilder.PackDirectory(pkgSrc, ms, privateKeyPem, publicKeyPem);
        return ms.ToArray();
    }

    /// <summary>
    /// 启动测试微内核并引导初始管理员会话
    /// </summary>
    /// <returns>异步启动任务</returns>
    private async Task StartKernelAsync()
    {
        _app = await KernelApplication.BuildInitializedAsync(
            [],
            opts =>
            {
                opts.DataDirectory = _tempDir;
            },
            bindKestrelPorts: false,
            configureBuilder: b => b.WebHost.UseTestServer());
        await _app.StartAsync();
        _client = _app.GetTestClient();
        _client.BaseAddress = new Uri("http://192.168.1.232:81/api/");
        await SendJsonAsync(
            "auth/bootstrap",
            """{"username":"admin","displayName":"OS Admin","password":"password123"}""");
    }

    /// <summary>
    /// 发送 JSON 请求并断言响应状态码及解析返回 JSON
    /// </summary>
    /// <param name="path">相对路径</param>
    /// <param name="body">JSON 请求体</param>
    /// <param name="status">期望状态码</param>
    /// <param name="method">HTTP 方法</param>
    /// <returns>解析后的 JsonElement 克隆</returns>
    private async Task<JsonElement> SendJsonAsync(string path, string? body = null, int status = 200, string? method = null)
    {
        using var resp = await SendRawAsync(path, body, status, method);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    /// <summary>
    /// 发送原始 HTTP 请求并自动维护会话 Cookie
    /// </summary>
    /// <param name="path">相对路径</param>
    /// <param name="body">请求体</param>
    /// <param name="status">期望状态码</param>
    /// <param name="method">HTTP 方法</param>
    /// <returns>HTTP 响应</returns>
    private async Task<HttpResponseMessage> SendRawAsync(string path, string? body = null, int status = 200, string? method = null)
    {
        var req = new HttpRequestMessage(new HttpMethod(method ?? (body is null ? "GET" : "POST")), path);
        if (body is not null)
        {
            req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        var resp = await _client!.SendAsync(req);
        Assert.Equal(status, (int)resp.StatusCode);
        if (resp.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            _client.DefaultRequestHeaders.Remove("Cookie");
            _client.DefaultRequestHeaders.Add("Cookie", Assert.Single(cookies).Split(';')[0]);
        }

        return resp;
    }
}
