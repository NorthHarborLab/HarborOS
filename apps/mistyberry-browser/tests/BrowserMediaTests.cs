using MistyBerry.Browser.Server;
using Xunit;

namespace MistyBerry.Browser.Tests;

/// <summary>
/// 检查静态画面恢复, 运动采集上限以及视频控制通道的隔离
/// </summary>
public sealed class BrowserMediaTests
{
    /// <summary>
    /// 单次滚动不降低清晰度, 视频停止后恢复逻辑视口的完整画面
    /// </summary>
    [Fact]
    public void CapturePreservesLayoutAndIgnoresShortBursts()
    {
        var policy = new CapturePolicy();
        Assert.False(policy.Sample(30));
        Assert.False(policy.Sample(2));
        Assert.Equal((1920, 1080, 80), policy.Settings(1920, 1080));
        Assert.False(policy.Sample(15));
        Assert.True(policy.Sample(15));
        Assert.Equal((1280, 720, 60), policy.Settings(1920, 1080));
        Assert.Equal((720, 1280, 60), policy.Settings(1080, 1920));
        Assert.Equal((600, 400, 60), policy.Settings(600, 400));
        Assert.False(policy.Sample(3));
        Assert.False(policy.Sample(8));
        Assert.False(policy.Sample(0));
        Assert.True(policy.Sample(0));
        Assert.Equal((1920, 1080, 80), policy.Settings(1920, 1080));
        Assert.False(policy.Sample(29));
        Assert.True(policy.Sample(30));
        Assert.Equal((1280, 720, 60), policy.Settings(1920, 1080));
        Assert.Equal((1280, 533, 60), policy.Settings(2400, 1000));
    }

    /// <summary>
    /// 无协商时的伪造确认或迟到应答不得关闭图片, 断开后不能启动编码器
    /// </summary>
    /// <returns>关闭观看者并验证信号的任务</returns>
    [Fact]
    public async Task UnnegotiatedVideoNeverSuppressesFallback()
    {
        var relay = new VideoRelay((_, _) => Assert.Fail("Unexpected relay output"));
        relay.Signal(new("rtc-answer", Text: "invalid"));
        relay.Signal(new("rtc-ready"));
        Assert.False(relay.Push([1, 2], false));
        await relay.CloseAsync();
        relay.Signal(new("rtc-start"));
        Assert.False(relay.Push([3], true));
        await relay.CloseAsync();
    }
}
