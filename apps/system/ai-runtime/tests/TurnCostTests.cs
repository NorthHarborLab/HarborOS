using System.Text.Json;
using Xunit;

namespace MistyBerry.AiRuntime.Tests;

/// <summary>
/// 验证本轮回执不会把累计费用和无效金额误报为本轮消费
/// </summary>
public sealed class TurnCostTests
{
    /// <summary>
    /// 核对零费用, 精确小数, 缺失字段, 负数与重复字段
    /// </summary>
    /// <param name="json">模拟上游用量</param>
    /// <param name="expected">应交付的金额或未知</param>
    [Theory]
    [InlineData("{\"costUsd\":0}", "0")]
    [InlineData("{\"cost_usd\":\"0.000123\"}", "0.000123")]
    [InlineData("{\"totalCostUsd\":1}", null)]
    [InlineData("{\"costUsd\":-1}", null)]
    [InlineData("{\"costUsd\":1,\"costUsd\":2}", null)]
    public void ReadsOnlyTurnAmount(string json, string? expected)
    {
        using var payload = JsonDocument.Parse(json);
        Assert.Equal(expected, RuntimeSession.ReadTurnCost(payload.RootElement));
    }
}
