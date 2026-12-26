using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Harbor.Kernel.SystemTools;
using Harbor.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Harbor.Kernel.Tests;

/// <summary>
/// 通过真实请求管道验证系统工具和数据库
/// </summary>
public sealed class M2SystemToolsTests : IAsyncDisposable
{
    /// <summary>
    /// 测试数据目录
    /// </summary>
    private readonly string directory = Directory.CreateTempSubdirectory("harbor-tools-").FullName;

    /// <summary>
    /// 测试服务
    /// </summary>
    private WebApplication app = null!;

    /// <summary>
    /// 桌面客户端
    /// </summary>
    private HttpClient client = null!;

    /// <summary>
    /// 启动独立数据库及管理员会话
    /// </summary>
    /// <returns>启动任务</returns>
    private async Task Start()
    {
        app = await KernelApplication.BuildInitializedAsync([], o => o.DataDirectory = directory, false, b =>
        {
            b.WebHost.UseTestServer();
            b.Services.AddSingleton(_ => new HttpClient(new Upstream()));
        });
        await app.StartAsync();
        client = app.GetTestClient();
        client.BaseAddress = new Uri("http://localhost:81/api/");
        await Send("auth/bootstrap", """{"username":"root","displayName":"管理员","password":"password1"}""");
    }

    /// <summary>
    /// 释放服务并清理临时文件
    /// </summary>
    /// <returns>释放任务</returns>
    public async ValueTask DisposeAsync()
    {
        client?.Dispose();
        if (app != null)
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }

