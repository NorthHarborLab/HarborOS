using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using MistyBerry.AppSdk;
using MistyBerry.AppSdk.Testing;
using MistyBerry.Packager;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 描述网关测试端点返回给单元测试的强类型回显载荷
/// </summary>
/// <param name="Username">当前已认证调用方登录名</param>
/// <param name="AccountId">当前已认证账号标识</param>
/// <param name="AppId">注入的 SDK 上下文应用标识</param>
/// <param name="IsKernelHosted">运行时托管标记</param>
internal sealed record OverhaulGatewayEchoDto(
    string Username,
    long AccountId,
    string AppId,
    bool IsKernelHosted);

/// <summary>
/// 为 AppSdkOverhaulTests 提供零反射源生成 JSON 序列化上下文
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(OverhaulGatewayEchoDto))]
internal sealed partial class OverhaulTestJsonContext : JsonSerializerContext
{
}

/// <summary>
/// 验证 MistyBerry.AppSdk 0.3.0 零反射宿主网关, 显式身份作用域, 内存测试桩, 静态 MCP 摘要与 MistyBerry.Packager 脚手架升级
/// </summary>
public sealed class AppSdkOverhaulTests : IDisposable
{
    /// <summary>
    /// 串行化涉及进程环境变量修改的测试用例以消除并发干扰
    /// </summary>
    private static readonly SemaphoreSlim EnvGate = new(1, 1);

    /// <summary>
    /// 当前测试实例独占的临时工作目录路径
    /// </summary>
    private readonly string _tempRoot = Directory.CreateTempSubdirectory("mistyberry-sdk-overhaul-").FullName;

    /// <summary>
    /// 清理当前测试实例创建的临时工作目录
    /// </summary>
    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// 验证 CreateAppBuilder 严格限制本地开发 HTTP 仅允许回环地址且在存在实例令牌时拒绝回退至 TCP
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task CreateAppBuilderEnforcesUnixSocketOrStrictLoopbackDevHttp()
    {
        await WithEnvironmentAsync(
            new Dictionary<string, string?>
            {
                [MistyBerryAppHost.EnvAppSocket] = null,
                [MistyBerryAppHost.EnvInstanceToken] = null,
                [MistyBerryAppHost.EnvDevListenHttp] = null,
            },
            () =>
            {
                Assert.Throws<InvalidOperationException>(() => MistyBerryAppHost.CreateAppBuilder([]));
                return Task.CompletedTask;
            });

        await WithEnvironmentAsync(
            new Dictionary<string, string?>
            {
                [MistyBerryAppHost.EnvAppSocket] = null,
                [MistyBerryAppHost.EnvInstanceToken] = "hosted-secret-token",
                [MistyBerryAppHost.EnvDevListenHttp] = "http://127.0.0.1:5099",
            },
            () =>
            {
                Assert.Throws<InvalidOperationException>(() => MistyBerryAppHost.CreateAppBuilder([]));
                return Task.CompletedTask;
            });

        await WithEnvironmentAsync(
            new Dictionary<string, string?>
            {
                [MistyBerryAppHost.EnvAppSocket] = null,
                [MistyBerryAppHost.EnvInstanceToken] = null,
                [MistyBerryAppHost.EnvDevListenHttp] = "http://0.0.0.0:5099",
            },
            () =>
            {
                Assert.Throws<InvalidOperationException>(() => MistyBerryAppHost.CreateAppBuilder([]));
                return Task.CompletedTask;
            });

        var dataDir = Path.Combine(_tempRoot, "standalone-data");
        await WithEnvironmentAsync(
            new Dictionary<string, string?>
            {
                [MistyBerryAppHost.EnvAppSocket] = null,
                [MistyBerryAppHost.EnvInstanceToken] = null,
                [MistyBerryAppHost.EnvDevListenHttp] = "http://127.0.0.1:0",
                [MistyBerryAppHost.EnvAppDataDir] = dataDir,
                [MistyBerryAppHost.EnvMaxMemoryMb] = "384",
                [MistyBerryAppHost.EnvResourceQuotaMode] = "systemd-cgroup",
            },
            async () =>
            {
                var builder = MistyBerryAppHost.CreateAppBuilder([]);
                builder.AddMistyBerryApp(OverhaulTestJsonContext.Default);
                await using (var app = builder.Build())
                {
                    var runtime = app.Services.GetRequiredService<MistyBerryAppRuntime>();
                    Assert.False(runtime.IsKernelHosted);
                    Assert.Equal(Path.GetFullPath(dataDir), runtime.DataDir);
                    Assert.Equal(384, runtime.MaxMemoryMb);
                    Assert.Equal("systemd-cgroup", runtime.ResourceQuotaMode);
                    Assert.IsType<FakeMistyBerryKernelSdkClient>(app.Services.GetRequiredService<IMistyBerryKernelSdkClient>());
                }
            });
    }

