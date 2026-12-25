using Harbor.HostBridge;
using System.Formats.Tar;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Harbor.HostBridge.HostFileOperationKind;

namespace Harbor.Kernel.Core;

/// <summary>
/// 使用受控文件块处理压缩包
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 使用关闭时自动清理的临时流
    /// </summary>
    /// <returns>处理结果</returns>
    private static FileStream TemporaryStream() => new(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
        new FileStreamOptions { Mode = FileMode.CreateNew, Share = FileShare.None, Access = FileAccess.ReadWrite,
            Options = FileOptions.DeleteOnClose | FileOptions.Asynchronous });

    /// <summary>
    /// 分页遍历目录并排除符号链接
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <param name="prefix">逻辑路径前缀</param>
    /// <param name="sudo">是否申请提权</param>
    /// <returns>处理结果</returns>
    private async IAsyncEnumerable<(HostFileEntryItem Entry, string Name)> ArchiveMembers(string path, string prefix, bool sudo)
    {
        var entry = (await FileOp(new() { Operation = Properties, Path = path, Sudo = sudo })).Properties!.Entry;
        if (entry.EntryKind == "symlink")
        {
            yield break;
        }
        var name = prefix + entry.Name;
        yield return (entry, name);
        if (entry.EntryKind == "directory")
        {
            for (var page = 1; ; page++)
            {
                var list = (await FileOp(new() { Operation = List, Path = path, Page = page, PageSize = 1000, Sudo = sudo, ShowHidden = true })).List!;
                foreach (var item in list.Items)
                {
                    await foreach (var member in ArchiveMembers(item.Path, name + "/", sudo))
                    {
                        yield return member;
                    }
                }
                if (page * 1000 >= list.Total)
                {
                    break;
                }
            }
        }
    }

    /// <summary>
    /// 顺序写入压缩成员并返回条目数
    /// </summary>
    /// <param name="output">输出流</param>
    /// <param name="paths">目标路径列表</param>
    /// <param name="format">压缩格式</param>
    /// <param name="sudo">是否申请提权</param>
    /// <returns>处理结果</returns>
    private async Task<int> PackArchive(Stream output, string[] paths, string format, bool sudo)
    {
        using var gzip = format == "tar.gz" ? new GZipStream(output, CompressionLevel.Fastest, true) : null;
        using var tar = format != "zip" ? new TarWriter(gzip ?? output, leaveOpen: true) : null;
        using var zip = format == "zip" ? new ZipArchive(output, ZipArchiveMode.Create, true) : null;
        var count = 0;
        foreach (var path in paths)
        {
            await foreach (var (entry, name) in ArchiveMembers(path, "", sudo))
            {
                var dir = entry.EntryKind == "directory";
                if (zip != null)
                {
                    var item = zip.CreateEntry(dir ? name + "/" : name, CompressionLevel.Fastest);
                    if (!dir)
                    {
                        using var data = item.Open();
                        await CopyRange(entry.Path, sudo, data, 0, entry.SizeBytes - 1);
                    }
                }
                else
                {
                    var item = new PaxTarEntry(dir ? TarEntryType.Directory : TarEntryType.RegularFile, name);
                    await using var data = TemporaryStream();
                    if (!dir)
                    {
                        await CopyRange(entry.Path, sudo, data, 0, entry.SizeBytes - 1);
                        data.Position = 0;
                        item.DataStream = data;
                    }
                    await tar!.WriteEntryAsync(item, Ct);
                }
                count++;
            }
        }
        return count;
    }

    /// <summary>
    /// 列出或安全提取普通文件和目录
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <param name="format">压缩格式</param>
    /// <param name="target">目标</param>
    /// <param name="policy">同名文件冲突策略</param>
    /// <param name="sudo">是否申请提权</param>
    /// <returns>处理结果</returns>
    private async Task<JsonObject> UnpackArchive(string path, string format, string? target, string? policy, bool sudo)
    {
        await using var source = TemporaryStream();
        var entry = (await FileOp(new() { Operation = Properties, Path = path, Sudo = sudo })).Properties!.Entry;
        await CopyRange(path, sudo, source, 0, entry.SizeBytes - 1);
        source.Position = 0;
        var items = new JsonArray();
        long bytes = 0;
        async Task Member(string name, bool directory, long size, long compressed, Stream? data)
        {
            name = name.TrimEnd('/');
            if (name.StartsWith("./", StringComparison.Ordinal))
            {
                name = name[2..];
            }
            if (directory && name is "." or "")
            {
                return;
            }
            if (items.Count >= 100000 || size < 0 || size > 8589934592L - bytes)
            {
                throw new InvalidDataException();
            }
            bytes += size;
            items.Add((JsonNode)new JsonObject { ["path"] = name, ["kind"] = directory ? "directory" : "file",
                ["sizeBytes"] = size, ["compressedBytes"] = compressed });
            if (target == null)
            {
                return;
            }
            var destination = ChildPath(target, name);
            await EnsureParents(target, destination, sudo);
            if (directory)
            {
                await EnsureDirectory(destination, sudo);
                return;
            }
            if (policy is "skip" or "rename")
            {
                for (var i = 1; ; i++)
                {
                    try
                    {
                        await FileOp(new() { Operation = Properties, Path = destination, Sudo = sudo });
                    }
                    catch (HostBridgeException ex) when (ex.StatusCode == 404)
                    {
                        break;
                    }
                    if (policy == "skip")
                    {
                        return;
                    }
                    destination = ChildPath(target, name + "." + i);
                }
            }
            await CommitFile(destination, data ?? Stream.Null, policy == "overwrite", sudo);
        }
        if (format == "zip")
        {
            using var zip = new ZipArchive(source);
            foreach (var item in zip.Entries)
            {
                await using var input = item.Open();
                await Member(item.FullName, item.Name.Length == 0, item.Length, item.CompressedLength, input);
            }
        }
        else
        {
            using var gzip = format == "tar.gz" ? new GZipStream(source, CompressionMode.Decompress, true) : null;
            using var tar = new TarReader((Stream?)gzip ?? source);
            while (await tar.GetNextEntryAsync(cancellationToken: Ct) is { } item)
            {
                if (item.EntryType is not (TarEntryType.Directory or TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                {
                    throw new InvalidDataException();
                }
                await Member(item.Name, item.EntryType == TarEntryType.Directory, item.Length, item.Length, item.DataStream);
            }
        }
        return new() { ["archivePath"] = path, ["format"] = format, ["items"] = items,
            ["totalEntries"] = items.Count, ["totalUncompressedBytes"] = bytes, ["truncated"] = false };
    }

    /// <summary>
    /// 分派归档任务并保存任务中心可查询的结果
    /// </summary>
    /// <param name="action">路由操作</param>
    /// <param name="body">正文</param>
    /// <param name="path">目标路径</param>
    /// <param name="paths">目标路径列表</param>
    /// <param name="sudo">是否申请提权</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> ArchiveOperation(string action, JsonObject body, string? path, string[]? paths, bool sudo)
    {
        var operation = action.Split('/')[1];
        var target = (body["targetPath"] ?? body["targetDirectory"])?.ToString();
        path ??= body["archivePath"]?.ToString() ?? target ?? throw new JsonException();
        var format = body["format"]?.ToString() ?? (path.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) ? "tar.gz" :
            path.EndsWith(".tar", StringComparison.OrdinalIgnoreCase) ? "tar" : "zip");
        FileSudo(sudo, (paths ?? []).Append(path).Append(target));
        if (format is not ("tar" or "tar.gz" or "zip"))
        {
            return Error();
        }
        if (operation == "entries")
        {
            return Json(await UnpackArchive(path, format, null, null, sudo));
        }
        if (target == null)
        {
            return Error();
        }
        var id = NewId();
        var job = new JsonObject { ["id"] = id, ["operation"] = operation, ["status"] = "running",
            ["targetPath"] = target, ["createdAt"] = DateTimeOffset.UtcNow, ["updatedAt"] = DateTimeOffset.UtcNow };
        var key = (User.Profile.Id, "archives", id);
        Files.Records[key] = job.DeepClone().AsObject();
        try
        {
            int count;
            if (operation == "compress")
            {
                await using var output = TemporaryStream();
                count = await PackArchive(output, paths ?? throw new JsonException(), format, sudo);
                output.Position = 0;
                await CommitFile(target, output, body["overwrite"]?.ToString() == "true", sudo);
            }
            else
            {
                await EnsureDirectory(target, sudo);
                var result = await UnpackArchive(path, format, target, body["conflictPolicy"]?.ToString(), sudo);
                count = result["totalEntries"]!.GetValue<int>();
            }
            job["status"] = "completed";
            job["processedEntries"] = count;
            job["totalEntries"] = count;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or HostBridgeException or JsonException)
        {
            job["status"] = "failed";
            job["error"] = ex is HostBridgeException bridge ? bridge.ErrorCode : "archive_invalid";
        }
        job["updatedAt"] = DateTimeOffset.UtcNow;
        Files.Records[key] = job;
        return Json(job);
    }
}
