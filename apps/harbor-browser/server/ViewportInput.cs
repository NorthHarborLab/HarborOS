namespace MistyBerry.Browser.Server;

/// <summary>
/// 串行处理单个同屏连接, 仅在浏览器忙碌时合并连续悬停或同位置同方向的滚动
/// </summary>
/// <param name="dispatch">在会话操作锁内执行一次输入的回调</param>
internal sealed class ViewportInput(Func<BrowserWsClientMessageDto, Task> dispatch)
{
    /// <summary>
    /// 保护接收循环和分派任务共享的单个待发位置
    /// </summary>
    private readonly Lock _sync = new();

    /// <summary>
    /// 等待前一条操作完成的最新悬停或累计滚动
    /// </summary>
    private BrowserWsClientMessageDto? _pending;

    /// <summary>
    /// 当前输入和最多一个待发输入的完成信号, 仅由连接接收循环更新
    /// </summary>
    public Task Completion { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// 按序接收输入, 点击, 拖动和键盘必须等之前的移动与滚动完成
    /// </summary>
    /// <param name="message">本连接的下一条已解析输入</param>
    /// <returns>可继续读取下一条消息的信号</returns>
    public async Task SubmitAsync(BrowserWsClientMessageDto message)
    {
        if (message is not { Type: "mouse", EventType: "mouseMoved" or "mouseWheel", Button: "none", Modifiers: 0 })
        {
            await Completion;
            await dispatch(message);
            return;
        }

        if (Completion.IsCompleted)
        {
            await Completion;
            Completion = dispatch(message);
            return;
        }

        var waitForPending = false;
        lock (_sync)
        {
            if (_pending is null)
            {
                _pending = message;
            }
            else if (TryMerge(message))
            {
                return;
            }
            else
            {
                // 先排空待发位置再处理改变方向或滚动目标的消息。
                waitForPending = true;
            }
        }
        if (waitForPending)
        {
            await Completion;
            Completion = dispatch(message);
            return;
        }
        Completion = DispatchPendingAsync(Completion);
    }

    /// <summary>
    /// 在锁内替换悬停或累加同一目标的滚动, 限制单次增量避免过大跳跃
    /// </summary>
    /// <param name="message">待合并的连续输入</param>
    /// <returns>成功合并时返回真</returns>
    private bool TryMerge(BrowserWsClientMessageDto message)
    {
        var previous = _pending!;
        if (previous.EventType != message.EventType)
        {
            return false;
        }
        if (message.EventType == "mouseMoved")
        {
            _pending = message;
            return true;
        }
        var dx = previous.DeltaX + message.DeltaX;
        var dy = previous.DeltaY + message.DeltaY;
        if (previous.X != message.X || previous.Y != message.Y ||
            previous.DeltaX * message.DeltaX < 0 || previous.DeltaY * message.DeltaY < 0 ||
            Math.Abs(dx) > 480 || Math.Abs(dy) > 480)
        {
            return false;
        }
        _pending = message with { DeltaX = dx, DeltaY = dy };
        return true;
    }

    /// <summary>
    /// 前序输入完成后取走待发消息, 立即腾出等待位
    /// </summary>
    /// <param name="previous">前一条分派的完成信号</param>
    /// <returns>当前消息的分派任务</returns>
    private async Task DispatchPendingAsync(Task previous)
    {
        await previous;
        BrowserWsClientMessageDto latest;
        lock (_sync)
        {
            latest = _pending!;
            _pending = null;
        }
        await dispatch(latest);
    }
}
