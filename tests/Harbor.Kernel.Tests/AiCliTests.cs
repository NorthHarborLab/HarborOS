using System.Text;
using System.Text.Json;
using Harbor.Kernel.Contracts;
using Harbor.Kernel.SystemTools;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Harbor.Kernel.Tests;

/// <summary>
/// 验证本机 agy 与 codex CLI 解析器及配置持久化接口
/// </summary>
public sealed class AiCliTests : IAsyncDisposable
{
    /// <summary>
    /// 测试临时数据目录
    /// </summary>
    private readonly string directory = Directory.CreateTempSubdirectory("harbor-ai-cli-").FullName;

    /// <summary>
    /// 测试宿主应用实例
    /// </summary>
    private WebApplication? app;

    /// <summary>
    /// 测试 HTTP 客户端
    /// </summary>
    private HttpClient? client;

    /// <summary>
    /// 释放测试宿主与临时目录
    /// </summary>
    /// <returns>异步释放任务</returns>
    public async ValueTask DisposeAsync()
    {
        client?.Dispose();
        if (app is not null)
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }

        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// 验证 agy usage --json 输出解析为准确的配额窗口百分比与重置时间
    /// </summary>
    [Fact]
    public void ParseAgyUsageReturnsQuotaWindows()
    {
        const string sample = """
            {"status":"SUCCESS","command":{"name":"usage","data":{"groups":[
              {"name":"Gemini Models","buckets":[
                {"id":"gemini-weekly","name":"Weekly Limit Remaining","window":"weekly","remaining_fraction":0.7453,"reset_time":"2026-12-30T01:32:03Z"},
                {"id":"gemini-5h","name":"Five Hour Limit Remaining","window":"5h","remaining_fraction":0.8613,"reset_time":"2026-12-26T06:01:54Z"}
              ]}
            ]}}}
            """;

        var quotas = AiCliParsers.ParseAgyUsage(sample);
        Assert.Equal(2, quotas.Length);
        Assert.Equal("Gemini Models · Weekly Limit Remaining", quotas[0].Label);
        Assert.Equal(75, quotas[0].RemainingPercent);
        Assert.Equal("2026-12-30T01:32:03.0000000+00:00", quotas[0].ResetsAt);
        Assert.Equal(86, quotas[1].RemainingPercent);
    }

    /// <summary>
    /// 验证 agy ACP session/new 同时支持 availableModels 与 configOptions 模型及模式提取
    /// </summary>
    [Fact]
    public void ParseAgySessionMergesAvailableModelsAndConfigOptions()
    {
        const string sample = """
            {
              "sessionId": "s1",
              "configOptions": [
                {"id": "thought_level", "currentValue": "high", "options": [{"value": "low"}, {"value": "high"}]},
                {"id": "mode", "currentValue": "plan", "options": [{"value": "plan"}, {"value": "auto"}]}
              ],
              "models": {
                "currentModelId": "gemini-4-neon-high",
                "availableModels": [
                  {"modelId": "gemini-4-neon-high", "name": "Gemini Neon (High)"},
                  {"modelId": "gemini-helium-high", "name": "Gemini Helium (High)"}
                ]
              }
            }
            """;

        using var doc = JsonDocument.Parse(sample);
        var (models, modes) = AiCliParsers.ParseAgySession(doc.RootElement);
        Assert.Equal(2, models.Length);
        Assert.True(models[0].IsDefault);
        Assert.Equal("Gemini Neon (High)", models[0].DisplayName);
        Assert.Equal(["low", "high"], models[0].Efforts);
        Assert.Equal(["plan", "auto"], modes);
    }

    /// <summary>
    /// 验证 agy 插件 JSON 列表与空 MCP 列表输出解析
    /// </summary>
    [Fact]
    public void ParseAgyExtensionsHandlesPluginsAndEmptyMcp()
    {
        Assert.Empty(AiCliParsers.ParseAgyMcpList("No MCP servers configured.\n"));

        const string plugins = """
            [
              {"name": "cloudflare", "enabled": true, "version": "1.0.4"},
              {"name": "gmail", "enabled": false, "version": "0.0.10"}
            ]
            """;
        var parsed = AiCliParsers.ParseAgyPluginsJson(plugins);
        Assert.Equal(2, parsed.Length);
        Assert.Equal("cloudflare", parsed[0].Name);
        Assert.True(parsed[0].Enabled);
        Assert.Equal("gmail", parsed[1].Name);
        Assert.False(parsed[1].Enabled);
    }

