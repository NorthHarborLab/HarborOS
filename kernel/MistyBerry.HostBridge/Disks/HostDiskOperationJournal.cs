using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MistyBerry.HostBridge.Disks;

/// <summary>
/// 在特权守护进程侧通过原子临时文件与 fsync 维护不含秘密的高危存储操作持久状态机与断线重启对账日志
/// </summary>
internal sealed class HostDiskOperationJournal
{
    /// <summary>
    /// 持久操作日志根目录路径
    /// </summary>
    private readonly string _journalDirectory;

    /// <summary>
    /// proc 虚拟文件系统根目录用于校验工作子进程存活与启动时刻
    /// </summary>
    private readonly string _procRoot;

    /// <summary>
    /// 进程内同步门控锁对象
    /// </summary>
    private readonly object _sync = new();

    /// <summary>
    /// 初始化守护进程存储操作持久日志管理器实例
    /// </summary>
    /// <param name="journalDirectory">持久目录默认 /var/lib/mistyberry/host-agent/disk-ops</param>
    /// <param name="procRoot">proc 根目录默认 /proc</param>
    public HostDiskOperationJournal(
        string journalDirectory = "/var/lib/mistyberry/host-agent/disk-ops",
        string procRoot = "/proc")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(journalDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(procRoot);
        _journalDirectory = Path.GetFullPath(journalDirectory);
        _procRoot = procRoot;
    }

    /// <summary>
    /// 读取当前进程或指定 PID 在 /proc/pid/stat 中的第 22 字段启动时钟滴答数以防止 PID 回绕误判
    /// </summary>
    /// <param name="pid">目标进程正整数 PID</param>
    /// <param name="procRoot">proc 根目录默认 /proc</param>
    /// <returns>进程启动时刻 ticks, 进程不存在或非 Linux 时返回 null</returns>
    public static long? TryReadProcessStartTimeTicks(int pid, string procRoot = "/proc")
    {
        if (pid <= 0)
        {
            return null;
        }

        var statPath = Path.Combine(procRoot, pid.ToString(CultureInfo.InvariantCulture), "stat");
        var text = HostStorageDependencyGraph.ReadOptionalSingleLine(statPath);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var closeParen = text.LastIndexOf(')');
        if (closeParen < 0 || closeParen + 2 >= text.Length)
        {
            return null;
        }

        var fieldsAfterComm = text[(closeParen + 2)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fieldsAfterComm.Length <= 19)
        {
            return null;
        }

        return long.TryParse(fieldsAfterComm[19], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks)
            ? ticks
            : null;
    }

    /// <summary>
    /// 按操作雪花 ID 读取日志并在工作子进程已退出时自动执行跨崩溃状态对账收敛
    /// </summary>
    /// <param name="operationId">雪花操作标识</param>
    /// <returns>对账后的操作日志记录, 未找到时返回 null</returns>
    public HostDiskOperationJournalRecord? GetAndReconcile(long operationId)
    {
        lock (_sync)
        {
            var path = GetRecordFilePath(operationId);
            if (!File.Exists(path))
            {
                return null;
            }

            var record = ReadRecordFromFileOrThrow(path);
            return ReconcileIfStaleLocked(record);
        }
    }

    /// <summary>
    /// 按客户端幂等键检索既有操作记录以阻断超时后的重复破坏性提交
    /// </summary>
    /// <param name="idempotencyKey">非空幂等键</param>
    /// <returns>匹配的既有记录并完成存活性对账, 未命中时返回 null</returns>
    public HostDiskOperationJournalRecord? FindByIdempotencyKey(string idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return null;
        }

