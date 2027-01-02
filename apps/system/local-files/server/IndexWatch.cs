using static MistyBerry.Files.Server.HostLocalFileExecutor;

namespace MistyBerry.Files.Server;

/// <summary>
/// 合并连续文件事件并按路径增量刷新索引与发布事件总线通知
/// </summary>
internal sealed partial class FileIndex
{
    /// <summary>
    /// 单个监听器允许累积的最大增量路径数量
    /// </summary>
    private const int MaxPendingDeltas = 1024;

    /// <summary>
    /// 进程内的目录监听表
    /// </summary>
    private static readonly Dictionary<(string Database, string Root), Watch> Watches = new();

    /// <summary>
    /// 保护监听表的增删
    /// </summary>
    private static readonly Lock WatchGate = new();

    /// <summary>
    /// 描述单条文件系统增量变更事件
    /// </summary>
    /// <param name="Kind">事件类型 (created/changed/deleted/renamed)</param>
    /// <param name="Path">受影响路径</param>
    /// <param name="OldPath">重命名原路径</param>
    /// <param name="TimestampMs">事件毫秒时间戳</param>
    internal sealed record WatchDelta(
        string Kind,
        string Path,
        string? OldPath,
        long TimestampMs);

    /// <summary>
    /// 捕获每路径增量变化而不在系统通知线程上访问用户文件
    /// </summary>
    private sealed class Watch : IDisposable
    {
        /// <summary>
        /// 当前目录的原生监听器
        /// </summary>
        private readonly FileSystemWatcher watcher;

        /// <summary>
        /// 保护待处理增量队列
        /// </summary>
        private readonly Lock deltaGate = new();

        /// <summary>
        /// 待按路径增量处理的变更表
        /// </summary>
        private readonly Dictionary<string, WatchDelta> pending = new(StringComparer.Ordinal);

        /// <summary>
        /// 自上次扫描以来是否需要全量重扫
        /// </summary>
        internal int Dirty = 1;

        /// <summary>
        /// 启动监听并忽略服务自身的数据库写入
        /// </summary>
        /// <param name="root">经过验证的主目录内路径</param>
        internal Watch(string root)
        {
            watcher = new(root) { IncludeSubdirectories = true };
            watcher.Created += OnCreated;
            watcher.Deleted += OnDeleted;
            watcher.Changed += OnChanged;
            watcher.Renamed += OnRenamed;
            watcher.Error += (_, _) => MarkFullRescan();
            watcher.EnableRaisingEvents = true;
        }

        /// <summary>
        /// 标记需要执行一次完整重扫
        /// </summary>
        private void MarkFullRescan()
        {
            lock (deltaGate)
            {
                pending.Clear();
            }
            Interlocked.Exchange(ref Dirty, 1);
        }

        /// <summary>
        /// 记录单条增量变更事件并在超限时回退全量重扫
        /// </summary>
        /// <param name="kind">事件类型</param>
        /// <param name="fullPath">变更路径</param>
        /// <param name="oldPath">重命名原路径</param>
        private void Enqueue(string kind, string fullPath, string? oldPath = null)
        {
            if (Within(Program.DataDirectory, fullPath))
            {
                return;
            }

            var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(fullPath));
            var normalizedOld = oldPath == null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(oldPath));
            var delta = new WatchDelta(kind, normalized, normalizedOld, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            lock (deltaGate)
            {
                if (pending.Count >= MaxPendingDeltas && !pending.ContainsKey(normalized))
                {
                    pending.Clear();
                    Interlocked.Exchange(ref Dirty, 1);
                    return;
                }
                if (pending.TryGetValue(normalized, out var existing) &&
                    existing.Kind == "renamed" &&
                    kind == "changed")
                {
                    // 保留重命名原路径信息, 避免后续 changed 事件覆盖导致元数据继承丢失
                    pending[normalized] = existing with { TimestampMs = delta.TimestampMs };
                    return;
                }
                pending[normalized] = delta;
            }
        }

        /// <summary>
        /// 原子提取当前累积的增量事件并清空队列
        /// </summary>
        /// <returns>待应用增量数组</returns>
        internal WatchDelta[] DrainDeltas()
        {
            lock (deltaGate)
            {
                if (pending.Count == 0)
                {
                    return [];
                }
                var copy = pending.Values.ToArray();
                pending.Clear();
                return copy;
            }
        }

