using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static MistyBerry.HostBridge.Disks.DiskExecution;
using Kind = MistyBerry.HostBridge.Disks.HostDiskOperationKind;

namespace MistyBerry.HostBridge.Disks;

/// <summary>
/// 在受控内存预算内管理加密卷和短期头备份
/// </summary>
/// <param name="context">持有设备闭包锁的执行环境</param>
internal sealed class HostLuksExecutor(DiskExecution context)
{
    /// <summary>
    /// 固定加密工具路径
    /// </summary>
    private const string Crypt = "/usr/sbin/cryptsetup";

    /// <summary>
    /// 串行化本进程的口令派生, 跨进程由全局变更锁互斥
    /// </summary>
    private static readonly SemaphoreSlim PbkdfGate = new(1, 1);

    /// <summary>
    /// 计算扣除系统保底后的可用派生内存
    /// </summary>
    /// <param name="procRoot">内核进程目录</param>
    /// <returns>允许使用的最大千字节数</returns>
    private static long Budget(string procRoot)
    {
        var path = Path.Combine(procRoot, "meminfo");
        if (procRoot != "/proc" && !File.Exists(path))
        {
            return 65536;
        }

        var line = File.ReadLines(path).FirstOrDefault(s => s.StartsWith("MemAvailable:", StringComparison.Ordinal));
        var parts = line?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var available = parts is [_, var value, "kB"] ? long.Parse(value, CultureInfo.InvariantCulture) : 0;
        Require(available >= 512 * 1024 + 32768, "luks_pbkdf_memory_exceeded", "系统可用内存不足");
        return Math.Min(262144, available - 512 * 1024);
    }

    /// <summary>
    /// 核对加密卷标识以阻止操作错卷
    /// </summary>
    /// <param name="env">执行环境</param>
    /// <param name="path">已核验的块设备</param>
    /// <param name="expected">预期卷标识</param>
    /// <returns>异步核验任务</returns>
    private static async Task VerifyUuidAsync(DiskExecution env, string path, string? expected)
    {
        var uuid = (await env.CommandAsync(Crypt, ["luksUUID", path])).Trim();
        Require(!string.IsNullOrWhiteSpace(expected) && uuid.Equals(expected, StringComparison.OrdinalIgnoreCase),
            "luks_uuid_mismatch", "加密卷标识不匹配");
    }

    /// <summary>
    /// 仅计入通过摘要实际绑定到加密数据段的有效密钥槽
    /// </summary>
    /// <param name="env">命令通道</param>
    /// <param name="path">加密设备</param>
    /// <param name="budget">内存上限</param>
    /// <returns>可用槽号集合</returns>
    private static async Task<HashSet<int>> ActiveSlotsAsync(DiskExecution env, string path, long budget)
    {
        var json = await env.CommandAsync(Crypt, ["luksDump", "--dump-json-metadata", path]);
        using (var doc = JsonDocument.Parse(json))
        {
            var root = doc.RootElement;
            var bound = new HashSet<string>(StringComparer.Ordinal);
            var segments = root.GetProperty("segments");
            foreach (var digest in root.GetProperty("digests").EnumerateObject())
            {
                if (digest.Value.GetProperty("segments").EnumerateArray().Any(id =>
                    segments.TryGetProperty(id.GetString()!, out var segment)
                    && segment.GetProperty("type").GetString() == "crypt"))
                {
                    foreach (var slot in digest.Value.GetProperty("keyslots").EnumerateArray())
                    {
                        bound.Add(slot.GetString()!);
                    }
                }
            }

            var active = new HashSet<int>();
            foreach (var slot in root.GetProperty("keyslots").EnumerateObject())
            {
                var kdf = slot.Value.GetProperty("kdf");
                if (kdf.TryGetProperty("memory", out var memory))
                {
                    Require(memory.GetInt64() > 0 && memory.GetInt64() <= budget,
                        "luks_pbkdf_memory_exceeded", "密钥槽所需内存超过当前预算");
                }

                if (bound.Contains(slot.Name) && slot.Value.GetProperty("type").GetString() == "luks2")
                {
                    active.Add(int.Parse(slot.Name, CultureInfo.InvariantCulture));
                }
            }

            return active;
        }
    }

