using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace MistyBerry.HostBridge.Disks;

/// <summary>
/// 以独立文件锁, 唯一标记校验, 外部冲突检查, 同目录独占临时文件预检, fsync 与原子 rename 安全维护 /etc/fstab 与 mdadm.conf 托管区块
/// </summary>
internal sealed class HostStorageConfigurationWriter
{
    /// <summary>
    /// /etc/fstab 中 MistyBerry 专属托管区块起始标记
    /// </summary>
    public const string FstabBeginMarker = "# BEGIN MISTYBERRY MANAGED MOUNTS";

    /// <summary>
    /// /etc/fstab 中 MistyBerry 专属托管区块结束标记
    /// </summary>
    public const string FstabEndMarker = "# END MISTYBERRY MANAGED MOUNTS";

    /// <summary>
    /// mdadm.conf 中 MistyBerry 专属托管区块起始标记
    /// </summary>
    public const string MdadmBeginMarker = "# BEGIN MISTYBERRY MANAGED ARRAYS";

    /// <summary>
    /// mdadm.conf 中 MistyBerry 专属托管区块结束标记
    /// </summary>
    public const string MdadmEndMarker = "# END MISTYBERRY MANAGED ARRAYS";

    /// <summary>
    /// 配置文件独立锁存放目录
    /// </summary>
    private readonly string _lockDirectory;

    /// <summary>
    /// 可选注入的候选 fstab 预检委托, 默认在存在 /usr/bin/findmnt 时调用 findmnt --verify --tab-file
    /// </summary>
    private readonly Func<string, (bool Valid, string? ErrorMessage)> _fstabValidator;

