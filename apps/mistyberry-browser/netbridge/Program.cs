namespace MistyBerry.Browser.NetBridge;

/// <summary>
/// 沙箱内零依赖 Native AOT 回环至 Unix 域套接字微桥接程序入口
/// </summary>
internal static class Program
{
    /// <summary>
    /// 解析桥接参数, 绑定 POSIX 终止信号并运行全双工转发循环
    /// </summary>
    /// <param name="args">命令行参数</param>
    /// <returns>进程退出码</returns>
    public static async Task<int> Main(string[] args)
    {
        NetBridgeOptions options;
        try
        {
            options = NetBridgeRelay.ParseArguments(args);
        }
        catch (ArgumentException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 2;
        }

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cts.Cancel();
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // 退出竞态下取消源已释放时忽略
            }
        };

        await using var relay = new NetBridgeRelay(options);
        if (options.WindowSocketPath is { } path)
        {
            relay.Start(cts.Token);
            await DesktopWindow.ServeAsync(path, cts.Token);
        }
        else
        {
            await relay.RunUntilCancelledAsync(cts.Token).ConfigureAwait(false);
        }
        return 0;
    }
}
