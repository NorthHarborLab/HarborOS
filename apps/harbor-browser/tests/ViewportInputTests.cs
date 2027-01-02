using System.Net.WebSockets;
using MistyBerry.Browser.Server;
using Xunit;

namespace MistyBerry.Browser.Tests;

/// <summary>
/// 模拟浏览器和观看者响应缓慢时的输入合并及画面发送顺序
/// </summary>
public sealed class ViewportInputTests
{
    /// <summary>
    /// 首个悬停未完成时合并后续坐标, 点击不能越过悬停, 拖动和键盘不能被合并
    /// </summary>
    /// <returns>验证完整事件顺序的任务</returns>
    [Fact]
    public async Task SlowHoverPreservesClickDragAndTypingOrder()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var received = new List<double>();
        var input = new ViewportInput(message =>
        {
            received.Add(message.X);
            return gate.Task;
        });
        for (var i = 1; i <= 200; i++)
        {
            await input.SubmitAsync(new("mouse", "mouseMoved", i, Button: "none"));
        }
        var click = input.SubmitAsync(new("mouse", "mousePressed", 201, Button: "left"));
        Assert.False(click.IsCompleted);
        Assert.Equal([1d], received);
        gate.SetResult();
        await click;
        await input.SubmitAsync(new("mouse", "mouseMoved", 202, Button: "left"));
        await input.SubmitAsync(new("mouse", "mouseMoved", 203, Button: "left"));
        await input.SubmitAsync(new("mouse", "mouseReleased", 204, Button: "left"));
        await input.SubmitAsync(new("key", "keyDown", 205));
        await input.SubmitAsync(new("ime", X: 206));
        Assert.Equal([1d, 200, 201, 202, 203, 204, 205, 206], received);
    }

    /// <summary>
    /// 等待期间只累加同方向同坐标的滚动, 不跨越反向滚动, 目标变更或按键
    /// </summary>
    /// <returns>检查滚动距离和输入顺序的任务</returns>
    [Fact]
    public async Task WheelPreservesDistanceAndBoundaries()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var received = new List<BrowserWsClientMessageDto>();
        var input = new ViewportInput(message =>
        {
            received.Add(message);
            return gate.Task;
        });
        var wheel = new BrowserWsClientMessageDto("mouse", "mouseWheel", 40, 90, "none", DeltaY: 2.5);
        for (var i = 0; i < 100; i++)
        {
            await input.SubmitAsync(wheel);
        }
        var reversed = input.SubmitAsync(wheel with { DeltaY = -8 });
        Assert.False(reversed.IsCompleted);
        gate.SetResult();
        await reversed;
        await input.SubmitAsync(wheel with { X = 20 });
        await input.SubmitAsync(new("key", "keyDown"));
        Assert.Equal([2.5, 247.5, -8, 2.5, 0], received.Select(m => m.DeltaY));
        Assert.Equal(20, received[3].X);
        Assert.Equal("key", received[^1].Type);
    }

    /// <summary>
    /// 慢速网络下仅替换相邻的待发画面, 不覆盖在途画面或跨越控制帧
    /// </summary>
    /// <returns>检查最终画面和控制消息顺序的任务</returns>
    [Fact]
    public async Task SlowViewerReceivesFinalFrameInOrder()
    {
        var output = new ViewportOutput();
        Assert.True(output.TryPost(WebSocketMessageType.Binary, [1]));
        await using var reader = output.ReadAllAsync(CancellationToken.None).GetAsyncEnumerator();
        Assert.True(await reader.MoveNextAsync());
        for (byte i = 2; i <= 100; i++)
        {
            Assert.True(output.TryPost(WebSocketMessageType.Binary, [i]));
        }
        Assert.Equal(1, reader.Current.Data[0]);
        Assert.True(output.TryPost(WebSocketMessageType.Text, [101]));
        Assert.True(output.TryPost(WebSocketMessageType.Binary, [102]));
        Assert.True(output.TryPost(WebSocketMessageType.Binary, [103]));
        output.Complete();
        Assert.False(output.TryPost(WebSocketMessageType.Binary, [104]));
        Assert.True(await reader.MoveNextAsync());
        Assert.Equal(100, reader.Current.Data[0]);
        Assert.True(await reader.MoveNextAsync());
        Assert.Equal(WebSocketMessageType.Text, reader.Current.Type);
        Assert.Equal(101, reader.Current.Data[0]);
        Assert.True(await reader.MoveNextAsync());
        Assert.Equal(103, reader.Current.Data[0]);
        Assert.False(await reader.MoveNextAsync());
    }
}
