using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Packages;
using Microsoft.Extensions.DependencyInjection;
using MistyBerry.Kernel.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 在隔离数据库和真实回环传输中核验线上派发, 只使用合成输入和临时证书
/// </summary>
public sealed partial class M3PackageRuntimeTests
{
    /// <summary>
    /// 仅监听回环随机端口的合成决策服务, 保存测试输入以核对外发范围
    /// </summary>
    private sealed class DecisionServer : IAsyncDisposable
    {
        /// <summary>
        /// 本次用例独享的服务
        /// </summary>
        private readonly WebApplication app;

        /// <summary>
        /// 仅在测试期间有效的服务证书
        /// </summary>
        private readonly X509Certificate2 certificate;

        /// <summary>
        /// 只信任当前证书且禁止代理与重定向的测试客户端
        /// </summary>
        internal HttpClient Client { get; }

        /// <summary>
        /// 测试上游地址
        /// </summary>
        internal string Url => app.Urls.Single() + "/v1";

        /// <summary>
        /// 已实际抵达服务的派发次数
        /// </summary>
        internal int Calls;

        /// <summary>
        /// 最近收到的合成文本
        /// </summary>
        internal string Body = "";

        /// <summary>
        /// 控制故障注入和响应延时的本地回调
        /// </summary>
        internal Func<HttpContext, string, Task>? Override { get; set; }

