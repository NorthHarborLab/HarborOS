using System.Text.Json;
using Xunit;

namespace MistyBerry.AiRuntime.Tests;

/// <summary>
/// 独立校验 agy 与 Codex 的发现及配额协议
/// </summary>
public sealed class ParserTests
{
    /// <summary>
    /// 验证分组模型和推理选项保持原生标识, 缺少模式不能被标为只读
    /// </summary>
    [Fact]
    public void DeepSeekOptionsKeepOpaqueValuesAndNoImplicitPlan()
    {
        using var json = JsonDocument.Parse("""
            {"configOptions":[{"id":"model","category":"model","currentValue":"[\"provider\",\"flash\"]",
              "options":[{"group":"provider","options":[{"value":"[\"provider\",\"flash\"]","name":"Flash"}]}]},
              {"id":"reasoning_effort","category":"thought_level","currentValue":"high","options":[{"value":"off"},{"value":"high"}]}]}
            """);
        var (models, modes) = AiCliParsers.ParseAcpSession(json.RootElement);
        var model = Assert.Single(models);
        Assert.Equal("""["provider","flash"]""", model.Id);
        Assert.True(model.IsDefault);
        Assert.Equal("high", model.DefaultEffort);
        Assert.Equal(["off", "high"], model.Efforts);
        Assert.Equal(["default"], RuntimeSession.WorkspaceModes("deepseek-harness", modes));
        Assert.Equal(["plan", "default"], RuntimeSession.WorkspaceModes("opencode", ["plan", "build", "research"]));
        Assert.Empty(RuntimeSession.WorkspaceModes("cursor", ["unsupported"]));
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
    public void ParseAcpSessionMergesAvailableModelsAndConfigOptions()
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
        var (models, modes) = AiCliParsers.ParseAcpSession(doc.RootElement);
        Assert.Equal(2, models.Length);
        Assert.True(models[0].IsDefault);
        Assert.Equal("Gemini Neon (High)", models[0].DisplayName);
        Assert.Equal(["low", "high"], models[0].Efforts);
        Assert.Equal(["plan", "auto"], modes);
    }

    /// <summary>
    /// 验证 Codex model/list, rateLimits/read  解析结果
    /// </summary>
    [Fact]
    public void ParseCodexModelsRateLimitsWork()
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

    }

    /// <summary>
    /// 验证 agy 输出前缀含花括号日志时仍能提取末尾完整配额 JSON
    /// </summary>
    [Fact]
    public void ParseAgyUsageIgnoresPrefixBraces()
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
    }
}