        /// <summary>
        /// 处理创建事件
        /// </summary>
        /// <param name="sender">事件源</param>
        /// <param name="e">文件变化信息</param>
        private void OnCreated(object sender, FileSystemEventArgs e) => Enqueue("created", e.FullPath);

        /// <summary>
        /// 处理删除事件
        /// </summary>
        /// <param name="sender">事件源</param>
        /// <param name="e">文件变化信息</param>
        private void OnDeleted(object sender, FileSystemEventArgs e) => Enqueue("deleted", e.FullPath);

        /// <summary>
        /// 处理修改事件
        /// </summary>
        /// <param name="sender">事件源</param>
        /// <param name="e">文件变化信息</param>
        private void OnChanged(object sender, FileSystemEventArgs e) => Enqueue("changed", e.FullPath);

        /// <summary>
        /// 处理重命名事件
        /// </summary>
        /// <param name="sender">事件源</param>
        /// <param name="e">重命名信息</param>
        private void OnRenamed(object sender, RenamedEventArgs e) => Enqueue("renamed", e.FullPath, e.OldFullPath);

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
            if (!enabled || !Within(home, root) || IsPrivacyExcluded(root))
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
    /// 判断指定路径是否为影响整棵子树索引范围的忽略标记文件
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <returns>属于忽略标记文件时返回真</returns>
    private static bool IsIgnoreMarkerFile(string path) =>
        Path.GetFileName(path) is ".gitignore" or ".mistyberryignore" or ".nomedia";

    /// <summary>
    /// 沿根目录到目标父目录逐级编译忽略规则并检查无条件排除标记
    /// </summary>
    /// <param name="root">索引根路径</param>
    /// <param name="baseMatcher">根级默认规则</param>
    /// <param name="targetPath">目标条目路径</param>
    /// <param name="respectGitignore">是否遵循局部忽略规则</param>
    /// <returns>完整继承链匹配器</returns>
    private static GitIgnoreMatcher BuildAncestorMatcher(
        string root,
        GitIgnoreMatcher baseMatcher,
        string targetPath,
        bool respectGitignore)
    {
        var matcher = baseMatcher.ExtendForDirectory(root, "", respectGitignore);
        if (matcher.IsSubtreeExcluded)
        {
            return matcher;
        }

        var parentDir = Path.GetDirectoryName(targetPath);
        if (string.IsNullOrEmpty(parentDir) || parentDir == root || !Within(root, parentDir))
        {
            return matcher;
        }

        var relParent = Path.GetRelativePath(root, parentDir).Replace('\\', '/');
        var segments = relParent.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var current = root;
        var relAccum = "";
        for (var i = 0; i < segments.Length; i++)
        {
            current = Path.Combine(current, segments[i]);
            relAccum = relAccum.Length == 0 ? segments[i] : relAccum + "/" + segments[i];
            matcher = matcher.ExtendForDirectory(current, relAccum, respectGitignore);
            if (matcher.IsSubtreeExcluded)
            {
                return matcher;
            }
        }

        return matcher;
    }

