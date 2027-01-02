using MistyBerry.HostBridge;

namespace MistyBerry.HostAgent;

/// <summary>
/// MistyBerry 宿主机 Native AOT 特权分离守护进程启动入口
/// </summary>
public static class Program
{
    /// <summary>
    /// 解析命令行参数并运行宿主机特权守护循环直至收到终止信号
    /// </summary>
    /// <param name="args">命令行参数 (--socket, --allow-uid, --version, --pty-worker)</param>
    /// <returns>进程退出码</returns>
    public static async Task<int> Main(string[] args)
    {
        if (args is ["--pty-worker", ..])
        {
            return await HostPtyWorkerRunner.RunAsync(args);
        }

        if (args.Contains("--disk-smart-worker", StringComparer.Ordinal))
        {
            return await MistyBerry.HostBridge.Disks.HostNativeSmartReader.RunSmartWorkerModeAsync().ConfigureAwait(false);
        }

        if (args.Contains("--disk-op-worker", StringComparer.Ordinal))
        {
            return await MistyBerry.HostBridge.Disks.HostDiskOperationCoordinator.RunOperationWorkerModeAsync().ConfigureAwait(false);
        }

        var socketPath = Environment.GetEnvironmentVariable("MISTYBERRY_HOST_AGENT_SOCKET")
                         ?? "/run/mistyberry/host-agent.sock";
        var authTokenFile = Environment.GetEnvironmentVariable("MISTYBERRY_HOST_AGENT_AUTH_TOKEN_FILE");
        var allowedUids = new List<uint>();

        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--version")
            {
                Console.WriteLine(HostAgentServer.AgentVersion);
                return 0;
            }

            if (args[i] == "--socket" && i + 1 < args.Length)
            {
                socketPath = args[++i];
            }
            else if (args[i] == "--allow-uid" && i + 1 < args.Length && uint.TryParse(args[++i], out var uid))
            {
                allowedUids.Add(uid);
            }
            else if (args[i] == "--auth-token-file" && i + 1 < args.Length)
            {
                authTokenFile = args[++i];
            }
        }

        using var shutdownCts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            shutdownCts.Cancel();
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                shutdownCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        };

        await using var server = new HostAgentServer(socketPath, allowedUids, authTokenFile);
        await server.StartAsync(shutdownCts.Token).ConfigureAwait(false);
        Console.WriteLine($"MistyBerry.HostAgent {HostAgentServer.AgentVersion} listening on {server.SocketPath} (euid={LinuxPeerCredentials.GetCurrentEffectiveUid()})");

        try
        {
            await Task.Delay(Timeout.Infinite, shutdownCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        return 0;
    }
}