    /// <summary>
    /// 验证 UseMistyBerryGateway 身份提取, 双语异常映射, RequireMistyBerryAdmin, RequireMistyBerrySudo, 生命周期钩子与文件库挂载
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task UseMistyBerryGatewayExtractsCallerMapsBilingualErrorsAndGuardsAdminSudoHooksAndLibraries()
    {
        var installedCalled = 0;
        var shutdownCalled = 0;

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.AddMistyBerryApp(OverhaulTestJsonContext.Default);

        await using (var app = builder.Build())
        {
            var fakeSdk = app.Services.GetRequiredService<FakeMistyBerryKernelSdkClient>();
            fakeSdk.Context = new MistyBerrySdkContextResponse("demo-notes", "1.1.0", ["workspace.read"], _tempRoot);

            app.UseMistyBerryGateway();

            app.MapGet("/echo", (RequestDelegate)(async ctx =>
            {
                var caller = ctx.GetMistyBerryCaller();
                var sdk = ctx.RequestServices.GetRequiredService<IMistyBerryKernelSdkClient>();
                var runtime = ctx.RequestServices.GetRequiredService<MistyBerryAppRuntime>();
                var sdkCtx = await sdk.GetContextAsync(ctx.RequestAborted);
                await Results.Json(
                    new OverhaulGatewayEchoDto(caller.Username, caller.AccountId, sdkCtx.AppId, runtime.IsKernelHosted),
                    OverhaulTestJsonContext.Default.OverhaulGatewayEchoDto).ExecuteAsync(ctx);
            }));

            app.MapGet("/err/sdk", (RequestDelegate)(_ =>
                throw new MistyBerrySdkException(429, "ai_budget_exceeded", "Daily AI budget exceeded")));

            app.MapGet("/err/unavailable", (RequestDelegate)(_ =>
                throw new HttpRequestException("UDS refused")));

            app.MapGet("/err/timeout", (RequestDelegate)(_ =>
                throw new OperationCanceledException("Upstream timed out")));

            app.MapPost("/admin-only", (RequestDelegate)(ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status204NoContent;
                return Task.CompletedTask;
            })).RequireMistyBerryAdmin();

            app.MapPost("/sudo-only", (RequestDelegate)(ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status204NoContent;
                return Task.CompletedTask;
            })).RequireMistyBerrySudo();

            app.MapMistyBerryLifecycleHooks(
                onInstall: (_, _) =>
                {
                    Interlocked.Increment(ref installedCalled);
                    return Task.CompletedTask;
                },
                onShutdown: (_, _) =>
                {
                    Interlocked.Increment(ref shutdownCalled);
                    return Task.CompletedTask;
                });

            app.MapMistyBerryFileLibrary("/libraries/notes", (_, caller, _) =>
            {
                IReadOnlyList<MistyBerryFileLibraryRoot> roots =
                [
                    new MistyBerryFileLibraryRoot($"notes-{caller.AccountId}", $"/home/{caller.Username}/Notes", 1893456000000L),
                ];
                return Task.FromResult(roots);
            });

