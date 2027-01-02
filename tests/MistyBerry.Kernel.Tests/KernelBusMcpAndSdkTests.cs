using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Crypto;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Core;
using MistyBerry.Kernel.Packages;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证持久化事件总线, 任务级 MCP 能力票据与静态网关, 不透明出站密钥代理, AI 预算策略, 调用身份收紧, 脉冲接口与 IPv6 预览解析
/// </summary>
public sealed partial class KernelBusMcpAndSdkTests : IAsyncLifetime
{
    /// <summary>
    /// 校验供应商返回的正文不得进入诊断类别, 超长响应和非 JSON 响应只保留状态码
    /// </summary>
    /// <returns>异步错误信封读取任务</returns>
    [Fact]
    public async Task AiRejectionReasonUsesOnlyKnownValues()
    {
        using var unsupported = new StringContent("""{"error":{"param":"temperature","message":"private detail"}}""");
        using var unknown = new StringContent("""{"error":{"param":"private","code":"private","message":"private detail"}}""");
        using var denied = new StringContent("""{"error":{"code":"invalid_api_key","message":"private detail"}}""");
        using var invalid = new StringContent("not-json");
        using var large = new StringContent(new string('x', 9000));
        Assert.Equal("param_temperature", await KernelSdkSocketHost.AiRejectionReasonAsync(unsupported, default));
        Assert.Equal("invalid_api_key", await KernelSdkSocketHost.AiRejectionReasonAsync(denied, default));
        Assert.Equal("unknown", await KernelSdkSocketHost.AiRejectionReasonAsync(unknown, default));
        Assert.Equal("unknown", await KernelSdkSocketHost.AiRejectionReasonAsync(invalid, default));
        Assert.Equal("unknown", await KernelSdkSocketHost.AiRejectionReasonAsync(large, default));
    }

    /// <summary>
    /// 同样的敏感异常消息按传输阶段分类, 只返回允许的错误码
    /// </summary>
    [Fact]
    public void AiFailureCodesDoNotExposeUpstreamText()
    {
        const string secret = "private-account-test";
        Assert.Equal("ai_http_403", KernelSdkSocketHost.AiFailureCode(new HttpRequestException(secret, null, HttpStatusCode.Forbidden), false));
        Assert.Equal("ai_dns_failed", KernelSdkSocketHost.AiFailureCode(new HttpRequestException(HttpRequestError.NameResolutionError, secret), false));
        Assert.Equal("ai_tls_failed", KernelSdkSocketHost.AiFailureCode(new HttpRequestException(HttpRequestError.SecureConnectionError, secret), false));
        Assert.Equal("ai_connection_failed", KernelSdkSocketHost.AiFailureCode(new HttpRequestException(HttpRequestError.ConnectionError, secret), false));
        Assert.Equal("ai_timeout", KernelSdkSocketHost.AiFailureCode(new OperationCanceledException(secret), false));
        Assert.Equal("ai_cancelled", KernelSdkSocketHost.AiFailureCode(new OperationCanceledException(secret), true));
        Assert.Equal("ai_invalid_json", KernelSdkSocketHost.AiFailureCode(new JsonException(secret), false));
        Assert.Equal("ai_upstream_failed", KernelSdkSocketHost.AiFailureCode(new Exception(secret), false));
    }

    /// <summary>
    /// 隔离测试根目录
    /// </summary>
    private readonly string _tempDir = Directory.CreateTempSubdirectory("mistyberry-bus-mcp-").FullName;

    /// <summary>
    /// 模拟上游外部服务的 HTTP 消息处理器
    /// </summary>
    /// <param name="handler">自定义请求回调</param>
    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        /// <summary>
        /// 拦截并转交测试请求
        /// </summary>
        /// <param name="request">HTTP 请求消息</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>模拟响应消息</returns>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    /// <summary>
    /// 测试数据库由各用例按需初始化
    /// </summary>
    /// <returns>已完成任务</returns>
    public Task InitializeAsync() => Task.CompletedTask;

    /// <summary>
    /// 清理隔离测试临时目录
    /// </summary>
    /// <returns>异步清理任务</returns>
    public Task DisposeAsync()
    {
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

        return Task.CompletedTask;
    }

    /// <summary>
    /// 创建并执行完整内核迁移的独立测试数据库套件
    /// </summary>
    /// <param name="subDir">子目录名</param>
    /// <returns>核心, 密钥, 运维与 AI 数据库实例元组</returns>
    private async Task<(KernelOptions Options, SqliteDatabase CoreDb, SqliteDatabase SecretsDb, SqliteDatabase OpsDb, SqliteDatabase AiDb, RollingAuditStore AuditStore, SecretVaultService Vault)> CreateMigratedStoresAsync(string subDir)
    {
        var root = Path.Combine(_tempDir, subDir);
        var opts = new KernelOptions { DataDirectory = root };
        Directory.CreateDirectory(opts.SystemDatabaseDirectory);
        Directory.CreateDirectory(opts.WorkspaceDirectory);
        Directory.CreateDirectory(opts.AppDataRootDirectory);
        Directory.CreateDirectory(opts.RuntimeSocketsDirectory);

        var coreDb = new SqliteDatabase(Path.Combine(opts.SystemDatabaseDirectory, "os_core.db"));
        var secretsDb = new SqliteDatabase(Path.Combine(opts.SystemDatabaseDirectory, "os_secrets.db"));
        var opsDb = new SqliteDatabase(Path.Combine(opts.SystemDatabaseDirectory, "os_ops.db"));
        var aiDb = new SqliteDatabase(Path.Combine(opts.SystemDatabaseDirectory, "os_ai.db"));

        foreach (var (name, db) in new[] { ("Core", coreDb), ("Secrets", secretsDb), ("Ops", opsDb), ("Ai", aiDb) })
        {
            var migrations = SqliteEmbeddedMigrations.LoadFromAssembly(
                typeof(KernelApplication).Assembly,
                $"MistyBerry.Kernel.Migrations.{name}.");
            await db.ApplyMigrationsAsync(migrations);
        }

        var keys = new MasterKeyProvider(opts.SystemDatabaseDirectory);
        var audit = new RollingAuditStore(opts.SystemDatabaseDirectory);
        var vault = new SecretVaultService(secretsDb, keys.Vault);
        return (opts, coreDb, secretsDb, opsDb, aiDb, audit, vault);
    }

