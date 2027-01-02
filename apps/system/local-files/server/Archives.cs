using System.Collections.Concurrent;
using System.Formats.Tar;
using System.IO.Compression;
using static MistyBerry.Files.Server.HostLocalFileExecutor;

namespace MistyBerry.Files.Server;

/// <summary>
/// 使用相同的受限文件流实现在线归档和目录下载
/// </summary>
internal sealed partial class FileApi
{
    /// <summary>
    /// 可取消任务的状态快照
    /// </summary>
    /// <param name="Data">对外状态</param>
    /// <param name="Stop">取消源</param>
    private sealed record Job(JsonObject Data, CancellationTokenSource Stop);

    /// <summary>
    /// 账号隔离的后台作业
    /// </summary>
    private static readonly ConcurrentDictionary<(long Account, string Kind, string Id), Job> Jobs = new();

    /// <summary>
    /// 读取或请求取消正在执行的任务
    /// </summary>
    /// <param name="action">请求路由</param>
    /// <param name="kind">任务类别</param>
    /// <returns>任务快照</returns>
    private IResult JobStatus(string action, string kind)
    {
        var job = Jobs.GetValueOrDefault((caller.AccountId, kind, id)) ?? throw Missing();
        if (action.EndsWith("/cancel") && job.Data["status"]?.ToString() == "running")
        {
            job.Stop.Cancel();
        }
        return Json(job.Data);
    }

    /// <summary>
    /// 在后台执行任务, 发布不可变状态供轮询读取
    /// </summary>
    /// <param name="kind">任务类别</param>
    /// <param name="initial">初始状态</param>
    /// <param name="work">作业主体</param>
    /// <returns>任务启动响应</returns>
    private IResult StartJob(string kind, JsonObject initial, Func<JsonObject, CancellationToken, Task> work)
    {
        var cutoff = DateTimeOffset.UtcNow.AddHours(-1);
        foreach (var pair in Jobs)
        {
            if (pair.Value.Data["completedAtUtc"] is { } end && end.GetValue<DateTimeOffset>() < cutoff)
            {
                Jobs.TryRemove(pair.Key, out _);
            }
        }
        var token = Guid.NewGuid().ToString("N");
        var key = (caller.AccountId, kind, token);
        var stop = new CancellationTokenSource();
        initial["id"] = token;
        initial["jobId"] = token;
        initial["status"] = "running";
        Jobs[key] = new(initial, stop);
        _ = Task.Run(async () =>
        {
            var job = initial.DeepClone().AsObject();
            try
            {
                await work(job, stop.Token);
                job["status"] = "completed";
            }
            catch (OperationCanceledException)
            {
                job["status"] = "cancelled";
            }
            catch (Exception ex)
            {
                job["status"] = "failed";
                var error = ex is FileFault fault ? fault.ErrorCode : kind == "archives" ? "archive_invalid" : "transfer_failed";
                job["error"] = error;
                job["errorMessage"] = error;
            }
            job["updatedAt"] = DateTimeOffset.UtcNow;
            job["completedAtUtc"] = DateTimeOffset.UtcNow;
            Jobs[key] = new(job, stop);
        });
        return Json(initial);
    }

    /// <summary>
    /// 遍历安全的普通文件和目录, 排除链接
    /// </summary>
    /// <param name="fs">文件访问边界</param>
    /// <param name="path">起始路径</param>
    /// <param name="prefix">归档内前缀</param>
    /// <param name="ct">取消信号</param>
    /// <returns>成员名和元数据</returns>
    private static IEnumerable<(HostFileEntryItem Entry, string Name)> Members(
        HostLocalFileExecutor fs, string path, string prefix, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var entry = fs.Entry(path);
        if (entry.EntryKind is not ("directory" or "file"))
        {
            yield break;
        }
        var name = prefix + entry.Name;
        ChildPath("/", name);
        yield return (entry, name);
        if (entry.EntryKind == "directory")
        {
            foreach (var child in fs.Children(path))
            {
                foreach (var member in Members(fs, child.Path, name + "/", ct))
                {
                    yield return member;
                }
            }
        }
    }

