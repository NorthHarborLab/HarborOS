using System.Globalization;
using System.Text.Json;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 仅解析当前成功轮次的显式美元费用, 不使用上下文或会话累计值
/// </summary>
internal sealed partial class RuntimeSession
{
    /// <summary>
    /// 只接受唯一且非负的美元字段, 拒绝币种不明或精度越界的记录
    /// </summary>
    /// <param name="usage">终帧的本轮用量对象</param>
    /// <returns>规范十进制文本或未知</returns>
    internal static string? ReadTurnCost(JsonElement usage)
    {
        if (usage.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        string? result = null;
        foreach (var field in usage.EnumerateObject())
        {
            if (field.Name is not ("costUsd" or "cost_usd"))
            {
                continue;
            }
            var raw = field.Value.ToString();
            if (result is not null || raw.Length is 0 or > 28 ||
                !decimal.TryParse(raw, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
            {
                return null;
            }
            result = amount.ToString(CultureInfo.InvariantCulture);
        }
        return result;
    }
}