        lock (_sync)
        {
            if (!Directory.Exists(_journalDirectory))
            {
                return null;
            }

            foreach (var file in Directory.EnumerateFiles(_journalDirectory, "op-*.json"))
            {
                HostDiskOperationJournalRecord? candidate;
                try
                {
                    candidate = ReadRecordFromFileOrThrow(file);
                }
                catch (HostBridgeException)
                {
                    continue;
                }

                if (string.Equals(candidate.IdempotencyKey, idempotencyKey.Trim(), StringComparison.Ordinal))
                {
                    return ReconcileIfStaleLocked(candidate);
                }
            }

            return null;
        }
    }

    /// <summary>
    /// 列出最近记录的存储变更操作日志并按启动时间倒序返回
    /// </summary>
    /// <param name="limit">最大返回条数默认 50</param>
    /// <returns>已完成对账的操作结果摘要列表</returns>
    public HostDiskOperationExecutionResult[] ListRecent(int limit = 50)
    {
        var clamped = Math.Clamp(limit, 1, 200);
        lock (_sync)
        {
            if (!Directory.Exists(_journalDirectory))
            {
                return [];
            }

            var items = new List<HostDiskOperationJournalRecord>();
            foreach (var file in Directory.EnumerateFiles(_journalDirectory, "op-*.json"))
            {
                try
                {
                    var rec = ReadRecordFromFileOrThrow(file);
                    items.Add(ReconcileIfStaleLocked(rec));
                }
                catch (HostBridgeException)
                {
                }
            }

            return items
                .OrderByDescending(static x => x.StartedAtUtc, StringComparer.Ordinal)
                .Take(clamped)
                .Select(ToExecutionResult)
                .ToArray();
        }
    }

    /// <summary>
    /// 将操作记录以同目录独占临时文件 + fsync + 原子 rename + 父目录 fsync 写入持久存储, 写入失败时直接抛出异常阻断不可逆步骤
    /// </summary>
    /// <param name="record">不含任何口令或密钥材料的操作状态记录</param>
    public void WriteAndFsyncOrThrow(HostDiskOperationJournalRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        lock (_sync)
        {
            HostDiskOperationLock.EnsureSecureDirectory(_journalDirectory);
            var targetPath = GetRecordFilePath(record.OperationId);
            var tempName = $"op-{record.OperationId.ToString(CultureInfo.InvariantCulture)}.{Guid.NewGuid():N}.tmp";
            var tempPath = Path.Combine(_journalDirectory, tempName);
            var utf8Bytes = JsonSerializer.SerializeToUtf8Bytes(
                record,
                HostBridgeJsonContext.GetRequiredTypeInfo<HostDiskOperationJournalRecord>());

            if (OperatingSystem.IsLinux())
            {
                if (!LinuxBlockDeviceInterop.TryOpenNoFollow(
                        _journalDirectory,
                        LinuxBlockDeviceInterop.OpenReadOnly | LinuxBlockDeviceInterop.OpenDirectory,
                        out var dirHandle,
                        out var dirErrno) || dirHandle is null)
                {
                    throw new HostBridgeException(
                        500,
                        "disk_journal_dir_open_failed",
                        $"无法打开存储操作持久日志目录 {_journalDirectory} (errno={dirErrno})");
                }

                using (dirHandle)
                {
                    if (!LinuxBlockDeviceInterop.TryCreateExclusiveInDirectory(
                            dirHandle,
                            tempName,
                            0x180,
                            out var fileHandle,
                            out var createErrno) || fileHandle is null)
                    {
                        throw new HostBridgeException(
                            500,
                            "disk_journal_write_failed",
                            $"无法创建操作持久日志临时文件 (errno={createErrno})");
                    }

                    try
                    {
                        using (var fs = new FileStream(fileHandle, FileAccess.Write, bufferSize: 4096))
                        {
                            fs.Write(utf8Bytes, 0, utf8Bytes.Length);
                            fs.Flush();
                            if (!LinuxBlockDeviceInterop.TryFsync(fs.SafeFileHandle))
                            {
                                throw new HostBridgeException(500, "disk_journal_fsync_failed", "操作持久日志 fsync 刷盘失败");
                            }
                        }

                        if (!LinuxBlockDeviceInterop.TryAtomicRename(tempPath, targetPath, out var renameErrno))
                        {
                            throw new HostBridgeException(
                                500,
                                "disk_journal_rename_failed",
                                $"操作持久日志原子替换失败 (errno={renameErrno})");
                        }

                        _ = LinuxBlockDeviceInterop.TryFsync(dirHandle);
                    }
                    catch
                    {
                        TryBestEffortDelete(tempPath);
                        throw;
                    }
                }

                return;
            }

            File.WriteAllBytes(tempPath, utf8Bytes);
            File.Move(tempPath, targetPath, overwrite: true);
        }
    }

    /// <summary>
    /// 将内部持久日志记录投影为外部执行结果契约
    /// </summary>
    /// <param name="record">持久日志记录</param>
    /// <returns>外部执行结果快照</returns>
    public static HostDiskOperationExecutionResult ToExecutionResult(HostDiskOperationJournalRecord record) =>
        new(
            record.OperationId,
            record.State,
            record.IrreversibleBoundaryCrossed,
            record.CreatedDeviceOrPath,
            record.ErrorCode,
            record.Message,
            record.StartedAtUtc,
            record.UpdatedAtUtc);

    /// <summary>
    /// 检查处于 Executing 状态的记录所关联的工作器进程是否仍然存活, 若进程已消失则按是否跨过不可逆边界收敛状态
    /// </summary>
    /// <param name="record">原始记录</param>
    /// <returns>收敛后的最新记录</returns>
    private HostDiskOperationJournalRecord ReconcileIfStaleLocked(HostDiskOperationJournalRecord record)
    {
        if (record.State != HostDiskOperationState.Executing)
        {
            return record;
        }

        if (IsRecordedWorkerStillAlive(record.WorkerPid, record.WorkerStartTimeTicks))
        {
            return record;
        }

        var now = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        var nextState = record.IrreversibleBoundaryCrossed
            ? HostDiskOperationState.OutcomeUnknown
            : HostDiskOperationState.FailedBeforeWrite;
        var errorCode = record.IrreversibleBoundaryCrossed
            ? "disk_operation_interrupted_unknown"
            : "disk_operation_aborted_before_write";
        var msg = record.IrreversibleBoundaryCrossed
            ? $"操作在步骤 '{record.CurrentStep}' 执行期间守护进程或工作器非正常中断, 严禁自动重试, 请刷新拓扑核对实际磁盘状态"
            : $"操作在进入磁盘写入前中断于步骤 '{record.CurrentStep}', 磁盘内容未被修改";

        var updated = record with
        {
            State = nextState,
            ErrorCode = errorCode,
            Message = msg,
            UpdatedAtUtc = now,
        };
        WriteAndFsyncOrThrow(updated);
        return updated;
    }

    /// <summary>
    /// 联合校验工作器 PID 与启动时钟滴答以确认原执行进程是否仍在运行
    /// </summary>
    /// <param name="workerPid">记录的进程 PID</param>
    /// <param name="expectedStartTicks">记录的启动 ticks</param>
    /// <returns>进程存活且启动时刻匹配时返回 true</returns>
    private bool IsRecordedWorkerStillAlive(int? workerPid, long? expectedStartTicks)
    {
        if (workerPid is null or <= 0)
        {
            return false;
        }

        if (workerPid.Value == Environment.ProcessId && expectedStartTicks is null)
        {
            return true;
        }

        var currentTicks = TryReadProcessStartTimeTicks(workerPid.Value, _procRoot);
        if (currentTicks is null)
        {
            return false;
        }

        return expectedStartTicks is null || currentTicks.Value == expectedStartTicks.Value;
    }

    /// <summary>
    /// 从磁盘读取并反序列化单条操作日志 JSON, 损坏时失败关闭抛出明确异常
    /// </summary>
    /// <param name="filePath">日志文件路径</param>
    /// <returns>反序列化后的日志对象</returns>
    private static HostDiskOperationJournalRecord ReadRecordFromFileOrThrow(string filePath)
    {
        try
        {
            var json = File.ReadAllText(filePath, Encoding.UTF8);
            return JsonSerializer.Deserialize(
                       json,
                       HostBridgeJsonContext.GetRequiredTypeInfo<HostDiskOperationJournalRecord>())
                   ?? throw new HostBridgeException(500, "disk_journal_corrupted", $"存储操作持久日志为空: {filePath}");
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            throw new HostBridgeException(500, "disk_journal_corrupted", $"读取存储操作持久日志损坏: {ex.Message}");
        }
    }

    /// <summary>
    /// 生成指定操作雪花 ID 对应的规范日志文件路径
    /// </summary>
    /// <param name="operationId">操作雪花 ID</param>
    /// <returns>文件绝对路径</returns>
    private string GetRecordFilePath(long operationId) =>
        Path.Combine(_journalDirectory, string.Create(CultureInfo.InvariantCulture, $"op-{operationId}.json"));

    /// <summary>
    /// 尽力清理写入失败残留的临时文件
    /// </summary>
    /// <param name="tempPath">临时文件路径</param>
    private static void TryBestEffortDelete(string tempPath)
    {
        try
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
        catch (IOException)
        {
        }
    }
}
