using System.Security.Cryptography;

namespace MistyBerry.Files.Server;

/// <summary>
/// 将有界字节变更应用到目录委托和单文件写授权共同指向的版本
/// </summary>
internal sealed partial class HostLocalFileExecutor
{
    /// <summary>
    /// 避免同一文件的两个在途替换交错交换原件
    /// </summary>
    private static readonly SemaphoreSlim Replacements = new(1, 1);

    /// <summary>
    /// 比较固定节点的身份, 不受交换引起的状态变更时间更新影响
    /// </summary>
    /// <param name="left">首次固定的节点</param>
    /// <param name="right">当前路径对应的节点</param>
    /// <returns>是否为相同设备上的同一节点</returns>
    private static bool SameNode(LinuxFileNode left, LinuxFileNode right) =>
        left.Stat.Inode == right.Stat.Inode && left.Stat.DeviceMajor == right.Stat.DeviceMajor &&
        left.Stat.DeviceMinor == right.Stat.DeviceMinor;

    /// <summary>
    /// 校验候选文件所在节点及刷盘后的完整内容
    /// </summary>
    /// <param name="node">固定的普通文件</param>
    /// <param name="digest">预期的内容摘要</param>
    /// <param name="ct">取消信号</param>
    /// <returns>校验任务</returns>
    private static async Task VerifyContentAsync(LinuxFileNode node, string digest, CancellationToken ct)
    {
        if (!node.Regular || node.Stat.Links != 1)
        {
            throw Denied();
        }
        using var stream = File.OpenRead(node.Reference);
        if (Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct)) != digest)
        {
            throw new FileFault(409, "file_changed", "文件内容已改变");
        }
    }

    /// <summary>
    /// 复核当前可见版本与独立写权限, 原子交换并将旧节点保留为同目录的唯一备份
    /// </summary>
    /// <param name="root">已授权的根目录</param>
    /// <param name="key">请求的原文件指纹</param>
    /// <param name="target">内核按单文件授权计算的相对路径</param>
    /// <param name="patch">限定为一个连续区间的字节替换及前后摘要</param>
    /// <param name="account">当前账号编号</param>
    /// <param name="uid">授权的宿主用户</param>
    /// <param name="ct">取消信号</param>
    /// <param name="expires">内核复核的来源和单文件授权的最早到期时间</param>
    /// <returns>新文件的版本信息和备份名</returns>
    internal async Task<JsonObject> ReplaceVersionAsync(string root, string key, string target, JsonObject patch,
        long account, uint uid, CancellationToken ct, long expires)
    {
        if (!OperatingSystem.IsLinux() || _request.Sudo || account <= 0 || key.Length != 64 ||
            expires <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() ||
            patch["offset"]?.GetValue<int>() is not (>= 0 and var offset) ||
            patch["remove"]?.GetValue<int>() is not (>= 0 and <= 65537 and var remove) ||
            patch["insert"]?.GetValue<string>() is not { Length: > 0 and <= 87384 } payload ||
            patch["before"]?.GetValue<string>() is not { Length: 64 } before ||
            patch["after"]?.GetValue<string>() is not { Length: 64 } after || before == after)
        {
            throw Invalid();
        }
        var insert = Convert.FromBase64String(payload);
        await Replacements.WaitAsync(ct);
        try
        {
            root = Check(root, false);
            var row = ResolveVersion(root, key, ct) ?? throw Denied();
            var length = row["size"]!.GetValue<long>();
            if (row["path"]!.ToString() != target || length is <= 0 or > 134217728 || offset > length - remove ||
                insert.Length is 0 or > 65537 || length - remove + insert.Length > 134217728)
            {
                throw Denied();
            }
            var path = Check(Path.Combine(root, target), true);
            var folder = Parent(path);
            using var parent = PinDirectory(folder);
            using var old = new LinuxFileNode(path);
            if (!old.Regular || old.Stat.Links != 1 || old.Stat.Uid != uid || (old.Stat.Mode & 128) == 0 ||
                LinuxFileNode.Access(old.Reference, 6) != 0 || FileIndex.Fingerprint(MetadataRow(target, old.Stat)) != key)
            {
                throw Denied();
            }
            var backup = $"mistyberry-{Guid.NewGuid():N}.bak";
            var backupPath = Child(folder, backup);
            var pinned = Path.Combine(parent.Reference, Path.GetFileName(path));
            var temp = Path.Combine(parent.Reference, backup);
            using var input = File.OpenRead(old.Reference);
            using var output = Create(temp, old);
            var exchanged = false;
            try
            {
                using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[65536];
                for (long position = 0; position < length;)
                {
                    var count = (int)Math.Min(buffer.Length, length - position);
                    await input.ReadExactlyAsync(buffer.AsMemory(0, count), ct);
                    digest.AppendData(buffer, 0, count);
                    var prefix = (int)Math.Clamp(offset - position, 0, count);
                    var suffix = (int)Math.Clamp(offset + remove - position, 0, count);
                    await output.WriteAsync(buffer.AsMemory(0, prefix), ct);
                    if (position <= offset && offset < position + count)
                    {
                        await output.WriteAsync(insert, ct);
                    }
                    await output.WriteAsync(buffer.AsMemory(suffix, count - suffix), ct);
                    position += count;
                }
                if (offset == length)
                {
                    await output.WriteAsync(insert, ct);
                }
                if (Convert.ToHexStringLower(digest.GetHashAndReset()) != before)
                {
                    throw new FileFault(409, "file_changed", "原件已改变");
                }
                File.SetUnixFileMode(output.SafeFileHandle, (UnixFileMode)(old.Stat.Mode & 511));
                output.Flush(true);
                output.Close();
                using var candidate = new LinuxFileNode(backupPath);
                await VerifyContentAsync(candidate, after, ct);
                ActivePrivacyExclusions.Value = FileIndex.LoadPrivacyExclusions(account, _home);
                using var current = PinDirectory(folder);
                if (!SameNode(parent, current) || ResolveVersion(root, key, ct) is null ||
                    expires <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() ||
                    candidate.Stat.Uid != old.Stat.Uid || candidate.Stat.Gid != old.Stat.Gid)
                {
                    throw Denied();
                }
                ct.ThrowIfCancellationRequested();
                if (LinuxFileNode.Rename(-100, temp, -100, pinned, 2) != 0)
                {
                    throw new IOException("当前目录不支持原子交换");
                }
                // 从此刻起即使核验失败也不得把备份当作临时文件删除
                exchanged = true;
                using var displaced = new LinuxFileNode(backupPath);
                using var saved = new LinuxFileNode(path);
                if (!SameNode(saved, candidate) || !SameNode(displaced, old) || saved.Stat.Links != 1 ||
                    displaced.Stat.Links != 1 || displaced.Stat.Size != length ||
                    displaced.Stat.Modified != old.Stat.Modified || displaced.Stat.ModifiedNanos != old.Stat.ModifiedNanos)
                {
                    if (SameNode(saved, candidate))
                    {
                        LinuxFileNode.Rename(-100, temp, -100, pinned, 2);
                    }
                    throw new FileFault(409, "file_changed", "文件在交换时改变，请核对备份");
                }
                var result = MetadataRow(target, saved.Stat);
                var next = FileIndex.Fingerprint(result);
                lock (Locations)
                {
                    if (Locations.TryGetValue(root, out var map))
                    {
                        var updated = new Dictionary<string, string>(map, StringComparer.Ordinal) { [next] = target };
                        updated.Remove(key);
                        Locations[root] = updated;
                    }
                }
                result["key"] = next;
                result["backup"] = backup;
                return result;
            }
            finally
            {
                if (!exchanged)
                {
                    File.Delete(temp);
                }
            }
        }
        finally
        {
            Replacements.Release();
        }
    }
}