    /// <summary>
    /// 应用按路径采集的增量变更并在总线可用时发布结构化文件变更事件
    /// </summary>
    /// <param name="root">索引根路径</param>
    /// <param name="deltas">待应用的增量变更</param>
    /// <param name="ct">取消信号</param>
    private void ApplyIncrementalDeltas(string root, WatchDelta[] deltas, CancellationToken ct)
    {
        var settings = Settings();
        var matcher = GitIgnoreMatcher.Parse(settings.Rules);

        // 若忽略标记文件变动或存在新建/移入目录, 回退全量扫描以确保子树与祖先统计精确
        var requiresRescan = deltas.Any(d =>
            IsIgnoreMarkerFile(d.Path) ||
            (d.OldPath != null && IsIgnoreMarkerFile(d.OldPath)) ||
            (d.Kind is "created" or "renamed" && Directory.Exists(d.Path)));
        if (requiresRescan)
        {
            Scan(root, true, ct, true);
            var safeChanges = new JsonArray();
            foreach (var d in deltas)
            {
                if (IsPrivacyExcluded(d.Path) || (d.OldPath != null && IsPrivacyExcluded(d.OldPath)))
                {
                    continue;
                }
                safeChanges.Add((JsonNode)new JsonObject
                {
                    ["kind"] = d.Kind,
                    ["path"] = d.Path,
                    ["oldPath"] = d.OldPath,
                    ["timestampMs"] = d.TimestampMs
                });
            }
            if (safeChanges.Count > 0)
            {
                PublishChangeEvent(root, safeChanges);
            }
            return;
        }

        var generation = DateTimeOffset.UtcNow.Ticks;
        var publishedDeltas = new JsonArray();

        Execute("BEGIN IMMEDIATE");
        try
        {
            var removedMeta = new Dictionary<string, Queue<CachedEntryMeta>>(StringComparer.Ordinal);
            foreach (var delta in deltas)
            {
                ct.ThrowIfCancellationRequested();
                var pathExcluded = IsPrivacyExcluded(delta.Path);
                var oldExcluded = delta.OldPath != null && IsPrivacyExcluded(delta.OldPath);
                if (delta.Kind is "deleted" or "renamed")
                {
                    var removePath = delta.Kind == "renamed" && delta.OldPath != null ? delta.OldPath : delta.Path;
                    using (var oldCmd = Command(
                        "SELECT Path,SizeBytes,ModifiedAtMs,ContentSha256,MetadataJson,IndexedAtUtc FROM main.local_file_index_entries WHERE Path=$p0",
                        removePath))
                    {
                        using (var reader = oldCmd.ExecuteReader())
                        {
                            if (reader.Read() && !reader.IsDBNull(3))
                            {
                                var sha = reader.GetString(3);
                                var entry = new CachedEntryMeta(
                                    reader.GetString(0),
                                    reader.GetInt64(1),
                                    reader.IsDBNull(2) ? -1 : reader.GetInt64(2),
                                    sha,
                                    reader.IsDBNull(4) ? null : reader.GetString(4),
                                    reader.GetString(5));
                                if (!removedMeta.TryGetValue(sha, out var q))
                                {
                                    q = new Queue<CachedEntryMeta>();
                                    removedMeta[sha] = q;
                                }
                                q.Enqueue(entry);
                            }
                        }
                    }

                    var subPrefix = removePath.TrimEnd('/') + "/";
                    Execute("DELETE FROM main.local_file_index_entries WHERE Path=$p0 OR instr(Path,$p1)=1", removePath, subPrefix);
                }

                if (delta.Kind != "deleted" && !pathExcluded && Within(root, delta.Path))
                {
                    var rel = Path.GetRelativePath(root, delta.Path);
                    var dirMatcher = BuildAncestorMatcher(root, matcher, delta.Path, settings.Respect);
                    if (!dirMatcher.IsSubtreeExcluded && !dirMatcher.IsIgnored(rel, Directory.Exists(delta.Path)))
                    {
                        using var existingNode = Existing(delta.Path);
                        if (existingNode is { Regular: true } or { Directory: true })
                        {
                            var item = files.Entry(delta.Path);
                            if (item.EntryKind == "directory")
                            {
                                var selfMatcher = dirMatcher.ExtendForDirectory(delta.Path, rel, settings.Respect);
                                if (selfMatcher.IsSubtreeExcluded)
                                {
                                    Execute("DELETE FROM main.local_file_index_entries WHERE Path=$p0 OR instr(Path,$p1)=1",
                                        delta.Path, delta.Path.TrimEnd('/') + "/");
                                    continue;
                                }
                            }

                            var previousByPath = new Dictionary<string, CachedEntryMeta>(StringComparer.Ordinal);
                            var currentMeta = ReadEntryMeta(item.Path);
                            if (currentMeta is { } cm)
                            {
                                previousByPath[item.Path] = new CachedEntryMeta(
                                    item.Path,
                                    cm.SizeBytes,
                                    cm.ModifiedAtMs ?? -1,
                                    cm.ContentSha256,
                                    cm.MetadataJson,
                                    cm.IndexedAtUtc);
                            }

                            var (sha256, metadataJson, indexedAt) = ResolveFileHashAndMetadata(
                                item,
                                previousByPath,
                                new HashSet<string>(StringComparer.Ordinal),
                                removedMeta);
                            Execute("""
                                INSERT OR REPLACE INTO main.local_file_index_entries(
                                    Id,Path,ParentPath,Name,NameLower,Extension,EntryKind,SizeBytes,DirectChildCount,
                                    RecursiveFileCount,RecursiveDirectoryCount,UnixMode,ModeText,OwnerName,GroupName,
                                    IsHidden,IsReadOnly,SymlinkTarget,ModifiedAtUtc,IndexedAtUtc,ScanGeneration,
                                    ContentSha256,ModifiedAtMs,MetadataJson)
                                VALUES(NULL,$p0,$p1,$p2,$p3,$p4,$p5,$p6,0,0,0,$p7,$p8,$p9,$p10,$p11,$p12,$p13,$p14,$p15,$p16,$p17,$p18,$p19)
                                """, item.Path, item.ParentPath, item.Name, item.Name.ToLowerInvariant(), item.Extension,
                                item.EntryKind, item.SizeBytes, item.UnixMode ?? 0, item.ModeText, item.OwnerName,
                                item.GroupName, item.IsHidden, item.IsReadOnly, (object?)item.SymlinkTarget ?? DBNull.Value,
                                item.ModifiedAt.ToString("O"), indexedAt, generation,
                                (object?)sha256 ?? DBNull.Value, item.ModifiedAt.ToUnixTimeMilliseconds(),
                                (object?)metadataJson ?? DBNull.Value);
                        }
                    }
                }

                // 严格过滤隐私盲区路径与重命名原路径, 且仅投递相对路径摘要避免暴露宿主机绝对目录
                if (!pathExcluded && !oldExcluded)
                {
                    var relPath = Path.GetRelativePath(root, delta.Path).Replace('\\', '/');
                    var relOldPath = delta.OldPath is null ? null : Path.GetRelativePath(root, delta.OldPath).Replace('\\', '/');
                    publishedDeltas.Add((JsonNode)new JsonObject
                    {
                        ["kind"] = delta.Kind,
                        ["relativePath"] = relPath,
                        ["oldRelativePath"] = relOldPath,
                        ["timestampMs"] = delta.TimestampMs
                    });
                }
            }

            var subRootPrefix = root.TrimEnd('/') + "/";
            var filesCount = Count("SELECT count(*) FROM main.local_file_index_entries WHERE EntryKind='file' AND instr(Path,$p0)=1", subRootPrefix);
            var dirsCount = Count("SELECT count(*) FROM main.local_file_index_entries WHERE EntryKind='directory' AND instr(Path,$p0)=1", subRootPrefix);
            var totalSize = Count("SELECT ifnull(sum(SizeBytes),0) FROM main.local_file_index_entries WHERE EntryKind='file' AND instr(Path,$p0)=1", subRootPrefix);
            Execute("""
                UPDATE main.local_file_index_roots
                SET TotalFiles=$p1, TotalDirectories=$p2, TotalSizeBytes=$p3, LastScanCompletedAtUtc=$p4, ScanGeneration=$p5
                WHERE RootPath=$p0
                """, root, filesCount, dirsCount, totalSize, DateTimeOffset.UtcNow.ToString("O"), generation);
            Execute("COMMIT");
        }
        catch
        {
            Execute("ROLLBACK");
            throw;
        }

        if (publishedDeltas.Count > 0)
        {
            PublishChangeEvent(root, publishedDeltas);
        }
    }

