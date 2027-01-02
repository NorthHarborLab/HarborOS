using System.Text.Json.Nodes;
using MistyBerry.Kernel.Packages;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 校验低优先级任务的压力事件只携带公开状态和原因类别
/// </summary>
public sealed class ResourcePressureTests
{
    /// <summary>
    /// 前台让位与真实负载可区分, 未知字符串不能成为事件数据
    /// </summary>
    /// <param name="reason">模拟的门控结果</param>
    /// <param name="expected">对外允许的类别</param>
    [Theory]
    [InlineData("foreground", "foreground")]
    [InlineData("cpu_high", "cpu_high")]
    [InlineData("thermal_high", "thermal_high")]
    [InlineData("memory_high", "memory_high")]
    [InlineData("io_high", "io_high")]
    [InlineData("low_power", "low_power")]
    [InlineData("sensor_fault", "sensor_fault")]
    [InlineData("cooldown", "cooldown")]
    [InlineData("unexpected\"sensor", "preempted")]
    [InlineData(null, "preempted")]
    public void PressureReasonIsBoundedAndClearedOnRecovery(string? reason, string expected)
    {
        var data = JsonNode.Parse(KernelSdkSocketHost.PressurePayload(true, reason))!.AsObject();
        Assert.Equal(3, data.Count);
        Assert.Equal(1, data["version"]!.GetValue<int>());
        Assert.True(data["paused"]!.GetValue<bool>());
        Assert.Equal(expected, data["reason"]!.GetValue<string>());
        Assert.Equal("""{"version":1,"paused":false}""", KernelSdkSocketHost.PressurePayload(false, reason));
    }
}