    /// <summary>
    /// 直接向输出流写入归档, 保留空目录
    /// </summary>
    /// <param name="fs">访问边界</param>
    /// <param name="output">目标流</param>
    /// <param name="paths">选中文件</param>
    /// <param name="format">归档类型</param>
    /// <param name="ct">取消信号</param>
    /// <returns>条目数和解压大小</returns>
    private static async Task<(int Count, long Bytes)> Pack(HostLocalFileExecutor fs, Stream output,
        string[] paths, string format, CancellationToken ct)
    {
        await using var gzip = format == "tar.gz" ? new GZipStream(output, CompressionLevel.Fastest, true) : null;
        await using var tar = format != "zip" ? new TarWriter(gzip ?? output, leaveOpen: true) : null;
        await using var zip = format == "zip" ? new ZipArchive(output, ZipArchiveMode.Create, true) : null;
        var count = 0;
        long bytes = 0;
        foreach (var path in paths)
        {
            foreach (var (entry, name) in Members(fs, path, "", ct))
            {
                var dir = entry.EntryKind == "directory";
                await using var input = dir ? null : fs.OpenRead(entry.Path);
                if (zip != null)
                {
                    var item = zip.CreateEntry(dir ? name + "/" : name, CompressionLevel.Fastest);
                    await using var data = await item.OpenAsync(ct);
                    if (input != null)
                    {
                        await input.CopyToAsync(data, ct);
                    }
                }
                else
                {
                    var item = new PaxTarEntry(dir ? TarEntryType.Directory : TarEntryType.RegularFile, name);
                    if (input != null)
                    {
                        item.DataStream = input;
                    }
                    await tar!.WriteEntryAsync(item, ct);
                }
                count++;
                bytes += entry.SizeBytes;
            }
        }
        return (count, bytes);
    }

    /// <summary>
    /// 在同一归档的所有成员间共享提取限制和统计
    /// </summary>
    /// <param name="fs">文件访问边界</param>
    /// <param name="target">可空提取目录</param>
    /// <param name="policy">冲突处理策略</param>
    /// <param name="ct">取消信号</param>
    private sealed class Extraction(HostLocalFileExecutor fs, string? target, string? policy, CancellationToken ct)
    {
        /// <summary>
        /// 供浏览器显示的成员摘要
        /// </summary>
        internal readonly JsonArray Items = new();

        /// <summary>
        /// 已检查成员数量
        /// </summary>
        internal int Count { get; private set; }

        /// <summary>
        /// 全部成员的未压缩总长度
        /// </summary>
        internal long Bytes { get; private set; }

        /// <summary>
        /// 校验归档内相对路径并安全写入单个成员
        /// </summary>
        /// <param name="name">成员路径</param>
        /// <param name="directory">是否为目录</param>
        /// <param name="size">原始大小</param>
        /// <param name="compressed">压缩大小</param>
        /// <param name="data">可空数据流</param>
        /// <param name="updated">最后修改时间</param>
        /// <returns>提取任务</returns>
        internal async Task Member(string name, bool directory, long size, long compressed, Stream? data, DateTimeOffset updated)
        {
            ct.ThrowIfCancellationRequested();
            name = name.TrimEnd('/');
            while (name.StartsWith("./", StringComparison.Ordinal))
            {
                name = name[2..];
            }
            if (directory && name is "." or "")
            {
                return;
            }
            var destination = ChildPath(target ?? "/", name);
            if (++Count > 100000 || size < 0 || size > 8589934592L - Bytes)
            {
                throw new InvalidDataException();
            }
            Bytes += size;
            if (target == null)
            {
                if (Items.Count < 5000)
                {
                    Items.Add((JsonNode)new JsonObject { ["path"] = name, ["kind"] = directory ? "directory" : "file",
                        ["sizeBytes"] = size, ["compressedBytes"] = compressed, ["updatedAt"] = updated });
                }
                return;
            }
            fs.Check(destination, true);
            EnsureDirectory(fs, directory ? destination : Path.GetDirectoryName(destination)!);
            if (directory)
            {
                return;
            }
            using var previous = Existing(destination);
            if (previous != null && policy == "skip")
            {
                return;
            }
            if (policy == "rename")
            {
                destination = fs.VacantName(destination, false);
            }
            await fs.Commit(destination, data ?? Stream.Null, policy == "overwrite", ct);
        }
    }