    /// <summary>
    /// 验证 Codex model/list, rateLimits/read 与 mcp list --json 解析结果
    /// </summary>
    [Fact]
    public void ParseCodexModelsRateLimitsAndMcpWork()
    {
        const string modelPage = """
            {"data":[
              {"id":"gpt-6.3-astra","displayName":"GPT-6.3-Astra","hidden":false,"isDefault":true,
               "supportedReasoningEfforts":[{"reasoningEffort":"low"},{"reasoningEffort":"high"}],
               "inputModalities":["text","image"]},
              {"id":"hidden-model","hidden":true}
            ]}
            """;
        using var modelDoc = JsonDocument.Parse(modelPage);
        var models = AiCliParsers.ParseCodexModels(modelDoc.RootElement);
        Assert.Single(models);
        Assert.Equal("gpt-6.3-astra", models[0].Id);
        Assert.Equal(["low", "high"], models[0].Efforts);
        Assert.Equal(["text", "image"], models[0].InputModalities);

        const string limits = """
            {"rateLimitsByLimitId":{
              "codex":{"limitId":"codex","primary":{"usedPercent":12,"windowDurationMins":10080,"resetsAt":1798856514}}
            }}
            """;
        using var limitsDoc = JsonDocument.Parse(limits);
        var quotas = AiCliParsers.ParseCodexRateLimits(limitsDoc.RootElement);
        Assert.Single(quotas);
        Assert.Equal("codex · 7d", quotas[0].Label);
        Assert.Equal(88, quotas[0].RemainingPercent);
        Assert.NotNull(quotas[0].ResetsAt);

        const string mcps = """
            [
              {"name":"pixso_mcp","enabled":true,"transport":{"type":"streamable_http","url":"https://pixso.cn/mcp"}},
              {"name":"codex_app","enabled":false,"transport":{"type":"stdio","command":"/tmp/launch"}}
            ]
            """;
        var parsedMcps = AiCliParsers.ParseCodexMcpJson(mcps);
        Assert.Equal(2, parsedMcps.Length);
        Assert.Equal("streamable_http", parsedMcps[0].Transport);
        Assert.True(parsedMcps[0].Enabled);
        Assert.Equal("stdio", parsedMcps[1].Transport);
        Assert.False(parsedMcps[1].Enabled);
    }

    /// <summary>
    /// 验证 AI 配置接口默认返回 agy 与 codex 并支持持久化更新
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task AiConfigIncludesAndPersistsCliEngines()
    {
        app = await KernelApplication.BuildInitializedAsync([], o => o.DataDirectory = directory, false, b =>
        {
            b.WebHost.UseTestServer();
        });
        await app.StartAsync();
        client = app.GetTestClient();
        client.BaseAddress = new Uri("http://localhost:81/api/");
        client.DefaultRequestHeaders.Add("Origin", "http://localhost:81");

        await SendAsync("auth/bootstrap", """{"username":"root","displayName":"管理员","password":"password1"}""");
        var initial = await SendAsync("system/ai/config");
        var initialCli = initial.GetProperty("cliEngines");
        Assert.Equal(2, initialCli.GetArrayLength());
        Assert.Equal("agy", initialCli[0].GetProperty("code").GetString());
        Assert.Equal("codex", initialCli[1].GetProperty("code").GetString());

        var updatePayload = """
            {"cliEngines":[
              {"code":"agy","displayName":"AGY Local","enabled":true,"executablePath":"/usr/bin/agy"},
              {"code":"codex","displayName":"Codex Local","enabled":false,"executablePath":null}
            ]}
            """;
        await SendAsync("system/ai/cli/engines", updatePayload, method: "PUT");

        var reloaded = await SendAsync("system/ai/config");
        var updatedCli = reloaded.GetProperty("cliEngines");
        Assert.Equal("AGY Local", updatedCli[0].GetProperty("displayName").GetString());
        Assert.Equal("/usr/bin/agy", updatedCli[0].GetProperty("executablePath").GetString());
        Assert.False(updatedCli[1].GetProperty("enabled").GetBoolean());
        var service = app.Services.GetRequiredService<AiCliService>();
        await service.QuotasAsync(123, null, false, "codex", true, default);
        Assert.Single(await service.GetCachedQuotasSnapshotAsync(123, default));
        Assert.Empty(await service.GetCachedQuotasSnapshotAsync(12, default));
        Assert.Empty(await service.GetCachedQuotasSnapshotAsync(0, default));
    }

