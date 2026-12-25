using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Harbor.HostAgent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Xunit;

namespace Harbor.Kernel.Tests;

/// <summary>
/// 验证 M2-C 反向代理网关, 在线 VACUUM INTO 加密备份, 30 秒自动回滚防火墙, 磁盘拓扑 SMART 与交互式终端 WebSocket
/// </summary>
public sealed class M2CHostToolsTests : IAsyncDisposable
{
    /// <summary>
    /// 隔离测试数据目录
    /// </summary>
    private readonly string _tempDir = Directory.CreateTempSubdirectory("harbor-m2c-").FullName;

    /// <summary>
    /// 内嵌宿主机特权守护服务
    /// </summary>
    private HostAgentServer? _hostAgent;

    /// <summary>
    /// 测试微内核宿主实例
    /// </summary>
    private WebApplication? _app;

    /// <summary>
    /// 管理员测试 HTTP 客户端
    /// </summary>
    private HttpClient? _client;

    /// <summary>
    /// 停止测试微内核与守护进程并清理临时目录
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
    /// 验证反向代理网关路由健康探测, Caddy/Nginx 配置导出与五库在线 VACUUM INTO 加密备份及口令完整性校验
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task GatewayHealthProbeConfigExportAndOnlineEncryptedBackupVerifyEndToEnd()
    {
        await StartClusterAsync();

        using var upstreamListener = new TcpListener(IPAddress.Loopback, 0);
        upstreamListener.Start();
        var upstreamPort = ((IPEndPoint)upstreamListener.LocalEndpoint).Port;
        var upstreamTask = Task.Run(async () =>
        {
            using var tcp = await upstreamListener.AcceptTcpClientAsync();
            await using var stream = tcp.GetStream();
            var buf = new byte[512];
            _ = await stream.ReadAsync(buf);
            await stream.WriteAsync(Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"));
        });

        var route = await SendJsonAsync(
            "system/gateway/routes",
            $$"""{"name":"Local App","domain":"app.harbor.local","pathPrefix":"/","upstreamUrl":"http://127.0.0.1:{{upstreamPort}}","tlsMode":"auto","certSecretRef":null,"preserveHost":true,"websocketEnabled":true,"enabled":true}""",
            201);
        var routeId = route.GetProperty("id").GetString()!;

        var probe = await SendJsonAsync($"system/gateway/routes/{routeId}/probe", "{}");
        Assert.True(probe.GetProperty("healthy").GetBoolean());
        Assert.Equal(200, probe.GetProperty("statusCode").GetInt32());
        await upstreamTask;

        var caddy = await SendJsonAsync("system/gateway/config-preview?engine=caddy");
        Assert.Contains("app.harbor.local", caddy.GetProperty("configText").GetString(), StringComparison.Ordinal);
        var nginx = await SendJsonAsync("system/gateway/config-preview?engine=nginx");
        Assert.Contains("proxy_set_header Upgrade", nginx.GetProperty("configText").GetString(), StringComparison.Ordinal);

        await SendJsonAsync("system/files/text", """{"relativePath":"config.yaml","content":"env: prod"}""", 200, "PUT");
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");

        var backup = await SendJsonAsync(
            "system/backups",
            """{"name":"Nightly Snapshot","includeDatabases":true,"includeWorkspace":true,"passphrase":"correct-horse-battery"}""",
            201);
        var backupId = backup.GetProperty("id").GetString()!;
        Assert.True(backup.GetProperty("customPassphrase").GetBoolean());
        Assert.True(backup.GetProperty("sizeBytes").GetInt64() > 100);

        await SendJsonAsync(
            $"system/backups/{backupId}/verify",
            """{"passphrase":"wrong-passphrase"}""",
            400);

        var verified = await SendJsonAsync(
            $"system/backups/{backupId}/verify",
            """{"passphrase":"correct-horse-battery"}""");
        Assert.True(verified.GetProperty("valid").GetBoolean());
        var entries = verified.GetProperty("entries").EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Contains("databases/os_core.db", entries);
        Assert.Contains("databases/os_secrets.db", entries);
        Assert.Contains("databases/os_ops.db", entries);
        Assert.Contains("databases/os_ai.db", entries);
        Assert.Contains("workspace.zip", entries);

        using var dl = await _client!.GetAsync($"system/backups/{backupId}/download");
        Assert.Equal(HttpStatusCode.OK, dl.StatusCode);
        var rawBytes = await dl.Content.ReadAsByteArrayAsync();
        Assert.Equal(backup.GetProperty("sizeBytes").GetInt64(), rawBytes.LongLength);

        await SendRawAsync($"system/backups/{backupId}", null, 204, "DELETE");
    }

    /// <summary>
    /// 验证防火墙双语语义规则, 防失联保护端口注入, 30 秒待确认倒计时事务以及确认与立即回滚状态机
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task FirewallBilingualRulesProtectedPortsAndThirtySecondRollbackTransactionWork()
    {
        await StartClusterAsync();
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");

        var rule = await SendJsonAsync(
            "system/host/firewall/rules",
            """{"priority":50,"direction":"INPUT","action":"ACCEPT","protocol":"tcp","portRange":"5432","sourceCidr":"10.0.0.0/8","comment":"Postgres LAN","enabled":true}""",
            201);
        Assert.False(string.IsNullOrWhiteSpace(rule.GetProperty("summaryZh").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(rule.GetProperty("summaryEn").GetString()));

        var applied = await SendJsonAsync("system/host/firewall/apply", """{"defaultInputPolicy":"DROP"}""");
        Assert.NotEqual(JsonValueKind.Null, applied.GetProperty("pendingConfirmation").ValueKind);
        var ruleset = applied.GetProperty("generatedRuleset").GetString()!;
        Assert.Contains("--dport 22 -j ACCEPT", ruleset, StringComparison.Ordinal);
        Assert.Contains("--dport 81 -j ACCEPT", ruleset, StringComparison.Ordinal);
        Assert.Contains("5432", ruleset, StringComparison.Ordinal);

        var confirmed = await SendJsonAsync("system/host/firewall/confirm", "{}");
        Assert.Equal(JsonValueKind.Null, confirmed.GetProperty("pendingConfirmation").ValueKind);

        var secondApply = await SendJsonAsync("system/host/firewall/apply", """{"defaultInputPolicy":"ACCEPT"}""");
        Assert.NotEqual(JsonValueKind.Null, secondApply.GetProperty("pendingConfirmation").ValueKind);
        var rolledBack = await SendJsonAsync("system/host/firewall/rollback", "{}");
        Assert.Equal(JsonValueKind.Null, rolledBack.GetProperty("pendingConfirmation").ValueKind);
    }

    /// <summary>
    /// 验证宿主机磁盘拓扑与 SMART 诊断接口以及交互式终端单次票据和双向 WebSocket Shell 执行
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task DisksTopologyAndInteractiveWebSocketTerminalStreamExecuteCleanly()
    {
        await StartClusterAsync();

        var topo = await SendJsonAsync("system/host/disks/topology");
        Assert.True(topo.GetProperty("capabilities").GetProperty("hostAgentConnected").GetBoolean());
        _ = await SendJsonAsync("system/host/disks/smart?includeStandby=false");
        _ = await SendJsonAsync("system/host/disks/operations/journal");

        var profile = await SendJsonAsync(
            "system/terminal/profiles",
            """{"name":"Edge Node","host":"10.20.30.40","port":2222,"username":"ops","authKind":"key","secretKeyRef":"edge_ssh","defaultDirectory":"/srv"}""",
            201);
        Assert.Equal(2222, profile.GetProperty("port").GetInt32());

        await SendJsonAsync("system/terminal/ticket", """{"profileId":null,"sudo":true}""", 403);
        var userTicketRes = await SendJsonAsync("system/terminal/ticket", """{"profileId":null,"sudo":false}""");
        Assert.False(string.IsNullOrWhiteSpace(userTicketRes.GetProperty("wsPath").GetString()));
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        var ticketRes = await SendJsonAsync("system/terminal/ticket", """{"profileId":null}""");
        var wsPath = ticketRes.GetProperty("wsPath").GetString()!;

        var wsClient = _app!.GetTestServer().CreateWebSocketClient();
        using var ws = await wsClient.ConnectAsync(new Uri($"ws://localhost:81{wsPath}"), CancellationToken.None);

        var sendBytes = Encoding.UTF8.GetBytes("""{"type":"input","data":"echo HARBOR_M2C_PTY_OK\nexit\n"}""");
        await ws.SendAsync(sendBytes, WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);

        var combinedOutput = new StringBuilder();
        var buf = new byte[4096];
        using var readCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (ws.State == WebSocketState.Open && !readCts.IsCancellationRequested)
        {
            var received = await ws.ReceiveAsync(buf, readCts.Token);
            if (received.MessageType == WebSocketMessageType.Close)
            {
                break;
            }

            var text = Encoding.UTF8.GetString(buf, 0, received.Count);
            combinedOutput.Append(text);
            if (text.Contains("\"type\":\"exit\"", StringComparison.Ordinal))
            {
                break;
            }
        }

        Assert.Contains("HARBOR_M2C_PTY_OK", combinedOutput.ToString(), StringComparison.Ordinal);

        using var replayAttempt = await _client!.GetAsync(wsPath.Replace("/api/", "", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.Unauthorized, replayAttempt.StatusCode);
    }

    /// <summary>
    /// 启动测试微内核与特权 HostAgent 守护进程并引导管理员会话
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
    /// 发送 JSON 请求并断言状态码及解析响应 JSON
    /// </summary>
    /// <param name="path">相对路径</param>
    /// <param name="body">请求体</param>
    /// <param name="status">期望状态码</param>
    /// <param name="method">显式 HTTP 方法</param>
    /// <returns>响应 JSON 根节点克隆</returns>
    private async Task<JsonElement> SendJsonAsync(string path, string? body = null, int status = 200, string? method = null)
    {
        using var resp = await SendRawAsync(path, body, status, method);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    /// <summary>
    /// 发送原始请求并自动保存登录会话 Cookie
    /// </summary>
    /// <param name="path">相对路径</param>
    /// <param name="body">请求体</param>
    /// <param name="status">期望状态码</param>
    /// <param name="method">显式 HTTP 方法</param>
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