    /// <summary>
    /// 向内核事件总线投递结构化文件变更事件 (总线不可用时静默降级)
    /// </summary>
    /// <param name="root">索引根目录</param>
    /// <param name="changes">变更明细数组</param>
    private static void PublishChangeEvent(string root, JsonArray changes)
    {
        var sdk = Program.SdkClient;
        if (sdk is null)
        {
            return;
        }

        var rootId = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(root)))[..16];
        var payload = new JsonObject
        {
            ["rootId"] = rootId,
            ["changes"] = changes,
            ["publishedAtMs"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
        var payloadJson = JsonSerializer.Serialize(payload, FilesJson.Default.JsonObject);
        _ = Task.Run(async () =>
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await sdk.PublishEventAsync(
                    new MistyBerrySdkEventPublishRequest("local-files.changed", payloadJson),
                    timeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or OperationCanceledException or IOException or InvalidOperationException)
            {
                // 事件总线不可用时忽略通知失败
            }
        });
    }

    /// <summary>
    /// 唤醒后恢复监听并优先应用按路径增量变更, 必要时回退全量重扫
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
                var candidate = reader.GetString(0);
                if (!IsPrivacyExcluded(candidate))
                {
                    roots.Add(candidate);
                }
            }
        }
        foreach (var root in roots)
        {
            try
            {
                var watch = MonitorRoot(root, true);
                if (watch == null)
                {
                    continue;
                }

                if (Interlocked.Exchange(ref watch.Dirty, 0) == 1)
                {
                    _ = watch.DrainDeltas();
                    Scan(root, true, ct, true);
                    continue;
                }

                var deltas = watch.DrainDeltas();
                if (deltas.Length > 0)
                {
                    ApplyIncrementalDeltas(root, deltas, ct);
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