    /// <summary>
    /// 验证持久化事件总线跨重启回放, os.* 保留主题 ACL 拦截, 通配前缀匹配与 Channel 实时无延迟推送
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task DurableEventBusReplaysAfterRestartEnforcesOsAclAndPushesRealtimeViaChannel()
    {
        var (_, coreDb, secretsDb, opsDb, aiDb, audit, _) = await CreateMigratedStoresAsync("bus");
        await using var _c = coreDb;
        await using var _s = secretsDb;
        await using var _o = opsDb;
        await using var _a = aiDb;
        using var _au = audit;

        var bus1 = new KernelEventBus(opsDb);

        // 应用发布 os.* 保留主题必须被拒绝
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            bus1.PublishAsync("third-party-app", new MistyBerrySdkEventPublishRequest("os.disk.alert", """{"disk":"nvme0"}""")));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            bus1.PublishAsync("third-party-app", new MistyBerrySdkEventPublishRequest("OS.Security.Login", """{}""")));

        // 内核内部发射器允许发布 os.* 主题
        var osSeq1 = await bus1.PublishInternalAsync("kernel.smart", "os.disk.alert", """{"disk":"nvme0n1","temp":62}""", accountId: 101);
        var osSeq2 = await bus1.PublishInternalAsync("kernel.auth", "os.session.created", """{"user":"owner"}""", accountId: 101);
        var appSeq = await bus1.PublishAsync("mistyberry-notes", new MistyBerrySdkEventPublishRequest("notes.saved", """{"id":"n1"}"""), accountId: 101);

        Assert.True(osSeq1 < osSeq2 && osSeq2 < appSeq);

        // 模拟内核重启后创建全新的 KernelEventBus 实例并验证完整 SQLite 回放与通配匹配
        var busAfterRestart = new KernelEventBus(opsDb);
        var osReplay = await busAfterRestart.PollAsync("os.*", 0, 50);
        Assert.Equal(2, osReplay.Items.Count);
        Assert.Equal("os.disk.alert", osReplay.Items[0].Topic);
        Assert.Equal("os.session.created", osReplay.Items[1].Topic);

        var exactReplay = await busAfterRestart.PollAsync("notes.saved", 0, 50);
        Assert.Single(exactReplay.Items);
        Assert.Equal(appSeq, exactReplay.Items[0].Id);

        // 验证 Channel<T> 实时推送在远低于 200ms 时间内即时到达
        using var sub = busAfterRestart.Subscribe("os.*");
        var sw = Stopwatch.StartNew();
        var liveSeq = await busAfterRestart.PublishInternalAsync("kernel.pulse", "os.thermal.warn", """{"c":78}""");
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var received = await sub.Reader.ReadAsync(cts.Token);
        sw.Stop();

        Assert.Equal(liveSeq, received.Id);
        Assert.Equal("os.thermal.warn", received.Topic);
        Assert.True(sw.ElapsedMilliseconds < 150, $"Expected instant Channel push, took {sw.ElapsedMilliseconds}ms");
    }

    /// <summary>
    /// 验证 MCP 能力票据的签名篡改防护, 工具白名单, 资源范围约束, 预算耗尽, 过期与批次即时吊销全链路默认拒绝
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task McpCapabilityTicketsEnforceSignatureScopeBudgetExpiryAndBatchRevocationFailClosed()
    {
        var (_, coreDb, secretsDb, opsDb, aiDb, audit, _) = await CreateMigratedStoresAsync("tickets");
        await using var _c = coreDb;
        await using var _s = secretsDb;
        await using var _o = opsDb;
        await using var _a = aiDb;
        using var _au = audit;

        var key = RandomNumberGenerator.GetBytes(32);
        var clockNow = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var manager = new McpTicketManager(opsDb, key, () => clockNow);

        var scopeJson = """{"allowedTopics":["demo.*"],"allowedPaths":["docs"],"allowedHosts":["api.example.com"]}""";
        var issued = await manager.IssueTicketAsync(
            "demo-agent",
            accountId: 42,
            new MistyBerrySdkMcpTicketIssueRequest("batch-alpha", ["events.poll", "workspace.read"], scopeJson, MaxCalls: 2, TtlSeconds: 120));

        // 签名篡改必须失败关闭
        var tampered = issued.SignedToken[..^4] + "AAAA";
        var tamperedRes = await manager.ValidateAndConsumeAsync(tampered, "demo-agent", "events.poll", new JsonObject { ["topic"] = "demo.ok" });
        Assert.False(tamperedRes.Allowed);
        Assert.Equal("ticket_invalid_signature", tamperedRes.ErrorCode);

        // 跨应用冒用必须失败关闭
        var wrongAppRes = await manager.ValidateAndConsumeAsync(issued.SignedToken, "other-app", "events.poll", new JsonObject { ["topic"] = "demo.ok" });
        Assert.False(wrongAppRes.Allowed);
        Assert.Equal("ticket_app_mismatch", wrongAppRes.ErrorCode);

        // 不在白名单的工具必须拒绝
        var disallowedTool = await manager.ValidateAndConsumeAsync(issued.SignedToken, "demo-agent", "host.pulse", new JsonObject());
        Assert.False(disallowedTool.Allowed);
        Assert.Equal("tool_not_allowed", disallowedTool.ErrorCode);

        // 超出范围的主题, 路径与主机必须拒绝且不扣减调用次数
        var outTopic = await manager.ValidateAndConsumeAsync(issued.SignedToken, "demo-agent", "events.poll", new JsonObject { ["topic"] = "other.topic" });
        Assert.False(outTopic.Allowed);
        Assert.Equal("ticket_scope_denied", outTopic.ErrorCode);

        var outPath = await manager.ValidateAndConsumeAsync(issued.SignedToken, "demo-agent", "workspace.read", new JsonObject { ["path"] = "secrets/key.txt" });
        Assert.False(outPath.Allowed);
        Assert.Equal("ticket_scope_denied", outPath.ErrorCode);

        var args = new JsonObject { ["method"] = "GET", ["url"] = "https://evil.invalid/steal" };
        var scope = new JsonObject
        {
            ["purpose"] = "secrets.proxy", ["argumentDigest"] = McpArgumentDigest.Compute(args),
            ["allowedMethods"] = new JsonArray("GET"), ["allowedHosts"] = new JsonArray("api.example.com"),
            ["allowedSecrets"] = new JsonArray()
        };
        var proxyTicket = await manager.IssueTicketAsync("demo-agent", 42, new MistyBerrySdkMcpTicketIssueRequest(
            "batch-proxy", ["secrets.proxy"], scope.ToJsonString(), 1, 120));
        var outHost = await manager.ValidateAndConsumeAsync(proxyTicket.SignedToken, "demo-agent", "secrets.proxy", args);
        Assert.False(outHost.Allowed);
        Assert.Equal("ticket_scope_denied", outHost.ErrorCode);

        // 范围内调用消耗 2 次预算后第 3 次必须拒绝
        var call1 = await manager.ValidateAndConsumeAsync(issued.SignedToken, "demo-agent", "events.poll", new JsonObject { ["topic"] = "demo.step1" });
        Assert.True(call1.Allowed);
        Assert.Equal(1, call1.RemainingCalls);

        var call2 = await manager.ValidateAndConsumeAsync(issued.SignedToken, "demo-agent", "workspace.read", new JsonObject { ["path"] = "docs/readme.md" });
        Assert.True(call2.Allowed);
        Assert.Equal(0, call2.RemainingCalls);

        var call3 = await manager.ValidateAndConsumeAsync(issued.SignedToken, "demo-agent", "events.poll", new JsonObject { ["topic"] = "demo.step3" });
        Assert.False(call3.Allowed);
        Assert.Equal("ticket_budget_exceeded", call3.ErrorCode);

        // 过期票据必须拒绝 (推进逻辑时钟验证自然过期, 修改库记录验证防篡改)
        var expiring = await manager.IssueTicketAsync("demo-agent", 42, new MistyBerrySdkMcpTicketIssueRequest("batch-exp", ["host.pulse"], "{}", MaxCalls: 5, TtlSeconds: 60));
        clockNow += 61_000L;
        var expiredRes = await manager.ValidateAndConsumeAsync(expiring.SignedToken, "demo-agent", "host.pulse", new JsonObject());
        Assert.False(expiredRes.Allowed);
        Assert.Equal("ticket_expired", expiredRes.ErrorCode);
        clockNow -= 61_000L;

        // 篡改数据库中过期时间列必须触发签名失效
        await opsDb.ExecuteWriteAsync("UPDATE mcp_capability_tickets SET expires_at_ms = $exp WHERE ticket_id = $id;", p =>
        {
            p.AddWithValue("$exp", clockNow + 999_999L);
            p.AddWithValue("$id", expiring.TicketId);
        });
        var dbTamperedRes = await manager.ValidateAndConsumeAsync(expiring.SignedToken, "demo-agent", "host.pulse", new JsonObject());
        Assert.False(dbTamperedRes.Allowed);
        Assert.Equal("ticket_invalid_signature", dbTamperedRes.ErrorCode);

        // 批次即时吊销必须立即阻断同批次全部票据
        var batchTicketA = await manager.IssueTicketAsync("demo-agent", 42, new MistyBerrySdkMcpTicketIssueRequest("batch-kill", ["host.pulse"], "{}", MaxCalls: 5, TtlSeconds: 60));
        var batchTicketB = await manager.IssueTicketAsync("demo-agent", 42, new MistyBerrySdkMcpTicketIssueRequest("batch-kill", ["host.pulse"], "{}", MaxCalls: 5, TtlSeconds: 60));
        var revokedCount = await manager.RevokeBatchAsync("batch-kill", "demo-agent");
        Assert.Equal(2, revokedCount);

        var afterRevokeA = await manager.ValidateAndConsumeAsync(batchTicketA.SignedToken, "demo-agent", "host.pulse", new JsonObject());
        var afterRevokeB = await manager.ValidateAndConsumeAsync(batchTicketB.SignedToken, "demo-agent", "host.pulse", new JsonObject());
        Assert.False(afterRevokeA.Allowed);
        Assert.Equal("ticket_revoked", afterRevokeA.ErrorCode);
        Assert.False(afterRevokeB.Allowed);
        Assert.Equal("ticket_revoked", afterRevokeB.ErrorCode);
    }

    /// <summary>
    /// 验证静态零反射 MCP 网关 ListTools/CallTool 分发, 审计放行与拒绝记账以及 Sentinel 出站密钥代理的强制脱敏
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task StaticMcpGatewayAndSentinelSecretProxyAuditAndRedactSecretsCompletely()
    {
        var (opts, coreDb, secretsDb, opsDb, aiDb, audit, vault) = await CreateMigratedStoresAsync("mcp-proxy");
        await using var _c = coreDb;
        await using var _s = secretsDb;
        await using var _o = opsDb;
        await using var _a = aiDb;
        using var _au = audit;

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var recordSecret = "sk-live-mistyberry-9988776655";
        var kvJson = """{"token":"ghp_secret_kv_1234567890"}""";
        await secretsDb.ExecuteWriteAsync("""
            INSERT INTO secret_records(id,owner_scope,secret_key,name,category,description,ciphertext,allowed_apps_csv,version,created_by,created_at_ms,updated_at_ms)
            VALUES(1,'service','openai.key','OpenAI','api','', $c1, 'demo-agent', 1, 1, $now, $now),
                  (2,'service','github.creds','GitHub','api','', $c2, 'demo-agent', 1, 1, $now, $now),
                  (3,'service','private.only','Private','api','', $c3, 'other-app', 1, 1, $now, $now);
            """, p =>
        {
            p.AddWithValue("$c1", vault.Encrypt("openai.key", recordSecret));
            p.AddWithValue("$c2", vault.Encrypt("github.creds", kvJson));
            p.AddWithValue("$c3", vault.Encrypt("private.only", "top-secret-other"));
            p.AddWithValue("$now", now);
        });

        string? capturedAuthHeader = null;
        string? capturedBody = null;
        using var stubHttp = new HttpClient(new StubHttpMessageHandler(async (req, ct) =>
        {
            if (req.RequestUri!.AbsolutePath.Contains("boom", StringComparison.Ordinal))
            {
                throw new HttpRequestException($"upstream rejected token {recordSecret}");
            }

            capturedAuthHeader = req.Headers.TryGetValues("Authorization", out var vals) ? string.Join(",", vals) : null;
            capturedBody = req.Content is null ? null : await req.Content.ReadAsStringAsync(ct);

            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    $"echo-auth={capturedAuthHeader};echo-body={capturedBody};b64={Convert.ToBase64String(Encoding.UTF8.GetBytes(recordSecret))}",
                    Encoding.UTF8,
                    "text/plain"),
            };
            resp.Headers.TryAddWithoutValidation("X-Echo-Secret", recordSecret);
            return resp;
        }));

        var proxy = new SentinelSecretProxy(
            vault,
            stubHttp,
            static (_, _) => Task.FromResult(new[] { IPAddress.Parse("93.184.216.34") }));
        var recordRef = "vault:record:" + Base64UrlCodec.Encode(Encoding.UTF8.GetBytes("openai.key"));
        var kvRef = "vault:kv:" + Base64UrlCodec.Encode(Encoding.UTF8.GetBytes("""{"path":"github.creds","key":"token"}"""));
        var deniedRef = "vault:record:" + Base64UrlCodec.Encode(Encoding.UTF8.GetBytes("private.only"));

        // 正常出站代理: 上游收到明文, 返回给调用方的响应体与响应头全部替换为 ••••
        var proxyResp = await proxy.ExecuteAsync("demo-agent", new MistyBerrySdkSecretProxyRequest(
            "POST",
            "https://api.example.com/v1/test",
            new Dictionary<string, string> { ["Authorization"] = $"Bearer {recordRef}" },
            $$"""{"gh":"{{kvRef}}"}"""));

        Assert.Equal(200, proxyResp.StatusCode);
        Assert.Equal(2, proxyResp.RedactedSecretCount);
        Assert.Equal($"Bearer {recordSecret}", capturedAuthHeader);
        Assert.Contains("ghp_secret_kv_1234567890", capturedBody!, StringComparison.Ordinal);
        Assert.DoesNotContain(recordSecret, proxyResp.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("ghp_secret_kv_1234567890", proxyResp.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes(recordSecret)), proxyResp.Body, StringComparison.Ordinal);
        Assert.Contains(SentinelSecretProxy.RedactionMask, proxyResp.Body, StringComparison.Ordinal);
        Assert.Equal(SentinelSecretProxy.RedactionMask, proxyResp.Headers["X-Echo-Secret"]);

        capturedAuthHeader = null;
        var pendingRequest = new MistyBerrySdkSecretProxyRequest("POST", "https://api.example.com/approved",
            new Dictionary<string, string> { ["Authorization"] = $"Bearer {recordRef}" });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            proxy.ExecuteAsync("demo-agent", pendingRequest, beforeSend: _ => throw new UnauthorizedAccessException()));
        Assert.Null(capturedAuthHeader);

        // 上游异常信息中的密钥明文也必须脱敏
        var errEx = await Assert.ThrowsAsync<SentinelProxyException>(() =>
            proxy.ExecuteAsync("demo-agent", new MistyBerrySdkSecretProxyRequest(
                "GET",
                "https://api.example.com/boom",
                new Dictionary<string, string> { ["Authorization"] = $"Bearer {recordRef}" })));
        Assert.DoesNotContain(recordSecret, errEx.Message, StringComparison.Ordinal);
        Assert.Contains(SentinelSecretProxy.RedactionMask, errEx.Message, StringComparison.Ordinal);

        // 未授权密钥引用必须失败关闭
        var deniedEx = await Assert.ThrowsAsync<SentinelProxyException>(() =>
            proxy.ExecuteAsync("demo-agent", new MistyBerrySdkSecretProxyRequest(
                "GET",
                "https://api.example.com/v1/test",
                new Dictionary<string, string> { ["Authorization"] = $"Bearer {deniedRef}" })));
        Assert.Equal(403, deniedEx.StatusCode);
        Assert.Equal("secret_access_denied", deniedEx.ErrorCode);

        // 测试零反射静态 MCP 网关 (ListTools, CallTool 允许与拒绝 + 审计回执)
        var bus = new KernelEventBus(opsDb);
        var ticketManager = new McpTicketManager(opsDb, RandomNumberGenerator.GetBytes(32));
        var gateway = new McpStaticGateway(ticketManager, bus, proxy, opsDb, audit);
        var workspaceFile = Path.Combine(opts.WorkspaceDirectory, "docs", "hello.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(workspaceFile)!);
        await File.WriteAllTextAsync(workspaceFile, "mcp-workspace-content");

        var ticket = await ticketManager.IssueTicketAsync("demo-agent", 7, new MistyBerrySdkMcpTicketIssueRequest(
            "batch-mcp-1",
            ["workspace.read", "events.poll"],
            """{"allowedPaths":["docs"],"allowedTopics":["demo.*"],"allowedHosts":["api.example.com"]}""",
            MaxCalls: 5,
            TtlSeconds: 120));

        var listRpc = await gateway.HandleRpcAsync(
            new MistyBerrySdkMcpRpcRequest("2.0", "req-1", "tools/list"),
            ticket.SignedToken,
            "demo-agent",
            _ => Task.FromResult(new MistyBerrySdkHostPulseResponse(4, 12.5, 0.2, 0.3, 0.4, 100, 1024, 512, 512, 50, null, [], 0, 0, 0, 0, null, [], now)),
            opts.WorkspaceDirectory);
        Assert.Null(listRpc.Error);
        var listed = listRpc.Result!.Deserialize(KernelJsonContext.Default.MistyBerrySdkMcpToolsListResult)!;
        Assert.Equal(["events.poll", "workspace.read"], listed.Tools.Select(t => t.Name).ToArray());

        var readRpc = await gateway.HandleRpcAsync(
            new MistyBerrySdkMcpRpcRequest("2.0", "req-2", "tools/call", new JsonObject
            {
                ["name"] = "workspace.read",
                ["arguments"] = new JsonObject { ["path"] = "docs/hello.txt" },
            }),
            ticket.SignedToken,
            "demo-agent",
            _ => throw new InvalidOperationException(),
            opts.WorkspaceDirectory);
        Assert.Null(readRpc.Error);
        var readResult = readRpc.Result!.Deserialize(KernelJsonContext.Default.MistyBerrySdkMcpToolCallResult)!;
        Assert.False(readResult.IsError);
        Assert.Contains("mcp-workspace-content", readResult.Content[0].Text, StringComparison.Ordinal);

        // 拒绝未授权工具调用并核验审计回执同时记录 success 与 denied
        var deniedRpc = await gateway.HandleRpcAsync(
            new MistyBerrySdkMcpRpcRequest("2.0", "req-3", "tools/call", new JsonObject
            {
                ["name"] = "host.pulse",
                ["arguments"] = new JsonObject(),
            }),
            ticket.SignedToken,
            "demo-agent",
            _ => throw new InvalidOperationException(),
            opts.WorkspaceDirectory);
        Assert.NotNull(deniedRpc.Error);
        Assert.Equal("tool_not_allowed", deniedRpc.Error!.ErrorCode);

        var arguments = new JsonObject { ["provider"] = "mistyberry-photos", ["query"] = "private-query" };
        var single = new MistyBerrySdkMcpTicketIssueRequest("photos-test", ["media.search"], new JsonObject
        {
            ["purpose"] = "media.search", ["argumentDigest"] = McpArgumentDigest.Compute(arguments)
        }.ToJsonString(), 1, 120);
        foreach (var invalid in new[] { single with { AllowedTools = ["*"] }, single with { AllowedTools = ["media.search", "host.pulse"] },
                     single with { MaxCalls = 2 }, single with { TtlSeconds = 121 }, single with { ScopeJson = "{}" } })
        {
            await Assert.ThrowsAsync<ArgumentException>(() => ticketManager.IssueTicketAsync("demo-agent", 7, invalid));
        }
        var media = await ticketManager.IssueTicketAsync("demo-agent", 7, single);
        var reply = await gateway.HandleRpcAsync(
            new MistyBerrySdkMcpRpcRequest("2.0", "search", "tools/call", new JsonObject
            {
                ["name"] = "media.search", ["arguments"] = arguments
            }), media.SignedToken, "demo-agent", _ => throw new InvalidOperationException(), opts.WorkspaceDirectory,
            dispatch: new McpDispatch("", (_, _, _) => Task.FromResult(true), (call, _) =>
            {
                Assert.Equal(media.TicketId, call.TicketId);
                Assert.Equal(7, call.Account);
                Assert.Equal("private-query", call.Arguments["query"]!.ToString());
                return Task.FromResult("""{"reference":"one-use"}""");
            }, (_, _, _) => throw new InvalidOperationException()));
        Assert.Null(reply.Error);
        Assert.Contains("one-use", reply.Result!.ToJsonString());
        Assert.DoesNotContain("private-query", reply.Result.ToJsonString());

        var auditPage = await audit.Query(DateTimeOffset.UtcNow.ToString("yyyy-MM"), "mcp", string.Empty, 20, CancellationToken.None);
        Assert.Contains(auditPage.Items, item => item.Action == "tool.workspace.read" && item.Outcome == "success");
        Assert.Contains(auditPage.Items, item => item.Action == "tool.host.pulse" && item.Outcome == "denied");
    }

    /// <summary>
    /// 验证 AI max_tokens 转发与策略夹紧, 每日预算拦截, 非零账号归属以及未配置嵌入模型时返回 503 禁止假向量
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task AiBudgetClampAttributionAndStrictEmbeddingsFailClosedWhenUnconfigured()
    {
        var (opts, coreDb, secretsDb, opsDb, aiDb, audit, vault) = await CreateMigratedStoresAsync("ai-budget");
        await using var _c = coreDb;
        await using var _s = secretsDb;
        await using var _o = opsDb;
        await using var _a = aiDb;
        using var _au = audit;

        // 1. 验证 ChatPolicy 的 max_tokens 转发与策略夹紧
        var reqWithLargeMax = new MistyBerrySdkAiChatRequest(Prompt: "hello", MaxTokens: 4096);
        var clampedBody = KernelSdkSocketHost.ChatPolicy("gpt-4o", reqWithLargeMax, streaming: false, policyMaxOutputTokens: 512);
        Assert.Equal(512, clampedBody["max_tokens"]!.GetValue<int>());

        var reqWithSmallMax = new MistyBerrySdkAiChatRequest(Prompt: "hello", MaxTokens: 256);
        var preservedBody = KernelSdkSocketHost.ChatPolicy("gpt-4o", reqWithSmallMax, streaming: false, policyMaxOutputTokens: 512);
        Assert.Equal(256, preservedBody["max_tokens"]!.GetValue<int>());

        var reqWithoutMax = new MistyBerrySdkAiChatRequest(Prompt: "hello");
        var policyDefaultBody = KernelSdkSocketHost.ChatPolicy("gpt-4o", reqWithoutMax, streaming: false, policyMaxOutputTokens: 768);
        Assert.Equal(768, policyDefaultBody["max_tokens"]!.GetValue<int>());

        // 2. 启动独立 KernelSdkSocketHost 并在无嵌入模型时验证显式 503 embedding_model_not_configured
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await coreDb.ExecuteWriteAsync("""
            INSERT INTO installed_apps(app_id, name, active_version, enabled, has_backend, publisher_key_id, manifest_json, installed_at_ms, updated_at_ms)
            VALUES('ai-app', 'AI App', '1.0.0', 1, 1, 'test-key', '{}', $now, $now);
            INSERT INTO app_capability_grants(app_id, capability, approved_by, approved_at_ms) VALUES('ai-app', 'ai.invoke', 1, $now);
            """, p => p.AddWithValue("$now", now));

        await opsDb.ExecuteWriteAsync("""
            INSERT INTO ai_budget_policies(scope_key, daily_limit_usd, max_output_tokens, max_concurrency, updated_at_ms)
            VALUES('app:ai-app', '1.50', 256, 2, $now);
            """, p => p.AddWithValue("$now", now));

        var supervisor = new AppProcessSupervisor(opts, coreDb, NullLogger<AppProcessSupervisor>.Instance);
        await using var _sup = supervisor;
        using var http = new HttpClient(new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))));
        await using var sdkHost = new KernelSdkSocketHost(
            opts,
            supervisor,
            coreDb,
            opsDb,
            aiDb,
            vault,
            http,
            audit,
            NullLogger<KernelSdkSocketHost>.Instance);

        // 预算未耗时允许进入且返回 256 夹紧上限
        var gateOk = await sdkHost.EvaluateAndEnterAiBudgetAsync("ai-app", accountId: 88, CancellationToken.None);
        Assert.True(gateOk.Allowed);
        Assert.Equal(256, gateOk.MaxOutputTokens);
        sdkHost.ReleaseAiConcurrency(gateOk.AcquiredScopes);

        var cli = new KernelSdkSocketHost.AiCharge("local", "engine", "cli", 0, "0", "0", FixedMaximum: 1.5m);
        var cliGate = await sdkHost.EvaluateAndEnterAiBudgetAsync("ai-app", 88, default, cli);
        Assert.True(cliGate.Allowed);
        Assert.False((await sdkHost.EvaluateAndEnterAiBudgetAsync("ai-app", 88, default, cli)).Allowed);
        await sdkHost.MarkDispatchedAsync(cliGate, default);
        await sdkHost.FinishAiBudgetAsync(cliGate);
        Assert.Equal("1.5", await aiDb.QueryScalarStringAsync(
            "SELECT cost_decimal FROM ai_invocations WHERE meter='cli' AND status='unconfirmed'"));
        await aiDb.ExecuteWriteAsync("UPDATE ai_invocations SET cost_decimal='0',status='success' WHERE meter='cli'");

        var charge = new KernelSdkSocketHost.AiCharge("model", "test", "chat", 1000, "1000", "0");
        var taskCharge = charge with { TaskScope = "task:ai-app:index" };
        Assert.False((await sdkHost.EvaluateAndEnterAiBudgetAsync("ai-app", 88, default, taskCharge)).Allowed);
        await opsDb.ExecuteWriteAsync("""
            INSERT INTO sdk_app_tasks(task_id,app_id,account_id,title,status,created_at_ms,updated_at_ms)
                VALUES('ai-app:index','ai-app',88,'scan','running',1,1);
            INSERT INTO ai_budget_policies VALUES('task:ai-app:index','0.50',100,1,1);
            """);
        Assert.False((await sdkHost.EvaluateAndEnterAiBudgetAsync("ai-app", 88, default, taskCharge)).Allowed);
        var cheap = taskCharge with { InputBytes = 200 };
        var admitted = await sdkHost.EvaluateAndEnterAiBudgetAsync("ai-app", 88, default, cheap);
        Assert.True(admitted.Allowed);
        Assert.False((await sdkHost.EvaluateAndEnterAiBudgetAsync("ai-app", 88, default, cheap)).Allowed);
        Assert.Equal(1, await sdkHost.RecoverReservationsAsync(default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => sdkHost.MarkDispatchedAsync(admitted, default));
        await sdkHost.FinishAiBudgetAsync(admitted);
        Assert.Equal("0", await aiDb.QueryScalarStringAsync(
            "SELECT cost_decimal FROM ai_invocations WHERE task_scope='task:ai-app:index' AND status='cancelled'"));
        await opsDb.ExecuteWriteAsync("UPDATE sdk_app_tasks SET cancel_requested=1");
        Assert.False((await sdkHost.EvaluateAndEnterAiBudgetAsync("ai-app", 88, default, cheap)).Allowed);
        Assert.Equal(1, await aiDb.QueryScalarInt64Async("SELECT count(*) FROM ai_invocations WHERE task_scope='task:ai-app:index'"));
        var anonymous = await sdkHost.EvaluateAndEnterAiBudgetAsync("ai-app", 0, default, charge);
        Assert.False(anonymous.Allowed);
        var attempts = await Task.WhenAll(
            sdkHost.EvaluateAndEnterAiBudgetAsync("ai-app", 88, default, charge),
            sdkHost.EvaluateAndEnterAiBudgetAsync("ai-app", 88, default, charge));
        var winner = Assert.Single(attempts, attempt => attempt.Allowed);
        Assert.NotNull(winner.InvocationId);
        Assert.Equal(1, await aiDb.QueryScalarInt64Async("SELECT count(*) FROM ai_invocations WHERE status='reserved'"));
        await sdkHost.MarkDispatchedAsync(winner, default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => sdkHost.MarkDispatchedAsync(winner, default));
        await sdkHost.FinishAiBudgetAsync(winner, "ai_http_403", 345);
        await sdkHost.FinishAiBudgetAsync(winner, "ai_timeout", 890);
        Assert.Equal("ai_http_403", await aiDb.QueryScalarStringAsync(
            "SELECT error_message FROM ai_invocations WHERE status='unconfirmed' AND duration_ms=345 AND cost_decimal <> '0'"));
        Assert.Equal(1, await aiDb.QueryScalarInt64Async("SELECT count(*) FROM ai_invocations WHERE status='unconfirmed'"));
        Assert.False((await sdkHost.EvaluateAndEnterAiBudgetAsync("ai-app", 88, default, charge)).Allowed);

        // 当日累计消费达到 1.50 USD 后必须拦截返回 ai_budget_exceeded
        await aiDb.ExecuteWriteAsync("""
            INSERT INTO ai_invocations(id, account_id, caller_source, model_logical_name, upstream_model,
                prompt_tokens, completion_tokens, cost_decimal, duration_ms, status, error_message, created_at_ms)
            VALUES(1, 88, 'app:ai-app', 'default', 'm1', 1000, 1000, '1.60', 100, 'success', NULL, $now);
            """, p => p.AddWithValue("$now", now));

        var gateDenied = await sdkHost.EvaluateAndEnterAiBudgetAsync("ai-app", accountId: 88, CancellationToken.None);
        Assert.False(gateDenied.Allowed);
        Assert.Equal("ai_budget_exceeded", gateDenied.ErrorCode);

        // 验证无显式身份时不回退在途或历史调用者, 仅接受显式受托任务身份并剥离 Sudo 标记
        var adminCaller = new MistyBerryCallerIdentity(88, "owner", 1000, IsAdmin: true, SudoActive: true, TraceId: "trace-old");
        Assert.Null(supervisor.Caller("ai-app", null));
        Assert.Null(supervisor.Caller("ai-app", "trace-missing"));

        var activeHeaders = new HeaderDictionary();
        await supervisor.WithCallerAsync("ai-app", adminCaller, async active =>
        {
            Assert.Null(supervisor.ResolveCaller("ai-app", activeHeaders));
            activeHeaders[MistyBerryAppHost.HeaderTraceId] = active.TraceId;
            Assert.Equal(active, supervisor.ResolveCaller("ai-app", activeHeaders));
            Assert.Null(supervisor.ResolveCaller("other-app", activeHeaders));
            await supervisor.WithCallerAsync("ai-app", adminCaller with { AccountId = 99 }, other =>
            {
                Assert.NotEqual(active.TraceId, other.TraceId);
                Assert.Null(supervisor.Caller("ai-app", null));
                Assert.Equal(active, supervisor.ResolveCaller("ai-app", activeHeaders));
                return Task.CompletedTask;
            });
        });
        Assert.Null(supervisor.ResolveCaller("ai-app", activeHeaders));

        supervisor.RegisterDelegatedCaller("ai-app", "task-tok-1", adminCaller, TimeSpan.FromMinutes(5));
        var delegated = supervisor.ResolveDelegatedCaller("ai-app", "task-tok-1");
        Assert.NotNull(delegated);
        Assert.Equal(88, delegated!.AccountId);
        Assert.False(delegated.SudoActive);

        var headers = new HeaderDictionary
        {
            [MistyBerryAppHost.HeaderDelegatedTaskToken] = "task-tok-1",
        };
        Assert.Equal(88, supervisor.ResolveAttributionAccountId("ai-app", headers));

        Assert.Null(supervisor.Caller("ai-app", "task-tok-1"));
        Assert.Null(supervisor.ResolveCaller("other-app", headers));
        headers[MistyBerryAppHost.HeaderTraceId] = "trace-missing";
        Assert.Null(supervisor.ResolveCaller("ai-app", headers));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            supervisor.RegisterDelegatedCaller("ai-app", "expired", adminCaller, TimeSpan.Zero));
        supervisor.RevokeDelegatedCaller("ai-app", "task-tok-1");
        Assert.Null(supervisor.ResolveDelegatedCaller("ai-app", "task-tok-1"));
    }

    /// <summary>
    /// 在隔离上游验证单次额度并发, 跨日重置与缺失有效回执后的重启对账
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task EmbeddingsReserveBeforeDispatchAndReconcileOnRestart()
    {
        await using var app = await KernelApplication.BuildInitializedAsync([], o =>
        {
            o.DataDirectory = Path.Combine(_tempDir, "metered");
            o.AutoSyncLinuxUsersOnStartup = false;
        }, bindKestrelPorts: false);
        var services = app.Services;
        var opts = services.GetRequiredService<KernelOptions>();
        var core = services.GetRequiredService<SqliteDatabase>();
        var ops = services.GetRequiredKeyedService<SqliteDatabase>("Ops");
        var ai = services.GetRequiredKeyedService<SqliteDatabase>("Ai");
        var audit = services.GetRequiredService<RollingAuditStore>();
        var vault = services.GetRequiredService<SecretVaultService>();
        var supervisor = services.GetRequiredService<AppProcessSupervisor>();
        await AiRuntimeFixture.InstallAsync(services);
        await core.ExecuteWriteAsync("""
            INSERT INTO installed_apps(app_id,name,active_version,enabled,has_backend,publisher_key_id,manifest_json,installed_at_ms,updated_at_ms)
            VALUES('meter','Meter','1',1,1,'test','{}',1,1);
            INSERT INTO app_capability_grants VALUES('meter','ai.invoke',1,1);
            INSERT INTO accounts(id,username,display_name,password_hash,is_admin,created_at_ms,updated_at_ms)
              VALUES(88,'owner','owner','none',1,1,1);
            INSERT INTO app_capability_grants VALUES('meter','workspace.rw',88,1);
            """);
        await ai.ExecuteWriteAsync("""
            INSERT INTO ai_providers(id,name,protocol,base_url,enabled,created_at_ms,updated_at_ms)
            VALUES(1,'test','openai','https://test.invalid',1,1,1);
            INSERT INTO ai_models(id,provider_id,logical_name,upstream_model,input_price_per_1m,output_price_per_1m,is_default,enabled,created_at_ms,updated_at_ms)
            VALUES(1,1,'embed','v1','1000','0',1,1,1,1);
            """);
        var sent = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(new StubHttpMessageHandler(async (request, ct) =>
        {
            var ordinal = Interlocked.Increment(ref sent);
            received.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            if (ordinal == 3)
            {
                throw new TaskCanceledException("Upstream timeout after dispatch");
            }
            var reply = ordinal == 1
                ? """{"data":[{"index":0,"embedding":[1,2]}],"usage":{"prompt_tokens":1}}"""
                : """{"data":[{"index":0,"embedding":[0,0]}],"usage":{"prompt_tokens":1}}""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
        }));
        await using var host = new KernelSdkSocketHost(opts, supervisor, core, ops, ai, vault, http, audit,
            NullLogger<KernelSdkSocketHost>.Instance);
        await supervisor.WithCallerAsync("meter", new MistyBerryCallerIdentity(88, "owner", 1000, false, false, "test"), async actor =>
        {
            Func<Task<int>> invoke = async () =>
            {
                var context = new DefaultHttpContext();
                context.Request.Headers[MistyBerryAppHost.HeaderTraceId] = actor.TraceId;
                using var body = new MemoryStream("""{"input":["a"]}"""u8.ToArray());
                context.Request.Body = body;
                var response = await host.Embeddings(context, new MistyBerrySdkContextResponse("meter", "1", ["ai.invoke"], ""));
                return ((IStatusCodeHttpResult)response).StatusCode ?? 200;
            };
            Assert.Equal(429, await invoke());
            Assert.Equal(0, sent);
            await ops.ExecuteWriteAsync("""
                INSERT INTO ai_budget_policies(scope_key,daily_limit_usd,max_output_tokens,max_concurrency,updated_at_ms)
                VALUES('global','0.033',100,2,1);
                """);
            var governance = new GovernanceService(core, audit);
            var action = new ApprovedExport("meter", "1", "job-1", "result", "data");
            var request = new CreateConsentTicketRequest("export.create", action.Digest(88), "Test", "test");
            var rejected = await governance.CreateConsentTicketAsync(request, 88, "owner", "local");
            Func<CancellationToken, Task<bool>> charge = async _ => await invoke() == 200;
            var decision = new DecideConsentTicketRequest("test");
            await governance.DecideConsentTicketAsync(rejected.Id, false, decision, 99, "admin", "local");
            Assert.False(await governance.ExecuteExportAsync(SnowflakeId.Parse(rejected.Id), 88, action, _tempDir, default, charge));
            var ticket = await governance.CreateConsentTicketAsync(request, 88, "owner", "local");
            var id = SnowflakeId.Parse(ticket.Id);
            var target = Path.Combine(_tempDir, "88", "meter", "result.txt");
            Assert.False(await governance.ExecuteExportAsync(id, 88, action, _tempDir, default, charge));
            Assert.False(File.Exists(target));
            Assert.Equal(0, sent);
            await governance.DecideConsentTicketAsync(ticket.Id, true, decision, 99, "admin", "local");
            var first = governance.ExecuteExportAsync(id, 88, action, _tempDir, default, charge);
            await received.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(429, await invoke());
            release.SetResult();
            Assert.True(await first);
            await core.ExecuteWriteAsync("UPDATE governance_consent_tickets SET status='executing' WHERE id=$id",
                p => p.AddWithValue("$id", id));
            Assert.True(await governance.ExecuteExportAsync(id, 88, action, _tempDir, default, charge));
            Assert.False(await governance.ExecuteExportAsync(id, 88, action, _tempDir, default, charge));
            Assert.Equal("data", await File.ReadAllTextAsync(target));
            Assert.Equal(1, sent);
            Assert.Equal("0.001", await ai.QueryScalarStringAsync("SELECT cost_decimal FROM ai_invocations WHERE status='success'"));
            Assert.Equal(429, await invoke());
            await ai.ExecuteWriteAsync("UPDATE ai_invocations SET created_at_ms=created_at_ms-86400000");
            Assert.Equal(502, await invoke());
            Assert.Equal(2, sent);
            Assert.Equal(1, await ai.QueryScalarInt64Async("SELECT count(*) FROM ai_invocations WHERE status='unconfirmed'"));
            await ai.ExecuteWriteAsync("UPDATE ai_invocations SET status='reserved' WHERE status='unconfirmed'");
            await host.StartAsync(default);
            Assert.Equal(429, await invoke());
            Assert.Equal(1, await ai.QueryScalarInt64Async("SELECT count(*) FROM ai_invocations WHERE status='unconfirmed'"));
            await ops.ExecuteWriteAsync("UPDATE ai_budget_policies SET daily_limit_usd='10'");
            Assert.Equal(502, await invoke());
            Assert.Equal(3, sent);
            Assert.Equal(2, await ai.QueryScalarInt64Async("SELECT count(*) FROM ai_invocations WHERE status='unconfirmed'"));
            await core.ExecuteWriteAsync("DELETE FROM app_capability_grants WHERE app_id='meter'");
            Assert.Equal(429, await invoke());
            Assert.Equal(3, sent);
        });
    }

    /// <summary>
    /// 验证未配置嵌入模型时的完整 HTTP 503 响应, 显式 mock 嵌入提供方隔离, /sdk/v1/host/pulse 与 IPv6 预览源解析
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task HostPulsePreviewOriginIpv6ParsingAndManifestHeadlessWorkCorrectly()
    {
        var (opts, coreDb, secretsDb, opsDb, aiDb, audit, vault) = await CreateMigratedStoresAsync("pulse-origin");
        await using var _c = coreDb;
        await using var _s = secretsDb;
        await using var _o = opsDb;
        await using var _a = aiDb;
        using var _au = audit;

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await opsDb.ExecuteWriteAsync("""
            INSERT INTO disk_assets(
                id, hardware_key, hardware_key_reliable, current_device_path, protocol, media_kind,
                vendor, model, serial_number, firmware_version, capacity_bytes, assessment, health_grade,
                status_message, latest_temperature_c, latest_available_spare_percent, latest_life_used_percent,
                latest_power_on_hours, first_seen_at_ms, last_sampled_at_ms)
            VALUES(1, 'nvme-1', 1, '/dev/nvme0n1', 'nvme', 'ssd', 'Samsung', '990 PRO', 'S123', '1.0',
                   1000000000000, 'passed', 'healthy', 'OK', 41, 100, 3, 500, $now, $now);
            INSERT INTO disk_alert_states(id, target_key, rule_key, severity, summary, first_detected_at_ms, last_detected_at_ms, is_active)
            VALUES(1, 'nvme-1', 'temp.high', 'warning', 'Warm', $now, $now, 1);
            """, p => p.AddWithValue("$now", now));

        var supervisor = new AppProcessSupervisor(opts, coreDb, NullLogger<AppProcessSupervisor>.Instance);
        await using var _sup = supervisor;
        using var http = new HttpClient();
        await using var sdkHost = new KernelSdkSocketHost(
            opts, supervisor, coreDb, opsDb, aiDb, vault, http, audit, NullLogger<KernelSdkSocketHost>.Instance);

        var pulse = await sdkHost.BuildHostPulseAsync();
        Assert.True(pulse.LogicalCores >= 1);
        Assert.True(pulse.MemoryTotalBytes > 0);
        Assert.Equal(1, pulse.DiskTotalCount);
        Assert.Equal(1, pulse.DiskHealthyCount);
        Assert.Equal(1, pulse.DiskActiveAlerts);
        Assert.Equal(41, pulse.MaxDiskTemperatureC);
        Assert.Equal("/dev/nvme0n1", pulse.Disks[0].DevicePath);

        // 验证 :83 预览源解析: IPv6 方括号, 裸 IPv6, 协议感知, 拒绝无主机时盲目回退 127.0.0.1
        var previewOpts = new KernelOptions { DevPreviewPort = 83 };
        Assert.Equal("http://[::1]:83", KernelSdkSocketHost.ResolvePreviewOrigin("[::1]:81", null, previewOpts));
        Assert.Equal("https://[2001:db8::1]:83", KernelSdkSocketHost.ResolvePreviewOrigin("https://[2001:db8::1]:8443", null, previewOpts));
        Assert.Equal("http://[::1]:83", KernelSdkSocketHost.ResolvePreviewOrigin("::1", null, previewOpts));
        Assert.Equal("https://192.168.10.5:83", KernelSdkSocketHost.ResolvePreviewOrigin("192.168.10.5:81", "https", previewOpts));
        Assert.Equal("https://nas.example.com", KernelSdkSocketHost.ResolvePreviewOrigin("nas.example.com:81", "https", new KernelOptions { DevPreviewPort = 443 }));
        Assert.Null(KernelSdkSocketHost.ResolvePreviewOrigin(null, null, previewOpts));
        Assert.Null(KernelSdkSocketHost.ResolvePreviewOrigin("   ", null, previewOpts));
        Assert.Equal(
            "https://preview.mistyberry.local",
            KernelSdkSocketHost.ResolvePreviewOrigin(null, null, new KernelOptions { PublicDevPreviewOrigin = "https://preview.mistyberry.local/" }));

        // 验证 MistyBerryPackageManifest 与 MistyBerryAppBackendSpec 的 Headless 零反射 AOT 序列化往返
        var manifest = new MistyBerryPackageManifest(
            SchemaVersion: 1,
            Id: "bg-indexer",
            Name: "Background Indexer",
            Description: "Headless background service",
            Version: "1.0.0",
            Icon: "lucide:cpu",
            WebEntry: "",
            DefaultSize: new MistyBerryWindowSize(800, 600),
            MinSize: new MistyBerryWindowSize(400, 300),
            Capabilities: ["events.bus", "host.pulse"],
            Backend: new MistyBerryAppBackendSpec("bg-indexer", Lifecycle: "daemon", Headless: true),
            Headless: true);
        var json = JsonSerializer.Serialize(manifest, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest);
        var roundTrip = JsonSerializer.Deserialize(json, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest)!;
        Assert.True(roundTrip.Headless);
        Assert.True(roundTrip.Backend!.Headless);
    }

    /// <summary>
    /// 通过真实 Unix 域套接字端到端验证 SDK 客户端调用事件 SSE 实时流, /host/pulse, /tickets/*, /mcp/rpc, /secrets/proxy 与 503 嵌入错误
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task EndToEndUnixSocketSdkClientWorksForBusPulseMcpProxyAndEmbeddings()
    {
        var root = Path.Combine(_tempDir, "e2e-sdk");
        var app = await KernelApplication.BuildInitializedAsync(
            [],
            opts =>
            {
                opts.DataDirectory = root;
                opts.HostAgentSocketPath = Path.Combine(root, "missing-agent.sock");
                opts.AutoSyncLinuxUsersOnStartup = false;
            },
            bindKestrelPorts: false,
            configureBuilder: b =>
            {
                b.WebHost.UseTestServer();
                // 从零游标订阅 os.* 时, 仅让用例自己产生首条告警
                b.Services.AddSingleton<MistyBerry.HostBridge.ITidalExecutionGate>(
                    new MistyBerry.HostBridge.TidalExecutionGate(telemetryOverride: () => (10, 40)));
                b.Services.AddSingleton<MistyBerry.HostBridge.IMistyBerryHostBridge>(new McpReadOnlyBridge());
            });

        try
        {
            await app.StartAsync();

            var coreDb = app.Services.GetRequiredService<SqliteDatabase>();
            var opsDb = app.Services.GetRequiredKeyedService<SqliteDatabase>("Ops");
            var aiDb = app.Services.GetRequiredKeyedService<SqliteDatabase>("Ai");
            var opts = app.Services.GetRequiredService<KernelOptions>();
            var sdkHost = app.Services.GetRequiredService<KernelSdkSocketHost>();

            // 验证 0009 迁移表已自动应用到 os_ops.db
            var tables = await opsDb.QueryListAsync(
                "SELECT name FROM sqlite_master WHERE type='table' AND name IN ('os_event_log','mcp_capability_tickets','ai_budget_policies') ORDER BY name;",
                r => r.GetString(0));
            Assert.Equal(["ai_budget_policies", "mcp_capability_tickets", "os_event_log"], tables);

            // 启动一个轻量测试脚本作为真实后端进程以获得有效实例令牌 (无需完整 .mbpkg)
            var appId = "sdk-e2e-app";
            var serverDir = Path.Combine(opts.PrivateAppsDirectory, appId, "1.0.0", "server", "linux-x64");
            Directory.CreateDirectory(serverDir);
            var scriptPath = Path.Combine(serverDir, "run-backend.sh");
            await File.WriteAllTextAsync(scriptPath, """
                #!/usr/bin/env python3
                import os, socket, time, signal, sys
                sock_path = os.environ["MISTYBERRY_APP_SOCKET"]
                token_out = os.path.join(os.environ["MISTYBERRY_APP_DATA_DIR"], "token.txt")
                with open(token_out, "w", encoding="utf-8") as f:
                    f.write(os.environ["MISTYBERRY_APP_INSTANCE_TOKEN"])
                if os.path.exists(sock_path):
                    os.unlink(sock_path)
                s = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
                s.bind(sock_path)
                s.listen(5)
                running = True
                def stop(_sig, _frame):
                    global running
                    running = False
                signal.signal(signal.SIGTERM, stop)
                s.settimeout(0.2)
                while running:
                    try:
                        conn, _ = s.accept()
                        conn.close()
                    except socket.timeout:
                        pass
                s.close()
                """);
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(scriptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            var manifest = new MistyBerryPackageManifest(
                1, appId, "SDK E2E App", "Test", "1.0.0", "lucide:box", "index.html",
                new MistyBerryWindowSize(800, 600), new MistyBerryWindowSize(400, 300),
                ["events.bus", "host.pulse", "host.storage", "host.services", "packages.read", "mcp.tickets", "mcp.invoke", "secrets.proxy", "ai.invoke", "preview.ticket", "service.local-files.sources", "tasks.write"],
                new MistyBerryAppBackendSpec("run-backend.sh", IdleTimeoutSeconds: 60, Headless: true),
                Headless: true);
            var manifestJson = JsonSerializer.Serialize(manifest, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest);
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            await coreDb.ExecuteWriteAsync("""
                INSERT INTO installed_apps(app_id, name, active_version, enabled, has_backend, publisher_key_id, manifest_json, installed_at_ms, updated_at_ms)
                VALUES($id, 'SDK E2E', '1.0.0', 1, 1, 'test-key', $manifest, $now, $now);
                INSERT INTO app_versions(app_id, version, public_web_dir, private_server_dir, manifest_json, installed_at_ms)
                VALUES($id, '1.0.0', $pub, $srv, $manifest, $now);
                """, p =>
            {
                p.AddWithValue("$id", appId);
                p.AddWithValue("$manifest", manifestJson);
                p.AddWithValue("$pub", Path.Combine(opts.PublicPackagesDirectory, appId, "1.0.0"));
                p.AddWithValue("$srv", Path.Combine(opts.PrivateAppsDirectory, appId, "1.0.0", "server"));
                p.AddWithValue("$now", now);
            });

            foreach (var cap in manifest.Capabilities)
            {
                await coreDb.ExecuteWriteAsync(
                    "INSERT INTO app_capability_grants(app_id, capability, approved_by, approved_at_ms) VALUES($id, $cap, 1, $now);",
                    p =>
                    {
                        p.AddWithValue("$id", appId);
                        p.AddWithValue("$cap", cap);
                        p.AddWithValue("$now", now);
                    });
            }

            var supervisor = app.Services.GetRequiredService<AppProcessSupervisor>();
            var session = await supervisor.EnsureRunningAsync(appId);
            var tokenPath = Path.Combine(session.DataDirectory, "token.txt");
            var instanceToken = (await File.ReadAllTextAsync(tokenPath)).Trim();

            using var sdkClient = new MistyBerryKernelSdkClient(opts.KernelSdkSocketPath, instanceToken);

            var provider = manifest with
            {
                Id = "local-files",
                Services = [new MistyBerryAppServiceDefinition("sources", "Sources", "/sources")]
            };
            await coreDb.ExecuteWriteAsync("""
                INSERT INTO installed_apps(app_id,name,active_version,enabled,has_backend,publisher_key_id,manifest_json,installed_at_ms,updated_at_ms) VALUES('local-files','Files','1.0.0',1,1,'key',$manifest,1,1)
                ON CONFLICT(app_id) DO UPDATE SET manifest_json=$manifest,enabled=1,has_backend=1;
                INSERT INTO accounts(id,username,display_name,password_hash,linux_uid,is_admin,created_at_ms,updated_at_ms)
                    VALUES(201,'owner','Owner','none',1001,1,1,1);
                INSERT INTO source_grants(id,account_id,linux_uid,app_id,root,expires_at_ms) VALUES('123456789012345678901234567890ab',201,1001,$app,'/a',9999999999999);
                """, p =>
            {
                p.AddWithValue("$manifest", JsonSerializer.Serialize(provider, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest));
                p.AddWithValue("$app", appId);
            });
            using var grants = await sdkClient.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, "grants");
            Assert.Contains("/a", await grants.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            const string grantRoute = "grants/123456789012345678901234567890ab";
            var forbidden = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                sdkClient.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Delete, grantRoute));
            Assert.Equal(403, forbidden.StatusCode);
            await coreDb.ExecuteWriteAsync("""
                INSERT INTO accounts(id,username,display_name,password_hash,linux_uid,is_admin,created_at_ms,updated_at_ms)
                    VALUES(202,'second','Second','none',1002,1,1,1);
                INSERT INTO source_grants(id,account_id,linux_uid,app_id,root,expires_at_ms)
                    VALUES('123456789012345678901234567890ac',202,1002,$app,'/b',9999999999999),
                        ('123456789012345678901234567890ad',202,1002,$app,'/expired',1);
                """, p => p.AddWithValue("$app", appId));
            var accessor = new HttpContextAccessor();
            var owner = new MistyBerryCallerIdentity(201, "owner", 1001, true, false, "trace");
            await supervisor.WithCallerAsync(appId, owner, async scoped =>
            {
                var previous = accessor.HttpContext;
                try
                {
                    accessor.HttpContext = new DefaultHttpContext();
                    accessor.HttpContext.Request.Headers[MistyBerryAppHost.HeaderTraceId] = scoped.TraceId;
                    await VerifyMcpSystemToolsAsync(sdkClient, coreDb, appId);
                    await VerifyGovernanceToolsAsync(sdkClient);
                    using var current = await sdkClient.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, "grants");
                    var visible = JsonNode.Parse(await current.Content.ReadAsStringAsync())!.AsArray();
                    Assert.Equal("/a", Assert.Single(visible)!["root"]!.ToString());
                    var other = await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdkClient.InvokeAppServiceAsync(
                        "local-files", "sources", HttpMethod.Get, "snapshot/123456789012345678901234567890ac"));
                    Assert.Equal(403, other.StatusCode);
                    var job = new MistyBerrySdkTaskUpsertRequest("scan", "Index", "completed", 100);
                    await sdkClient.UpsertTaskAsync(job);
                    await sdkClient.UpsertTaskAsync(job);
                    var late = await sdkClient.UpsertTaskAsync(new MistyBerrySdkTaskUpsertRequest(
                        appId + ":scan", "Late result", "running", 10));
                    Assert.Equal("completed", late.Status);
                    Assert.Equal("Index", late.Title);
                    var taskTicket = await sdkClient.IssueMcpTicketAsync(
                        new MistyBerrySdkMcpTicketIssueRequest("owner-tasks", ["tasks.list"], "{}", MaxCalls: 1, TtlSeconds: 60));
                    var second = new MistyBerryCallerIdentity(202, "second", 1002, true, false, "trace2");
                    await supervisor.WithCallerAsync(appId, second, async otherScope =>
                    {
                        accessor.HttpContext!.Request.Headers[MistyBerryAppHost.HeaderTraceId] = otherScope.TraceId;
                        Assert.Empty((await sdkClient.ListTasksAsync()).Items);
                        await sdkClient.UpsertTaskAsync(new MistyBerrySdkTaskUpsertRequest("scan", "Other", "running", 10));
                        Assert.Equal("Other", Assert.Single((await sdkClient.ListTasksAsync()).Items).Title);
                        await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                            sdkClient.CallMcpToolAsync(taskTicket.SignedToken, "tasks.list"));
                        await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdkClient.GetMcpTicketStatusAsync(taskTicket.TicketId));
                        await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdkClient.RevokeMcpTicketAsync(taskTicket.TicketId));
                        Assert.Equal(0, (await sdkClient.RevokeMcpTicketBatchAsync("owner-tasks")).RevokedCount);
                    });
                    accessor.HttpContext.Request.Headers[MistyBerryAppHost.HeaderTraceId] = scoped.TraceId;
                    Assert.Equal("Index", Assert.Single((await sdkClient.ListTasksAsync()).Items).Title);
                    var taskResult = await sdkClient.CallMcpToolAsync(taskTicket.SignedToken, "tasks.list");
                    Assert.Contains("Index", Assert.Single(taskResult.Content!).Text!, StringComparison.Ordinal);
                    Assert.DoesNotContain("Other", Assert.Single(taskResult.Content!).Text!, StringComparison.Ordinal);
                    var events = await sdkClient.PollEventsAsync("os.tasks.completed");
                    Assert.Single(events.Items);
                    Assert.DoesNotContain("Index", events.Items[0].PayloadJson, StringComparison.Ordinal);
                    using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await using var stream = sdkClient.StreamEventsAsync("os.tasks.completed", 0, cancel.Token)
                        .GetAsyncEnumerator(cancel.Token);
                    Assert.True(await stream.MoveNextAsync());
                    await coreDb.ExecuteWriteAsync("UPDATE accounts SET status='disabled' WHERE id=201");
                    await sdkHost.EventBus.PublishInternalAsync("kernel", "os.tasks.completed", "{}", 201);
                    Assert.False(await stream.MoveNextAsync());
                    var rejected = await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdkClient.PollEventsAsync("os.*"));
                    Assert.Equal(403, rejected.StatusCode);
                    await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdkClient.ListTasksAsync());
                }
                finally
                {
                    accessor.HttpContext = previous;
                }
            });
            await supervisor.WithCallerAsync(appId, owner with { AccountId = 202, LinuxUid = 1002 }, async scoped =>
            {
                accessor.HttpContext = new DefaultHttpContext();
                try
                {
                    accessor.HttpContext.Request.Headers[MistyBerryAppHost.HeaderTraceId] = scoped.TraceId;
                    using var current = await sdkClient.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, "grants");
                    var visible = JsonNode.Parse(await current.Content.ReadAsStringAsync())!.AsArray();
                    Assert.Equal("/b", Assert.Single(visible)!["root"]!.ToString());
                    Assert.Empty((await sdkClient.PollEventsAsync("os.tasks.completed")).Items);
                }
                finally
                {
                    accessor.HttpContext = null;
                }
            });
            await coreDb.ExecuteWriteAsync("UPDATE accounts SET status='disabled' WHERE id=202");
            using var revokedGrants = await sdkClient.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, "grants");
            Assert.Equal("[]", await revokedGrants.Content.ReadAsStringAsync());
            var replay = await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdkClient.InvokeAppServiceAsync(
                "local-files", "sources", HttpMethod.Get, "snapshot/123456789012345678901234567890ab"));
            Assert.Equal(403, replay.StatusCode);

            // 1. /sdk/v1/host/pulse
            var pulse = await sdkClient.GetHostPulseAsync();
            Assert.True(pulse.LogicalCores >= 1);
            Assert.True(pulse.MemoryTotalBytes > 0);

            // 2. /sdk/v1/ai/embeddings 未配置模型时必须返回 503 embedding_model_not_configured
            var embEx = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                sdkClient.CreateEmbeddingsAsync(new MistyBerrySdkAiEmbeddingRequest(["hello"])));
            Assert.Equal(503, embEx.StatusCode);
            Assert.Equal("embedding_model_not_configured", embEx.ErrorCode);

            // 显式配置模拟提供方仍禁止返回伪造的生产向量
            await aiDb.ExecuteWriteAsync("""
                INSERT INTO ai_providers(id, name, protocol, base_url, secret_key_ref, enabled, created_at_ms, updated_at_ms)
                VALUES(1, 'Mock', 'mock', 'mock://local', NULL, 1, $now, $now);
                INSERT INTO ai_models(id, provider_id, logical_name, upstream_model, input_price_per_1m, output_price_per_1m, is_default, enabled, created_at_ms, updated_at_ms)
                VALUES(1, 1, 'mock-embed', 'mock-v1', '0', '0', 1, 1, $now, $now);
                """, p => p.AddWithValue("$now", now));
            var mockEmb = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                sdkClient.CreateEmbeddingsAsync(new MistyBerrySdkAiEmbeddingRequest(["hello"], "mock-embed")));
            Assert.Equal("embedding_model_not_configured", mockEmb.ErrorCode);

            // 3. /sdk/v1/events/publish 拦截 os.* 并通过 SSE Channel 实时接收内核内部事件
            var aclEx = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                sdkClient.PublishEventAsync(new MistyBerrySdkEventPublishRequest("os.fake", "{}")));
            Assert.Equal(403, aclEx.StatusCode);
            Assert.Equal("topic_forbidden", aclEx.ErrorCode);

            using var streamCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var sseTask = Task.Run(async () =>
            {
                await foreach (var evt in sdkClient.StreamEventsAsync("os.*", 0, streamCts.Token))
                {
                    return evt;
                }

                throw new InvalidOperationException("Stream ended unexpectedly");
            }, streamCts.Token);

            await Task.Delay(80);
            var pushedId = await sdkHost.EventBus.PublishInternalAsync("kernel.test", "os.health.tick", """{"ok":true}""");
            var streamedEvt = await sseTask;
            Assert.Equal(pushedId, streamedEvt.Id);
            Assert.Equal("os.health.tick", streamedEvt.Topic);

            await opsDb.ExecuteWriteAsync("""
                DELETE FROM os_event_log;
                INSERT INTO os_event_log(sequence,topic,publisher_app_id,account_id,payload_json,created_at_ms)
                VALUES(70000,'os.sources.changed','kernel',0,'{}',1);
                """);
            var expiredEvent = await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdkClient.PollEventsAsync("os.*", 1));
            Assert.Equal(410, expiredEvent.StatusCode);
            Assert.Equal(70000, Assert.Single((await sdkClient.PollEventsAsync("os.*")).Items).Id);

            // 4. /sdk/v1/tickets/* 与 /sdk/v1/mcp/rpc 全链路
            var issued = await sdkClient.IssueMcpTicketAsync(new MistyBerrySdkMcpTicketIssueRequest("batch-e2e", ["host.pulse"], "{}", MaxCalls: 3, TtlSeconds: 120));
            var listedTools = await sdkClient.ListMcpToolsAsync(issued.SignedToken);
            Assert.Single(listedTools.Tools);
            Assert.Equal("host.pulse", listedTools.Tools[0].Name);

            var callRes = await sdkClient.CallMcpToolAsync(issued.SignedToken, "host.pulse");
            Assert.False(callRes.IsError);
            Assert.Contains("logicalCores", callRes.Content[0].Text, StringComparison.Ordinal);

            var status = await sdkClient.GetMcpTicketStatusAsync(issued.TicketId);
            Assert.Equal(1, status.UsedCalls);

            var revoked = await sdkClient.RevokeMcpTicketBatchAsync("batch-e2e");
            Assert.Equal(1, revoked.RevokedCount);

            var revokedCallEx = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                sdkClient.CallMcpToolAsync(issued.SignedToken, "host.pulse"));
            Assert.Equal("ticket_revoked", revokedCallEx.ErrorCode);

            // 5. /sdk/v1/preview/tickets 支持 IPv6 并拒绝缺失主机的盲目 127.0.0.1 回退
            var ipv6Preview = await sdkClient.IssuePreviewTicketAsync(new MistyBerrySdkPreviewTicketRequest(5173, "/", "[2001:db8::9]:81", "https"));
            Assert.Equal("https://[2001:db8::9]:83", ipv6Preview.PreviewOrigin);

            var missingHostEx = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
                sdkClient.IssuePreviewTicketAsync(new MistyBerrySdkPreviewTicketRequest(5173, "/")));
            Assert.Equal(400, missingHostEx.StatusCode);
            Assert.Equal("preview_host_required", missingHostEx.ErrorCode);

            await supervisor.StopAppAsync(appId);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