    /// <summary>
    /// 校验归档成员, 拒绝越界路径和链接, 按需解压
    /// </summary>
    /// <param name="fs">访问边界</param>
    /// <param name="path">归档路径</param>
    /// <param name="format">归档类型</param>
    /// <param name="target">可空解压目录</param>
    /// <param name="policy">冲突策略</param>
    /// <param name="ct">取消信号</param>
    /// <returns>归档摘要</returns>
    private static async Task<JsonObject> Unpack(HostLocalFileExecutor fs, string path, string format,
        string? target, string? policy, CancellationToken ct)
    {
        await using var source = fs.OpenRead(path);
        var extraction = new Extraction(fs, target, policy, ct);
        if (format == "zip")
        {
            using var zip = new ZipArchive(source, ZipArchiveMode.Read);
            foreach (var item in zip.Entries)
            {
                if (((item.ExternalAttributes >> 16) & 0xf000) is not (0 or 0x4000 or 0x8000))
                {
                    throw new InvalidDataException();
                }
                await using var input = item.Open();
                await extraction.Member(item.FullName, item.Name.Length == 0, item.Length, item.CompressedLength, input, item.LastWriteTime);
            }
        }
        else
        {
            using var gzip = format == "tar.gz" ? new GZipStream(source, CompressionMode.Decompress, true) : null;
            using var tar = new TarReader((Stream?)gzip ?? source);
            while (await tar.GetNextEntryAsync(cancellationToken: ct) is { } item)
            {
                if (item.EntryType is not (TarEntryType.Directory or TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                {
                    throw new InvalidDataException();
                }
                await extraction.Member(item.Name, item.EntryType == TarEntryType.Directory, item.Length, item.Length,
                    item.DataStream, item.ModificationTime);
            }
        }
        return new() { ["archivePath"] = path, ["format"] = format, ["items"] = extraction.Items,
            ["totalEntries"] = extraction.Count, ["totalUncompressedBytes"] = extraction.Bytes,
            ["truncated"] = target == null && extraction.Count > extraction.Items.Count };
    }

    /// <summary>
    /// 列出归档或提交压缩与解压作业
    /// </summary>
    /// <param name="action">路由操作</param>
    /// <param name="ct">取消信号</param>
    /// <returns>归档结果或任务</returns>
    private async Task<IResult> Archive(string action, CancellationToken ct)
    {
        if (action.StartsWith("archives/jobs/"))
        {
            return JobStatus(action, "archives");
        }
        var fs = Executor();
        var op = action.Split('/')[1];
        var path = fs.Check(Value("archivePath") ?? Value("path") ?? Value("targetPath"), op == "compress");
        var format = Value("format") ?? (path.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase) ? "tar.gz"
            : path.EndsWith(".tar", StringComparison.OrdinalIgnoreCase) ? "tar" : "zip");
        if (format is not ("tar" or "tar.gz" or "zip"))
        {
            throw new JsonException();
        }
        if (op == "entries")
        {
            return Json(await Unpack(fs, path, format, null, null, ct));
        }
        var target = op == "compress" ? fs.Check(Require("targetPath"), true) : fs.Check(Require("targetDirectory"), false);
        var paths = Paths().Select(p => fs.Check(p, false)).ToArray();
        if (op == "compress" && (paths.Length == 0 || paths.Contains(target)))
        {
            throw new JsonException();
        }
        var overwrite = Flag("overwrite");
        var policy = Value("conflictPolicy");
        return StartJob("archives", new()
        {
            ["operation"] = op, ["targetPath"] = target, ["processedEntries"] = 0, ["totalEntries"] = 0,
            ["processedBytes"] = 0, ["totalBytes"] = 0, ["error"] = null,
            ["createdAt"] = DateTimeOffset.UtcNow, ["updatedAt"] = DateTimeOffset.UtcNow
        }, async (job, token) =>
        {
            int count;
            long bytes;
            if (op == "compress")
            {
                var temp = Path.Combine(StateDirectory, Path.GetRandomFileName());
                await using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite,
                    FileShare.None, 65536, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
                (count, bytes) = await Pack(fs, output, paths, format, token);
                output.Position = 0;
                await fs.Commit(target, output, overwrite, token);
            }
            else
            {
                EnsureDirectory(fs, target);
                var result = await Unpack(fs, path, format, target, policy, token);
                count = result["totalEntries"]!.GetValue<int>();
                bytes = result["totalUncompressedBytes"]!.GetValue<long>();
            }
            job["processedEntries"] = count;
            job["totalEntries"] = count;
            job["processedBytes"] = bytes;
            job["totalBytes"] = bytes;
        });
    }
}