    /// <summary>
    /// 通过标准输入传递单个口令并在命令结束时立即擦除
    /// </summary>
    /// <param name="env">执行环境</param>
    /// <param name="args">不含秘密的参数</param>
    /// <param name="secret">原始口令</param>
    /// <returns>异步命令任务</returns>
    private static async Task WithKeyAsync(DiskExecution env, string[] args, string? secret)
    {
        Require(!string.IsNullOrEmpty(secret), "luks_passphrase_required");
        var bytes = new UTF8Encoding(false, true).GetBytes(secret!);
        try
        {
            await env.CommandAsync(Crypt, [.. args, "--key-file", "-"], bytes, "luks_key_rejected");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>
    /// 校验映射归属并在单并发预算内执行密钥变更
    /// </summary>
    /// <param name="env">持锁环境</param>
    /// <param name="request">加密卷操作</param>
    /// <returns>新映射路径或空值</returns>
    internal static async Task<string?> ExecuteAsync(DiskExecution env, HostDiskOperationSubmitRequest request)
    {
        var node = env.Node(request.TargetDevicePath);
        var dev = env.Paths[node.DevicePath];
        var kind = request.Kind;
        var name = request.LuksMapperName ?? "";
        var mapperPath = "/dev/mapper/" + name;
        if (kind is Kind.LuksClose or Kind.LuksOpen)
        {
            Require(Regex.IsMatch(name, @"\Amistyberry_crypt_[a-z0-9_]{1,40}\z"), "luks_invalid_mapper");
            var mapper = env.Graph.FindNode(mapperPath);
            if (kind == Kind.LuksClose)
            {
                Require(mapper is { Kind: "crypt", ComputedSafetyState: HostDiskSafetyState.Available }
                    && mapper.Holders.Count == 0 && mapper.DirectMounts.Count == 0 && mapper.Slaves.SetEquals([node.Name]),
                    "luks_mapper_busy");
                if (request.ExpectedLuksUuid is not null)
                {
                    await VerifyUuidAsync(env, dev, request.ExpectedLuksUuid);
                }

                env.BeforeWrite("luks-close", null);
                await env.CommandAsync(Crypt, ["close", name]);
                return null;
            }

            Require(mapper is null && !File.Exists(mapperPath), "luks_mapper_exists");
        }

        await PbkdfGate.WaitAsync();
        try
        {
            var budget = Budget(env.ProcRoot);
            string[] pbkdf = ["--pbkdf", "argon2id", "--pbkdf-memory", budget.ToString(CultureInfo.InvariantCulture),
                "--pbkdf-parallel", "2", "--iter-time", "1500"];
            var secret = request.LuksPassphrase;
            Require(!string.IsNullOrEmpty(secret), "luks_passphrase_required");
            if (kind == Kind.LuksFormat)
            {
                Require(node.ChildPartitions.Count == 0);
                CheckOverwrite(await env.ProbeAsync(dev), request.AllowOverwriteExistingSignatures);
                env.BeforeWrite("luks-format", null);
                await WithKeyAsync(env, ["luksFormat", "--type", "luks2", "-q", .. pbkdf, dev], secret);
                Require((await ActiveSlotsAsync(env, dev, budget)).Count > 0, "luks_format_unverified");
                return null;
            }

            if (request.ExpectedLuksUuid is not null)
            {
                await VerifyUuidAsync(env, dev, request.ExpectedLuksUuid);
            }

            var slots = await ActiveSlotsAsync(env, dev, budget);
            if (kind == Kind.LuksOpen)
            {
                Require(slots.Count > 0, "luks_last_usable_slot");
                env.BeforeWrite("luks-open", null);
                await WithKeyAsync(env, ["open", "--type", "luks", dev, name], secret);
                return mapperPath;
            }

            if (kind == Kind.LuksAddKeySlot)
            {
                var next = request.LuksNewPassphrase;
                Require(!string.IsNullOrEmpty(next) && next != secret, "luks_new_key_required");
                var dir = PrivateDirectory(env, "luks-keys");
                var oldFile = Path.Combine(dir, Guid.NewGuid().ToString("N"));
                var newFile = Path.Combine(dir, Guid.NewGuid().ToString("N"));
                try
                {
                    WriteKey(oldFile, secret!);
                    WriteKey(newFile, next!);
                    env.BeforeWrite("luks-add-key", null);
                    await env.CommandAsync(Crypt, ["luksAddKey", .. pbkdf, "--key-file", oldFile, "--new-keyfile", newFile, dev]);
                }
                finally
                {
                    try
                    {
                        Destroy(oldFile);
                    }
                    finally
                    {
                        Destroy(newFile);
                    }
                }

                await WithKeyAsync(env, ["open", "--test-passphrase", dev], next);
                return null;
            }

            var target = request.LuksTargetKeySlot ?? -1;
            var survivor = request.LuksVerifiedSurvivorSlot ?? -1;
            Require(kind == Kind.LuksRemoveKeySlot && target != survivor && slots.Count >= 2
                && slots.Contains(target) && slots.Contains(survivor), "luks_last_usable_slot", "必须保留另一有效密钥槽");
            await WithKeyAsync(env, ["open", "--test-passphrase", "--key-slot",
                survivor.ToString(CultureInfo.InvariantCulture), dev], secret);
            env.BeforeWrite("luks-kill-slot", null);
            await env.CommandAsync(Crypt, ["luksKillSlot", "-q", dev, target.ToString(CultureInfo.InvariantCulture)]);
            var remaining = await ActiveSlotsAsync(env, dev, budget);
            Require(remaining.Contains(survivor) && !remaining.Contains(target), "luks_slot_unverified");
            return null;
        }
        finally
        {
            PbkdfGate.Release();
        }
    }

    /// <summary>
    /// 建立仅属主可访问的内存工作区
    /// </summary>
    /// <param name="env">隔离根目录</param>
    /// <param name="name">固定子目录名</param>
    /// <returns>已校验目录路径</returns>
    private static string PrivateDirectory(DiskExecution env, string name)
    {
        var path = Path.Combine(env.RunRoot, name);
        Require(new DirectoryInfo(env.RunRoot).LinkTarget is null && new DirectoryInfo(path).LinkTarget is null);
        HostDiskOperationLock.EnsureSecureDirectory(path);
        if (OperatingSystem.IsLinux() || env.Runner is ProcessHostDiskCommandRunner)
        {
            Require(LinuxBlockDeviceInterop.IsTmpFsPath(path)
                && LinuxBlockDeviceInterop.TryStatxPath(path, false, out var stat)
                && stat.IsDirectory && (stat.Uid == 0 || env.Runner is not ProcessHostDiskCommandRunner)
                && (stat.Mode & 0x3f) == 0, "luks_tmpfs_required");
        }

        return path;
    }

    /// <summary>
    /// 排他创建无换行的一次性密钥文件
    /// </summary>
    /// <param name="path">随机文件名</param>
    /// <param name="secret">原始口令</param>
    private static void WriteKey(string path, string secret)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, BufferSize = 1 };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (var file = new FileStream(path, options))
        {
            var bytes = new UTF8Encoding(false, true).GetBytes(secret);
            try
            {
                file.Write(bytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
    }

    /// <summary>
    /// 限制擦除缓冲大小并在异常时仍移除敏感文件
    /// </summary>
    /// <param name="path">受控普通文件</param>
    private static void Destroy(string path)
    {
        Require(new FileInfo(path).LinkTarget is null);
        if (!File.Exists(path))
        {
            return;
        }

        Require(!OperatingSystem.IsLinux() || LinuxBlockDeviceInterop.TryStatxPath(path, false, out var stat)
            && stat.IsRegularFile && stat.Nlink == 1, "luks_unsafe_file");
        try
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None))
            {
                var zeros = new byte[65536];
                while (stream.Position < stream.Length)
                {
                    stream.Write(zeros, 0, (int)Math.Min(zeros.Length, stream.Length - stream.Position));
                }

                stream.Flush(true);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// 仅销毁受控句柄目录内的头备份
    /// </summary>
    /// <param name="dir">经过句柄校验的目录</param>
    private static void Cleanup(string dir)
    {
        Require(new DirectoryInfo(dir).LinkTarget is null);
        Destroy(Path.Combine(dir, "header.bin"));
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir);
        }
    }

    /// <summary>
    /// 在内存目录生成头文件并分块读取, 到期或读完立即清除
    /// </summary>
    /// <param name="req">会话指令和读取范围</param>
    /// <returns>会话标识及有限数据</returns>
    internal async Task<HostLuksHeaderBackupResult> ExecuteHeaderBackupAsync(HostLuksHeaderBackupRequest req)
    {
        var root = PrivateDirectory(context, "luks-hdr");
        foreach (var candidate in Directory.GetDirectories(root))
        {
            if (Guid.TryParseExact(Path.GetFileName(candidate), "N", out _)
                && Directory.GetLastWriteTimeUtc(candidate) < DateTime.UtcNow.AddMinutes(-5))
            {
                Cleanup(candidate);
            }
        }

        var prepare = req.Action == "prepare";
        var id = prepare ? Guid.NewGuid().ToString("N") : req.BackupHandleId ?? "";
        Require(Guid.TryParseExact(id, "N", out var handle) && id == handle.ToString("N"), "luks_invalid_handle");
        var dir = Path.Combine(root, id);
        var path = Path.Combine(dir, "header.bin");
        Require(new DirectoryInfo(dir).LinkTarget is null && new FileInfo(path).LinkTarget is null);
        if (prepare)
        {
            var dev = context.Paths[req.DevicePath!];
            await VerifyUuidAsync(context, dev, req.ExpectedLuksUuid);
            Require(!Directory.Exists(dir));
            HostDiskOperationLock.EnsureSecureDirectory(dir);
            try
            {
                await context.CommandAsync(Crypt, ["luksHeaderBackup", dev, "--header-backup-file", path]);
                var length = new FileInfo(path).Length;
                Require(length > 0, "luks_header_empty");
                return new(id, length, 0, [], false);
            }
            catch
            {
                Cleanup(dir);
                throw;
            }
        }

        if (req.Action == "cleanup")
        {
            Cleanup(dir);
            return new(id, 0, 0, [], true);
        }

        Require(req.Action == "read-chunk" && req.Offset >= 0 && req.MaxBytes is > 0 and <= 262144
            && File.Exists(path), "luks_invalid_chunk");
        long total;
        byte[] bytes;
        using (var file = File.OpenRead(path))
        {
            total = file.Length;
            Require(req.Offset <= total, "luks_invalid_offset");
            file.Position = req.Offset;
            bytes = new byte[(int)Math.Min(total - req.Offset, req.MaxBytes)];
            await file.ReadExactlyAsync(bytes);
        }

        var eof = bytes.Length == total - req.Offset;
        if (eof)
        {
            Cleanup(dir);
        }

        return new(id, total, req.Offset, bytes, eof);
    }
}
