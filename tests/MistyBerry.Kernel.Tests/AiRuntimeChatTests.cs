using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.Kernel.Packages;
using MistyBerry.Sqlite;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 用已安装的独立运行时验证真实 SDK 的对话与工具增量处理
/// </summary>
public sealed partial class AiCliStreamTurnTests
{
    /// <summary>
    /// 仅替代最后一跳模型 HTTP 调用
    /// </summary>
    private sealed class ChatProvider : HttpMessageHandler
    {
        /// <summary>
        /// 验证路由绑定和工具定义, 返回普通或分片响应
        /// </summary>
        /// <param name="request">内核派发的 HTTP 请求</param>
        /// <param name="cancellationToken">取消信号</param>
        /// <returns>测试响应</returns>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/v1/embeddings")
            {
                using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                Assert.Equal("bound-model", payload.RootElement.GetProperty("model").GetString());
                var bad = payload.RootElement.GetProperty("input")[0].GetString() == "invalid";
                return new HttpResponseMessage
                {
                    Content = new StringContent(bad
                        ? """{"data":[{"index":0,"embedding":[0,0]}],"usage":{"prompt_tokens":2}}"""
                        : """{"data":[{"index":1,"embedding":[1,2]},{"index":0,"embedding":[3,4]}],"usage":{"prompt_tokens":12}}""",
                        Encoding.UTF8, "application/json")
                };
            }
            Assert.Equal("https://test.invalid/v1/chat/completions", request.RequestUri!.ToString());
            using var doc = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var body = doc.RootElement;
            Assert.Equal("bound-model", body.GetProperty("model").GetString());
            Assert.Equal(400, body.GetProperty("max_completion_tokens").GetInt32());
            Assert.Equal("system", body.GetProperty("messages")[0].GetProperty("role").GetString());
            var content = body.GetProperty("messages")[1].GetProperty("content");
            if (content.ValueKind == JsonValueKind.Array)
            {
                Assert.Equal("hello", content[0].GetProperty("text").GetString());
                Assert.Equal("data:image/png;base64,iVBORw0KGgo=", content[1].GetProperty("image_url").GetProperty("url").GetString());
            }
            else
            {
                Assert.Equal("hello", content.GetString());
            }
            Assert.Equal("search", body.GetProperty("tools")[0].GetProperty("function").GetProperty("name").GetString());
            var stream = body.GetProperty("stream").GetBoolean();
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = stream ? new StringContent("""
                    : keep-alive

                    data: {"choices":[{"delta":{"content":"a","tool_calls":[{"index":0,"id":"id1","function":{"name":"sea","arguments":"{"}}]}}]}

                    data: {"choices":[{"delta":{"content":"b","tool_calls":[{"index":0,"function":{"name":"rch","arguments":"}"}}]},"finish_reason":"tool_calls"}]}

                    data: {"choices":[],"usage":{"prompt_tokens":13,"completion_tokens":7}}

                    data: [DONE]
                    """, Encoding.UTF8, "text/event-stream") : new StringContent("""
                    {"choices":[{"message":{"content":"plain"}}],"usage":{"prompt_tokens":11,"completion_tokens":3}}
                    """, Encoding.UTF8, "application/json")
            };
        }
    }

    /// <summary>
    /// 复用同一应用与在途身份检验旧 SDK, 不依赖真实供应商
    /// </summary>
    /// <param name="sdk">应用实例客户端</param>
    /// <param name="db">隔离的计费库</param>
    /// <returns>测试任务</returns>
    private static async Task VerifyChatAsync(MistyBerryKernelSdkClient sdk, SqliteDatabase db)
    {
        await db.ExecuteWriteAsync("""
            INSERT INTO ai_providers(id,name,protocol,base_url,enabled,created_at_ms,updated_at_ms)
            VALUES(9001,'Chat','openai-compatible','https://test.invalid/v1',1,1,1);
            INSERT INTO ai_models(id,provider_id,logical_name,upstream_model,input_price_per_1m,output_price_per_1m,is_default,enabled,created_at_ms,updated_at_ms,metadata_json)
            VALUES(9002,9001,'runtime-model','bound-model','0','0',0,1,1,1,'{"maxOutputTokenParameter":"max_completion_tokens"}');
            """);
        var input = new MistyBerrySdkAiChatRequest("hello", "runtime-model", "instructions",
            Tools: [new("search", "lookup", """{"type":"object"}""")], MaxTokens: 400);
        var reply = await sdk.ChatCompletionAsync(input);
        Assert.Equal("plain", reply.Reply);
        Assert.Equal(11, reply.PromptTokens);
        Assert.Equal(3, reply.CompletionTokens);
        var visual = input with
        {
            Prompt = "", Messages = [new("user", "hello", Images: [new("image/png", "iVBORw0KGgo=")])]
        };
        var missing = await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdk.ChatCompletionAsync(visual));
        Assert.Equal(400, missing.StatusCode);
        await db.ExecuteWriteAsync("""
            UPDATE ai_models SET metadata_json=json_set(metadata_json,'$.capabilities','Text, Vision, ToolCalls') WHERE id=9002;
            """);
        Assert.Equal("plain", (await sdk.ChatCompletionAsync(visual)).Reply);
        var chunks = new List<MistyBerrySdkAiStreamChunk>();
        await foreach (var chunk in sdk.StreamChatCompletionAsync(input))
        {
            chunks.Add(chunk);
        }
        Assert.Equal(["a", "b"], chunks.Where(c => !c.Done).Select(c => c.Delta));
        var last = Assert.Single(chunks, c => c.Done);
        Assert.Equal("tool_calls", last.FinishReason);
        Assert.Equal(13, last.PromptTokens);
        Assert.Equal(7, last.CompletionTokens);
        Assert.Equal(reply.CostDecimal, last.CostDecimal);
        Assert.All(chunks.Where(c => !c.Done), c => Assert.Null(c.CostDecimal));
        Assert.Equal(new MistyBerrySdkAiToolCall("id1", "search", "{}"), Assert.Single(last.ToolCalls!));
        var vectors = await sdk.CreateEmbeddingsAsync(new(["first", "second"], "runtime-model"));
        Assert.Equal(12, vectors.PromptTokens);
        Assert.Equal([3f, 4f], vectors.Embeddings[0]);
        Assert.Equal([1f, 2f], vectors.Embeddings[1]);
        var invalid = await Assert.ThrowsAsync<MistyBerrySdkException>(() => sdk.CreateEmbeddingsAsync(new(["invalid"], "runtime-model")));
        Assert.Equal(502, invalid.StatusCode);
        Assert.Equal(1L, await db.QueryScalarInt64Async("""
            SELECT COUNT(*) FROM ai_invocations WHERE account_id=301 AND status='success' AND prompt_tokens=13 AND completion_tokens=7
            """));
    }

    /// <summary>
    /// 断线不重放派发, 下一次请求按需重启运行时并验证协议版本
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task MissingAndDisconnectedRuntimeFailClosedAndRecover()
    {
        await using var app = await KernelApplication.BuildInitializedAsync([], o =>
        {
            o.DataDirectory = Path.Combine(_tempDir, "kernel");
            o.SystemPackagesDirectory = Path.Combine(_tempDir, "empty");
            o.AutoSyncLinuxUsersOnStartup = false;
        }, bindKestrelPorts: false, configureBuilder: b => b.WebHost.UseTestServer());
        await app.StartAsync();
        try
        {
            var services = app.Services;
            var supervisor = services.GetRequiredService<AppProcessSupervisor>();
            var installer = services.GetRequiredService<MbpkgPackageInstaller>();
            using var archive = await AiRuntimeFixture.PackAsync(services);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            var ct = deadline.Token;
            var dispatched = 0;
            var input = new MistyBerrySdkAiChatRequest("hi");
            async Task InvokeAsync()
            {
                await supervisor.ChatRuntimeAsync(input, KernelSdkSocketHost.ChatPolicy("local", input, false), async _ =>
                {
                    dispatched++;
                    await supervisor.StopAppAsync("ai-runtime", ct);
                    return new HttpResponseMessage { Content = new StringContent("{}") };
                }, null, ct);
            }

            await Assert.ThrowsAsync<InvalidOperationException>(InvokeAsync);
            Assert.Equal(0, dispatched);
            var unseeded = await Assert.ThrowsAsync<MbpkgInstallException>(() => installer.InstallAsync(archive, [], false, 1, "test", ct));
            Assert.Equal("ai_runtime_seed_required", unseeded.ErrorCode);
            archive.Position = 0;
            await installer.InstallSystemSeedAsync(archive, ct);
            var before = await supervisor.EnsureRunningAsync("ai-runtime", ct);
            var speech = new JsonObject
            {
                ["operation"] = "speech", ["provider"] = "volcengine-speech", ["text"] = "hello",
                ["voice"] = "calm", ["speed"] = 1.0, ["format"] = "wav"
            };
            var volc = await supervisor.InvokeRuntimeAsync(speech, null, ct);
            Assert.Equal("calm", volc["audio"]!["voice_type"]!.ToString());
            Assert.Null(volc["app"]!["appid"]);
            speech["provider"] = "openai-compatible";
            var compatible = await supervisor.InvokeRuntimeAsync(speech, null, ct);
            Assert.Equal("hello", compatible["input"]!.ToString());
            Assert.Equal("wav", compatible["response_format"]!.ToString());
            var transcription = new JsonObject { ["operation"] = "transcription", ["mime"] = "audio/ogg" };
            var transcript = await supervisor.InvokeRuntimeAsync(transcription, async channel =>
            {
                Assert.Equal("ogg", (await channel.ReadAsync(ct))["extension"]!.ToString());
                await channel.SendAsync(new JsonObject { ["body"] = new JsonObject { ["text"] = " hello " } }, ct);
                return await channel.ResultAsync(ct);
            }, ct);
            Assert.Equal("hello", transcript["text"]!.ToString());
            await Assert.ThrowsAsync<IOException>(InvokeAsync);
            Assert.Equal(1, dispatched);
            var unknown = new JsonObject { ["operation"] = "future-operation" };
            await Assert.ThrowsAsync<ArgumentException>(() => supervisor.InvokeRuntimeAsync(unknown, null, ct));
            var restarted = await supervisor.EnsureRunningAsync("ai-runtime", ct);
            Assert.NotEqual(before.Pid, restarted.Pid);
            var missing = await Assert.ThrowsAsync<MbpkgInstallException>(() => installer.RollbackSystemPackageAsync("ai-runtime", ct));
            Assert.Equal("ai_runtime_seed_required", missing.ErrorCode);
            Assert.Equal(restarted.Pid, (await supervisor.EnsureRunningAsync("ai-runtime", ct)).Pid);

            var factory = Directory.CreateDirectory(Path.Combine(_tempDir, "empty"));
            archive.Position = 0;
            await using (var bundle = File.Create(Path.Combine(factory.FullName, "ai-runtime.mbpkg")))
            {
                await archive.CopyToAsync(bundle, ct);
            }
            var nextVersion = AiRuntimeFixture.NextVersion(before.Version);
            using var upgrade = await AiRuntimeFixture.PackAsync(services, nextVersion);
            await installer.InstallAsync(upgrade, [], false, 1, "test", ct);
            Assert.Equal(nextVersion, (await supervisor.EnsureRunningAsync("ai-runtime", ct)).Version);
            Assert.True(await installer.RollbackSystemPackageAsync("ai-runtime", ct));
            Assert.Equal(before.Version, (await supervisor.EnsureRunningAsync("ai-runtime", ct)).Version);
        }
        finally
        {
            await app.StopAsync();
        }
    }
}
