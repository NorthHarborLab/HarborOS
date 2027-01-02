using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.HostBridge;

/// <summary>
/// 在本机停用应用后核验版本树并复制隔离私库, 不接受链接和设备节点
/// </summary>
public static class PackageSnapshot
{
    /// <summary>
    /// 获取有界目录树摘要, 可同步复制到尚不存在的私有目录
    /// </summary>
    /// <param name="source">内核解析出的版本或应用数据根目录</param>
    /// <param name="copy">私库副本目录, 仅创建新目录</param>
    /// <param name="ct">中断信号</param>
    /// <returns>目录树摘要或表示不存在的标志</returns>
    public static async Task<string> DigestAsync(string source, string? copy, CancellationToken ct)
    {
        var root = Path.GetFullPath(source);
        try
        {
            using var probe = new LinuxFileNode(root);
            if (!probe.Directory)
            {
                throw new UnauthorizedAccessException();
            }
        }
        catch (HostBridgeException ex) when (ex.StatusCode == 404)
        {
            return "-";
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var budget = 2L * 1024 * 1024 * 1024;
        var remaining = 50000;
        await Visit(root, copy, 0);
        return Convert.ToHexStringLower(hash.GetHashAndReset());

        async Task Visit(string item, string? target, int depth)
        {
            ct.ThrowIfCancellationRequested();
            using var node = new LinuxFileNode(item);
            if (--remaining < 0 || depth > 32 || (node.Stat.Mode & 0xe00) != 0 ||
                !node.Directory && (!node.Regular || node.Stat.Links != 1 || (budget -= node.Stat.Size) < 0))
            {
                throw new UnauthorizedAccessException();
            }

            var relative = Path.GetRelativePath(root, item);
            hash.AppendData(Encoding.UTF8.GetBytes(FormattableString.Invariant(
                $"{relative}\0{node.Stat.Mode}:{node.Stat.Uid}:{node.Stat.Gid}\0")));
            if (node.Directory)
            {
                if (target != null && LinuxFileNode.Mkdir(target, 0x1c0) != 0)
                {
                    throw new IOException("无法新建私库快照目录");
                }
                var entries = Directory.EnumerateFileSystemEntries(node.Reference)
                    .Select(Path.GetFileName).Take(remaining + 1).Order(StringComparer.Ordinal).ToArray();
                if (entries.Length > remaining)
                {
                    throw new UnauthorizedAccessException();
                }
                foreach (var name in entries)
                {
                    await Visit(Path.Combine(item, name!), target == null ? null : Path.Combine(target, name!), depth + 1);
                }
            }
            else
            {
                await using var file = File.OpenRead(node.Reference);
                hash.AppendData(await SHA256.HashDataAsync(file, ct));
                if (target != null)
                {
                    file.Position = 0;
                    await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    await file.CopyToAsync(output, ct);
                    output.Flush(true);
                }
            }
            if (target != null && LinuxFileNode.Chmod(target, node.Stat.Mode & 0x1ff) != 0)
            {
                throw new IOException("无法保留快照权限");
            }
        }
    }

    /// <summary>
    /// 对两个已验证的同卷目录执行原子交换, 保留换出的数据
    /// </summary>
    /// <param name="data">活跃私库</param>
    /// <param name="copy">隔离私库</param>
    public static void Exchange(string data, string copy)
    {
        if (LinuxFileNode.Rename(-100, data, -100, copy, 2) != 0)
        {
            throw new IOException("无法原子交换私库");
        }
    }
}
