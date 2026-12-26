using System.Diagnostics;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Win32.SafeHandles;

namespace Harbor.Backup.Server;

/// <summary>
/// 统一浏览和打包时的宿主路径检查与数据库发现
/// </summary>
/// <param name="directory">应用私有根目录</param>
internal sealed partial class Sources(string directory)
{
    /// <summary>
    /// 描述已配置的 PostgreSQL 逻辑备份目标
    /// </summary>
    /// <param name="Name">安全归档名称</param>
    /// <param name="ConnectionUri">不含明文口令或供 pg_dump 使用的连接参数</param>
    /// <param name="Password">可选口令</param>
    internal sealed record PostgresTarget(
        string Name,
        string ConnectionUri,
        string? Password);

    /// <summary>
    /// 根据内核的应用数据布局定位系统数据根目录
    /// </summary>
    private readonly string root = Path.GetFullPath(Environment.GetEnvironmentVariable("HARBOR_DATA_DIR") ??
        (Directory.GetParent(directory) is { Name: "app-data", Parent: { } parent } ? parent.FullName : directory));

    /// <summary>
    /// 工作区的实际目录
    /// </summary>
    internal string Workspace => Environment.GetEnvironmentVariable("HARBOR_WORKSPACE_DIR") ?? Path.Combine(root, "workspace");

    /// <summary>
    /// 判断目标是否处于给定目录中
    /// </summary>
    /// <param name="path">规范化路径</param>
    /// <param name="parent">上级目录</param>
    /// <returns>是否相同或为后代</returns>
    private static bool Under(string path, string parent) =>
        path == parent || path.StartsWith(parent + "/", StringComparison.Ordinal);

    /// <summary>
    /// 拒绝伪文件系统, 私有运行数据和密钥文件
    /// </summary>
    /// <param name="path">规范化路径</param>
    /// <returns>是否可作为普通文件源</returns>
    private bool Allowed(string path)
    {
        if (Under(path, Workspace) && !Under(path, Path.Combine(directory, "archives")))
        {
            return SafeName(path);
        }
        return !Under(path, directory) && !Under(path, Path.Combine(root, "system")) &&
            !Under(path, Path.Combine(root, "app-data")) && !Under(path, Path.Combine(root, "private-apps")) &&
            !Under(path, Path.Combine(root, "run-sockets")) && !Under(path, Path.Combine(root, "backups")) &&
            (path == "/" || path.Split('/')[1] is "home" or "srv" or "mnt" or "media" or "tmp" or "opt" or "data" or "workspace") &&
            SafeName(path);
    }

    /// <summary>
    /// 排除敏感目录和常见凭证
    /// </summary>
    /// <param name="path">绝对路径</param>
    /// <returns>是否允许收录</returns>
    private static bool SafeName(string path) =>
        !path.Split('/').Any(part => part is ".ssh" or ".gnupg" or ".aws" or ".kube" or ".docker" or ".config" or ".secrets") &&
        Path.GetFileName(path) is not ("backup-master.key" or ".env" or ".netrc" or ".npmrc" or ".git-credentials") &&
        Path.GetExtension(path).ToLowerInvariant() is not (".pem" or ".key" or ".pfx" or ".p12" or ".hbk");

