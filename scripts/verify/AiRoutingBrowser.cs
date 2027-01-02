using System.Diagnostics;
using System.Text;
using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 通过测试进程独享套接字验证三个独立管理应用和真实内核
/// </summary>
public sealed partial class M3PackageRuntimeTests
{
    /// <summary>
    /// 串联保存策略, 预览, 派发, 脱敏记录和停用, 浏览器不接触测试超级管理员凭据
    /// </summary>
    /// <returns>完整交互核验任务</returns>
    [Fact]
    public async Task CandidateRoutingBrowser()
    {
        var cpu = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("MISTYBERRY_DECISION_STAGE"));
        if (cpu)
        {
            StageDecisionModels();
        }
        var online = Environment.GetEnvironmentVariable("MISTYBERRY_ONLINE_DECISION") == "1";
        await using var server = online ? new DecisionServer() : null;
        if (server is not null)
        {
            await StartOnlineAsync(server);
        }
        else
        {
            await StartKernelAsync(tidalGate: new TidalExecutionGate(telemetryOverride: () => (5, 30)));
            await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
        }
        var socket = Path.Combine(Directory.CreateTempSubdirectory("routing-").FullName, "bridge.sock");
        try
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.ConfigureKestrel(options => options.ListenUnixSocket(socket));
            await using var bridge = builder.Build();
            bridge.Run(async ctx =>
            {
                var path = ctx.Request.Path.Value;
                if ((ctx.Request.Method, path) is not (("GET" or "PUT", "/api/system/ai/routing") or
                    ("GET", "/api/system/ai/routing/usage") or ("POST", "/api/system/ai/routing/test")))
                {
                    ctx.Response.StatusCode = 404;
                    return;
                }
                using var reader = new StreamReader(ctx.Request.Body);
                var body = await reader.ReadToEndAsync(ctx.RequestAborted);
                using var req = new HttpRequestMessage(new HttpMethod(ctx.Request.Method), path[5..] + ctx.Request.QueryString.Value);
                req.Headers.Add("X-MistyBerry-Shell", "1");
                if (body.Length > 0)
                {
                    req.Content = new StringContent(body, Encoding.UTF8, "application/json");
                }
                using var result = await _client!.SendAsync(req, ctx.RequestAborted);
                ctx.Response.StatusCode = (int)result.StatusCode;
                await result.Content.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
            });
            await bridge.StartAsync();
            using var legacy = new MistyBerryKernelSdkClient(socket, "test-token");
            Assert.Equal("unsupported", (await legacy.RouteCandidatesAsync(ExampleRequest())).Status);
            var start = new ProcessStartInfo("node")
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetFullPath("../../../../../web", AppContext.BaseDirectory),
                ArgumentList = { "node_modules/@playwright/test/cli.js", "test", "ai-budgets.spec.ts",
                    "-g", "CandidateRoutingBrowser", "--workers=1", "--timeout=65000", "--reporter=list",
                    "--output", Path.Combine(_tempDir, "browser") },
                Environment = { ["MISTYBERRY_ROUTING_SOCKET"] = socket },
                RedirectStandardOutput = true
            };
            using var process = Process.Start(start) ?? throw new InvalidOperationException();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            try
            {
                var log = await process.StandardOutput.ReadToEndAsync(timeout.Token);
                await process.WaitForExitAsync(timeout.Token);
                Assert.True(process.ExitCode == 0 && log.Contains("1 passed", StringComparison.Ordinal), log);
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                }
            }
            var row = Assert.Single((await SendJsonAsync("system/ai/routing/usage")).EnumerateArray());
            Assert.Equal(online ? "sample" : cpu ? "local.scope-zh" : "local.exact", row.GetProperty("model").GetString());
            if (server is not null)
            {
                Assert.Equal(1, server.Calls);
                Assert.Equal("online", row.GetProperty("location").GetString());
            }
            else if (!cpu)
            {
                Assert.Equal("ai_abstained", row.GetProperty("error").GetString());
            }
            Assert.Equal(online ? "0.000116" : "0", row.GetProperty("cost").GetString());
            var snapshot = await SendJsonAsync("system/ai/routing");
            Assert.False(Assert.Single(snapshot.GetProperty("policies").EnumerateArray()).GetProperty("enabled").GetBoolean());
        }
        finally
        {
            File.Delete(socket);
            Directory.Delete(Path.GetDirectoryName(socket)!);
        }
    }
}