    /// <summary>
    /// 初始化系统存储配置原子写入器实例
    /// </summary>
    /// <param name="lockDirectory">锁目录默认 /run/mistyberry/locks/disks</param>
    /// <param name="fstabValidator">可选自定义候选 fstab 语法与语义校验器</param>
    public HostStorageConfigurationWriter(
        string lockDirectory = "/run/mistyberry/locks/disks",
        Func<string, (bool Valid, string? ErrorMessage)>? fstabValidator = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lockDirectory);
        _lockDirectory = lockDirectory;
        _fstabValidator = fstabValidator ?? DefaultValidateCandidateFstab;
    }

    /// <summary>
    /// 解析目标 fstab 文件中由 MistyBerry 专属托管区块维护的持久化挂载列表
    /// </summary>
    /// <param name="fstabPath">fstab 绝对路径默认 /etc/fstab</param>
    /// <returns>已登记的托管挂载条目数组</returns>
    public static HostManagedFstabEntry[] ReadManagedFstabEntries(string fstabPath = "/etc/fstab")
    {
        if (!File.Exists(fstabPath))
        {
            return [];
        }

        var lines = File.ReadAllLines(fstabPath, Encoding.UTF8);
        var (_, managedLines, _) = SplitManagedSectionOrThrow(lines, FstabBeginMarker, FstabEndMarker, fstabPath);
        var entries = new List<HostManagedFstabEntry>();

        foreach (var raw in managedLines)
        {
            var trimmed = raw.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#'))
            {
                continue;
            }

            var cols = trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length < 4 || !cols[0].StartsWith("UUID=", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var uuid = cols[0]["UUID=".Length..];
            var mp = HostStorageDependencyGraph.UnescapeMountOctal(cols[1]);
            var fsType = cols[2];
            var opts = cols[3];
            var dump = cols.Length >= 5 && int.TryParse(cols[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) ? d : 0;
            var pass = cols.Length >= 6 && int.TryParse(cols[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? p : 0;
            entries.Add(new HostManagedFstabEntry(uuid, mp, fsType, opts, dump, pass));
        }

        return [.. entries];
    }

    /// <summary>
    /// 在保留非托管系统条目原貌的前提下原子新增, 更新或移除一条 MistyBerry 受控 fstab 挂载记录并执行候选预检
    /// </summary>
    /// <param name="fstabPath">目标 fstab 路径默认 /etc/fstab</param>
    /// <param name="upsertEntry">待新增或按 UUID 更新的条目, 与 removeFsUuid 二选一</param>
    /// <param name="removeFsUuid">待移除的文件系统 UUID</param>
    /// <param name="removeMountPoint">可选按挂载点匹配的待移除路径</param>
    public void UpdateManagedFstabOrThrow(
        string fstabPath,
        HostManagedFstabEntry? upsertEntry,
        string? removeFsUuid = null,
        string? removeMountPoint = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fstabPath);
        using var configLock = HostDiskOperationLock.AcquireOrThrow(
            _lockDirectory,
            ["config_etc_fstab"],
            includeGlobalMutationLock: false);

        VerifyTargetRegularFileIfPresentOrThrow(fstabPath);
        var originalLines = File.Exists(fstabPath) ? File.ReadAllLines(fstabPath, Encoding.UTF8) : [];
        var (beforeLines, managedLines, afterLines) = SplitManagedSectionOrThrow(
            originalLines,
            FstabBeginMarker,
            FstabEndMarker,
            fstabPath);

        if (upsertEntry is not null)
        {
            ValidateFstabEntryFieldsOrThrow(upsertEntry);
            EnsureNoConflictWithUnmanagedFstabOrThrow(beforeLines.Concat(afterLines), upsertEntry);
        }

        var existingEntries = new List<HostManagedFstabEntry>();
        foreach (var line in managedLines)
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#'))
            {
                continue;
            }

            var cols = trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length < 4 || !cols[0].StartsWith("UUID=", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var uuid = cols[0]["UUID=".Length..];
            var mp = HostStorageDependencyGraph.UnescapeMountOctal(cols[1]);
            if (!string.IsNullOrWhiteSpace(removeFsUuid) && string.Equals(uuid, removeFsUuid.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(removeMountPoint)
                && string.Equals(
                    HostStorageDependencyGraph.NormalizeUnixPath(mp),
                    HostStorageDependencyGraph.NormalizeUnixPath(removeMountPoint),
                    StringComparison.Ordinal))
            {
                continue;
            }

            if (upsertEntry is not null
                && (string.Equals(uuid, upsertEntry.FsUuid, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(
                        HostStorageDependencyGraph.NormalizeUnixPath(mp),
                        HostStorageDependencyGraph.NormalizeUnixPath(upsertEntry.MountPoint),
                        StringComparison.Ordinal)))
            {
                continue;
            }

            var dump = cols.Length >= 5 && int.TryParse(cols[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) ? d : 0;
            var pass = cols.Length >= 6 && int.TryParse(cols[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) ? p : 0;
            existingEntries.Add(new HostManagedFstabEntry(uuid, mp, cols[2], cols[3], dump, pass));
        }

        if (upsertEntry is not null)
        {
            existingEntries.Add(upsertEntry);
        }

        var outputLines = new List<string>(beforeLines.Count + existingEntries.Count + afterLines.Count + 4);
        outputLines.AddRange(beforeLines);
        if (existingEntries.Count > 0)
        {
            if (outputLines.Count > 0 && !string.IsNullOrWhiteSpace(outputLines[^1]))
            {
                outputLines.Add(string.Empty);
            }

            outputLines.Add(FstabBeginMarker);
            foreach (var item in existingEntries.OrderBy(static e => e.MountPoint, StringComparer.Ordinal))
            {
                var escapedMp = EscapeFstabPath(HostStorageDependencyGraph.NormalizeUnixPath(item.MountPoint));
                outputLines.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"UUID={item.FsUuid} {escapedMp} {item.FileSystemType} {item.Options} {item.Dump} {item.Pass}"));
            }

            outputLines.Add(FstabEndMarker);
        }

        outputLines.AddRange(afterLines);
        var candidateContent = string.Join('\n', outputLines) + "\n";
        AtomicWriteWithValidationOrThrow(fstabPath, candidateContent, _fstabValidator);
    }

    /// <summary>
    /// 解析 mdadm.conf 托管区块中已登记的受控阵列 UUID 集合
    /// </summary>
    /// <param name="mdadmConfPath">配置文件路径</param>
    /// <returns>规范化阵列 UUID 集合</returns>
    public static HashSet<string> ReadManagedMdadmArrayUuids(string mdadmConfPath)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(mdadmConfPath) || !File.Exists(mdadmConfPath))
        {
            return result;
        }

        var lines = File.ReadAllLines(mdadmConfPath, Encoding.UTF8);
        var (_, managedLines, _) = SplitManagedSectionOrThrow(lines, MdadmBeginMarker, MdadmEndMarker, mdadmConfPath);
        foreach (var line in managedLines)
        {
            var uuid = TryExtractMdadmUuidToken(line);
            if (!string.IsNullOrWhiteSpace(uuid))
            {
                result.Add(uuid);
            }
        }

        return result;
    }

    /// <summary>
    /// 在系统 mdadm.conf 的 MistyBerry 专属托管段中原子登记或移除 MD 阵列定义
    /// </summary>
    /// <param name="mdadmConfPath">目标 mdadm.conf 绝对路径</param>
    /// <param name="arrayDevicePath">新增或更新时的阵列路径如 /dev/md0</param>
    /// <param name="upsertArrayUuid">新增或更新时的 MD Array UUID</param>
    /// <param name="removeArrayUuid">销毁或停用阵列时待移除的 MD Array UUID</param>
    public void UpdateManagedMdadmConfOrThrow(
        string mdadmConfPath,
        string? arrayDevicePath,
        string? upsertArrayUuid,
        string? removeArrayUuid = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mdadmConfPath);
        using var configLock = HostDiskOperationLock.AcquireOrThrow(
            _lockDirectory,
            ["config_mdadm_conf"],
            includeGlobalMutationLock: false);

        var parentDir = Path.GetDirectoryName(mdadmConfPath);
        if (!string.IsNullOrWhiteSpace(parentDir) && !Directory.Exists(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        VerifyTargetRegularFileIfPresentOrThrow(mdadmConfPath);
        var originalLines = File.Exists(mdadmConfPath) ? File.ReadAllLines(mdadmConfPath, Encoding.UTF8) : [];
        var (beforeLines, managedLines, afterLines) = SplitManagedSectionOrThrow(
            originalLines,
            MdadmBeginMarker,
            MdadmEndMarker,
            mdadmConfPath);

        if (!string.IsNullOrWhiteSpace(upsertArrayUuid))
        {
            foreach (var unmanaged in beforeLines.Concat(afterLines))
            {
                var existingUuid = TryExtractMdadmUuidToken(unmanaged);
                if (!string.IsNullOrWhiteSpace(existingUuid)
                    && string.Equals(existingUuid, upsertArrayUuid.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    throw new HostBridgeException(
                        409,
                        "mdadm_conf_conflict_unmanaged",
                        $"阵列 UUID {upsertArrayUuid} 已存在于系统非托管 mdadm.conf 条目中, 拒绝重复覆盖");
                }
            }
        }

        var keptManaged = new List<(string Dev, string Uuid)>();
        foreach (var line in managedLines)
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || !trimmed.StartsWith("ARRAY ", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var cols = trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            var dev = cols.Length >= 2 ? cols[1] : "/dev/md0";
            var uuid = TryExtractMdadmUuidToken(trimmed);
            if (string.IsNullOrWhiteSpace(uuid))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(removeArrayUuid)
                && string.Equals(uuid, removeArrayUuid.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(upsertArrayUuid)
                && string.Equals(uuid, upsertArrayUuid.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            keptManaged.Add((dev, uuid));
        }

        if (!string.IsNullOrWhiteSpace(upsertArrayUuid) && !string.IsNullOrWhiteSpace(arrayDevicePath))
        {
            ValidateSafeSingleLineTokenOrThrow(arrayDevicePath, "arrayDevicePath");
            ValidateSafeSingleLineTokenOrThrow(upsertArrayUuid, "upsertArrayUuid");
            keptManaged.Add((arrayDevicePath.Trim(), upsertArrayUuid.Trim()));
        }

        var outputLines = new List<string>(beforeLines.Count + keptManaged.Count + afterLines.Count + 4);
        outputLines.AddRange(beforeLines);
        if (keptManaged.Count > 0)
        {
            if (outputLines.Count > 0 && !string.IsNullOrWhiteSpace(outputLines[^1]))
            {
                outputLines.Add(string.Empty);
            }

            outputLines.Add(MdadmBeginMarker);
            foreach (var (dev, uuid) in keptManaged.OrderBy(static x => x.Dev, StringComparer.Ordinal))
            {
                outputLines.Add($"ARRAY {dev} metadata=1.2 UUID={uuid}");
            }

            outputLines.Add(MdadmEndMarker);
        }

        outputLines.AddRange(afterLines);
        var candidateContent = string.Join('\n', outputLines) + "\n";
        AtomicWriteWithValidationOrThrow(mdadmConfPath, candidateContent, validator: null);
    }

    /// <summary>
    /// 拆分配置文件为托管段之前, 托管段内部与托管段之后三部分, 发现标记成对缺失, 倒置或重复嵌套时立即拒绝修改
    /// </summary>
    /// <param name="lines">原始文件行数组</param>
    /// <param name="beginMarker">起始标记整行文本</param>
    /// <param name="endMarker">结束标记整行文本</param>
    /// <param name="filePath">用于错误提示的文件路径</param>
    /// <returns>三段文本行列表元组</returns>
    internal static (List<string> Before, List<string> Managed, List<string> After) SplitManagedSectionOrThrow(
        string[] lines,
        string beginMarker,
        string endMarker,
        string filePath)
    {
        var beginIndices = new List<int>();
        var endIndices = new List<int>();
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (string.Equals(trimmed, beginMarker, StringComparison.Ordinal))
            {
                beginIndices.Add(i);
            }
            else if (string.Equals(trimmed, endMarker, StringComparison.Ordinal))
            {
                endIndices.Add(i);
            }
        }

        if (beginIndices.Count == 0 && endIndices.Count == 0)
        {
            return ([.. lines], [], []);
        }

        if (beginIndices.Count != 1 || endIndices.Count != 1 || endIndices[0] < beginIndices[0])
        {
            throw new HostBridgeException(
                409,
                "storage_config_markers_corrupted",
                $"系统配置文件 {filePath} 中的 MistyBerry 托管起止标记不唯一或顺序损坏, 已拒绝自动覆写");
        }

        var begin = beginIndices[0];
        var end = endIndices[0];
        var before = lines[..begin].ToList();
        var managed = lines[(begin + 1)..end].ToList();
        var after = lines[(end + 1)..].ToList();
        return (before, managed, after);
    }

    /// <summary>
    /// 校验待写入的 fstab 条目各字段无换行注入, UUID 合法且不指向根分区或核心系统路径
    /// </summary>
    /// <param name="entry">候选 fstab 条目</param>
    private static void ValidateFstabEntryFieldsOrThrow(HostManagedFstabEntry entry)
    {
        ValidateSafeSingleLineTokenOrThrow(entry.FsUuid, "FsUuid");
        ValidateSafeSingleLineTokenOrThrow(entry.FileSystemType, "FileSystemType");
        ValidateSafeSingleLineTokenOrThrow(entry.Options, "Options");

        if (string.IsNullOrWhiteSpace(entry.MountPoint)
            || !entry.MountPoint.StartsWith("/mnt/mistyberry/", StringComparison.Ordinal)
            || entry.MountPoint.Contains('\n', StringComparison.Ordinal)
            || entry.MountPoint.Contains('\r', StringComparison.Ordinal)
            || entry.MountPoint.Contains('\0', StringComparison.Ordinal))
        {
            throw new HostBridgeException(
                422,
                "fstab_mountpoint_restricted",
                $"托管持久化挂载点必须位于 /mnt/mistyberry/ 受控目录下: {entry.MountPoint}");
        }
    }

    /// <summary>
    /// 检查候选托管条目是否与系统原有的非托管 fstab 行存在相同 UUID 或相同挂载点冲突
    /// </summary>
    /// <param name="unmanagedLines">非托管原始行序列</param>
    /// <param name="entry">新增或更新的托管条目</param>
    private static void EnsureNoConflictWithUnmanagedFstabOrThrow(
        IEnumerable<string> unmanagedLines,
        HostManagedFstabEntry entry)
    {
        var targetMp = HostStorageDependencyGraph.NormalizeUnixPath(entry.MountPoint);
        foreach (var raw in unmanagedLines)
        {
            var trimmed = raw.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#'))
            {
                continue;
            }

            var cols = trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (cols.Length < 2)
            {
                continue;
            }

            if (cols[0].StartsWith("UUID=", StringComparison.OrdinalIgnoreCase))
            {
                var existingUuid = cols[0]["UUID=".Length..].Trim('"');
                if (string.Equals(existingUuid, entry.FsUuid, StringComparison.OrdinalIgnoreCase))
                {
                    throw new HostBridgeException(
                        409,
                        "fstab_conflict_unmanaged_uuid",
                        $"文件系统 UUID={entry.FsUuid} 已在 /etc/fstab 非托管条目中定义, 拒绝重复挂载");
                }
            }

            var existingMp = HostStorageDependencyGraph.NormalizeUnixPath(
                HostStorageDependencyGraph.UnescapeMountOctal(cols[1]));
            if (string.Equals(existingMp, targetMp, StringComparison.Ordinal))
            {
                throw new HostBridgeException(
                    409,
                    "fstab_conflict_unmanaged_mountpoint",
                    $"挂载目录 {targetMp} 已在 /etc/fstab 非托管条目中定义, 拒绝覆盖");
            }
        }
    }

    /// <summary>
    /// 验证既有目标配置文件不是符号链接也不是多重硬链接文件
    /// </summary>
    /// <param name="targetPath">目标配置文件路径</param>
    private static void VerifyTargetRegularFileIfPresentOrThrow(string targetPath)
    {
        if (!File.Exists(targetPath) && (!OperatingSystem.IsLinux() || !LinuxBlockDeviceInterop.TryStatxPath(targetPath, followSymlinks: false, out _)))
        {
            return;
        }

        if (OperatingSystem.IsLinux() && LinuxBlockDeviceInterop.TryStatxPath(targetPath, followSymlinks: false, out var statx))
        {
            if (statx.IsSymlink || !statx.IsRegularFile || statx.Nlink > 1)
            {
                throw new HostBridgeException(
                    409,
                    "storage_config_file_unsafe",
                    $"拒绝修改非独立普通系统配置文件 (软链或多重硬链): {targetPath}");
            }
        }
    }

    /// <summary>
    /// 在同目录创建独占临时文件, 刷盘, 执行语法预检, 保存备份快照并原子重命名替换目标配置文件
    /// </summary>
    /// <param name="targetPath">目标系统配置文件路径</param>
    /// <param name="candidateContent">UTF-8 候选全文</param>
    /// <param name="validator">可选语法与可用性校验器</param>
    private static void AtomicWriteWithValidationOrThrow(
        string targetPath,
        string candidateContent,
        Func<string, (bool Valid, string? ErrorMessage)>? validator)
    {
        var fullTarget = Path.GetFullPath(targetPath);
        var parentDir = Path.GetDirectoryName(fullTarget)
                        ?? throw new HostBridgeException(500, "storage_config_invalid_dir", $"无效的配置文件路径 {targetPath}");
        var fileName = Path.GetFileName(fullTarget);
        var tempName = $".{fileName}.mistyberry-{Guid.NewGuid():N}.tmp";
        var tempPath = Path.Combine(parentDir, tempName);
        var backupPath = Path.Combine(parentDir, $".{fileName}.mistyberry.bak");
        var utf8Bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(candidateContent);

        var mode = 0x1a4;
        if (OperatingSystem.IsLinux() && LinuxBlockDeviceInterop.TryStatxPath(fullTarget, followSymlinks: false, out var origStat))
        {
            mode = origStat.Mode & 0x1ff;
        }

        try
        {
            if (OperatingSystem.IsLinux())
            {
                if (!LinuxBlockDeviceInterop.TryOpenNoFollow(
                        parentDir,
                        LinuxBlockDeviceInterop.OpenReadOnly | LinuxBlockDeviceInterop.OpenDirectory,
                        out var dirHandle,
                        out var dirErr) || dirHandle is null)
                {
                    throw new HostBridgeException(500, "storage_config_dir_open_failed", $"无法打开配置目录 {parentDir} (errno={dirErr})");
                }

                using (dirHandle)
                {
                    if (!LinuxBlockDeviceInterop.TryCreateExclusiveInDirectory(
                            dirHandle,
                            tempName,
                            mode,
                            out var tempHandle,
                            out var createErr) || tempHandle is null)
                    {
                        throw new HostBridgeException(500, "storage_config_tmp_failed", $"无法创建配置临时文件 (errno={createErr})");
                    }

                    using (var fs = new FileStream(tempHandle, FileAccess.Write, bufferSize: 4096))
                    {
                        fs.Write(utf8Bytes, 0, utf8Bytes.Length);
                        fs.Flush();
                        if (!LinuxBlockDeviceInterop.TryFsync(fs.SafeFileHandle))
                        {
                            throw new HostBridgeException(500, "storage_config_fsync_failed", "候选配置文件 fsync 失败");
                        }
                    }

                    if (validator is not null)
                    {
                        var (valid, errMsg) = validator(tempPath);
                        if (!valid)
                        {
                            throw new HostBridgeException(
                                422,
                                "fstab_validation_failed",
                                $"候选配置文件预检未通过, 原配置未作任何修改: {errMsg}");
                        }
                    }

                    if (File.Exists(fullTarget))
                    {
                        File.Copy(fullTarget, backupPath, overwrite: true);
                    }

                    if (!LinuxBlockDeviceInterop.TryAtomicRename(tempPath, fullTarget, out var renameErr))
                    {
                        throw new HostBridgeException(500, "storage_config_rename_failed", $"原子替换 {fullTarget} 失败 (errno={renameErr})");
                    }

                    _ = LinuxBlockDeviceInterop.TryFsync(dirHandle);
                }

                return;
            }

            File.WriteAllBytes(tempPath, utf8Bytes);
            if (validator is not null)
            {
                var (valid, errMsg) = validator(tempPath);
                if (!valid)
                {
                    throw new HostBridgeException(422, "fstab_validation_failed", $"候选配置预检未通过: {errMsg}");
                }
            }

            if (File.Exists(fullTarget))
            {
                File.Copy(fullTarget, backupPath, overwrite: true);
            }

            File.Move(tempPath, fullTarget, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    /// <summary>
    /// 默认调用 findmnt --verify --tab-file 对候选 fstab 文件做只读语法校验而不触发任何实际挂载
    /// </summary>
    /// <param name="candidatePath">候选临时文件路径</param>
    /// <returns>是否通过及错误摘要</returns>
    private static (bool Valid, string? ErrorMessage) DefaultValidateCandidateFstab(string candidatePath)
    {
        var findmntPath = File.Exists("/usr/bin/findmnt")
            ? "/usr/bin/findmnt"
            : File.Exists("/bin/findmnt")
                ? "/bin/findmnt"
                : null;
        if (findmntPath is null || !OperatingSystem.IsLinux())
        {
            return (true, null);
        }

        var psi = new ProcessStartInfo(findmntPath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("--verify");
        psi.ArgumentList.Add("--tab-file");
        psi.ArgumentList.Add(candidatePath);
        HostEnvironmentSanitizer.Sanitize(psi, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["LC_ALL"] = "C.UTF-8",
        });

        using var proc = Process.Start(psi);
        if (proc is null)
        {
            return (false, "无法启动 findmnt --verify 校验进程");
        }

        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        if (!proc.WaitForExit(10000))
        {
            try
            {
                proc.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            return (false, "findmnt --verify 预检超时");
        }

        if (proc.ExitCode == 0)
        {
            return (true, null);
        }

        var combined = $"{stderr}\n{stdout}".Trim();
        return (false, string.IsNullOrEmpty(combined) ? $"findmnt 退出码 {proc.ExitCode}" : combined);
    }

    /// <summary>
    /// 从 mdadm.conf 的 ARRAY 行提取 UUID= 令牌
    /// </summary>
    /// <param name="line">配置行</param>
    /// <returns>UUID 文本或 null</returns>
    private static string? TryExtractMdadmUuidToken(string line)
    {
        var trimmed = line.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#'))
        {
            return null;
        }

        foreach (var part in trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith("UUID=", StringComparison.OrdinalIgnoreCase) && part.Length > 5)
            {
                return part["UUID=".Length..].Trim('"');
            }
        }

        return null;
    }

    /// <summary>
    /// 校验配置令牌非空且不包含任何空白或控制字符以杜绝配置列注入
    /// </summary>
    /// <param name="value">待校验值</param>
    /// <param name="fieldName">字段名</param>
    private static void ValidateSafeSingleLineTokenOrThrow(string value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(static c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            throw new HostBridgeException(422, "storage_config_invalid_token", $"存储配置字段 {fieldName} 含有非法空白或控制字符");
        }
    }

    /// <summary>
    /// 转义 fstab 路径中的空白字符为八进制 \040
    /// </summary>
    /// <param name="path">规范路径</param>
    /// <returns>转义后的单列安全字符串</returns>
    private static string EscapeFstabPath(string path) =>
        path.Replace("\\", "\\134", StringComparison.Ordinal)
            .Replace(" ", "\\040", StringComparison.Ordinal)
            .Replace("\t", "\\011", StringComparison.Ordinal);
}