        /// <summary>
        /// 建立不接触系统信任库与真实供应商的单机服务
        /// </summary>
        internal DecisionServer()
        {
            using var key = ECDsa.Create();
            var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256);
            certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
            Client = new HttpClient(new HttpClientHandler
            {
                UseProxy = false, AllowAutoRedirect = false, UseCookies = false,
                ServerCertificateCustomValidationCallback = (req, cert, _, _) =>
                    req.RequestUri?.Host == "127.0.0.1" && certificate.Equals(cert)
            });
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, l => l.UseHttps(certificate)));
            app = builder.Build();
            app.Run(RespondAsync);
        }

        /// <summary>
        /// 启动后才能取得分配的端口
        /// </summary>
        /// <returns>服务就绪任务</returns>
        internal Task StartAsync() => app.StartAsync();

        /// <summary>
        /// 用请求中的临时编号构造真实格式的单选响应
        /// </summary>
        /// <param name="context">本机合成请求</param>
        /// <returns>响应完成任务</returns>
        private async Task RespondAsync(HttpContext context)
        {
            Interlocked.Increment(ref Calls);
            using var reader = new StreamReader(context.Request.Body);
            Body = await reader.ReadToEndAsync();
            var json = JsonNode.Parse(Body)!;
            var structured = context.Request.Path == "/v1/chat/completions";
            var payload = structured ? JsonNode.Parse(json["messages"]![1]!["content"]!.GetValue<string>())! : json;
            var id = payload["candidates"]![0]!["id"]!.GetValue<string>();
            if (context.Request.Headers.Authorization != "Bearer synthetic-value" || context.Request.Headers.ContainsKey("Cookie"))
            {
                context.Response.StatusCode = 401;
                return;
            }
            context.Response.ContentType = "application/json";
            if (Override is not null)
            {
                await Override(context, id);
                return;
            }
            if (structured)
            {
                var content = new JsonObject { ["id"] = id, ["abstained"] = false }.ToJsonString();
                var response = new JsonObject
                {
                    ["model"] = "classifier-1",
                    ["usage"] = new JsonObject { ["prompt_tokens"] = 100, ["completion_tokens"] = 8, ["total_tokens"] = 108 },
                    ["choices"] = new JsonArray(new JsonObject
                    {
                        ["finish_reason"] = "stop", ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = content }
                    })
                };
                await context.Response.WriteAsync(response.ToJsonString());
                return;
            }
            if (context.Request.Path == "/v1/decisions")
            {
                await context.Response.WriteAsync(new JsonObject { ["id"] = id, ["abstained"] = false, ["costUsd"] = 0.002m }.ToJsonString());
            }
        }

        /// <summary>
        /// 停止回环服务并释放测试信任与密钥
        /// </summary>
        /// <returns>清理任务</returns>
        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
            certificate.Dispose();
        }
    }

    /// <summary>
    /// 启动无默认线上权限的隔离内核并登记测试服务, 不创建任何路由授权
    /// </summary>
    /// <param name="server">本机上游</param>
    /// <returns>账号, 供应商和两种待选渠道</returns>
    private async Task<(string Account, string Provider, string Api, string Schema)> StartOnlineAsync(DecisionServer server)
    {
        await server.StartAsync();
        await StartKernelAsync(tidalGate: new TidalExecutionGate(telemetryOverride: () => (5, 30)), upstream: server.Client);
        await AiRuntimeFixture.InstallAsync(_app!.Services);
        await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        await SendJsonAsync("system/secrets", """
            {"secretKey":"decision-test","name":"key","category":"ai","description":"","allowedAppIds":[],"plaintext":"synthetic-value"}
            """, 201);
        var provider = (await SendJsonAsync("system/ai/providers", $$"""
            {"name":"fixture","baseUrl":"{{server.Url}}","secretKeyRef":"decision-test","protocol":"openai-compatible","enabled":true}
            """, 201)).GetProperty("id").GetString()!;
        await SendJsonAsync("system/ai/models", $$"""
            {"providerId":"{{provider}}","logicalName":"sample","upstreamModel":"classifier-1","inputPricePer1M":"1",
             "outputPricePer1M":"2","isDefault":true,"enabled":true}
            """, 201);
        await SendRawAsync("system/ai/budgets", """
            {"scopeKey":"global","dailyLimitUsd":"20","maxOutputTokens":64,"maxConcurrency":4,"updatedAtMs":0}
            """, 204, "PUT");
        var snapshot = (await SendJsonAsync("system/ai/routing")).Deserialize(KernelJsonContext.Default.AiRoutingSnapshot)!;
        return (snapshot.AccountId, provider, snapshot.Channels.Single(c => c.Protocol == "decision").Key,
            snapshot.Channels.Single(c => c.Protocol == "structured").Key);
    }

    /// <summary>
    /// 只有显式确认的协议可派发, 外发与收费权限可分别撤销, 配置变化须重新确认
    /// </summary>
    /// <returns>两种协议通过真实浏览器后端入口与回环服务的验证任务</returns>
    [Fact]
    public async Task OnlineDecisionPermissionsAndSettlement()
    {
        await using var server = new DecisionServer();
        var (account, provider, api, schema) = await StartOnlineAsync(server);
        var request = ExampleRequest() with { LocalOnly = false, MaximumUsd = 1, TimeoutMs = 5000 };
        Assert.Equal("no_route", (await TryRouteAsync(request)).Status);
        var policy = new AiCandidatePolicy("ai-playground", account, "decision", "playground", [api], "order", true, 1, true, 0);
        await SendRawAsync("system/ai/routing", JsonSerializer.Serialize(policy, KernelJsonContext.Default.AiCandidatePolicy), 400, "PUT");
        policy = await PutRouteAsync(policy with { Online = [new(api, 0.1m)] });
        Assert.Equal("local_only", (await TryRouteAsync(request with { LocalOnly = true })).Reason);
        Assert.Equal("price_limit", (await TryRouteAsync(request with { MaximumUsd = 0 })).Reason);
        policy = await PutRouteAsync(policy with { AllowRemote = false });
        Assert.Equal("local_only", (await TryRouteAsync(request)).Reason);
        policy = await PutRouteAsync(policy with { AllowRemote = true, MaximumUsd = 0 });
        Assert.Equal("price_limit", (await TryRouteAsync(request)).Reason);
        policy = await PutRouteAsync(policy with { MaximumUsd = 1 });
        Assert.Equal(0, server.Calls);
        var result = await TryRouteAsync(request);
        Assert.Equal("success", result.Status);
        Assert.Equal("once", Assert.Single(result.Ids));
        Assert.Equal(0.002m, result.CostUsd);
        Assert.Equal("duplicate", (await TryRouteAsync(request)).Status);
        Assert.Equal(1, server.Calls);
        var sent = JsonNode.Parse(server.Body)!;
        Assert.Equal(4, sent.AsObject().Count);
        Assert.Equal("这次用英文", sent["query"]!.GetValue<string>());
        Assert.DoesNotContain("once", server.Body);
        Assert.DoesNotContain("synthetic-value", server.Body);
        Assert.DoesNotContain(account, server.Body);
        Assert.DoesNotContain("ai-playground", server.Body);
        policy = await PutRouteAsync(policy with { Channels = [schema], Online = [new(schema, 0.1m)] });
        request = request with { RequestId = Guid.NewGuid() };
        result = await TryRouteAsync(request);
        Assert.Equal("success", result.Status);
        Assert.Equal("once", Assert.Single(result.Ids));
        Assert.Equal(0.000116m, result.CostUsd);
        var body = JsonNode.Parse(server.Body)!;
        Assert.True(body["response_format"]!["json_schema"]!["strict"]!.GetValue<bool>());
        Assert.Equal(64, body["max_tokens"]!.GetValue<int>());
        Assert.DoesNotContain("once", server.Body);
        Assert.DoesNotContain("synthetic-value", server.Body);
        await SendJsonAsync("system/ai/providers/" + provider, """
            {"name":"fixture","baseUrl":"https://changed.invalid","protocol":"openai-compatible","enabled":true}
            """, 200, "PUT");
        Assert.Equal("no_route", (await TryRouteAsync(request with { RequestId = Guid.NewGuid() })).Status);
        Assert.Equal(2, server.Calls);
        var ledger = await SendJsonAsync("system/ai/routing/usage");
        Assert.Equal(2, ledger.GetArrayLength());
        Assert.DoesNotContain("synthetic-value", ledger.GetRawText());
        Assert.DoesNotContain("classifier-1", ledger.GetRawText());
        Assert.DoesNotContain("这次", ledger.ToString());
    }

    /// <summary>
    /// 错误编号, 额外动作, 无效账单和超限响应都不得交付或重发, 拒判可以正常结算
    /// </summary>
    /// <returns>响应边界和故障账目验证任务</returns>
    [Fact]
    public async Task OnlineDecisionRejectsInvalidReceipts()
    {
        await using var server = new DecisionServer();
        var (account, _, api, schema) = await StartOnlineAsync(server);
        var policy = await PutRouteAsync(new("ai-playground", account, "decision", "playground", [api, "decision/local/local.exact/1"],
            "order", true, 1, true, 0, Online: [new(api, 0.1m)]));
        var request = ExampleRequest() with { LocalOnly = false, MaximumUsd = 1, TimeoutMs = 5000 };
        server.Override = (ctx, _) => ctx.Response.WriteAsync("""{"id":null,"abstained":true,"costUsd":0.001}""");
        var abstain = await TryRouteAsync(request);
        Assert.Equal("abstained", abstain.Status);
        Assert.Empty(abstain.Ids);
        Assert.Equal(0.001m, abstain.CostUsd);
        string[] invalid =
        [
            """{"id":"once","abstained":false,"costUsd":0}""",
            """{"id":"ID","abstained":true,"costUsd":0}""",
            """{"id":"ID","abstained":false,"costUsd":0,"action":"run"}""",
            """{"id":"ID","abstained":false,"costUsd":0,"score":1e999}""",
            """{"id":"ID","id":"ID","abstained":false,"costUsd":0}""",
            """{"id":"ID","abstained":false,"costUsd":0.2}""",
            """{"id":"ID","abstained":false,"costUsd":-1}""",
            """{"id":"ID","abstained":false}""",
            new string(' ', 16385) + """{"id":"ID","abstained":false,"costUsd":0}"""
        ];
        foreach (var body in invalid)
        {
            server.Override = (ctx, id) => ctx.Response.WriteAsync(body.Replace("ID", id, StringComparison.Ordinal));
            var next = request with { RequestId = Guid.NewGuid() };
            var result = await TryRouteAsync(next);
            Assert.Equal("unconfirmed", result.Status);
            Assert.Empty(result.Ids);
            Assert.Equal("duplicate", (await TryRouteAsync(next)).Status);
        }
        server.Override = (ctx, _) =>
        {
            ctx.Response.Redirect(server.Url + "/other");
            return Task.CompletedTask;
        };
        Assert.Equal("unconfirmed", (await TryRouteAsync(request with { RequestId = Guid.NewGuid() })).Status);
        policy = await PutRouteAsync(policy with { Channels = [schema], Online = [new(schema, 0.1m)] });
        server.Override = (ctx, _) => ctx.Response.WriteAsync("""
            {"model":"classifier-1","choices":[{"finish_reason":"stop","message":{"role":"assistant","tool_calls":[],"content":"{\"id\":null,\"abstained\":true}"}}],"usage":{"prompt_tokens":100,"completion_tokens":8}}
            """);
        Assert.Equal("unconfirmed", (await TryRouteAsync(request with { RequestId = Guid.NewGuid() })).Status);
        server.Override = (ctx, _) => Task.Delay(5000, ctx.RequestAborted);
        var lost = request with { RequestId = Guid.NewGuid(), TimeoutMs = 600 };
        Assert.Equal("unconfirmed", (await TryRouteAsync(lost)).Status);
        Assert.Equal("duplicate", (await TryRouteAsync(lost)).Status);
        Assert.Equal(invalid.Length + 4, server.Calls);
        var rows = (await SendJsonAsync("system/ai/routing/usage")).EnumerateArray().ToArray();
        Assert.Equal(server.Calls, rows.Length);
        Assert.Equal(server.Calls - 1, rows.Count(x => x.GetProperty("status").GetString() == "unconfirmed" &&
            x.GetProperty("cost").GetString() == "0.1"));
    }

    /// <summary>
    /// 供应商收到请求后撤销用途授权, 已知费用照常入账但不得交付结果
    /// </summary>
    /// <returns>并发撤权验证任务</returns>
    [Fact]
    public async Task OnlineDecisionRevocationDuringDispatch()
    {
        await using var server = new DecisionServer();
        var (account, _, api, _) = await StartOnlineAsync(server);
        var policy = await PutRouteAsync(new("ai-playground", account, "decision", "playground", [api], "order", true,
            1, true, 0, Online: [new(api, 0.1m)]));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Override = async (ctx, id) =>
        {
            started.SetResult();
            await finish.Task.WaitAsync(ctx.RequestAborted);
            await ctx.Response.WriteAsync(new JsonObject { ["id"] = id, ["abstained"] = false, ["costUsd"] = 0.003m }.ToJsonString());
        };
        var request = ExampleRequest() with { LocalOnly = false, MaximumUsd = 1, TimeoutMs = 8000 };
        var pending = TryRouteAsync(request);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await PutRouteAsync(policy with { AllowRemote = false });
        finish.SetResult();
        var result = await pending;
        Assert.Equal("revoked", result.Status);
        Assert.Empty(result.Ids);
        Assert.Equal(0.003m, result.CostUsd);
        var row = Assert.Single((await SendJsonAsync("system/ai/routing/usage")).EnumerateArray());
        Assert.Equal("ai_revoked", row.GetProperty("error").GetString());
        Assert.Equal("0.003", row.GetProperty("cost").GetString());
        Assert.Equal(1, server.Calls);
    }

    /// <summary>
    /// 真实应用套接字按在途身份核权, 失去应用能力后拒收已派发结果且不能再次外发
    /// </summary>
    /// <returns>实例, 权限和付费回执的端到端验证任务</returns>
    [Fact]
    public async Task OnlineDecisionSdkRevocation()
    {
        await using var server = new DecisionServer();
        var (account, _, api, _) = await StartOnlineAsync(server);
        var services = _app!.Services;
        var options = services.GetRequiredService<MistyBerry.Kernel.Configuration.KernelOptions>();
        var supervisor = services.GetRequiredService<AppProcessSupervisor>();
        var core = services.GetRequiredService<MistyBerry.Sqlite.SqliteDatabase>();
        const string app = "decision-test";
        var token = await AiSpeechSdkTests.StartStubAppAsync(options, core, supervisor, app, ["ai.invoke"]);
        using var sdk = new MistyBerryKernelSdkClient(options.KernelSdkSocketPath, token);
        var request = ExampleRequest() with { Purpose = "preference-scope", LocalOnly = false, MaximumUsd = 1, TimeoutMs = 5000 };
        await PutRouteAsync(new(app, account, "decision", request.Purpose, [api], "order", true, 1, true, 0, Online: [new(api, 0.1m)]));
        var missing = await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdk.RouteCandidatesAsync(request));
        Assert.Equal(403, missing.StatusCode);
        var caller = new MistyBerryCallerIdentity(long.Parse(account, System.Globalization.CultureInfo.InvariantCulture), "admin", 1001, true, false, "");
        await supervisor.WithCallerAsync(app, caller, async identity =>
        {
            var bound = sdk.WithCallerTrace(identity.TraceId);
            Assert.Equal("no_route", (await bound.RouteCandidatesAsync(request with { Purpose = "other" })).Status);
            Assert.Equal("no_route", (await bound.RouteCandidatesAsync(request with { LocalOnly = true })).Status);
            Assert.Equal(0, server.Calls);
            var first = await bound.RouteCandidatesAsync(request);
            Assert.Equal("once", Assert.Single(first.Ids));
            Assert.Equal("duplicate", (await bound.RouteCandidatesAsync(request)).Status);
            server.Override = async (ctx, id) =>
            {
                await core.ExecuteWriteAsync("DELETE FROM app_capability_grants WHERE app_id='decision-test' AND capability='ai.invoke'");
                await ctx.Response.WriteAsync(new JsonObject { ["id"] = id, ["abstained"] = false, ["costUsd"] = 0.001m }.ToJsonString());
            };
            var rejected = await bound.RouteCandidatesAsync(request with { RequestId = Guid.NewGuid() });
            Assert.Equal("revoked", rejected.Status);
            Assert.Empty(rejected.Ids);
            var denied = await Assert.ThrowsAsync<MistyBerrySdkException>(() => bound.RouteCandidatesAsync(request));
            Assert.Equal(403, denied.StatusCode);
            Assert.Equal(2, server.Calls);
        });
    }

    /// <summary>
    /// 结构化预占不足, 密钥已丢失或输入过长均在发送前停止并释放费用
    /// </summary>
    /// <returns>无外发与预占释放验证任务</returns>
    [Fact]
    public async Task OnlineDecisionPreparationFailure()
    {
        await using var server = new DecisionServer();
        var (account, provider, _, schema) = await StartOnlineAsync(server);
        var request = ExampleRequest() with { LocalOnly = false, MaximumUsd = 1, TimeoutMs = 5000 };
        var policy = await PutRouteAsync(new("ai-playground", account, "decision", "playground", [schema], "order", true,
            1, true, 0, Online: [new(schema, 0m)]));
        Assert.Equal("online_config", (await TryRouteAsync(request)).Reason);
        policy = await PutRouteAsync(policy with { Online = [new(schema, 0.1m)] });
        Assert.Equal("online_config", (await TryRouteAsync(request with { Query = new string('x', 513), RequestId = Guid.NewGuid() })).Reason);
        await SendJsonAsync("system/ai/providers/" + provider, $$"""
            {"name":"fixture","baseUrl":"{{server.Url}}","secretKeyRef":"missing","protocol":"openai-compatible","enabled":true}
            """, 200, "PUT");
        var snapshot = (await SendJsonAsync("system/ai/routing")).Deserialize(KernelJsonContext.Default.AiRoutingSnapshot)!;
        var changed = snapshot.Channels.Single(c => c.Protocol == "structured").Key;
        Assert.NotEqual(schema, changed);
        await PutRouteAsync(policy with { Channels = [changed], Online = [new(changed, 0.1m)] });
        Assert.Equal("online_config", (await TryRouteAsync(request with { RequestId = Guid.NewGuid() })).Reason);
        Assert.Equal(0, server.Calls);
        var rows = (await SendJsonAsync("system/ai/routing/usage")).EnumerateArray().ToArray();
        Assert.Equal(3, rows.Length);
        Assert.All(rows, row =>
        {
            Assert.Equal("0", row.GetProperty("cost").GetString());
            Assert.Equal("cancelled", row.GetProperty("status").GetString());
        });
    }
}