    /// <summary>
    /// 校验用户输入及所有上级目录, 禁止链接跳转和父级回退
    /// </summary>
    /// <param name="path">用户选择的路径</param>
    /// <returns>安全绝对路径</returns>
    internal string Resolve(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path.Length > 4096 || path.Split('/').Contains(".."))
        {
            throw new ArgumentException();
        }
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!Allowed(path) || HasLink(path))
        {
            throw new UnauthorizedAccessException();
        }
        return path;
    }

    /// <summary>
    /// 检查整条路径上的符号链接
    /// </summary>
    /// <param name="path">完整路径</param>
    /// <returns>是否包含链接</returns>
    private static bool HasLink(string path)
    {
        for (var current = path; current != null; current = Path.GetDirectoryName(current))
        {
            if (new FileInfo(current).LinkTarget != null)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 读取单层目录并忽略不可访问项
    /// </summary>
    /// <param name="path">已校验目录</param>
    /// <param name="reject">遇到链接是否拒绝任务</param>
    /// <returns>允许的目录成员</returns>
    private IEnumerable<FileSystemInfo> Children(string path, bool reject)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 };
        foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos("*", options))
        {
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                if (reject)
                {
                    throw new ArgumentException();
                }
                continue;
            }
            if (Allowed(entry.FullName))
            {
                yield return entry;
            }
        }
    }

    /// <summary>
    /// 列出指定目录下的安全备份源
    /// </summary>
    /// <param name="path">可选浏览路径</param>
    /// <returns>目录列表</returns>
    internal Listing Browse(string? path)
    {
        var current = Resolve(string.IsNullOrEmpty(path) ? "/" : path);
        var parent = Path.GetDirectoryName(current);
        var entries = Children(current, false).Take(4096)
            .Select(e => new FsEntry(e.Name, e.FullName, e is DirectoryInfo, false,
                e is FileInfo file ? file.Length : 0, e.LastWriteTimeUtc))
            .OrderByDescending(e => e.IsDirectory).ThenBy(e => e.Name, StringComparer.Ordinal).ToArray();
        return new Listing(current, parent != null && Allowed(parent) ? parent : null, entries);
    }

    /// <summary>
    /// 使用非阻塞和不跟随链接标记打开 Linux 文件
    /// </summary>
    /// <param name="path">绝对路径</param>
    /// <param name="flags">只读标志位</param>
    /// <returns>安全文件描述符</returns>
    [LibraryImport("libc", EntryPoint = "open", StringMarshalling = StringMarshalling.Utf8)]
    private static partial SafeFileHandle OpenFile(string path, int flags);

    /// <summary>
    /// 检查打开后的路径和大小, 排除并发替换的链接与特殊文件
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <param name="limit">允许的最大字节数</param>
    /// <returns>允许的文件内容或空引用</returns>
    internal static byte[]? Read(string path, long limit)
    {
        // O_CLOEXEC | O_NOFOLLOW | O_NONBLOCK
        using var handle = OpenFile(path, 0x80000 | 0x20000 | 0x800);
        if (handle.IsInvalid || new FileInfo($"/proc/self/fd/{handle.DangerousGetHandle()}").LinkTarget != path)
        {
            return null;
        }
        using var stream = new FileStream(handle, FileAccess.Read);
        if (!stream.CanSeek || stream.Length > limit)
        {
            return null;
        }
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return data;
    }

    /// <summary>
    /// 安全打开文件并将内容分块流式复制到目标流
    /// </summary>
    /// <param name="path">源文件路径</param>
    /// <param name="destination">目标写入流</param>
    /// <param name="maxBytes">单文件最大字节数</param>
    /// <param name="ct">取消信号</param>
    /// <returns>实际复制字节数, 跳过时返回负一</returns>
    internal static long CopyFileTo(string path, Stream destination, long maxBytes, CancellationToken ct)
    {
        // O_CLOEXEC | O_NOFOLLOW | O_NONBLOCK
        using var handle = OpenFile(path, 0x80000 | 0x20000 | 0x800);
        if (handle.IsInvalid || new FileInfo($"/proc/self/fd/{handle.DangerousGetHandle()}").LinkTarget != path)
        {
            return -1;
        }
        using var stream = new FileStream(handle, FileAccess.Read, 65536);
        if (!stream.CanSeek || stream.Length > maxBytes)
        {
            return -1;
        }

        var buffer = new byte[65536];
        long copied = 0;
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var read = stream.Read(buffer, 0, buffer.Length);
                if (read == 0)
                {
                    break;
                }
                copied += read;
                if (copied > maxBytes)
                {
                    return -1;
                }
                destination.Write(buffer, 0, read);
            }
            return copied;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    /// <summary>
    /// 仅检查文件是否可在不超过剩余预算的前提下流式读取
    /// </summary>
    /// <param name="path">源文件路径</param>
    /// <param name="remaining">剩余字节预算</param>
    /// <returns>文件长度或空值</returns>
    internal static long? ProbeFileLength(string path, long remaining)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.LinkTarget != null)
            {
                return null;
            }
            return info.Length > remaining ? -2 : info.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// 遍历匹配规则的文件, 限制目录深度和访问数量
    /// </summary>
    /// <param name="path">选择的绝对路径</param>
    /// <param name="excludes">排除模式</param>
    /// <param name="reject">遇到链接是否拒绝</param>
    /// <param name="ct">取消信号</param>
    /// <returns>待打包文件路径</returns>
    internal IEnumerable<string> Files(string path, string[] excludes, bool reject, CancellationToken ct)
    {
        var stack = new Stack<(string Path, int Depth)>();
        stack.Push((path, 0));
        var visited = 0;
        while (stack.TryPop(out var current))
        {
            ct.ThrowIfCancellationRequested();
            var full = current.Path;
            if (excludes.Any(pattern => FileSystemName.MatchesSimpleExpression(pattern, Path.GetFileName(full), false) ||
                FileSystemName.MatchesSimpleExpression(pattern, full, false)))
            {
                continue;
            }
            if (!Directory.Exists(full))
            {
                yield return full;
                continue;
            }
            try
            {
                if (HasLink(full) || current.Depth >= 64)
                {
                    continue;
                }
                foreach (var child in Children(full, reject))
                {
                    if (++visited > 100000)
                    {
                        throw new ArgumentException();
                    }
                    stack.Push((child.FullName, current.Depth + 1));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 并发删除或不可访问的子目录无需中断其余文件
            }
        }
    }

    /// <summary>
    /// 只从已知数据库目录发现可读取架构的 SQLite 源
    /// </summary>
    /// <returns>文件名到真实路径的映射</returns>
    internal SortedDictionary<string, string> Databases()
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var system = Path.Combine(root, "system");
        foreach (var folder in new[] { system, directory })
        {
            if (!Directory.Exists(folder) || HasLink(folder))
            {
                continue;
            }
            var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options))
            {
                if (file.Extension is not (".db" or ".sqlite" or ".sqlite3"))
                {
                    continue;
                }
                try
                {
                    if (file.Length < 16)
                    {
                        continue;
                    }
                    using var db = BackupStore.Open(file.FullName, true);
                    using var cmd = db.CreateCommand();
                    cmd.CommandText = "PRAGMA schema_version";
                    if (cmd.ExecuteScalar() != null)
                    {
                        result.TryAdd(file.Name, file.FullName);
                    }
                }
                catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
                {
                    // 忽略不可读数据库
                }
            }
        }
        return result;
    }

    /// <summary>
    /// 从只读连接在线压缩出一致性 SQLite 快照文件至磁盘
    /// </summary>
    /// <param name="path">已发现的数据库</param>
    /// <param name="outputPath">目标快照临时文件</param>
    /// <param name="limit">最大允许大小</param>
    /// <returns>是否成功生成快照</returns>
    internal bool SnapshotToFile(string path, string outputPath, long limit)
    {
        try
        {
            if (new FileInfo(path).Length > limit || HasLink(path))
            {
                return false;
            }
            using var db = BackupStore.Open(path, true);
            using var cmd = db.CreateCommand();
            cmd.CommandText = "VACUUM INTO $output";
            cmd.Parameters.AddWithValue("$output", outputPath);
            cmd.ExecuteNonQuery();
            return File.Exists(outputPath) && new FileInfo(outputPath).Length <= limit;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            File.Delete(outputPath);
            return false;
        }
    }

    /// <summary>
    /// 从只读连接在线压缩出一致性快照, 完成后立即移除临时文件
    /// </summary>
    /// <param name="path">已发现的数据库</param>
    /// <param name="limit">剩余空间上限</param>
    /// <returns>可读快照内容</returns>
    internal byte[]? Snapshot(string path, long limit)
    {
        var temp = Path.Combine(directory, "archives", Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            return SnapshotToFile(path, temp, limit) ? Read(temp, limit) : null;
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>
    /// 解析环境变量中配置的 PostgreSQL 备份目标列表
    /// </summary>
    /// <returns>去重后的目标列表</returns>
    internal static PostgresTarget[] PostgresTargets()
    {
        var raw = Environment.GetEnvironmentVariable("HARBOR_BACKUP_PG_TARGETS")
            ?? Environment.GetEnvironmentVariable("HARBOR_BACKUP_PG_URL");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        var results = new List<PostgresTarget>();
        var parts = raw.Split([';', ',', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var part in parts)
        {
            if (Uri.TryCreate(part, UriKind.Absolute, out var uri) &&
                uri.Scheme is "postgres" or "postgresql")
            {
                string? password = null;
                var builder = new UriBuilder(uri);
                if (!string.IsNullOrEmpty(uri.UserInfo))
                {
                    var colon = uri.UserInfo.IndexOf(':');
                    var user = colon >= 0 ? uri.UserInfo[..colon] : uri.UserInfo;
                    password = colon >= 0 ? Uri.UnescapeDataString(uri.UserInfo[(colon + 1)..]) : null;
                    builder.UserName = Uri.UnescapeDataString(user);
                    builder.Password = "";
                }
                if (!string.IsNullOrEmpty(builder.Query))
                {
                    var cleaned = builder.Query.TrimStart('?')
                        .Split('&', StringSplitOptions.RemoveEmptyEntries)
                        .Where(kv => !kv.StartsWith("password=", StringComparison.OrdinalIgnoreCase))
                        .ToArray();
                    builder.Query = string.Join("&", cleaned);
                }
                var sanitized = builder.Uri.ToString();

                var dbName = uri.AbsolutePath.Trim('/');
                if (string.IsNullOrWhiteSpace(dbName))
                {
                    dbName = "postgres";
                }
                results.Add(new PostgresTarget(SanitizeTargetName(dbName), sanitized, password));
            }
            else if (part.Contains("dbname=", StringComparison.OrdinalIgnoreCase))
            {
                string? password = null;
                var safePairs = new List<string>();
                foreach (var token in part.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (token.StartsWith("password=", StringComparison.OrdinalIgnoreCase))
                    {
                        password = token["password=".Length..];
                    }
                    else
                    {
                        safePairs.Add(token);
                    }
                }
                var sanitizedDsn = string.Join(" ", safePairs);
                var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sanitizedDsn)))[..8];
                results.Add(new PostgresTarget("pg-" + hash, sanitizedDsn, password));
            }
        }
        return results.ToArray();
    }

    /// <summary>
    /// 清理 PostgreSQL 归档条目名称仅保留安全字符
    /// </summary>
    /// <param name="rawName">原始库名</param>
    /// <returns>规范名称</returns>
    private static string SanitizeTargetName(string rawName)
    {
        var sb = new StringBuilder(rawName.Length);
        foreach (var ch in rawName)
        {
            sb.Append(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_');
        }
        return sb.Length == 0 ? "postgres" : sb.ToString();
    }

    /// <summary>
    /// 调用 pg_dump 生成自定义格式一致性 PostgreSQL 逻辑快照 (并发排空管道并通过权限 0600 的 PGPASSFILE 传递凭据)
    /// </summary>
    /// <param name="target">PostgreSQL 备份目标</param>
    /// <param name="outputPath">输出 dump 文件路径</param>
    /// <param name="ct">取消信号</param>
    /// <returns>成功时返回真</returns>
    internal static bool SnapshotPostgresToFile(PostgresTarget target, string outputPath, CancellationToken ct)
    {
        var pgDump = File.Exists("/usr/bin/pg_dump") ? "/usr/bin/pg_dump" : null;
        if (pgDump == null)
        {
            return false;
        }

        var start = new ProcessStartInfo(pgDump)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            ArgumentList = { "--format=custom", "--no-owner", "--file=" + outputPath, target.ConnectionUri }
        };
        string? pgPassFile = null;
        if (!string.IsNullOrEmpty(target.Password))
        {
            pgPassFile = outputPath + ".pgpass";
            var escaped = target.Password.Replace("\\", "\\\\", StringComparison.Ordinal).Replace(":", "\\:", StringComparison.Ordinal);
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None
            };
            if (OperatingSystem.IsLinux())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }
            using (var writer = new StreamWriter(new FileStream(pgPassFile, options), Encoding.UTF8))
            {
                writer.Write($"*:*:*:*:{escaped}\n");
            }
            start.Environment["PGPASSFILE"] = pgPassFile;
        }

        try
        {
            using var process = Process.Start(start);
            if (process == null)
            {
                return false;
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            try
            {
                var stdoutTask = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);
                Task.WhenAll(process.WaitForExitAsync(timeout.Token), stdoutTask, stderrTask).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                process.Kill(true);
                File.Delete(outputPath);
                return false;
            }
            if (process.ExitCode != 0 || !File.Exists(outputPath) || new FileInfo(outputPath).Length == 0)
            {
                File.Delete(outputPath);
                return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            File.Delete(outputPath);
            return false;
        }
        finally
        {
            if (pgPassFile != null && File.Exists(pgPassFile))
            {
                File.Delete(pgPassFile);
            }
        }
    }
}
