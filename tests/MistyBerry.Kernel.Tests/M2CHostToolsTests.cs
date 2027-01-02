using System.Text;
using System.Text.Json;
using MistyBerry.HostAgent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证 M2-C 防火墙 30 秒自动回滚事务与宿主机磁盘拓扑及 SMART 诊断接口
/// </summary>
public sealed class M2CHostToolsTests : IAsyncDisposable
{
    /// <summary>
    /// 隔离测试数据目录
    /// </summary>
    private readonly string _tempDir = Directory.CreateTempSubdirectory("mistyberry-m2c-").FullName;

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
    /// 验证宿主机磁盘拓扑与 SMART 诊断接口以及操作审计日志接口
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task DisksTopologySmartAndJournalExecuteCleanly()
    {
        await StartClusterAsync();

        var topo = await SendJsonAsync("system/host/disks/topology");
        Assert.True(topo.GetProperty("capabilities").GetProperty("hostAgentConnected").GetBoolean());
        _ = await SendJsonAsync("system/host/disks/smart?includeStandby=false");
        _ = await SendJsonAsync("system/host/disks/operations/journal");
    }

    /// <summary>
    /// 启动测试微内核与特权 HostAgent 守护进程并引导管理员会话
    /// </summary>
    /// <returns>异步启动任务</returns>
    private async Task StartClusterAsync()
    {
        var socketPath = Path.Combine(_tempDir, "host-agent.sock");
        _hostAgent = new HostAgentServer(socketPath, authTokenFile: socketPath + ".token");
        await _hostAgent.StartAsync();

        _app = await KernelApplication.BuildInitializedAsync(
            ["--MistyBerry:HostAgentAuthTokenFile=" + _hostAgent.AuthTokenFile],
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
        _client.DefaultRequestHeaders.Add("Origin", "http://localhost:81");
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