    /// <summary>
    /// 向测试内核发送 JSON 请求并维护会话 Cookie
    /// </summary>
    /// <param name="path">相对接口路径</param>
    /// <param name="body">可选 JSON 请求体</param>
    /// <param name="method">可选 HTTP 方法</param>
    /// <returns>解析后的响应 JSON 根元素</returns>
    private async Task<JsonElement> SendAsync(string path, string? body = null, string? method = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method ?? (body is null ? "GET" : "POST")), path);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        using var response = await client!.SendAsync(request);
        Assert.True(response.IsSuccessStatusCode, $"HTTP {(int)response.StatusCode} on {path}");
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            client.DefaultRequestHeaders.Remove("Cookie");
            client.DefaultRequestHeaders.Add("Cookie", Assert.Single(cookies).Split(';')[0]);
        }

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    /// <summary>
    /// 空采样仅可沿用同一引擎未过期的旧窗口, 不延长时间或掩盖登录状态变化
    /// </summary>
    [Fact]
    public void EmptyQuotaDoesNotEraseRecentWindowsOrMaskLogout()
    {
        var now = DateTimeOffset.UtcNow;
        var previous = new AiCliEngineQuotaStatusDto("codex", "Codex", true, true, null, "plus", false,
            [new("5h", 44, now.AddMinutes(2).ToString("O")), new("7d", 30, now.ToString("O"))],
            now.AddMinutes(-1).ToString("O"), false, []);
        var empty = previous with { Quotas = [], CapturedAt = now.ToString("O") };
        var cached = AiCliService.SelectQuotaSnapshot(empty, previous, now);
        Assert.True(cached.FromCache);
        Assert.Equal(previous.CapturedAt, cached.CapturedAt);
        Assert.Equal(44, Assert.Single(cached.Quotas).RemainingPercent);
        Assert.Same(empty, AiCliService.SelectQuotaSnapshot(empty, cached, now.AddMinutes(2)));
        foreach (var changed in new[] { empty with { LoginRequired = true }, empty with { Enabled = false },
            empty with { AccountType = "team" }, empty with { Engine = "agy" }, previous })
        {
            Assert.Same(changed, AiCliService.SelectQuotaSnapshot(changed, cached, now));
        }

        var longWindowPrevious = previous with
        {
            Quotas = [new("codex · 7d", 88, now.AddDays(5).ToString("O"))],
            CapturedAt = now.AddMinutes(-10).ToString("O"),
        };
        var preserved = AiCliService.SelectQuotaSnapshot(empty with { Warnings = ["瞬时超时"] }, longWindowPrevious, now);
        Assert.True(preserved.FromCache);
        Assert.Equal(88, Assert.Single(preserved.Quotas).RemainingPercent);
        Assert.Equal(["瞬时超时"], preserved.Warnings);
        Assert.Same(empty, AiCliService.SelectQuotaSnapshot(empty, longWindowPrevious, now.AddMinutes(25)));
    }

    /// <summary>
    /// 验证 agy 输出前缀含花括号日志时仍能提取末尾完整配额 JSON 且告警摘要自动净化
    /// </summary>
    [Fact]
    public void ParseAgyUsageIgnoresPrefixBracesAndSummarizesWarnings()
    {
        const string noisy = """
            WARN {"ignored": true} transient notice
            {"status":"SUCCESS","command":{"name":"usage","data":{"groups":[
              {"name":"Gemini Models","buckets":[
                {"id":"gemini-5h","name":"Five Hour Limit Remaining","window":"5h","remaining_fraction":0.62,"reset_time":"2026-12-30T06:00:00Z"}
              ]}
            ]}}}
            """;

        var quotas = AiCliParsers.ParseAgyUsage(noisy);
        Assert.Single(quotas);
        Assert.Equal(62, quotas[0].RemainingPercent);

        var warning = AiCliService.SummarizeCliWarning(
            "debug line\nError: Eligibility check failed:\tnot available in your location.\n",
            null,
            "fallback");
        Assert.Equal("Error: Eligibility check failed: not available in your location.", warning);
        Assert.Equal("fallback", AiCliService.SummarizeCliWarning("{\"status\":\"ERROR\"}", "", "fallback"));
    }
}
