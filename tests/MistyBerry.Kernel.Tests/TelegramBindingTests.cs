using System.Net;
using System.Text;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.SystemTools;
using Microsoft.AspNetCore.TestHost;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证密钥引用解析, Telegram 绑定口令匹配, 个人策略判定与 AI 元数据接口
/// </summary>
public sealed class TelegramBindingTests : IAsyncDisposable
{
    /// <summary>
    /// 隔离测试数据目录
    /// </summary>
    private readonly string directory = Directory.CreateTempSubdirectory("mistyberry-tg-tests-").FullName;

    /// <summary>
    /// 测试内核应用实例
    /// </summary>
    private Microsoft.AspNetCore.Builder.WebApplication? app;

    /// <summary>
    /// 释放测试应用并清理临时目录
    /// </summary>
    /// <returns>异步清理任务</returns>
    public async ValueTask DisposeAsync()
    {
        if (app is not null)
        {
            await app.DisposeAsync();
        }

        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, true);
        }
    }

    /// <summary>
    /// 校验绑定口令匹配规则覆盖裸口令与 /start 命令
    /// </summary>
    [Fact]
    public void MatchesCodeAcceptsExactCodeAndStartCommand()
    {
        Assert.True(TelegramNotificationService.MatchesCode("HB-ABCDEFGH23", "HB-ABCDEFGH23"));
        Assert.True(TelegramNotificationService.MatchesCode("/start HB-ABCDEFGH23", "HB-ABCDEFGH23"));
        Assert.True(TelegramNotificationService.MatchesCode("/start@mistyberry_bot HB-ABCDEFGH23", "HB-ABCDEFGH23"));
        Assert.False(TelegramNotificationService.MatchesCode("/start HB-WRONG00000", "HB-ABCDEFGH23"));
        Assert.False(TelegramNotificationService.MatchesCode("hello HB-ABCDEFGH23", "HB-ABCDEFGH23"));
    }

    /// <summary>
    /// 校验结构化 JSON 与纯文本凭据提取兼容 apiKey 与 botToken
    /// </summary>
    [Fact]
    public void ExtractCredentialFieldHandlesJsonAndPlaintext()
    {
        Assert.Equal("sk-demo-123", SecretVaultService.ExtractCredentialField("{\"apiKey\":\"sk-demo-123\"}", "apiKey", "token"));
        Assert.Equal("123456:ABCDEF", SecretVaultService.ExtractCredentialField("{\"botToken\":\"123456:ABCDEF\"}", "botToken", "token"));
        Assert.Equal("only-val", SecretVaultService.ExtractCredentialField("{\"custom\":\"only-val\"}", "apiKey"));
        Assert.Equal("raw-secret", SecretVaultService.ExtractCredentialField("  raw-secret  ", "apiKey"));
        Assert.Null(SecretVaultService.ExtractCredentialField("{\"a\":\"1\",\"b\":\"2\"}", "apiKey"));
    }

    /// <summary>
    /// 校验个人通知策略按级别正确解析 telegramEnabled 开关
    /// </summary>
    [Fact]
    public void UserPolicyEvaluatesChannelTogglePerSeverity()
    {
        const string json = """{"items":[{"level":"info","inboxEnabled":true,"telegramEnabled":false,"emailEnabled":false},{"level":"critical","inboxEnabled":true,"telegramEnabled":true,"emailEnabled":false}]}""";
        Assert.False(TelegramNotificationService.IsChannelEnabledInUserPolicy(json, "info", "telegramEnabled"));
        Assert.True(TelegramNotificationService.IsChannelEnabledInUserPolicy(json, "critical", "telegramEnabled"));
        Assert.False(TelegramNotificationService.IsChannelEnabledInUserPolicy(null, "critical", "telegramEnabled"));
    }

    /// <summary>
    /// 校验通知级别策略, 接收人选项, 渠道设置与 Telegram 未配置保护行为
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task NotificationPoliciesAndTelegramBindingEndpointsWork()
    {
        app = await KernelApplication.BuildInitializedAsync([], o => o.DataDirectory = directory, false, b =>
        {
            b.WebHost.UseTestServer();
        });
        await app.StartAsync();
        using var client = app.GetTestClient();
        client.BaseAddress = new Uri("http://localhost:81/");
        client.DefaultRequestHeaders.Add("Origin", "http://localhost:81");

        using (var boot = await client.PostAsync(
            "/api/auth/bootstrap",
            new StringContent("""{"username":"admin","displayName":"管理员","password":"StrongPass!123"}""", Encoding.UTF8, "application/json")))
        {
            Assert.True(boot.IsSuccessStatusCode, $"bootstrap HTTP {(int)boot.StatusCode}");
            if (boot.Headers.TryGetValues("Set-Cookie", out var cookies))
            {
                client.DefaultRequestHeaders.Add("Cookie", Assert.Single(cookies).Split(';')[0]);
            }
        }

        var policies = await client.GetFromJsonAsync(
            "/api/system/notifications/level-policies",
            KernelJsonContext.Default.NotificationLevelPolicyDtoArray);
        Assert.NotNull(policies);
        Assert.Equal(3, policies.Length);

        var recipients = await client.GetFromJsonAsync(
            "/api/system/notifications/recipients",
            KernelJsonContext.Default.NotificationRecipientOptionDtoArray);
        Assert.NotNull(recipients);
        Assert.Single(recipients);
        Assert.False(recipients[0].HasTelegram);

        var updatePolicy = await client.PutAsJsonAsync(
            "/api/system/notifications/level-policies/warning",
            new NotificationLevelPolicyInput(true, [recipients[0].AccountId]),
            KernelJsonContext.Default.NotificationLevelPolicyInput);
        Assert.Equal(HttpStatusCode.OK, updatePolicy.StatusCode);

        var startResp = await client.PostAsync("/api/auth/telegram-binding/start", null);
        Assert.Equal(HttpStatusCode.Conflict, startResp.StatusCode);

        var verifyResp = await client.PostAsync("/api/auth/telegram-binding/verify", null);
        Assert.Equal(HttpStatusCode.Conflict, verifyResp.StatusCode);

        var unbindResp = await client.DeleteAsync("/api/auth/telegram-binding");
        Assert.Equal(HttpStatusCode.NoContent, unbindResp.StatusCode);

        var providerResp = await client.PostAsJsonAsync(
            "/api/system/ai/providers",
            new ProviderInput("MockAI", "mock", "mock://local", null, true, "{\"capabilities\":\"Text\",\"timeoutSeconds\":120}"),
            KernelJsonContext.Default.ProviderInput);
        Assert.Equal(HttpStatusCode.Created, providerResp.StatusCode);
        var provider = await providerResp.Content.ReadFromJsonAsync(KernelJsonContext.Default.AiProviderDto);
        Assert.NotNull(provider);
        Assert.Contains("timeoutSeconds", provider.MetadataJson);

        var cfg = await client.GetFromJsonAsync("/api/system/ai/config", KernelJsonContext.Default.AiConfig);
        Assert.NotNull(cfg);
        Assert.Contains(cfg.Providers, p => p.Id == provider.Id && p.MetadataJson == provider.MetadataJson);

        using var secretCheck = await client.PostAsJsonAsync(
            "/api/system/notifications/channels/telegram/test",
            new NotificationChannelTestInput("12345", true),
            KernelJsonContext.Default.NotificationChannelTestInput);
        Assert.Equal(HttpStatusCode.OK, secretCheck.StatusCode);
        var testRes = await secretCheck.Content.ReadFromJsonAsync(KernelJsonContext.Default.NotificationChannelTestResultDto);
        Assert.NotNull(testRes);
        Assert.False(testRes.Succeeded);
        Assert.Equal("notification_telegram_unconfigured", testRes.ErrorCode);
    }
}
