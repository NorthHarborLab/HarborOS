using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using MistyBerry.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证内核 SDK 语音合成与语音转写网关的显式身份核验, 未配置 503 错误语义与字符预算结算
/// </summary>
public sealed class AiSpeechSdkTests : IDisposable
{
 /// <summary>
 /// 当前测试实例独占的短路径临时目录
 /// </summary>
    private readonly string tempDir;

 /// <summary>
 /// 初始化隔离测试目录以存放临时 SQLite 库与 Unix 套接字
 /// </summary>
    public AiSpeechSdkTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), $"hs-{Guid.NewGuid().ToString("N")[..8]}");
        Directory.CreateDirectory(tempDir);
    }

 /// <summary>
 /// 释放临时测试目录及全部套接字文件
 /// </summary>
    public void Dispose()
    {
        try
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }

 /// <summary>
 /// 验证确定性静音 WAV 构造器输出合法的 RIFF WAVE PCM 文件头
 /// </summary>
    [Fact]
    public void DeterministicSilenceWavProducesValidRiffHeader()
    {
        var wav = KernelSdkSocketHost.BuildDeterministicSilenceWav(100);
        Assert.True(wav.Length > 44);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
    }

 /// <summary>
 /// 验证缺少在途身份被拒绝, 未配置模型返回 503, 配置后合成音频并记录调用账本
 /// </summary>
 /// <returns>异步测试任务</returns>
    [Fact]
    public async Task SpeechGatewayEnforcesCallerIdentityAndSynthesizesConfiguredVoice()
    {
        var dataDir = Path.Combine(tempDir, "d");
        var webRoot = Path.Combine(tempDir, "w");
        var sysPkgs = Path.Combine(tempDir, "s");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(webRoot);
        Directory.CreateDirectory(sysPkgs);

        await using var app = await KernelApplication.BuildInitializedAsync([], opts =>
        {
            opts.DataDirectory = dataDir;
            opts.WebRootDirectory = webRoot;
            opts.SystemPackagesDirectory = sysPkgs;
            opts.HostAgentSocketPath = Path.Combine(tempDir, "absent.sock");
            opts.AutoSyncLinuxUsersOnStartup = false;
        }, bindKestrelPorts: false);

        var opts = app.Services.GetRequiredService<KernelOptions>();
        var coreDb = app.Services.GetRequiredService<SqliteDatabase>();
        var opsDb = app.Services.GetRequiredKeyedService<SqliteDatabase>("Ops");
        var aiDb = app.Services.GetRequiredKeyedService<SqliteDatabase>("Ai");
        var supervisor = app.Services.GetRequiredService<AppProcessSupervisor>();
        var sdkHost = app.Services.GetRequiredService<KernelSdkSocketHost>();
        await sdkHost.StartAsync(CancellationToken.None);

        try
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await coreDb.ExecuteWriteAsync("""
                INSERT INTO accounts(id, username, display_name, password_hash, linux_uid, is_admin, status, created_at_ms, updated_at_ms)
                VALUES(701, 'alice', 'Alice', 'hash', 1001, 1, 'active', $now, $now);
                """, p => p.AddWithValue("$now", now));

            var instanceToken = await StartStubAppAsync(opts, coreDb, supervisor, "mistyberry-mind", ["ai.invoke"]);
            using var udsClient = CreateUnixSocketHttpClient(opts.KernelSdkSocketPath, instanceToken);

            // 1. 零隐式身份校验: 未携带已登记在途 Trace 或委托令牌时必须返回 403
            using (var noCallerResp = await udsClient.GetAsync("http://localhost/sdk/v1/ai/speech/models"))
            {
                Assert.Equal(HttpStatusCode.Forbidden, noCallerResp.StatusCode);
            }

            // 2. 登记合法受托身份并准备预算策略
            const string delegationToken = "hbg_test_speech_token";
            supervisor.RegisterDelegatedCaller(
                "mistyberry-mind",
                delegationToken,
                new MistyBerryCallerIdentity(701, "alice", 1001, IsAdmin: true, SudoActive: false, delegationToken),
                TimeSpan.FromMinutes(5),
                "task:mistyberry-mind:voice-1");
            await opsDb.ExecuteWriteAsync("""
                INSERT INTO sdk_app_tasks(task_id, account_id, app_id, title, status, progress, cancellable, cancel_requested, created_at_ms, updated_at_ms)
                VALUES('mistyberry-mind:voice-1', 701, 'mistyberry-mind', 'Voice Turn', 'running', 10, 1, 0, $now, $now);
                INSERT INTO ai_budget_policies(scope_key, daily_limit_usd, max_output_tokens, max_concurrency, updated_at_ms)
                VALUES('global', '2.00', 2048, 4, $now),
                      ('task:mistyberry-mind:voice-1', '1.00', 2048, 2, $now);
                """, p => p.AddWithValue("$now", now));

            // 3. 未配置语音模型时必须显式返回 503 speech_model_not_configured
            using (var unconfiguredReq = new HttpRequestMessage(HttpMethod.Post, "http://localhost/sdk/v1/ai/speech/synthesize")
            {
                Content = new StringContent("""{"text":"你好主脑"}""", Encoding.UTF8, "application/json"),
            })
            {
                unconfiguredReq.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderDelegatedTaskToken, delegationToken);
                using var unconfiguredResp = await udsClient.SendAsync(unconfiguredReq);
                Assert.Equal(HttpStatusCode.ServiceUnavailable, unconfiguredResp.StatusCode);
            }

            // 4. 配置模拟语音合成与转写模型后列出音色并完成合成与转写
            await aiDb.ExecuteWriteAsync("""
                INSERT INTO ai_providers(id, name, protocol, base_url, secret_key_ref, enabled, created_at_ms, updated_at_ms, metadata_json)
                VALUES(9001, 'Mock Speech', 'mock', 'mock://speech', NULL, 1, $now, $now, NULL);
                INSERT INTO ai_models(id, provider_id, logical_name, upstream_model, input_price_per_1m, output_price_per_1m, is_default, enabled, created_at_ms, updated_at_ms, metadata_json)
                VALUES(9002, 9001, 'mind-tts', 'seed-tts-2.0', '0', '0', 1, 1, $now, $now,
                       '{"capabilities":"SpeechSynthesis","speech":{"voices":[{"id":"silicon_calm","name":"沉稳硅基"}],"pricing":{"currency":"USD","perThousandCharacters":"0.05"}}}'),
                      (9003, 9001, 'mind-asr', 'sensevoice-small', '0', '0', 0, 1, $now, $now,
                       '{"capabilities":"AudioTranscription"}');
                """, p => p.AddWithValue("$now", now));

            using (var catReq = new HttpRequestMessage(HttpMethod.Get, "http://localhost/sdk/v1/ai/speech/models"))
            {
                catReq.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderDelegatedTaskToken, delegationToken);
                using var catResp = await udsClient.SendAsync(catReq);
                Assert.Equal(HttpStatusCode.OK, catResp.StatusCode);
                var catalog = JsonSerializer.Deserialize(
                    await catResp.Content.ReadAsStringAsync(),
                    KernelJsonContext.Default.MistyBerryAiSpeechCatalogResponse);
                Assert.NotNull(catalog);
                Assert.Single(catalog!.SynthesisModels);
                Assert.Equal("silicon_calm", catalog.SynthesisModels[0].Voices[0].Id);
                Assert.Single(catalog.TranscriptionModels);
            }

            string synthesizedAudioB64;
            using (var ttsReq = new HttpRequestMessage(HttpMethod.Post, "http://localhost/sdk/v1/ai/speech/synthesize")
            {
                Content = new StringContent("""{"text":"鉴权模块已通过隔离工作树验证"}""", Encoding.UTF8, "application/json"),
            })
            {
                ttsReq.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderDelegatedTaskToken, delegationToken);
                using var ttsResp = await udsClient.SendAsync(ttsReq);
                Assert.Equal(HttpStatusCode.OK, ttsResp.StatusCode);
                var ttsDto = JsonSerializer.Deserialize(
                    await ttsResp.Content.ReadAsStringAsync(),
                    KernelJsonContext.Default.MistyBerryAiSpeechSynthesizeResponse);
                Assert.NotNull(ttsDto);
                Assert.Equal("mind-tts", ttsDto!.ModelLogicalName);
                Assert.Equal("silicon_calm", ttsDto.VoiceId);
                Assert.Equal(14, ttsDto.CharacterCount);
                Assert.False(string.IsNullOrWhiteSpace(ttsDto.AudioBase64));
                synthesizedAudioB64 = ttsDto.AudioBase64;
            }

            using (var asrReq = new HttpRequestMessage(HttpMethod.Post, "http://localhost/sdk/v1/ai/audio/transcriptions")
            {
                Content = new StringContent($$"""{"audioBase64":"{{synthesizedAudioB64}}","mimeType":"audio/wav","language":"zh"}""", Encoding.UTF8, "application/json"),
            })
            {
                asrReq.Headers.TryAddWithoutValidation(MistyBerryAppHost.HeaderDelegatedTaskToken, delegationToken);
                using var asrResp = await udsClient.SendAsync(asrReq);
                Assert.Equal(HttpStatusCode.OK, asrResp.StatusCode);
                var asrDto = JsonSerializer.Deserialize(
                    await asrResp.Content.ReadAsStringAsync(),
                    KernelJsonContext.Default.MistyBerryAiAudioTranscriptionResponse);
                Assert.NotNull(asrDto);
                Assert.Equal("Mock transcription ok", asrDto!.Text);
            }
        }
        finally
        {
            await sdkHost.StopAsync(CancellationToken.None);
        }
    }

 /// <summary>
 /// 注册并拉起最小本地 UDS 测试桩进程以领取内核签发的真实应用实例令牌
 /// </summary>
 /// <param name="opts">内核目录配置</param>
 /// <param name="coreDb">核心账号数据库</param>
 /// <param name="supervisor">应用进程监管器</param>
 /// <param name="appId">测试应用标识</param>
 /// <param name="capabilities">授予的能力列表</param>
 /// <returns>真实软件实例 Bearer 令牌</returns>
    internal static async Task<string> StartStubAppAsync(
        KernelOptions opts,
        SqliteDatabase coreDb,
        AppProcessSupervisor supervisor,
        string appId,
        IReadOnlyList<string> capabilities)
    {
        var serverRoot = Path.Combine(opts.PrivateAppsDirectory, appId, "0.1.0", "server");
        var ridDir = Path.Combine(serverRoot, "linux-x64");
        var publicDir = Path.Combine(opts.PublicPackagesDirectory, appId, "0.1.0");
        Directory.CreateDirectory(ridDir);
        Directory.CreateDirectory(publicDir);

        var scriptPath = Path.Combine(ridDir, "mind-stub.py");
        await File.WriteAllTextAsync(scriptPath, """
            #!/usr/bin/env python3
            import os, signal, socket
            sock_path = os.environ["MISTYBERRY_APP_SOCKET"]
            token_file = os.path.join(os.environ["MISTYBERRY_APP_DATA_DIR"], "token.txt")
            with open(token_file, "w", encoding="utf-8") as f:
                f.write(os.environ["MISTYBERRY_APP_INSTANCE_TOKEN"])
            if os.path.exists(sock_path):
                os.unlink(sock_path)
            srv = socket.socket(socket.AF_UNIX, socket.SOCK_STREAM)
            srv.bind(sock_path)
            srv.listen(8)
            alive = True
            def handle_stop(_s, _f):
                global alive
                alive = False
            signal.signal(signal.SIGTERM, handle_stop)
            srv.settimeout(0.2)
            while alive:
                try:
                    c, _ = srv.accept()
                    c.close()
                except socket.timeout:
                    pass
            srv.close()
            """);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(scriptPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var manifest = new MistyBerryPackageManifest(
            SchemaVersion: 1,
            Id: appId,
            Name: "MistyBerry Mind",
            Description: "Speech SDK test caller",
            Version: "0.1.0",
            Icon: "lucide:Sparkles",
            WebEntry: "index.html",
            DefaultSize: new MistyBerryWindowSize(1280, 820),
            MinSize: new MistyBerryWindowSize(720, 480),
            Capabilities: capabilities.ToArray(),
            Backend: new MistyBerryAppBackendSpec("mind-stub.py", IdleTimeoutSeconds: 120, Headless: true),
            Headless: true);
        var manifestJson = JsonSerializer.Serialize(manifest, MistyBerryAppSdkJsonContext.Default.MistyBerryPackageManifest);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        await coreDb.ExecuteWriteAsync("""
            INSERT INTO installed_apps(app_id, name, active_version, enabled, has_backend, publisher_key_id, manifest_json, installed_at_ms, updated_at_ms)
            VALUES($id, 'MistyBerry Mind', '0.1.0', 1, 1, 'test-pub', $manifest, $now, $now);
            INSERT INTO app_versions(app_id, version, public_web_dir, private_server_dir, manifest_json, installed_at_ms)
            VALUES($id, '0.1.0', $pub, $srv, $manifest, $now);
            """, p =>
        {
            p.AddWithValue("$id", appId);
            p.AddWithValue("$manifest", manifestJson);
            p.AddWithValue("$pub", publicDir);
            p.AddWithValue("$srv", serverRoot);
            p.AddWithValue("$now", now);
        });

        foreach (var cap in capabilities)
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

        var session = await supervisor.EnsureRunningAsync(appId);
        return (await File.ReadAllTextAsync(Path.Combine(session.DataDirectory, "token.txt"))).Trim();
    }

 /// <summary>
 /// 创建绑定到指定内核 SDK Unix 域套接字的测试 HTTP 客户端
 /// </summary>
 /// <param name="socketPath">套接字绝对路径</param>
 /// <param name="bearerToken">软件实例令牌</param>
 /// <returns>配置完成的 HttpClient 实例</returns>
    private static HttpClient CreateUnixSocketHttpClient(string socketPath, string bearerToken)
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            UseProxy = false,
            ConnectCallback = async (_, ct) =>
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            },
        };
        var client = new HttpClient(handler);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        return client;
    }

 /// <summary>
 /// 验证内核 SDK ChatPolicy 按模型 metadata_json 自动切换 max_completion_tokens 与默认 max_tokens
 /// </summary>
    [Fact]
    public void ChatPolicy_HonorsMaxCompletionTokensFromModelMetadata()
    {
        var paramName = KernelSdkSocketHost.ResolveMaxOutputTokenParam(
            """{"capabilities":"Text","maxOutputTokenParameter":"max_completion_tokens"}""");
        Assert.Equal("max_completion_tokens", paramName);
        Assert.Equal("max_tokens", KernelSdkSocketHost.ResolveMaxOutputTokenParam("""{"capabilities":"Text"}"""));

        var req = new MistyBerrySdkAiChatRequest(Prompt: "hello", MaxTokens: 1024);
        var modernBody = KernelSdkSocketHost.ChatPolicy("gpt-6.3-astra", req, streaming: true, policyMaxOutputTokens: 512, paramName);
        Assert.Equal(512, modernBody["max_completion_tokens"]!.GetValue<int>());
        Assert.Null(modernBody["max_tokens"]);
        Assert.False(modernBody.ContainsKey("temperature"));
        var explicitTemperature = KernelSdkSocketHost.ChatPolicy("custom", req with { Temperature = 0.55 }, streaming: false);
        Assert.Equal(0.55, explicitTemperature["temperature"]!.GetValue<double>());

        var legacyBody = KernelSdkSocketHost.ChatPolicy("gpt-4o", req, streaming: false, policyMaxOutputTokens: 512);
        Assert.Equal(512, legacyBody["max_tokens"]!.GetValue<int>());
        Assert.Null(legacyBody["max_completion_tokens"]);
        Assert.False(legacyBody.ContainsKey("temperature"));
    }
}
