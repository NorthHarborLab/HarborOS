using static Harbor.Files.Server.HostLocalFileExecutor;

namespace Harbor.Files.Server;

/// <summary>
/// 合并连续文件事件, 在下一次有权读取索引时刷新变化的目录
/// </summary>
internal sealed partial class FileIndex
{
    /// <summary>
    /// 进程内的目录监听表
    /// </summary>
    private static readonly Dictionary<(string Database, string Root), Watch> Watches = new();

    /// <summary>
    /// 保护监听表的增删
    /// </summary>
    private static readonly Lock WatchGate = new();

    /// <summary>
    /// 捕获变化而不在系统通知线程上访问用户文件
    /// </summary>
    private sealed class Watch : IDisposable
    {
        /// <summary>
        /// 当前目录的原生监听器
        /// </summary>
        private readonly FileSystemWatcher watcher;

        /// <summary>
        /// 自上次扫描以来是否收到变更
        /// </summary>
        internal int Dirty = 1;

        /// <summary>
        /// 启动监听并忽略服务自身的数据库写入
        /// </summary>
        /// <param name="root">经过验证的主目录内路径</param>
        internal Watch(string root)
        {
            watcher = new(root) { IncludeSubdirectories = true };
            watcher.Created += Changed;
            watcher.Deleted += Changed;
            watcher.Changed += Changed;
            watcher.Renamed += Changed;
            watcher.Error += (_, _) => Interlocked.Exchange(ref Dirty, 1);
            watcher.EnableRaisingEvents = true;
        }

        /// <summary>
        /// 将文件事件合并为一次扫描请求
        /// </summary>
        /// <param name="sender">事件源</param>
        /// <param name="e">文件变化信息</param>
        private void Changed(object sender, FileSystemEventArgs e)
        {
            if (!Within(Program.DataDirectory, e.FullPath))
            {
                Interlocked.Exchange(ref Dirty, 1);
            }
        }

        /// <summary>
        /// 停止目录监听
        /// </summary>
        public void Dispose() => watcher.Dispose();
    }

    /// <summary>
    /// 添加或删除监听, 不在提权会话结束后保留主目录外的访问
    /// </summary>
    /// <param name="root">索引根</param>
    /// <param name="enabled">是否监听</param>
    /// <returns>当前监听状态</returns>
    private Watch? MonitorRoot(string root, bool enabled)
    {
        var key = (database, root);
        lock (WatchGate)
        {
            if (!enabled || !Within(home, root))
            {
                if (Watches.Remove(key, out var previous))
                {
                    previous.Dispose();
                }
                return null;
            }
            if (!Watches.TryGetValue(key, out var watch))
            {
                using var node = PinDirectory(files.Check(root, false));
                watch = new Watch(root);
                Watches.Add(key, watch);
            }
            return watch;
        }
    }

    /// <summary>
    /// 唤醒后恢复监听, 扫描失败时保留最后成功提交的索引
    /// </summary>
    /// <param name="ct">请求取消信号</param>
    internal void Refresh(CancellationToken ct)
    {
        var roots = new List<string>();
        using var cmd = Command("SELECT RootPath FROM main.local_file_index_roots WHERE WatchEnabled=1");
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
            {
                roots.Add(reader.GetString(0));
            }
        }
        foreach (var root in roots)
        {
            try
            {
                var watch = MonitorRoot(root, true);
                if (watch != null && Interlocked.Exchange(ref watch.Dirty, 0) == 1)
                {
                    Scan(root, true, ct, true);
                }
            }
            catch (Exception ex) when (ex is IOException or FileFault or UnauthorizedAccessException)
            {
                MonitorRoot(root, false);
                Execute("UPDATE main.local_file_index_roots SET Status='failed', LastError='scan_failed' WHERE RootPath=$p0", root);
            }
        }
    }
}