        Directory.Delete(directory, true);
    }

    /// <summary>
    /// 发出桌面请求并跟踪会话
    /// </summary>
    /// <param name="path">接口地址</param>
    /// <param name="body">请求内容</param>
    /// <param name="status">预期状态</param>
    /// <param name="method">请求方法</param>
    /// <returns>响应数据</returns>
    private async Task<JsonElement> Send(string path, string? body = null, int status = 200, string? method = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method ?? (body == null ? "GET" : "POST")), path);
        if (body != null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request);
        Assert.Equal(status, (int)response.StatusCode);
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            client.DefaultRequestHeaders.Remove("Cookie");
            client.DefaultRequestHeaders.Add("Cookie", Assert.Single(cookies).Split(';')[0]);
        }

        if (status == 204)
        {
            return default;
        }

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    /// <summary>
    /// 测试密钥请求
    /// </summary>
    private const string Secret = """
        {"secretKey":"ApiKey","name":"key","category":"ai","description":"","allowedAppIds":["worker"],"plaintext":"private-value"}
        """;

    /// <summary>
    /// 检查明文隔离及授权应用和解密审计
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task VaultPreservesCiphertextAndAuditsReveal()
    {
        await Start();
        var record = await Send("system/secrets", Secret, 201);
        Assert.False(record.TryGetProperty("plaintext", out _));
        await Send("system/secrets", Secret, 409);
        var path = "system/secrets/" + record.GetProperty("id").GetString();
        var db = app.Services.GetRequiredKeyedService<SqliteDatabase>("Secrets");
        var before = await db.QueryScalarStringAsync("SELECT hex(ciphertext) FROM secret_records");
        var updated = await Send(path, """
            {"name":"renamed","category":"ai","description":"","allowedAppIds":["worker"],"plaintext":""}
            """, 200, "PUT");
        Assert.False(updated.TryGetProperty("plaintext", out _));
        Assert.Equal(before, await db.QueryScalarStringAsync("SELECT hex(ciphertext) FROM secret_records"));
        Assert.DoesNotContain("private-value", (await Send("system/secrets")).GetRawText());
        var vault = app.Services.GetRequiredService<SecretVaultService>();
        Assert.Null(await vault.TryResolveSecretByKeyAsync("apikey", "work", default));
        Assert.Equal("private-value", await vault.TryResolveSecretByKeyAsync("apikey", "worker", default));
        var reveal = await Send(path + "/reveal", method: "POST");
        Assert.Equal("private-value", reveal.GetProperty("plaintext").GetString());
        var page = await Send("system/audit/events?category=secret&search=secret.revealed");
        Assert.Equal("secret.revealed", Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("action").GetString());
        Assert.DoesNotContain("private-value", page.GetRawText());
        Assert.True(File.Exists(Path.Combine(directory, "system", $"os_audit_{DateTimeOffset.UtcNow:yyyy_MM}.db")));
        await Send(path, status: 204, method: "DELETE");
    }

    /// <summary>
    /// 检查跨月分文件和世界时筛选
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task AuditRollsByUtcMonth()
    {
        await Start();
        var store = app.Services.GetRequiredService<RollingAuditStore>();
        var time = new DateTimeOffset(2024, 3, 1, 1, 0, 0, TimeSpan.FromHours(2));
        await store.RecordAsync("probe", "first", "user", null, "", "success", "", "", time);
        await store.RecordAsync("probe", "second", "user", null, "", "success", "", "", time.AddHours(1));
        var months = (await Send("system/audit/months")).GetProperty("months").EnumerateArray().Select(m => m.GetString()).ToArray();
        Assert.True(Array.IndexOf(months, "2024-03") < Array.IndexOf(months, "2024-02"));
        foreach (var month in new[] { "2024-02", "2024-03" })
        {
            Assert.Contains(month, months);
            Assert.True(File.Exists(Path.Combine(directory, "system", $"os_audit_{month.Replace('-', '_')}.db")));
            var page = await Send("system/audit/events?month=" + month + "&category=probe");
            Assert.Equal(month, page.GetProperty("activeMonth").GetString());
            Assert.Equal(month == "2024-02" ? "first" : "second",
                Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("action").GetString());
        }

        await Send("system/audit/events?month=2024-13", status: 400);
    }

    /// <summary>
    /// 验证步进范围列表星期与闰日
    /// </summary>
    [Fact]
    public void CronComputesNextMinute()
    {
        var start = new DateTimeOffset(2024, 2, 28, 23, 50, 59, TimeSpan.Zero);
        Assert.True(CronScheduleParser.TryComputeNextUtc("*/15 * * * *", start, out var midnight));
        Assert.Equal(new DateTimeOffset(2024, 2, 29, 0, 0, 0, TimeSpan.Zero), midnight);
        Assert.True(CronScheduleParser.TryComputeNextUtc("5,10 1-3 * * 4", start, out var next));
        Assert.Equal(midnight.AddMinutes(65), next);
        Assert.True(CronScheduleParser.TryComputeNextUtc("0 0 29 2 *", midnight, out var leap));
        Assert.Equal(midnight.AddYears(4), leap);
        foreach (var invalid in new[] { "*/0 * * * *", "0 0 31 2 *", "* 24 * * *", "0 * * * 8", "0 3 * *" })
        {
            Assert.False(CronScheduleParser.TryComputeNextUtc(invalid, start, out _));
        }
    }

    /// <summary>
    /// 等待后台轮询执行到期任务并检查后续计划
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task ScheduledCleanupAdvancesNextRun()
    {
        await Start();
        var db = app.Services.GetRequiredService<SqliteDatabase>();
        var start = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await db.ExecuteWriteAsync("""
            INSERT INTO sessions(id,account_id,token_hash,user_agent,client_ip,expires_at_ms,created_at_ms)
            SELECT 1,id,'expired','','',1,0 FROM accounts;
            UPDATE cron_jobs SET next_run_ms=0;
            """);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        while (await db.QueryScalarInt64Async("SELECT COUNT(*) FROM cron_runs WHERE trigger_kind='scheduled'") == 0)
        {
            await Task.Delay(250, timeout.Token);
        }

        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT COUNT(*) FROM sessions WHERE token_hash='expired'"));
        Assert.Equal("success", await db.QueryScalarStringAsync("SELECT last_status FROM cron_jobs"));
        Assert.True(await db.QueryScalarInt64Async("SELECT next_run_ms FROM cron_jobs") > start);
    }

    /// <summary>
    /// 检查手动巡检历史与个人已读状态
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task HeartbeatAndReceipts()
    {
        await Start();
        var seed = Assert.Single((await Send("system/tasks")).GetProperty("items").EnumerateArray());
        Assert.Equal("0 3 * * *", seed.GetProperty("cronExpression").GetString());
        const string job = """
            {"name":"beat","cronExpression":"0 1 * * *","targetEndpoint":"system://inbox.heartbeat","payloadJson":null,"enabled":true}
            """;
        await Send("system/tasks", job.Replace("0 1", "60 1"), 400);
        var path = "system/tasks/" + (await Send("system/tasks", job, 201)).GetProperty("id").GetString();
        var run = await Send(path + "/run", method: "POST");
        Assert.Equal("success", run.GetProperty("status").GetString());
        var history = Assert.Single((await Send(path + "/runs")).GetProperty("items").EnumerateArray());
        Assert.Equal(run.GetProperty("id").GetString(), history.GetProperty("id").GetString());
        var inbox = await Send("desktop/inbox");
        Assert.Equal(1, inbox.GetProperty("unreadCount").GetInt32());
        var id = inbox.GetProperty("items")[0].GetProperty("id").GetString();
        await Send($"desktop/inbox/{id}/read", status: 204, method: "POST");
        Assert.Equal(0, (await Send("desktop/inbox")).GetProperty("unreadCount").GetInt32());
        await Send("system/notifications/channels", """
            {"name":"hook","kind":"webhook","endpointOrTarget":"https://test.invalid/hook","minSeverity":"warning","enabled":true}
            """, 201);
        await Send("system/notifications/test", """{"title":"test","body":"body","severity":"warning"}""");
        Assert.Equal(1, (await Send("desktop/inbox")).GetProperty("unreadCount").GetInt32());
        await Send("desktop/inbox/read-all", status: 204, method: "POST");
        Assert.Equal(0, (await Send("desktop/inbox")).GetProperty("unreadCount").GetInt32());
        await LoginMember();
        Assert.Equal(1, (await Send("desktop/inbox")).GetProperty("unreadCount").GetInt32());
    }

    /// <summary>
    /// 创建并登录仅有调试权限的用户
    /// </summary>
    /// <returns>切换任务</returns>
    private async Task LoginMember()
    {
        await Send("system/users", """
            {"username":"alex","password":"password2","displayName":"Alex","isAdmin":false,"allowSudo":false,"grantedAppIds":["ai-playground"]}
            """, 201);
        await Send("auth/login", """{"username":"alex","password":"password2"}""");
    }

    /// <summary>
    /// 创建含单价的默认模型
    /// </summary>
    /// <param name="url">供应商地址</param>
    /// <returns>供应商标识</returns>
    private async Task<string> ConfigureAi(string url)
    {
        var provider = await Send("system/ai/providers", $$"""
            {"name":"demo","protocol":"openai-compatible","baseUrl":"{{url}}","secretKeyRef":"apikey","enabled":true}
            """, 201);
        var id = provider.GetProperty("id").GetString()!;
        var model = await Send("system/ai/models", $$"""
            {"providerId":"{{id}}","logicalName":"demo","upstreamModel":"actual","inputPricePer1M":"1.25",
             "outputPricePer1M":"3.15","isDefault":true,"enabled":true}
            """, 201);
        Assert.Equal("1.25", model.GetProperty("inputPricePer1M").GetString());
        return id;
    }

    /// <summary>
    /// 调试请求体
    /// </summary>
    private const string Prompt = """{"modelLogicalName":"demo","messages":[{"role":"user","content":"hello"}]}""";

    /// <summary>
    /// 验证离线模型精确计费和跨软件授权
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task MockLedgerAndAccess()
    {
        await Start();
        await Send("system/secrets", Secret, 201);
        await ConfigureAi("mock://local");
        var reply = await Send("system/ai/chat", Prompt);
        Assert.Contains("hello", reply.GetProperty("reply").GetString());
        var cost = (reply.GetProperty("promptTokens").GetInt32() * 1.25m +
            reply.GetProperty("completionTokens").GetInt32() * 3.15m) / 1_000_000m;
        Assert.Equal(cost, decimal.Parse(reply.GetProperty("costDecimal").GetString()!, CultureInfo.InvariantCulture));
        await Send("system/ai/chat", Prompt);
        var ledger = await Send("system/ai/invocations");
        Assert.Equal(2, ledger.GetProperty("items").GetArrayLength());
        Assert.Equal(2 * cost, decimal.Parse(ledger.GetProperty("totalCostDecimal").GetString()!, CultureInfo.InvariantCulture));
        await LoginMember();
        await Send("system/ai/config");
        await Send("system/ai/chat", Prompt);
        await Send("system/ai/invocations", status: 403);
        Assert.Equal("app_access_denied", (await Send("system/secrets", status: 403)).GetProperty("code").GetString());
    }

    /// <summary>
    /// 检查兼容请求及上游失败记账
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task CompatibleChatAndFailure()
    {
        await Start();
        await Send("system/secrets", Secret, 201);
        var id = await ConfigureAi("https://test.invalid/v1/");
        var result = await Send("system/ai/chat", Prompt);
        Assert.Equal("response", result.GetProperty("reply").GetString());
        Assert.Equal(17, result.GetProperty("promptTokens").GetInt32());
        Assert.Equal(9, result.GetProperty("completionTokens").GetInt32());
        await Send("system/ai/providers/" + id, """
            {"name":"demo","protocol":"openai-compatible","baseUrl":"https://test.invalid/fail","enabled":true}
            """, 200, "PUT");
        await Send("system/ai/chat", Prompt, 502);
        var ledger = await Send("system/ai/invocations");
        Assert.Equal("failed", ledger.GetProperty("items")[0].GetProperty("status").GetString());
    }

    /// <summary>
    /// 验证个人与服务分区隔离、文件夹增删改重加密及服务端 SSH 密钥生成
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task SecretScopesFoldersAndSshGeneration()
    {
        await Start();
        var serviceSecret = await Send("system/secrets", """
            {"secretKey":"ai/openai","name":"openai","category":"apiKey","description":"","allowedAppIds":[],"plaintext":"{\"apiKey\":\"svc\"}","scope":"service"}
            """, 201);
        Assert.Equal("service", serviceSecret.GetProperty("scope").GetString());

        var sshGenerated = await Send("system/secrets", """
            {"secretKey":"ssh/node1","name":"node1","category":"ssh","description":"","allowedAppIds":[],"plaintext":null,"scope":"personal","generate":true}
            """, 201);
        Assert.Equal("personal", sshGenerated.GetProperty("scope").GetString());

        var sshPass = await Send("system/secrets", """
            {"secretKey":"ssh/pass1","name":"pass1","category":"sshPassword","description":"","allowedAppIds":[],"plaintext":null,"scope":"personal","generate":true}
            """, 201);
        Assert.Equal("personal", sshPass.GetProperty("scope").GetString());

        var serviceList = await Send("system/secrets?scope=service");
        Assert.Single(serviceList.GetProperty("items").EnumerateArray());
        Assert.Equal("ai/openai", serviceList.GetProperty("items")[0].GetProperty("secretKey").GetString());

        var personalList = await Send("system/secrets?scope=personal");
        Assert.Equal(2, personalList.GetProperty("items").GetArrayLength());

        var allList = await Send("system/secrets?scope=all");
        Assert.Equal(3, allList.GetProperty("items").GetArrayLength());

        var sshReveal = await Send("system/secrets/" + sshGenerated.GetProperty("id").GetString() + "/reveal", method: "POST");
        using (var sshDoc = JsonDocument.Parse(sshReveal.GetProperty("plaintext").GetString()!))
        {
            Assert.Contains("PRIVATE KEY", sshDoc.RootElement.GetProperty("privateKey").GetString());
            Assert.StartsWith("ecdsa-sha2-nistp256 ", sshDoc.RootElement.GetProperty("publicKey").GetString());
        }

        await Send("system/secrets/folders", """
            {"path":"empty-dir","scope":"service"}
            """, 201);
        await Send("system/secrets/folders?path=ai&scope=service", status: 409, method: "DELETE");
        var renamed = await Send("system/secrets/folders", """
            {"path":"ai","name":"llm","scope":"service"}
            """, 200, "PUT");
        Assert.Equal(1, renamed.GetProperty("affectedCount").GetInt32());

        var revealedRenamed = await Send("system/secrets/" + serviceSecret.GetProperty("id").GetString() + "/reveal", method: "POST");
        Assert.Equal("llm/openai", revealedRenamed.GetProperty("secretKey").GetString());
        Assert.Equal("{\"apiKey\":\"svc\"}", revealedRenamed.GetProperty("plaintext").GetString());

        await Send("system/secrets/folders?path=empty-dir&scope=service", status: 200, method: "DELETE");

        var sshProfile = await Send("system/terminal/profiles", """
            {"name":"node1","host":"127.0.0.1","port":22,"username":"dev","authKind":"key","secretKeyRef":"personal:ssh/node1","defaultDirectory":"~"}
            """, 201);
        var profileId = sshProfile.GetProperty("id").GetString();
        Assert.False(string.IsNullOrWhiteSpace(profileId));
        var ticket = await Send("system/terminal/ticket", $$"""
            {"profileId":"{{profileId}}","cwd":"~"}
            """, 200);
        Assert.False(string.IsNullOrWhiteSpace(ticket.GetProperty("ticket").GetString()));
    }

    /// <summary>
    /// 离线检查上游协议并模拟网络故障
    /// </summary>
    private sealed class Upstream : HttpMessageHandler
    {
        /// <summary>
        /// 拦截外部请求
        /// </summary>
        /// <param name="request">上游请求</param>
        /// <param name="cancellationToken">取消信号</param>
        /// <returns>测试响应</returns>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath != "/v1/chat/completions")
            {
                throw new HttpRequestException();
            }

            Assert.Equal("Bearer private-value", request.Headers.Authorization?.ToString());
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Assert.Equal("actual", body.RootElement.GetProperty("model").GetString());
            Assert.Equal("hello", body.RootElement.GetProperty("messages")[0].GetProperty("content").GetString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"choices":[{"message":{"role":"assistant","content":"response"}}],"usage":{"prompt_tokens":17,"completion_tokens":9}}
                    """, Encoding.UTF8, "application/json")
            };
        }
    }
}
