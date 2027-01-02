using System.Net.Sockets;
using MistyBerry.AppSdk;

namespace MistyBerry.Network.Server;

/// <summary>
/// 在常驻守护进程启动后异步读取私库 WireGuard 启用状态并带瞬态退避重试恢复宿主机虚拟网卡
/// </summary>
internal sealed class BootReconciler : BackgroundService
{
    /// <summary>
    /// 启动阶段连接内核或 HostAgent 发生瞬态未就绪时的短退避等待毫秒序列
    /// </summary>
    private static readonly int[] RetryDelaysMs = [250, 600, 1500, 3000, 5000];

    /// <summary>
    /// 核心网络与 WireGuard 协调器
    /// </summary>
    private readonly NetworkCoordinator _coordinator;

    /// <summary>
    /// 后台恢复服务日志记录器
    /// </summary>
    private readonly ILogger<BootReconciler> _logger;

    /// <summary>
    /// 初始化开机状态恢复后台服务
    /// </summary>
    /// <param name="coordinator">核心网络协调器</param>
    /// <param name="logger">日志记录器</param>
    public BootReconciler(NetworkCoordinator coordinator, ILogger<BootReconciler> logger)
    {
        _coordinator = coordinator;
        _logger = logger;
    }

    /// <summary>
    /// 异步执行带短退避重试的 WireGuard 开机/重启幂等恢复流程
    /// </summary>
    /// <param name="stoppingToken">宿主停止取消令牌</param>
    /// <returns>后台恢复执行任务</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        for (var attempt = 0; attempt <= RetryDelaysMs.Length; attempt++)
        {
            if (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            try
            {
                await _coordinator.ReconcileBootStateAsync(stoppingToken).ConfigureAwait(false);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (IsTransientStartupFailure(ex) && attempt < RetryDelaysMs.Length)
            {
                var delayMs = RetryDelaysMs[attempt];
                _logger.LogWarning(
                    "WireGuard boot reconcile transient failure on attempt {Attempt}, retrying in {DelayMs}ms: {Message}",
                    attempt + 1,
                    delayMs,
                    ex.Message);
                await Task.Delay(delayMs, stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "WireGuard boot reconcile failed permanently");
                return;
            }
        }
    }

    /// <summary>
    /// 判断异常是否属于内核或 HostAgent 启动初期的瞬态套接字未就绪错误
    /// </summary>
    /// <param name="ex">捕获的异常</param>
    /// <returns>属于可重试瞬态错误时返回 true</returns>
    private static bool IsTransientStartupFailure(Exception ex) =>
        ex is HttpRequestException
            or SocketException
            or IOException
            or MistyBerrySdkException { StatusCode: >= 500 }
            or NetworkError { Status: >= 500 };
}
