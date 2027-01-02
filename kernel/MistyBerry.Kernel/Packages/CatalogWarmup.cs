using MistyBerry.Kernel.Configuration;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 仅在启用了本地源且已有索引的主机上预热一次, 不信任磁盘索引中的内容
/// </summary>
/// <param name="options">本机软件源目录配置</param>
/// <param name="db">读取软件源启用状态的核心库</param>
/// <param name="installer">与前台请求共享扫描锁和已核验快照的安装器</param>
/// <param name="lifetime">停机时及时取消归档解压</param>
/// <param name="logger">不包含文件内容的诊断日志</param>
internal sealed class CatalogWarmup(KernelOptions options, SqliteDatabase db, MbpkgPackageInstaller installer,
    IHostApplicationLifetime lifetime, ILogger<CatalogWarmup> logger) : BackgroundService
{
    /// <summary>
    /// 不阻塞监听端口, 预热失败时由下次前台访问重新扫描
    /// </summary>
    /// <param name="stoppingToken">后台服务终止信号</param>
    /// <returns>本次预热任务</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!File.Exists(Path.Combine(options.PackagesCatalogDirectory, "index.json")))
        {
            return;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, lifetime.ApplicationStopping);
        try
        {
            if (await db.QueryScalarInt64Async("""
                SELECT EXISTS(SELECT 1 FROM package_sources WHERE id='local-default' AND is_builtin=1
                    AND enabled=1 AND kind='local' AND url='local://package-repo' AND index_key_id IS NULL)
                """, cancellationToken: linked.Token) != 0)
            {
                await installer.ScanCatalogPackagesAsync(null, null, linked.Token);
            }
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            // 退出时不发布未完成的快照
        }
        catch (Exception ex)
        {
            logger.LogWarning("Local package catalog warmup skipped: {ErrorType}", ex.GetType().Name);
        }
    }
}
