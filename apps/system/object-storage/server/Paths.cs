using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.Storage.Server;

/// <summary>
/// 统一约束本地和远端的桶内路径
/// </summary>
internal static class Paths
{
    /// <summary>
    /// 拒绝绝对路径及不安全的分量
    /// </summary>
    /// <param name="path">相对路径</param>
    /// <param name="root">是否允许根目录</param>
    /// <returns>安全路径</returns>
    internal static string Check(string? path, bool root = false)
    {
        if (root && string.IsNullOrEmpty(path))
        {
            return "";
        }
        if (string.IsNullOrWhiteSpace(path) || Encoding.UTF8.GetByteCount(path) > 1024 ||
            path.Contains('\\') || path.Contains(':') || path.Any(char.IsControl) ||
            path.Split('/').Any(p => string.IsNullOrWhiteSpace(p) || p is "." or ".." || Encoding.UTF8.GetByteCount(p) > 255))
        {
            throw new StorageError(400, "invalid_path");
        }
        return path;
    }

    /// <summary>
    /// 限制名称为单个分量
    /// </summary>
    /// <param name="name">文件名</param>
    /// <returns>已校验的名称</returns>
    internal static string Leaf(string? name) => Check(name).Contains('/') ? throw new StorageError(400, "invalid_path") : name!;

    /// <summary>
    /// 拼接相对路径
    /// </summary>
    /// <param name="parent">可选父目录</param>
    /// <param name="name">相对名称</param>
    /// <returns>桶内路径</returns>
    internal static string Join(string? parent, string name) => Check(string.IsNullOrEmpty(parent) ? name : parent + "/" + name);

    /// <summary>
    /// 获取当前对象路径的上级目录
    /// </summary>
    /// <param name="path">条目路径</param>
    /// <returns>直接父路径</returns>
    internal static string Parent(string path) => Path.GetDirectoryName(path) ?? "";

    /// <summary>
    /// 拦截符号链接及悬空链接
    /// </summary>
    /// <param name="path">本地路径</param>
    private static void RejectLink(string path)
    {
        if (new FileInfo(path).LinkTarget != null)
        {
            throw new StorageError(403, "path_forbidden");
        }
    }

    /// <summary>
    /// 初始化受控根目录
    /// </summary>
    /// <param name="root">绝对目录</param>
    /// <returns>根目录</returns>
    internal static string DirectoryRoot(string root)
    {
        RejectLink(root);
        Directory.CreateDirectory(root);
        return root;
    }

    /// <summary>
    /// 逐级校验文件系统边界
    /// </summary>
    /// <param name="root">受信根目录</param>
    /// <param name="path">桶内路径</param>
    /// <returns>本地绝对路径</returns>
    internal static string Resolve(string root, string path)
    {
        RejectLink(root);
        foreach (var part in Check(path, true).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            root = Path.Combine(root, part);
            RejectLink(root);
        }
        return root;
    }
}

/// <summary>
/// 以供应商版本和对象标签隔离的远端只读磁盘缓存
/// </summary>
internal sealed class BlobCache
{
    /// <summary>
    /// 约束本地对象缓存的总占用量
    /// </summary>
    private const long Capacity = 128 * 1024 * 1024;

    /// <summary>
    /// 缓存对象上限
    /// </summary>
    private const long Single = 4 * 1024 * 1024;

    /// <summary>
    /// 存放可重复读取的本地对象副本
    /// </summary>
    private readonly DirectoryInfo directory;

    /// <summary>
    /// 直接从本地缓存完成读取的累计次数
    /// </summary>
    private long hits;

    /// <summary>
    /// 本地缓存未能满足读取请求的累计次数
    /// </summary>
    private long misses;

    /// <summary>
    /// 初始化独立缓存目录
    /// </summary>
    /// <param name="root">应用私有目录</param>
    internal BlobCache(string root)
    {
        directory = new DirectoryInfo(Paths.DirectoryRoot(Path.Combine(root, "read-cache")));
    }

    /// <summary>
    /// 统计当前磁盘占用
    /// </summary>
    /// <returns>容量和计数</returns>
    internal CacheStatus Status()
    {
        lock (directory)
        {
            var files = directory.GetFiles("*.blob");
            return new CacheStatus(true, files.Length, files.Sum(f => f.Length), Capacity, Single, hits, misses);
        }
    }

    /// <summary>
    /// 清除缓存对象
    /// </summary>
    /// <returns>释放空间</returns>
    internal Cleared Clear()
    {
        lock (directory)
        {
            var status = Status();
            foreach (var file in directory.GetFiles("*.blob"))
            {
                file.Delete();
            }
            return new Cleared(status.BlobCount, status.BlobBytes);
        }
    }

    /// <summary>
    /// 尝试按对象版本读取缓存, 大对象直接传输
    /// </summary>
    /// <param name="remote">远端客户端</param>
    /// <param name="provider">供应商</param>
    /// <param name="entry">条目</param>
    /// <param name="destination">输出流</param>
    /// <param name="ct">取消信号</param>
    /// <returns>是否命中</returns>
    internal async Task<bool> Read(S3Client remote, Provider provider, Entry entry, Stream destination, CancellationToken ct)
    {
        if (entry.SizeBytes > Single || entry.Version == "0")
        {
            await remote.Read(entry, destination, ct);
            return false;
        }
        var key = $"{provider.Id}:{provider.Version}:{entry.BucketId}:{entry.Path}:{entry.Version}";
        var filename = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + ".blob";
        var path = Paths.Resolve(directory.FullName, filename);
        byte[]? data;
        lock (directory)
        {
            data = File.Exists(path) && new FileInfo(path).Length == entry.SizeBytes ? File.ReadAllBytes(path) : null;
            if (data != null)
            {
                hits++;
            }
            else
            {
                misses++;
            }
        }
        if (data != null)
        {
            await destination.WriteAsync(data, ct);
            return true;
        }
        data = new byte[entry.SizeBytes];
        using (var buffer = new MemoryStream(data))
        {
            await remote.Read(entry, buffer, ct);
            if (buffer.Position != entry.SizeBytes)
            {
                throw new StorageError(409, "version_conflict");
            }
        }
        lock (directory)
        {
            var size = Status().BlobBytes + data.Length;
            foreach (var file in directory.GetFiles("*.blob").OrderBy(f => f.LastWriteTimeUtc))
            {
                if (size <= Capacity)
                {
                    break;
                }
                size -= file.Length;
                file.Delete();
            }
            File.WriteAllBytes(path, data);
        }
        await destination.WriteAsync(data, ct);
        return false;
    }
}
