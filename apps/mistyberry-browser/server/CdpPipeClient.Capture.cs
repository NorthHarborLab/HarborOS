using System.Text.Json.Nodes;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 按连续半秒内的画面数量判别运动, 使用不同的进退阈值防止反复重启画面流
/// </summary>
internal sealed class CapturePolicy
{
    /// <summary>
    /// 相邻采样窗口满足切换条件的次数
    /// </summary>
    private int _streak;

    /// <summary>
    /// 连续运动时只改变回传画面, 保持页面布局与输入坐标不变
    /// </summary>
    public bool Motion => _motion;

    /// <summary>
    /// 管道读线程无需等待采样任务即可决定是否将帧送入编码器
    /// </summary>
    private volatile bool _motion;

    /// <summary>
    /// 连续两个高频窗口进入运动模式, 连续两个低频窗口恢复原图
    /// </summary>
    /// <param name="frames">半秒内收到的帧数</param>
    /// <returns>画面参数是否需要更新</returns>
    public bool Sample(int frames)
    {
        _streak = (Motion ? frames <= 4 : frames >= 9) ? _streak + 1 : 0;
        if (_streak < 2)
        {
            return false;
        }
        _motion = !Motion;
        _streak = 0;
        return true;
    }

    /// <summary>
    /// 按比例限制运动画面的长短边, 不放大小窗口或改变逻辑分辨率
    /// </summary>
    /// <param name="width">页面宽度</param>
    /// <param name="height">页面高度</param>
    /// <returns>截图宽高上限与 JPEG 质量</returns>
    public (int Width, int Height, int Quality) Settings(int width, int height)
    {
        if (!Motion)
        {
            return (width, height, 80);
        }
        const double limit = 1280;
        var scale = Math.Min(1, Math.Min(limit / Math.Max(width, height), limit * 9 / 16 / Math.Min(width, height)));
        return ((int)Math.Round(width * scale), (int)Math.Round(height * scale), 60);
    }
}

/// <summary>
/// 独立调节图像质量, 管道读取循环不等待浏览器响应
/// </summary>
internal sealed partial class CdpPipeClient
{
    /// <summary>
    /// 串行化标签切换, 视口变更及自适应画面命令
    /// </summary>
    private readonly SemaphoreSlim _captureGate = new(1, 1);

    /// <summary>
    /// 仅在持续运动期间启用视频传输, 退出时保留原始静帧
    /// </summary>
    internal bool IsMotion => _capture.Motion;

    /// <summary>
    /// 当前会话的采集策略
    /// </summary>
    private readonly CapturePolicy _capture = new();

    /// <summary>
    /// 采样期间已解码的图像数
    /// </summary>
    private int _frameCount;

    /// <summary>
    /// 随管道一同退出的采样任务
    /// </summary>
    private Task _sampling = Task.CompletedTask;

    /// <summary>
    /// 高频变化时节省编码开销, 停止后重新采集全分辨率静帧
    /// </summary>
    /// <param name="ct">管道关闭信号</param>
    /// <returns>采样终止任务</returns>
    private async Task AdaptCaptureAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        var retry = false;
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                var frames = Interlocked.Exchange(ref _frameCount, 0);
                await _captureGate.WaitAsync(ct);
                try
                {
                    if (!_capture.Sample(frames) && !retry)
                    {
                        continue;
                    }
                    var id = GetActiveCdpSessionId();
                    await SendCommandAsync("Page.stopScreencast", new JsonObject(), id, ct);
                    await StartScreencastOnSessionAsync(id, ct);
                    retry = false;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested &&
                    ex is InvalidOperationException or OperationCanceledException or IOException)
                {
                    // 标签销毁或命令超时后重试一次, 不阻塞后续交互。
                    retry = !retry;
                }
                finally
                {
                    _captureGate.Release();
                }
            }
        }
        catch (Exception ex) when (ct.IsCancellationRequested &&
            ex is OperationCanceledException or IOException or InvalidOperationException)
        {
            // 管道关闭。
        }
    }
}