            await app.StartAsync();
            using (var client = app.GetTestClient())
            {
                using (var unauthZh = await client.GetAsync("/echo"))
                {
                    Assert.Equal(HttpStatusCode.Unauthorized, unauthZh.StatusCode);
                    var err = await unauthZh.Content.ReadFromJsonAsync(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse);
                    Assert.NotNull(err);
                    Assert.Equal("caller_required", err.Code);
                    Assert.Contains("身份", err.Message, StringComparison.Ordinal);
                }

                using (var unauthEnReq = new HttpRequestMessage(HttpMethod.Get, "/echo"))
                {
                    unauthEnReq.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9,zh-CN;q=0.5");
                    using (var unauthEn = await client.SendAsync(unauthEnReq))
                    {
                        Assert.Equal(HttpStatusCode.Unauthorized, unauthEn.StatusCode);
                        var err = await unauthEn.Content.ReadFromJsonAsync(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse);
                        Assert.NotNull(err);
                        Assert.Equal("caller_required", err.Code);
                        Assert.Contains("identity", err.Message, StringComparison.OrdinalIgnoreCase);
                    }
                }

                var normalCaller = MistyBerryTestCallerHeaders.CreateCaller(2002, "alice", 1002);
                using (var echoReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(new HttpRequestMessage(HttpMethod.Get, "/echo"), normalCaller))
                {
                    using (var echoResp = await client.SendAsync(echoReq))
                    {
                        Assert.Equal(HttpStatusCode.OK, echoResp.StatusCode);
                        var dto = await echoResp.Content.ReadFromJsonAsync(OverhaulTestJsonContext.Default.OverhaulGatewayEchoDto);
                        Assert.NotNull(dto);
                        Assert.Equal("alice", dto.Username);
                        Assert.Equal(2002, dto.AccountId);
                        Assert.Equal("demo-notes", dto.AppId);
                        Assert.False(dto.IsKernelHosted);
                    }
                }

                using (var sdkErrReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(new HttpRequestMessage(HttpMethod.Get, "/err/sdk"), normalCaller))
                {
                    using (var sdkErrResp = await client.SendAsync(sdkErrReq))
                    {
                        Assert.Equal((HttpStatusCode)429, sdkErrResp.StatusCode);
                        var err = await sdkErrResp.Content.ReadFromJsonAsync(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse);
                        Assert.NotNull(err);
                        Assert.Equal("ai_budget_exceeded", err.Code);
                    }
                }

                using (var netErrReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(new HttpRequestMessage(HttpMethod.Get, "/err/unavailable"), normalCaller))
                {
                    using (var netErrResp = await client.SendAsync(netErrReq))
                    {
                        Assert.Equal(HttpStatusCode.BadGateway, netErrResp.StatusCode);
                        var err = await netErrResp.Content.ReadFromJsonAsync(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse);
                        Assert.NotNull(err);
                        Assert.Equal("sdk_unavailable", err.Code);
                    }
                }

                using (var timeoutReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(new HttpRequestMessage(HttpMethod.Get, "/err/timeout"), normalCaller))
                {
                    timeoutReq.Headers.TryAddWithoutValidation("Accept-Language", "en-US");
                    using (var timeoutResp = await client.SendAsync(timeoutReq))
                    {
                        Assert.Equal(HttpStatusCode.GatewayTimeout, timeoutResp.StatusCode);
                        var err = await timeoutResp.Content.ReadFromJsonAsync(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse);
                        Assert.NotNull(err);
                        Assert.Equal("sdk_timeout", err.Code);
                        Assert.Contains("timed out", err.Message, StringComparison.OrdinalIgnoreCase);
                    }
                }

                using (var nonAdminReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(new HttpRequestMessage(HttpMethod.Post, "/admin-only"), normalCaller))
                {
                    using (var nonAdminResp = await client.SendAsync(nonAdminReq))
                    {
                        Assert.Equal(HttpStatusCode.Forbidden, nonAdminResp.StatusCode);
                        var err = await nonAdminResp.Content.ReadFromJsonAsync(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse);
                        Assert.NotNull(err);
                        Assert.Equal("auth_admin_required", err.Code);
                    }
                }

                var adminNoSudo = MistyBerryTestCallerHeaders.CreateAdminCaller(sudoActive: false);
                using (var adminOkReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(new HttpRequestMessage(HttpMethod.Post, "/admin-only"), adminNoSudo))
                {
                    using (var adminOkResp = await client.SendAsync(adminOkReq))
                    {
                        Assert.Equal(HttpStatusCode.NoContent, adminOkResp.StatusCode);
                    }
                }

                using (var noSudoReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(new HttpRequestMessage(HttpMethod.Post, "/sudo-only"), adminNoSudo))
                {
                    using (var noSudoResp = await client.SendAsync(noSudoReq))
                    {
                        Assert.Equal(HttpStatusCode.Forbidden, noSudoResp.StatusCode);
                        var err = await noSudoResp.Content.ReadFromJsonAsync(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse);
                        Assert.NotNull(err);
                        Assert.Equal("sudo_elevation_required", err.Code);
                    }
                }

                var adminWithSudo = MistyBerryTestCallerHeaders.CreateAdminCaller(sudoActive: true);
                using (var sudoOkReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(new HttpRequestMessage(HttpMethod.Post, "/sudo-only"), adminWithSudo))
                {
                    using (var sudoOkResp = await client.SendAsync(sudoOkReq))
                    {
                        Assert.Equal(HttpStatusCode.NoContent, sudoOkResp.StatusCode);
                    }
                }

                using (var hookInstallResp = await client.PostAsync("/_mistyberry/hooks/install", new StringContent("{}", Encoding.UTF8, "application/json")))
                {
                    Assert.Equal(HttpStatusCode.NoContent, hookInstallResp.StatusCode);
                    Assert.Equal(1, installedCalled);
                }

                using (var hookShutdownResp = await client.PostAsync("/_mistyberry/hooks/shutdown", new StringContent("{}", Encoding.UTF8, "application/json")))
                {
                    Assert.Equal(HttpStatusCode.NoContent, hookShutdownResp.StatusCode);
                    Assert.Equal(1, shutdownCalled);
                }

                using (var libReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(new HttpRequestMessage(HttpMethod.Get, "/libraries/notes/roots"), normalCaller))
                {
                    using (var libResp = await client.SendAsync(libReq))
                    {
                        Assert.Equal(HttpStatusCode.OK, libResp.StatusCode);
                        Assert.Equal("no-store", libResp.Headers.CacheControl?.ToString());
                        var roots = await libResp.Content.ReadFromJsonAsync(MistyBerryAppSdkJsonContext.Default.MistyBerryFileLibraryRootArray);
                        Assert.NotNull(roots);
                        var root = Assert.Single(roots);
                        Assert.Equal("notes-2002", root.Id);
                        Assert.Equal("/home/alice/Notes", root.Root);
                        Assert.Equal(1893456000000L, root.Expires);
                    }
                }

                using (var delegatedLibReq = MistyBerryTestCallerHeaders.ApplyCallerHeaders(new HttpRequestMessage(HttpMethod.Get, "/libraries/notes/roots"), normalCaller))
                {
                    delegatedLibReq.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderDelegatedTaskToken, "bg-task-1");
                    using (var delegatedLibResp = await client.SendAsync(delegatedLibReq))
                    {
                        Assert.Equal(HttpStatusCode.Forbidden, delegatedLibResp.StatusCode);
                        var err = await delegatedLibResp.Content.ReadFromJsonAsync(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse);
                        Assert.NotNull(err);
                        Assert.Equal("foreground_caller_required", err.Code);
                    }
                }
            }
        }
    }

    /// <summary>
    /// 验证 WithDelegatedTask 与 WithCallerTrace 在脱离请求上下文的后台 Channel 队列中稳定注入身份头并验证幂等 GET 唤醒短退避重试
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task WithDelegatedTaskAndWithCallerTracePropagateAcrossChannelAndIdempotentGetRetriesWakeup()
    {
        var udsPath = Path.Combine(_tempRoot, "fake-kernel-sdk.sock");
        var capturedHeaders = new List<(string Path, string? TaskToken, string? TraceId, string? Auth, long? ContentLength)>();
        var sync = new object();

        WebApplication BuildUdsStubServer(string socketFile)
        {
            var stubBuilder = WebApplication.CreateSlimBuilder();
            stubBuilder.WebHost.ConfigureKestrel(k =>
            {
                k.ListenUnixSocket(socketFile);
            });
            var stubApp = stubBuilder.Build();
            stubApp.MapGet("/sdk/v1/context", (RequestDelegate)(async ctx =>
            {
                lock (sync)
                {
                    capturedHeaders.Add((
                        ctx.Request.Path.Value ?? string.Empty,
                        ctx.Request.Headers[MistyBerryAppHost.HeaderDelegatedTaskToken].FirstOrDefault(),
                        ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId].FirstOrDefault(),
                        ctx.Request.Headers.Authorization.FirstOrDefault(),
                        ctx.Request.ContentLength));
                }

                await Results.Json(
                    new MistyBerrySdkContextResponse("uds-app", "0.3.0", [], _tempRoot),
                    MistyBerryAppSdkJsonContext.Default.MistyBerrySdkContextResponse).ExecuteAsync(ctx);
            }));
            stubApp.MapPut("/sdk/v1/secrets/{key}", (RequestDelegate)(async ctx =>
            {
                var key = ctx.Request.RouteValues["key"]?.ToString() ?? "unknown";
                var putReq = await JsonSerializer.DeserializeAsync(
                    ctx.Request.Body,
                    MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSecretPutRequest,
                    ctx.RequestAborted);
                lock (sync)
                {
                    capturedHeaders.Add((
                        ctx.Request.Path.Value ?? string.Empty,
                        ctx.Request.Headers[MistyBerryAppHost.HeaderDelegatedTaskToken].FirstOrDefault(),
                        ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId].FirstOrDefault(),
                        ctx.Request.Headers.Authorization.FirstOrDefault(),
                        ctx.Request.ContentLength));
                }

                await Results.Json(
                    new MistyBerrySdkSecretMetadata(key, putReq?.Name ?? key, "app", string.Empty, 100L),
                    MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSecretMetadata).ExecuteAsync(ctx);
            }));
            return stubApp;
        }

        await using (var stub = BuildUdsStubServer(udsPath))
        {
            await stub.StartAsync();

            using (var rootClient = new MistyBerryKernelSdkClient(udsPath, "inst-token-xyz"))
            {
                var channel = Channel.CreateUnbounded<Func<Task>>();
                var consumer = Task.Run(async () =>
                {
                    await foreach (var work in channel.Reader.ReadAllAsync())
                    {
                        await work();
                    }
                });

                var delegatedView = rootClient.WithDelegatedTask("delegated-tok-888");
                var traceView = rootClient.WithCallerTrace("trace-id-999");

                await channel.Writer.WriteAsync(async () =>
                {
                    var ctxResp = await delegatedView.GetContextAsync();
                    Assert.Equal("uds-app", ctxResp.AppId);
                });

                await channel.Writer.WriteAsync(async () =>
                {
                    var meta = await traceView.PutSecretAsync("api_key", new MistyBerrySdkSecretPutRequest("API Key", "secret-val"));
                    Assert.Equal("api_key", meta.SecretKey);
                });

                channel.Writer.Complete();
                await consumer;
            }
        }

        Assert.Equal(2, capturedHeaders.Count);
        Assert.Equal("Bearer inst-token-xyz", capturedHeaders[0].Auth);
        Assert.Equal("delegated-tok-888", capturedHeaders[0].TaskToken);
        Assert.Null(capturedHeaders[0].TraceId);

        Assert.Equal("Bearer inst-token-xyz", capturedHeaders[1].Auth);
        Assert.Null(capturedHeaders[1].TaskToken);
        Assert.Equal("trace-id-999", capturedHeaders[1].TraceId);
        Assert.True(capturedHeaders[1].ContentLength > 0);

        var delayedUdsPath = Path.Combine(_tempRoot, "delayed-wakeup.sock");
        await using (var delayedStub = BuildUdsStubServer(delayedUdsPath))
        {
            using (var wakeupClient = new MistyBerryKernelSdkClient(delayedUdsPath, "inst-wakeup"))
            {
                var delayedStartTask = Task.Run(async () =>
                {
                    await Task.Delay(25);
                    await delayedStub.StartAsync();
                });

                var contextResult = await wakeupClient.GetContextAsync();
                await delayedStartTask;
                Assert.Equal("uds-app", contextResult.AppId);
            }
        }

        var missingPostUdsPath = Path.Combine(_tempRoot, "never-bound.sock");
        using (var postClient = new MistyBerryKernelSdkClient(missingPostUdsPath, "inst-post"))
        {
            await Assert.ThrowsAsync<HttpRequestException>(() =>
                postClient.SendNotificationAsync(new MistyBerrySdkNotificationRequest("T", "B")));
        }
    }

    /// <summary>
    /// 验证 MistyBerryMcpCanonicalizer 递归字典序摘要稳定性以及 FakeMistyBerryKernelSdkClient 全套内存桩与 CallSingleTicketMcpToolAsync 闭环
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task CanonicalizerAndFakeClientVerifySingleTicketMcpWorkspaceSecretsEventsAndTasks()
    {
        var argsOrderA = new JsonObject
        {
            ["query"] = "海港 落日",
            ["provider"] = "mistyberry-photos",
            ["filters"] = new JsonObject
            {
                ["zKey"] = true,
                ["aKey"] = 42,
            },
            ["items"] = new JsonArray(
                new JsonObject { ["b"] = 2, ["a"] = 1 },
                new JsonObject { ["d"] = null, ["c"] = "ok" }),
        };

        var argsOrderB = new JsonObject
        {
            ["items"] = new JsonArray(
                new JsonObject { ["a"] = 1, ["b"] = 2 },
                new JsonObject { ["c"] = "ok", ["d"] = null }),
            ["filters"] = new JsonObject
            {
                ["aKey"] = 42,
                ["zKey"] = true,
            },
            ["provider"] = "mistyberry-photos",
            ["query"] = "海港 落日",
        };

        var digestA = MistyBerryMcpCanonicalizer.ComputeArgumentDigest(argsOrderA);
        var digestB = MistyBerryMcpCanonicalizer.ComputeArgumentDigest(argsOrderB);
        var kernelDigest = MistyBerry.Kernel.Packages.McpArgumentDigest.Compute(argsOrderA);
        Assert.Equal(64, digestA.Length);
        Assert.Equal(digestA, digestB);
        Assert.Equal(kernelDigest, digestA);

        var scopeJson = MistyBerryMcpCanonicalizer.BuildSingleToolScopeJson("media.search", argsOrderA);
        Assert.Equal($"{{\"argumentDigest\":\"{digestA}\",\"purpose\":\"media.search\"}}", scopeJson);

        var fake = new FakeMistyBerryKernelSdkClient();
        fake.SetSecret("db_password", "s3cr3t");
        var secret = await fake.GetSecretAsync("db_password");
        Assert.Equal("s3cr3t", secret.Plaintext);

        await fake.SendNotificationAsync(new MistyBerrySdkNotificationRequest("Backup", "Completed"));
        Assert.Single(fake.SentNotifications);

        await fake.WriteWorkspaceTextAsync(new MistyBerrySdkWorkspaceTextPayload("docs/readme.md", "# Hello"));
        var wsList = await fake.ListWorkspaceAsync("docs");
        Assert.Single(wsList.Items);
        Assert.Equal("readme.md", wsList.Items[0].Name);
        var wsRead = await fake.ReadWorkspaceTextAsync("docs/readme.md");
        Assert.Equal("# Hello", wsRead.Content);

        var pub = await fake.PublishEventAsync(new MistyBerrySdkEventPublishRequest("notes.updated", "{\"id\":1}"));
        Assert.True(pub.Id > 0);
        var polled = await fake.PollEventsAsync("notes.*");
        Assert.Single(polled.Items);
        await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
            fake.PublishEventAsync(new MistyBerrySdkEventPublishRequest("os.spoof", "{}")));

        await fake.UpsertTaskAsync(new MistyBerrySdkTaskUpsertRequest("t-1", "Indexing", "running", 50.0));
        Assert.Single((await fake.ListTasksAsync()).Items);
        await fake.DeleteTaskAsync("t-1");
        Assert.Empty((await fake.ListTasksAsync()).Items);

        fake.RegisterMcpTool("media.search", args => $"{{\"reference\":\"ref-for-{args["provider"]?.GetValue<string>()}\"}}");
        var scopedFake = fake.WithDelegatedTask("task-mcp-01");
        var mcpResult = await scopedFake.CallSingleTicketMcpToolAsync(
            "batch-photos-1",
            "media.search",
            new JsonObject { ["query"] = "海港 落日", ["provider"] = "mistyberry-photos" },
            ttlSeconds: 60);
        Assert.False(mcpResult.IsError);
        Assert.Contains("ref-for-mistyberry-photos", mcpResult.Content[0].Text, StringComparison.Ordinal);

        Assert.Contains(
            fake.RecordedCalls,
            call => call.Operation == nameof(IMistyBerryKernelSdkClient.IssueMcpTicketAsync) &&
                    call.DelegatedTaskToken == "task-mcp-01");

        var singleTicket = await fake.IssueMcpTicketAsync(new MistyBerrySdkMcpTicketIssueRequest(
            "batch-tamper",
            ["media.search"],
            MistyBerryMcpCanonicalizer.BuildSingleToolScopeJson("media.search", new JsonObject { ["provider"] = "mistyberry-photos", ["query"] = "A" }),
            MaxCalls: 1,
            TtlSeconds: 60));

        var mismatchEx = await Assert.ThrowsAsync<MistyBerrySdkException>(() =>
            fake.CallMcpToolAsync(singleTicket.SignedToken, "media.search", new JsonObject { ["provider"] = "mistyberry-photos", ["query"] = "B" }));
        Assert.Equal("mcp_scope_mismatch", mismatchEx.ErrorCode);
    }

    /// <summary>
    /// 验证 MistyBerry.Packager 动态选取最新 SemVer SDK 制品, 支持 --frontend-only 与 --with-sqlite, 导出 Draft 2020-12 Schema 与 check 检查器
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task PackagerScaffoldsAllModesWithDynamicSdkVersionsGeneratesSchemaAndValidatesProjects()
    {
        var fakeSdkDir = Path.Combine(_tempRoot, "sdk-artifacts");
        Directory.CreateDirectory(Path.Combine(fakeSdkDir, "nuget"));
        Directory.CreateDirectory(Path.Combine(fakeSdkDir, "npm"));

        await File.WriteAllTextAsync(Path.Combine(fakeSdkDir, "nuget", "MistyBerry.AppSdk.0.2.0-dev.2.nupkg"), "old-dev2");
        await File.WriteAllTextAsync(Path.Combine(fakeSdkDir, "nuget", "MistyBerry.AppSdk.0.2.0-dev.6.nupkg"), "old-dev6");
        await File.WriteAllTextAsync(Path.Combine(fakeSdkDir, "nuget", "MistyBerry.AppSdk.0.3.0.nupkg"), "new-030");
        await File.WriteAllTextAsync(Path.Combine(fakeSdkDir, "nuget", "MistyBerry.Sqlite.0.2.0-dev.2.nupkg"), "old-sqlite");
        await File.WriteAllTextAsync(Path.Combine(fakeSdkDir, "nuget", "MistyBerry.Sqlite.0.3.0.nupkg"), "new-sqlite-030");
        await File.WriteAllTextAsync(Path.Combine(fakeSdkDir, "npm", "mistyberry-desktop-sdk-1.1.0-dev.3.tgz"), "old-npm");
        await File.WriteAllTextAsync(Path.Combine(fakeSdkDir, "npm", "mistyberry-desktop-sdk-1.2.0.tgz"), "new-npm-120");

        var fullDir = Path.Combine(_tempRoot, "app-fullstack");
        var webOnlyDir = Path.Combine(_tempRoot, "app-frontend");
        var sqliteDir = Path.Combine(_tempRoot, "app-sqlite");
        var headlessDir = Path.Combine(_tempRoot, "app-headless");

        await WithEnvironmentAsync(
            new Dictionary<string, string?>
            {
                ["MISTYBERRY_SDK_DIR"] = fakeSdkDir,
            },
            () =>
            {
                Assert.Equal(0, MistyBerry.Packager.Program.Main(["new", "demo-full", "--dir", fullDir, "--name", "Demo Full"]));
                Assert.Equal(0, MistyBerry.Packager.Program.Main(["new", "demo-web", "--dir", webOnlyDir, "--frontend-only"]));
                Assert.Equal(0, MistyBerry.Packager.Program.Main(["new", "demo-sql", "--dir", sqliteDir, "--with-sqlite"]));
                Assert.Equal(0, MistyBerry.Packager.Program.Main(["new", "demo-svc", "--dir", headlessDir, "--headless", "--daemon"]));
                Assert.Equal(1, MistyBerry.Packager.Program.Main(["new", "bad-combo", "--dir", Path.Combine(_tempRoot, "bad"), "--frontend-only", "--with-sqlite"]));
                return Task.CompletedTask;
            });

        var fullCsproj = await File.ReadAllTextAsync(Path.Combine(fullDir, "server", "Server.csproj"));
        Assert.Contains("Version=\"0.3.0\"", fullCsproj, StringComparison.Ordinal);
        Assert.DoesNotContain("0.2.0-dev.2", fullCsproj, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(fullDir, "server", "vendor", "MistyBerry.AppSdk.0.3.0.nupkg")));

        var fullPkgJson = await File.ReadAllTextAsync(Path.Combine(fullDir, "web", "package.json"));
        Assert.Contains("file:vendor/mistyberry-desktop-sdk-1.2.0.tgz", fullPkgJson, StringComparison.Ordinal);
        Assert.DoesNotContain("1.1.0-dev.3", fullPkgJson, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(fullDir, "web", "vendor", "mistyberry-desktop-sdk-1.2.0.tgz")));

        var fullProgramCs = await File.ReadAllTextAsync(Path.Combine(fullDir, "server", "Program.cs"));
        Assert.Contains("AddMistyBerryApp", fullProgramCs, StringComparison.Ordinal);
        Assert.Contains("UseMistyBerryGateway", fullProgramCs, StringComparison.Ordinal);

        var fullAppVue = await File.ReadAllTextAsync(Path.Combine(fullDir, "web", "src", "App.vue"));
        Assert.Contains("AppSidebarLayout", fullAppVue, StringComparison.Ordinal);
        Assert.Contains("useAppLoading", fullAppVue, StringComparison.Ordinal);
        Assert.Contains("useMistyBerryDesktop", fullAppVue, StringComparison.Ordinal);
        Assert.Contains("useAppFeedback", fullAppVue, StringComparison.Ordinal);
        Assert.Contains("createTranslator", fullAppVue, StringComparison.Ordinal);
        Assert.DoesNotContain("<h1", fullAppVue, StringComparison.OrdinalIgnoreCase);

        var fullBuildSh = await File.ReadAllTextAsync(Path.Combine(fullDir, "build-mbpkg.sh"));
        Assert.Contains("--locked-mode", fullBuildSh, StringComparison.Ordinal);
        Assert.Contains("--frozen-lockfile", fullBuildSh, StringComparison.Ordinal);
        Assert.DoesNotContain("private.pem", fullBuildSh, StringComparison.Ordinal);

        Assert.False(Directory.Exists(Path.Combine(webOnlyDir, "server")));
        var webManifest = JsonSerializer.Deserialize(
            await File.ReadAllBytesAsync(Path.Combine(webOnlyDir, "manifest.json")),
            MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest);
        Assert.NotNull(webManifest);
        Assert.Null(webManifest.Backend);

        var sqliteCsproj = await File.ReadAllTextAsync(Path.Combine(sqliteDir, "server", "Server.csproj"));
        Assert.Contains("Include=\"MistyBerry.Sqlite\" Version=\"0.3.0\"", sqliteCsproj, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(sqliteDir, "server", "vendor", "MistyBerry.Sqlite.0.3.0.nupkg")));
        Assert.True(File.Exists(Path.Combine(sqliteDir, "server", "Migrations", "0001_init.sql")));
        var sqliteProgramCs = await File.ReadAllTextAsync(Path.Combine(sqliteDir, "server", "Program.cs"));
        Assert.Contains("SqliteEmbeddedMigrations.LoadFromAssembly", sqliteProgramCs, StringComparison.Ordinal);

        Assert.False(Directory.Exists(Path.Combine(headlessDir, "web")));
        var headlessManifest = JsonSerializer.Deserialize(
            await File.ReadAllBytesAsync(Path.Combine(headlessDir, "manifest.json")),
            MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest);
        Assert.NotNull(headlessManifest);
        Assert.Equal("daemon", headlessManifest.Backend?.Lifecycle);
        Assert.True(headlessManifest.Backend?.Headless);

        var schemaOutPath = Path.Combine(_tempRoot, "manifest.schema.json");
        Assert.Equal(0, MistyBerry.Packager.Program.Main(["schema", schemaOutPath]));
        var schemaJson = await File.ReadAllTextAsync(schemaOutPath);
        using (var doc = JsonDocument.Parse(schemaJson))
        {
            Assert.Equal("https://json-schema.org/draft/2020-12/schema", doc.RootElement.GetProperty("$schema").GetString());
            Assert.True(doc.RootElement.GetProperty("properties").TryGetProperty("capabilities", out _));
            Assert.True(doc.RootElement.GetProperty("$defs").TryGetProperty("backendSpec", out _));
        }

        var repoSchemaPath = FindRepoFile("docs/schemas/manifest.schema.json");
        Assert.True(File.Exists(repoSchemaPath));
        Assert.Equal(schemaJson, await File.ReadAllTextAsync(repoSchemaPath));

        Assert.Equal(1, MistyBerry.Packager.Program.Main(["check", fullDir]));

        await File.WriteAllTextAsync(Path.Combine(fullDir, "server", "packages.lock.json"), "{\"version\":2,\"dependencies\":{}}");
        await File.WriteAllTextAsync(Path.Combine(fullDir, "web", "pnpm-lock.yaml"), "lockfileVersion: '9.0'\n");
        Assert.Equal(0, MistyBerry.Packager.Program.Main(["check", fullDir]));

        await File.WriteAllTextAsync(Path.Combine(webOnlyDir, "web", "pnpm-lock.yaml"), "lockfileVersion: '9.0'\n");
        Assert.Equal(0, MistyBerry.Packager.Program.Main(["check", webOnlyDir]));

        var leakedKeyPath = Path.Combine(webOnlyDir, "publisher.pem");
        await File.WriteAllTextAsync(leakedKeyPath, "PRIVATE KEY");
        var keyFailure = PackageProjectChecker.Check(webOnlyDir);
        Assert.False(keyFailure.Passed);
        Assert.Contains(keyFailure.Errors, e => e.Contains("publisher.pem", StringComparison.Ordinal));
        File.Delete(leakedKeyPath);

        var badFrontendManifest = webManifest with { Capabilities = ["host.docker"] };
        await File.WriteAllBytesAsync(
            Path.Combine(webOnlyDir, "manifest.json"),
            JsonSerializer.SerializeToUtf8Bytes(badFrontendManifest, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest));
        var capFailure = PackageProjectChecker.Check(webOnlyDir);
        Assert.False(capFailure.Passed);
        Assert.Contains(capFailure.Errors, e => e.Contains("host.docker", StringComparison.Ordinal));
    }

    /// <summary>
    /// 验证仓库真实系统前端受审核基线保护, 且显式指定冲突身份时拒绝
    /// </summary>
    /// <param name="id">发行清单指定的系统工具标识</param>
    [Theory]
    [InlineData("host-disks")]
    [InlineData("host-firewall")]
    [InlineData("host-logs")]
    [InlineData("host-monitor")]
    [InlineData("host-packages")]
    [InlineData("host-ports")]
    [InlineData("host-services")]
    public void SystemFrontendUsesReviewedCapabilities(string id)
    {
        var root = FindRepoFile($"apps/system/{id}");
        Assert.True(PackageProjectChecker.Check(root).Passed);
        Assert.True(PackageProjectChecker.Check(root, id).Passed);
        Assert.False(PackageProjectChecker.Check(root, "host-network").Passed);
    }

    /// <summary>
    /// 验证伪造仓库目录和自带策略不能获得授权, 外部暂存必须显式绑定身份并通过文件检查
    /// </summary>
    [Fact]
    public void ExternalSystemStageRequiresIndependentIdentity()
    {
        var root = Path.Combine(_tempRoot, "apps", "system", "host-ports");
        Directory.CreateDirectory(Path.Combine(root, "web"));
        File.WriteAllText(Path.Combine(root, "web", "index.html"), "<html></html>");
        File.Copy(FindRepoFile("apps/system/host-ports/manifest.json"), Path.Combine(root, "manifest.json"));
        File.WriteAllText(Path.Combine(_tempRoot, "MistyBerry.slnx"), "<Solution />");
        File.WriteAllText(Path.Combine(root, "system-package-policy.json"), "{}");
        Assert.False(PackageProjectChecker.Check(root).Passed);
        Assert.Equal(0, MistyBerry.Packager.Program.Main(["check", root, "--system-id", "host-ports"]));
        Assert.Equal(1, MistyBerry.Packager.Program.Main(["check", root, "--system-id", "host-disks"]));
        Assert.Equal(1, MistyBerry.Packager.Program.Main(["check", root, "--system-id"]));
        Assert.Equal(1, MistyBerry.Packager.Program.Main(["check", root, "--system-id", "host-ports", "--system-id", "host-ports"]));

        var link = Path.Combine(_tempRoot, "alias");
        Directory.CreateSymbolicLink(link, root);
        Assert.False(PackageProjectChecker.Check(link, "host-ports").Passed);
        File.WriteAllText(Path.Combine(root, "example.pem"), "fixture");
        Assert.Contains(PackageProjectChecker.Check(root, "host-ports").Errors,
            error => error.Contains("example.pem", StringComparison.Ordinal));
    }

    /// <summary>
    /// 验证系统候选无法增删或重复权限, 偷换身份, 添加后端或改变系统依赖和界面模式
    /// </summary>
    /// <param name="field">待篡改的清单字段名称</param>
    /// <param name="value">模拟违规声明的 JSON 片段</param>
    [Theory]
    [InlineData("id", "\"other-app\"")]
    [InlineData("capabilities", "[]")]
    [InlineData("capabilities", "[\"host.logs/read\"]")]
    [InlineData("capabilities", "[\"host.logs/read\",\"host.logs/manage\",\"host.exec\"]")]
    [InlineData("capabilities", "[\"host.logs/read\",\"host.logs/manage\",\"host.logs/manage\"]")]
    [InlineData("capabilities", "[\"host.logs/manage\",\"host.logs/read\"]")]
    [InlineData("aptDependencies", "[{\"package\":\"curl\"}]")]
    [InlineData("backend", "{\"entrypoint\":\"service\"}")]
    [InlineData("headless", "true")]
    public void SystemStageRejectsPolicyDrift(string field, string value)
    {
        var manifest = JsonNode.Parse(File.ReadAllText(FindRepoFile("apps/system/host-logs/manifest.json")))!.AsObject();
        manifest[field] = JsonNode.Parse(value);
        Directory.CreateDirectory(Path.Combine(_tempRoot, "web"));
        File.WriteAllText(Path.Combine(_tempRoot, "web", "index.html"), "<html></html>");
        File.WriteAllText(Path.Combine(_tempRoot, "manifest.json"), manifest.ToJsonString());
        var report = PackageProjectChecker.Check(_tempRoot, "host-logs");
        Assert.False(report.Passed);
        Assert.Contains(report.Errors, error => error.Contains("policy mismatch", StringComparison.Ordinal) ||
                                              error.Contains("Invalid manifest", StringComparison.Ordinal));
    }

    /// <summary>
    /// 在串行门控内临时覆写环境变量并在委托结束后精确还原原始值
    /// </summary>
    /// <param name="overrides">待覆写的环境变量键值映射</param>
    /// <param name="action">在覆写环境内执行的异步操作</param>
    /// <returns>异步完成任务</returns>
    private static async Task WithEnvironmentAsync(
        IReadOnlyDictionary<string, string?> overrides,
        Func<Task> action)
    {
        await EnvGate.WaitAsync();
        var previous = new Dictionary<string, string?>(StringComparer.Ordinal);
        try
        {
            foreach (var (key, value) in overrides)
            {
                previous[key] = Environment.GetEnvironmentVariable(key);
                Environment.SetEnvironmentVariable(key, value);
            }

            await action();
        }
        finally
        {
            foreach (var (key, oldValue) in previous)
            {
                Environment.SetEnvironmentVariable(key, oldValue);
            }

            EnvGate.Release();
        }
    }

    /// <summary>
    /// 从当前测试基目录向上定位包含 MistyBerry.slnx 的仓库内指定相对路径文件
    /// </summary>
    /// <param name="relativePath">仓库内相对路径</param>
    /// <returns>拼接后的绝对文件路径</returns>
    private static string FindRepoFile(string relativePath)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MistyBerry.slnx")))
            {
                return Path.Combine(dir.FullName, relativePath);
            }
        }

        return Path.GetFullPath(relativePath);
    }
}
