using Harbor.HostBridge;
using Harbor.Kernel.Contracts;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Harbor.HostBridge.HostFileOperationKind;

namespace Harbor.Kernel.Core;

/// <summary>
/// 处理本机文件分片和短期下载授权
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 将安全相对路径拼接到目标目录
    /// </summary>
    /// <param name="root">根目录</param>
    /// <param name="relative">相对文件路径</param>
    /// <returns>处理结果</returns>
    private static string ChildPath(string root, string relative)
    {
        if (!Path.IsPathFullyQualified(root) || relative.Split('/').Any(part => part is "" or "." or ".." || part.IndexOfAny(['\\', '\0']) >= 0))
        {
            throw new JsonException();
        }
        return Path.Combine(root, relative);
    }

    /// <summary>
    /// 使用受限执行器创建上传路径中的子目录
    /// </summary>
    /// <param name="root">根目录</param>
    /// <param name="path">目标路径</param>
    /// <param name="sudo">是否申请提权</param>
    /// <returns>异步任务</returns>
    private async Task EnsureParents(string root, string path, bool sudo)
    {
        var current = root;
        foreach (var part in Path.GetRelativePath(root, path).Split('/').SkipLast(1))
        {
            current = ChildPath(current, part);
            await EnsureDirectory(current, sudo);
        }
    }

    /// <summary>
    /// 在目标所在目录中创建隔离的暂存文件并在完成后移动
    /// </summary>
    /// <param name="target">目标</param>
    /// <param name="input">待写入的数据流</param>
    /// <param name="overwrite">是否覆盖同名文件</param>
    /// <param name="sudo">是否申请提权</param>
    /// <returns>异步任务</returns>
    private async Task CommitFile(string target, Stream input, bool overwrite, bool sudo)
    {
        if (ProtectedDatabase(target))
        {
            throw new HostBridgeException(403, "path_forbidden", "数据库文件受保护");
        }
        var parent = Path.GetDirectoryName(target)!;
        var slot = ChildPath(parent, ".harbor-upload-" + Guid.NewGuid().ToString("N"));
        var temp = ChildPath(slot, Path.GetFileName(target));
        await FileOp(new() { Operation = CreateDirectory, Path = parent, Name = Path.GetFileName(slot), Sudo = sudo });
        try
        {
            var buffer = new byte[1024 * 1024];
            long offset = 0;
            do
            {
                var count = await input.ReadAsync(buffer, Ct);
                if (count == 0 && offset > 0)
                {
                    break;
                }
                await FileOp(new() { Operation = WriteRange, Path = temp, Sudo = sudo, Data = buffer[..count], RangeOffset = offset });
                offset += count;
                if (count == 0)
                {
                    break;
                }
            } while (true);
            await FileOp(new() { Operation = Move, Path = temp, Sudo = sudo, TargetDirectory = parent,
                ConflictPolicy = overwrite ? "overwrite" : "fail" });
        }
        finally
        {
            await FileOp(new() { Operation = Delete, Path = slot, Sudo = sudo });
        }
    }

    /// <summary>
    /// 管理分片上传及原子提交
    /// </summary>
    /// <param name="action">路由操作</param>
    /// <param name="body">正文</param>
    /// <param name="sudo">是否申请提权</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> UploadSession(string action, JsonObject body, bool sudo)
    {
        var id = action == "uploads" ? NewId() : TargetId;
        var key = (User.Profile.Id, "upload", id);
        var directory = Path.Combine(options.DataDirectory, "uploads");
        var temp = Path.Combine(directory, id);
        if (action == "uploads")
        {
            var root = body["directoryPath"]?.ToString() ?? AccountHome;
            var target = ChildPath(root, body["relativePath"]?.ToString() ?? body["fileName"]?.ToString() ?? "");
            var length = body["totalBytes"]?.GetValue<long>() ?? -1;
            var chunk = Math.Clamp(body["chunkSizeBytes"]?.GetValue<int>() ?? 1048576, 1, 4194304);
            var count = length >= 1 ? (length - 1) / chunk + 1 : 0;
            if (length < 0 || count > 1000000)
            {
                return Error();
            }
            FileSudo(sudo, [target]);
            await EnsureParents(root, target, sudo);
            Directory.CreateDirectory(directory);
            using var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write);
            var state = new JsonObject { ["sessionId"] = id, ["targetPath"] = target, ["totalBytes"] = length,
                ["chunkSizeBytes"] = chunk, ["totalParts"] = (int)count, ["uploadedParts"] = new JsonArray(),
                ["expiresAt"] = DateTimeOffset.UtcNow.AddHours(12), ["overwrite"] = body["overwrite"]?.ToString() == "true", ["sudo"] = sudo };
            Files.Records[key] = state;
            Files.UploadLocks[id] = new(1, 1);
            return Json(state);
        }
        if (!Files.UploadLocks.TryGetValue(id, out var gate))
        {
            return Error(404, "not_found");
        }
        await gate.WaitAsync(Ct);
        try
        {
            if (!Files.Records.TryGetValue(key, out var previous))
            {
                return Error(404, "not_found");
            }
            var state = previous.DeepClone().AsObject();
            if (HttpMethods.IsGet(context.Request.Method))
            {
                return Json(state);
            }
            var abort = HttpMethods.IsDelete(context.Request.Method);
            var target = state["targetPath"]!.ToString();
            var parts = state["uploadedParts"]!.AsArray();
            var length = state["totalBytes"]!.GetValue<long>();
            var count = state["totalParts"]!.GetValue<int>();
            if (!abort && state["expiresAt"]!.GetValue<DateTimeOffset>() < DateTimeOffset.UtcNow)
            {
                return Error(410, "not_found");
            }
            if (HttpMethods.IsPut(context.Request.Method))
            {
                if (!int.TryParse(context.Request.RouteValues["partNumber"]?.ToString(), out var number) || number < 1 || number > count)
                {
                    return Error();
                }
                var chunk = state["chunkSizeBytes"]!.GetValue<int>();
                var offset = (number - 1L) * chunk;
                var bytes = new byte[Math.Min(chunk, length - offset)];
                await context.Request.Body.ReadExactlyAsync(bytes, Ct);
                if (await context.Request.Body.ReadAsync(new byte[1], Ct) != 0)
                {
                    return Error();
                }
                await using var file = new FileStream(temp, FileMode.Open, FileAccess.Write);
                file.Position = offset;
                await file.WriteAsync(bytes, Ct);
                if (!parts.Any(p => p!.GetValue<int>() == number))
                {
                    parts.Add((JsonNode)number);
                }
                state["partNumber"] = number;
                Files.Records[key] = state;
                return Json(state);
            }
            if (!abort)
            {
                if (parts.Count != count)
                {
                    return Error(409, "upload_incomplete");
                }
                await using var file = File.OpenRead(temp);
                await CommitFile(target, file, state["overwrite"]!.GetValue<bool>(), state["sudo"]!.GetValue<bool>());
            }
            File.Delete(temp);
            Files.Records.TryRemove(key, out _);
            Files.UploadLocks.TryRemove(id, out _);
            return abort ? Json(new() { ["aborted"] = true }) : Json(new() { ["targetPath"] = target, ["sizeBytes"] = length });
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// 创建可用于多次范围请求的账号绑定票据
    /// </summary>
    /// <param name="action">路由操作</param>
    /// <param name="paths">目标路径列表</param>
    /// <param name="sudo">是否申请提权</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> FileTicket(string action, string[] paths, bool sudo)
    {
        foreach (var pair in Files.Records.Where(pair => pair.Key.Kind is "media" or "download" &&
            pair.Value["expires"]!.GetValue<long>() <= Now))
        {
            Files.Records.TryRemove(pair.Key, out _);
        }
        var media = action == "media-tickets";
        if (paths.Length == 0 || media && paths.Length != 1)
        {
            return Error();
        }
        FileSudo(sudo, paths);
        var entry = (await FileOp(new() { Operation = Properties, Path = paths[0], Sudo = sudo })).Properties!.Entry;
        var archive = paths.Length > 1 || entry.EntryKind == "directory";
        var kind = entry.ContentType.Split('/')[0];
        if (media && kind is not ("image" or "audio" or "video"))
        {
            return Error();
        }
        var ticket = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var expires = DateTimeOffset.UtcNow.AddMinutes(15);
        var type = media ? "media" : "download";
        Files.Records[(User.Profile.Id, type, ticket)] = new() { ["paths"] = JsonSerializer.SerializeToNode(paths, KernelJsonContext.Default.StringArray),
            ["archive"] = archive, ["sudo"] = sudo, ["expires"] = expires.ToUnixTimeMilliseconds() };
        return Json(new() { ["ticket"] = ticket, [media ? "url" : "downloadUrl"] = $"/api/storage/local-files/{type}/{ticket}",
            ["name"] = entry.Name, ["fileName"] = archive ? "files.zip" : entry.Name, ["mediaKind"] = kind,
            ["contentType"] = entry.ContentType, ["sizeBytes"] = entry.SizeBytes, ["isArchiveStream"] = archive, ["expiresAt"] = expires });
    }

    /// <summary>
    /// 校验票据并以有限大小的块流式发送
    /// </summary>
    /// <param name="media">是否以内联媒体形式返回</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> TicketStream(bool media)
    {
        var key = (User.Profile.Id, media ? "media" : "download", context.Request.RouteValues["ticket"]!.ToString()!);
        if (!Files.Records.TryGetValue(key, out var ticket) || ticket["expires"]!.GetValue<long>() <= Now)
        {
            return Error(404, "not_found");
        }
        var paths = ticket["paths"]!.Deserialize(KernelJsonContext.Default.StringArray)!;
        var sudo = ticket["sudo"]!.GetValue<bool>();
        if (ticket["archive"]!.GetValue<bool>())
        {
            var archive = TemporaryStream();
            try
            {
                await PackArchive(archive, paths, "zip", sudo);
                archive.Position = 0;
                return Results.Stream(archive, "application/zip", "files.zip", enableRangeProcessing: true);
            }
            catch
            {
                await archive.DisposeAsync();
                throw;
            }
        }
        return await StreamFile(paths[0], sudo, media);
    }

    /// <summary>
    /// 解析单段字节范围并保持下载文件名安全
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <param name="sudo">是否申请提权</param>
    /// <param name="media">是否以内联媒体形式返回</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> StreamFile(string path, bool sudo, bool media)
    {
        var first = (await FileOp(new() { Operation = ReadRange, Path = path, Sudo = sudo, RangeMaxBytes = 1 })).Range!;
        var length = first.TotalBytes;
        var start = 0L;
        var end = length - 1;
        var response = context.Response;
        response.Headers.AcceptRanges = "bytes";
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers.ContentSecurityPolicy = "sandbox";
        if (context.Request.Headers.Range.Count > 0)
        {
            Microsoft.Net.Http.Headers.RangeHeaderValue.TryParse(context.Request.Headers.Range.ToString(), out var range);
            if (range == null || range.Unit != "bytes" || range.Ranges.Count != 1)
            {
                response.Headers.ContentRange = $"bytes */{length}";
                return Results.StatusCode(416);
            }
            var part = range.Ranges.Single();
            start = part.From ?? Math.Max(0, length - part.To!.Value);
            end = part.From == null ? end : Math.Min(end, part.To ?? end);
            if (start > end)
            {
                response.Headers.ContentRange = $"bytes */{length}";
                return Results.StatusCode(416);
            }
            response.StatusCode = 206;
            response.Headers.ContentRange = $"bytes {start}-{end}/{length}";
        }
        response.ContentLength = end - start + 1;
        if (!media)
        {
            response.Headers.ContentDisposition = "attachment; filename*=UTF-8''" + Uri.EscapeDataString(first.Name);
        }
        return Results.Stream(stream => CopyRange(path, sudo, stream, start, end), first.ContentType);
    }

    /// <summary>
    /// 将经过校验的文件范围复制到目标流
    /// </summary>
    /// <param name="path">目标路径</param>
    /// <param name="sudo">是否申请提权</param>
    /// <param name="stream">目标数据流</param>
    /// <param name="start">起始字节偏移</param>
    /// <param name="end">最后一个字节的偏移</param>
    /// <returns>异步任务</returns>
    private async Task CopyRange(string path, bool sudo, Stream stream, long start, long end)
    {
        while (start <= end)
        {
            var block = (await FileOp(new() { Operation = ReadRange, Path = path, Sudo = sudo,
                RangeOffset = start, RangeMaxBytes = (int)Math.Min(end - start + 1, 1048576) })).Range!;
            if (block.BytesRead == 0)
            {
                throw new EndOfStreamException();
            }
            await stream.WriteAsync(block.Data, Ct);
            start += block.BytesRead;
        }
    }

    /// <summary>
    /// 在受控工作区内为本地对象桶分配独立目录
    /// </summary>
    /// <param name="action">路由操作</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> LocalBucket(string action)
    {
        var bucket = await Ops.QueryScalarStringAsync("""
            SELECT bucket_name FROM storage_buckets WHERE (id=$id OR bucket_name=$id) AND provider='local' AND enabled=1 LIMIT 1
            """, p => p.AddWithValue("$id", context.Request.RouteValues["id"]), Ct);
        if (bucket == null || bucket.Contains('/') || !TryResolveWorkspacePath("buckets/" + bucket, false, out var directory, out _))
        {
            return Error(404, "not_found");
        }
        Directory.CreateDirectory(directory);
        var prefix = "buckets/" + bucket + "/";
        var name = Query("path") ?? Query("key") ?? "";
        if (action == "upload")
        {
            var body = await Read(KernelJsonContext.Default.UploadFileBase64Input);
            return await UploadWorkspaceFile(body with { DirectoryPath = prefix + body.DirectoryPath });
        }
        context.Request.QueryString = QueryString.Create("path", prefix + name);
        return action switch
        {
            "list" => await ListWorkspaceFiles(), "text" => await ReadWorkspaceText(), _ => await DownloadWorkspaceFile()
        };
    }
}
