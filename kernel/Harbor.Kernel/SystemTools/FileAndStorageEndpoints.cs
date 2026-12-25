using System.IO.Compression;
using System.Text;
using Harbor.Kernel.Contracts;

namespace Harbor.Kernel.Core;

/// <summary>
/// 承载 Harbor File 受控工作区文件浏览器, 在线文本读写, ZIP 归档与对象存储桶挂载接口
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 在线文本读写与单次 Base64 上传允许的最大字节数 (4 MiB)
    /// </summary>
    private const long MaxInlineFileBytes = 4 * 1024 * 1024;

    /// <summary>
    /// 注册受控文件管理与对象存储桶逻辑挂载路由
    /// </summary>
    /// <param name="routes">API 路由组</param>
    /// <param name="invoke">请求处理器包装委托</param>
    internal static void MapFilesAndStorage(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        routes.MapGet("/system/files/list", invoke(api =>
            api.WithAccess("harbor-file", () => api.ListWorkspaceFiles())));
        routes.MapGet("/system/files/text", invoke(api =>
            api.WithAccess("harbor-file", () => api.ReadWorkspaceText())));
        routes.MapPut("/system/files/text", invoke(api =>
            api.WithAccess("harbor-file", async () => await api.SaveWorkspaceText(await api.Read(KernelJsonContext.Default.SaveFileTextInput)), "files.save-text")));
        routes.MapPost("/system/files/mkdir", invoke(api =>
            api.WithAccess("harbor-file", async () => await api.CreateWorkspaceDirectory(await api.Read(KernelJsonContext.Default.CreateDirectoryInput)), "files.mkdir")));
        routes.MapPost("/system/files/rename", invoke(api =>
            api.WithAccess("harbor-file", async () => await api.RenameWorkspaceEntry(await api.Read(KernelJsonContext.Default.RenameFileInput)), "files.rename")));
        routes.MapPost("/system/files/upload", invoke(api =>
            api.WithAccess("harbor-file", async () => await api.UploadWorkspaceFile(await api.Read(KernelJsonContext.Default.UploadFileBase64Input)), "files.upload")));
        routes.MapGet("/system/files/download", invoke(api =>
            api.WithAccess("harbor-file", () => api.DownloadWorkspaceFile())));
        routes.MapPost("/system/files/zip", invoke(api =>
            api.WithAccess("harbor-file", async () => await api.ZipWorkspaceEntry(await api.Read(KernelJsonContext.Default.ZipOperationInput)), "files.zip")));
        routes.MapPost("/system/files/unzip", invoke(api =>
            api.WithAccess("harbor-file", async () => await api.UnzipWorkspaceArchive(await api.Read(KernelJsonContext.Default.ZipOperationInput)), "files.unzip")));
        routes.MapDelete("/system/files", invoke(api =>
            api.WithAccess("harbor-file", () => api.DeleteWorkspaceEntry(), "files.delete")));

        routes.MapGet("/system/files/buckets", invoke(api =>
            api.WithAccess("harbor-file", () => api.ListStorageBuckets())));
        routes.MapPost("/system/files/buckets", invoke(api =>
            api.WithAccess("harbor-file", async () => await api.SaveStorageBucket(await api.Read(KernelJsonContext.Default.StorageBucketInput)), "storage.bucket.created")));
        routes.MapPut("/system/files/buckets/{id}", invoke(api =>
            api.WithAccess("harbor-file", async () => await api.SaveStorageBucket(await api.Read(KernelJsonContext.Default.StorageBucketInput)), "storage.bucket.updated")));
        routes.MapDelete("/system/files/buckets/{id}", invoke(api =>
            api.WithAccess("harbor-file", () => api.DeleteRecord(api.Ops, "DELETE FROM storage_buckets WHERE id=$id"), "storage.bucket.deleted")));
    }

    /// <summary>
    /// 校验并将相对路径解析为受控工作区内的安全绝对路径, 拦截目录穿越与符号链接逃逸
    /// </summary>
    /// <param name="relativePath">调用方传入的相对路径</param>
    /// <param name="allowRoot">是否允许直接指向工作区根目录</param>
    /// <param name="fullPath">解析成功后的绝对路径</param>
    /// <param name="normalizedRelative">规范化后的正斜杠相对路径</param>
    /// <returns>路径安全且未跨越符号链接边界时返回真</returns>
    private bool TryResolveWorkspacePath(
        string? relativePath,
        bool allowRoot,
        out string fullPath,
        out string normalizedRelative)
    {
        fullPath = string.Empty;
        normalizedRelative = string.Empty;
        var root = Path.GetFullPath(options.WorkspaceDirectory);
        Directory.CreateDirectory(root);
        var rootPrefix = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;

        var raw = (relativePath ?? string.Empty).Replace('\\', '/').Trim().Trim('/');
        if (raw.Length == 0)
        {
            if (!allowRoot)
            {
                return false;
            }

            fullPath = root;
            return true;
        }

        var parts = raw.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var current = root;
        foreach (var part in parts)
        {
            if (part is "." or ".." || part.IndexOfAny(['\0', ':']) >= 0)
            {
                return false;
            }

            current = Path.Combine(current, part);
            var candidate = Path.GetFullPath(current);
            if (!candidate.StartsWith(rootPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            if (File.Exists(candidate) && new FileInfo(candidate).LinkTarget is not null)
            {
                return false;
            }

            if (Directory.Exists(candidate) && new DirectoryInfo(candidate).LinkTarget is not null)
            {
                return false;
            }
        }

        fullPath = Path.GetFullPath(current);
        normalizedRelative = string.Join('/', parts);
        return true;
    }

    /// <summary>
    /// 将本地文件系统节点映射为前端传输 DTO
    /// </summary>
    /// <param name="root">工作区根目录</param>
    /// <param name="entryPath">目标文件或目录绝对路径</param>
    /// <returns>文件条目 DTO</returns>
    private static FileEntryDto MapWorkspaceEntry(string root, string entryPath)
    {
        var rel = Path.GetRelativePath(root, entryPath).Replace('\\', '/');
        if (Directory.Exists(entryPath))
        {
            var dir = new DirectoryInfo(entryPath);
            return new FileEntryDto(
                dir.Name,
                rel,
                IsDirectory: true,
                SizeBytes: 0,
                ModifiedAtMs: new DateTimeOffset(dir.LastWriteTimeUtc, TimeSpan.Zero).ToUnixTimeMilliseconds(),
                Extension: string.Empty);
        }

        var file = new FileInfo(entryPath);
        return new FileEntryDto(
            file.Name,
            rel,
            IsDirectory: false,
            SizeBytes: file.Length,
            ModifiedAtMs: new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero).ToUnixTimeMilliseconds(),
            Extension: file.Extension.ToLowerInvariant());
    }

    /// <summary>
    /// 列出受控工作区指定目录的子目录与文件
    /// </summary>
    /// <returns>目录内容响应</returns>
    private Task<IResult> ListWorkspaceFiles()
    {
        var queryPath = context.Request.Query["path"].ToString();
        if (!TryResolveWorkspacePath(queryPath, allowRoot: true, out var targetDir, out var normalized))
        {
            return Task.FromResult(Error(403, "path_forbidden"));
        }

        if (!Directory.Exists(targetDir))
        {
            return Task.FromResult(Error(404, "not_found"));
        }

        var root = Path.GetFullPath(options.WorkspaceDirectory);
        var entries = new List<FileEntryDto>();
        foreach (var dir in Directory.EnumerateDirectories(targetDir))
        {
            if (new DirectoryInfo(dir).LinkTarget is null)
            {
                entries.Add(MapWorkspaceEntry(root, dir));
            }
        }

        foreach (var file in Directory.EnumerateFiles(targetDir))
        {
            if (new FileInfo(file).LinkTarget is null)
            {
                entries.Add(MapWorkspaceEntry(root, file));
            }
        }

        var sorted = entries
            .OrderByDescending(e => e.IsDirectory)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return Task.FromResult(Results.Json(
            new FileListResponse(normalized, root, sorted),
            KernelJsonContext.Default.FileListResponse));
    }

    /// <summary>
    /// 读取受控工作区内文本文件内容
    /// </summary>
    /// <returns>UTF-8 文本响应</returns>
    private async Task<IResult> ReadWorkspaceText()
    {
        var queryPath = context.Request.Query["path"].ToString();
        if (!TryResolveWorkspacePath(queryPath, allowRoot: false, out var filePath, out var normalized))
        {
            return Error(403, "path_forbidden");
        }

        if (!File.Exists(filePath))
        {
            return Error(404, "not_found");
        }

        var info = new FileInfo(filePath);
        if (info.Length > MaxInlineFileBytes)
        {
            return Error(413, "file_too_large");
        }

        var text = await File.ReadAllTextAsync(filePath, Encoding.UTF8, Ct);
        var modified = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero).ToUnixTimeMilliseconds();
        return Results.Json(
            new FileTextDto(normalized, text, info.Length, modified),
            KernelJsonContext.Default.FileTextDto);
    }

    /// <summary>
    /// 保存受控工作区内 UTF-8 文本文件
    /// </summary>
    /// <param name="input">文本保存请求</param>
    /// <returns>保存后的文件条目 DTO</returns>
    private async Task<IResult> SaveWorkspaceText(SaveFileTextInput input)
    {
        if (input.Content is null || !TryResolveWorkspacePath(input.RelativePath, allowRoot: false, out var filePath, out var normalized))
        {
            return Error(403, "path_forbidden");
        }

        var bytes = Encoding.UTF8.GetBytes(input.Content);
        if (bytes.LongLength > MaxInlineFileBytes)
        {
            return Error(413, "file_too_large");
        }

        AuditTarget = normalized;
        var parent = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        await File.WriteAllBytesAsync(filePath, bytes, Ct);
        var root = Path.GetFullPath(options.WorkspaceDirectory);
        return Results.Json(MapWorkspaceEntry(root, filePath), KernelJsonContext.Default.FileEntryDto);
    }

    /// <summary>
    /// 在受控工作区创建目录
    /// </summary>
    /// <param name="input">新建目录请求</param>
    /// <returns>新建目录条目 DTO</returns>
    private Task<IResult> CreateWorkspaceDirectory(CreateDirectoryInput input)
    {
        if (!TryResolveWorkspacePath(input.RelativePath, allowRoot: false, out var dirPath, out var normalized))
        {
            return Task.FromResult(Error(403, "path_forbidden"));
        }

        AuditTarget = normalized;
        Directory.CreateDirectory(dirPath);
        var root = Path.GetFullPath(options.WorkspaceDirectory);
        return Task.FromResult(Results.Json(
            MapWorkspaceEntry(root, dirPath),
            KernelJsonContext.Default.FileEntryDto,
            statusCode: StatusCodes.Status201Created));
    }

    /// <summary>
    /// 在同一父目录内重命名文件或目录
    /// </summary>
    /// <param name="input">重命名请求</param>
    /// <returns>重命名后的条目 DTO</returns>
    private Task<IResult> RenameWorkspaceEntry(RenameFileInput input)
    {
        if (string.IsNullOrWhiteSpace(input.TargetName) ||
            input.TargetName.IndexOfAny(['/', '\\', ':', '\0']) >= 0 ||
            input.TargetName is "." or "..")
        {
            return Task.FromResult(Error());
        }

        if (!TryResolveWorkspacePath(input.SourcePath, allowRoot: false, out var sourceFull, out var sourceRel))
        {
            return Task.FromResult(Error(403, "path_forbidden"));
        }

        var parentDir = Path.GetDirectoryName(sourceFull);
        if (string.IsNullOrEmpty(parentDir))
        {
            return Task.FromResult(Error(403, "path_forbidden"));
        }

        var destFull = Path.Combine(parentDir, input.TargetName.Trim());
        if (File.Exists(destFull) || Directory.Exists(destFull))
        {
            return Task.FromResult(Error(409, "duplicate_key"));
        }

        AuditTarget = sourceRel;
        if (Directory.Exists(sourceFull))
        {
            Directory.Move(sourceFull, destFull);
        }
        else if (File.Exists(sourceFull))
        {
            File.Move(sourceFull, destFull);
        }
        else
        {
            return Task.FromResult(Error(404, "not_found"));
        }

        var root = Path.GetFullPath(options.WorkspaceDirectory);
        return Task.FromResult(Results.Json(MapWorkspaceEntry(root, destFull), KernelJsonContext.Default.FileEntryDto));
    }

    /// <summary>
    /// 接收 Base64 编码上传文件并写入受控工作区目录
    /// </summary>
    /// <param name="input">上传请求</param>
    /// <returns>已保存文件条目 DTO</returns>
    private async Task<IResult> UploadWorkspaceFile(UploadFileBase64Input input)
    {
        if (string.IsNullOrWhiteSpace(input.FileName) ||
            input.FileName.IndexOfAny(['/', '\\', ':', '\0']) >= 0 ||
            input.FileName is "." or "..")
        {
            return Error();
        }

        var combinedRel = string.IsNullOrWhiteSpace(input.DirectoryPath)
            ? input.FileName.Trim()
            : $"{input.DirectoryPath.Trim('/')}/{input.FileName.Trim()}";
        if (!TryResolveWorkspacePath(combinedRel, allowRoot: false, out var destFull, out var normalized))
        {
            return Error(403, "path_forbidden");
        }

        byte[] rawBytes;
        try
        {
            rawBytes = Convert.FromBase64String(input.ContentBase64 ?? string.Empty);
        }
        catch (FormatException)
        {
            return Error();
        }

        if (rawBytes.LongLength > MaxInlineFileBytes)
        {
            return Error(413, "file_too_large");
        }

        AuditTarget = normalized;
        var parent = Path.GetDirectoryName(destFull);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        if (ProtectedDatabase(destFull))
        {
            return Error(403, "path_forbidden");
        }
        await File.WriteAllBytesAsync(destFull, rawBytes, Ct);
        var root = Path.GetFullPath(options.WorkspaceDirectory);
        return Results.Json(
            MapWorkspaceEntry(root, destFull),
            KernelJsonContext.Default.FileEntryDto,
            statusCode: StatusCodes.Status201Created);
    }

    /// <summary>
    /// 下载受控工作区中的单个文件
    /// </summary>
    /// <returns>二进制文件流响应</returns>
    private Task<IResult> DownloadWorkspaceFile()
    {
        var queryPath = context.Request.Query["path"].ToString();
        if (!TryResolveWorkspacePath(queryPath, allowRoot: false, out var filePath, out _))
        {
            return Task.FromResult(Error(403, "path_forbidden"));
        }

        if (!File.Exists(filePath))
        {
            return Task.FromResult(Error(404, "not_found"));
        }

        var fileName = Path.GetFileName(filePath);
        return Task.FromResult(Results.File(filePath, "application/octet-stream", fileName));
    }

    /// <summary>
    /// 将受控工作区中的文件或目录打包为 ZIP 归档
    /// </summary>
    /// <param name="input">打包参数</param>
    /// <returns>生成的归档文件条目 DTO</returns>
    private Task<IResult> ZipWorkspaceEntry(ZipOperationInput input)
    {
        if (!TryResolveWorkspacePath(input.SourcePath, allowRoot: false, out var sourceFull, out var sourceRel) ||
            !TryResolveWorkspacePath(input.TargetPath, allowRoot: false, out var targetFull, out _))
        {
            return Task.FromResult(Error(403, "path_forbidden"));
        }

        if (!targetFull.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            targetFull += ".zip";
        }

        if (File.Exists(targetFull))
        {
            File.Delete(targetFull);
        }

        var parent = Path.GetDirectoryName(targetFull);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        AuditTarget = sourceRel;
        if (Directory.Exists(sourceFull))
        {
            ZipFile.CreateFromDirectory(sourceFull, targetFull, CompressionLevel.Fastest, includeBaseDirectory: false);
        }
        else if (File.Exists(sourceFull))
        {
            using (var archive = ZipFile.Open(targetFull, ZipArchiveMode.Create))
            {
                archive.CreateEntryFromFile(sourceFull, Path.GetFileName(sourceFull), CompressionLevel.Fastest);
            }
        }
        else
        {
            return Task.FromResult(Error(404, "not_found"));
        }

        var root = Path.GetFullPath(options.WorkspaceDirectory);
        return Task.FromResult(Results.Json(
            MapWorkspaceEntry(root, targetFull),
            KernelJsonContext.Default.FileEntryDto,
            statusCode: StatusCodes.Status201Created));
    }

    /// <summary>
    /// 安全解压受控工作区内的 ZIP 归档并严格拦截 ZipSlip 路径越界
    /// </summary>
    /// <param name="input">解压参数</param>
    /// <returns>目标解压目录的最新列表响应</returns>
    private Task<IResult> UnzipWorkspaceArchive(ZipOperationInput input)
    {
        if (!TryResolveWorkspacePath(input.SourcePath, allowRoot: false, out var archiveFull, out var archiveRel) ||
            !TryResolveWorkspacePath(input.TargetPath, allowRoot: true, out var destDirFull, out var destRel))
        {
            return Task.FromResult(Error(403, "path_forbidden"));
        }

        if (!File.Exists(archiveFull))
        {
            return Task.FromResult(Error(404, "not_found"));
        }

        Directory.CreateDirectory(destDirFull);
        var destPrefix = destDirFull.EndsWith(Path.DirectorySeparatorChar)
            ? destDirFull
            : destDirFull + Path.DirectorySeparatorChar;

        AuditTarget = archiveRel;
        try
        {
            using (var archive = ZipFile.OpenRead(archiveFull))
            {
                foreach (var entry in archive.Entries)
                {
                    var cleanEntry = entry.FullName.Replace('\\', '/').TrimStart('/');
                    if (string.IsNullOrEmpty(cleanEntry))
                    {
                        continue;
                    }

                    var targetEntryPath = Path.GetFullPath(Path.Combine(destDirFull, cleanEntry));
                    if (!targetEntryPath.StartsWith(destPrefix, StringComparison.Ordinal))
                    {
                        return Task.FromResult(Error(403, "path_forbidden"));
                    }

                    if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                    {
                        Directory.CreateDirectory(targetEntryPath);
                    }
                    else
                    {
                        var entryDir = Path.GetDirectoryName(targetEntryPath);
                        if (!string.IsNullOrEmpty(entryDir))
                        {
                            Directory.CreateDirectory(entryDir);
                        }

                        entry.ExtractToFile(targetEntryPath, overwrite: true);
                    }
                }
            }
        }
        catch (InvalidDataException)
        {
            return Task.FromResult(Error());
        }

        var root = Path.GetFullPath(options.WorkspaceDirectory);
        var items = Directory.EnumerateFileSystemEntries(destDirFull)
            .Select(p => MapWorkspaceEntry(root, p))
            .OrderByDescending(e => e.IsDirectory)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return Task.FromResult(Results.Json(
            new FileListResponse(destRel, root, items),
            KernelJsonContext.Default.FileListResponse));
    }

    /// <summary>
    /// 删除受控工作区中的指定文件或目录
    /// </summary>
    /// <returns>无内容状态响应</returns>
    private Task<IResult> DeleteWorkspaceEntry()
    {
        var queryPath = context.Request.Query["path"].ToString();
        if (!TryResolveWorkspacePath(queryPath, allowRoot: false, out var targetFull, out var normalized))
        {
            return Task.FromResult(Error(403, "path_forbidden"));
        }

        AuditTarget = normalized;
        if (Directory.Exists(targetFull))
        {
            Directory.Delete(targetFull, recursive: true);
            return Task.FromResult(Results.NoContent());
        }

        if (File.Exists(targetFull))
        {
            File.Delete(targetFull);
            return Task.FromResult(Results.NoContent());
        }

        return Task.FromResult(Error(404, "not_found"));
    }

    /// <summary>
    /// 列出已配置的对象存储桶逻辑挂载记录
    /// </summary>
    /// <returns>对象存储桶列表响应</returns>
    private async Task<IResult> ListStorageBuckets()
    {
        var items = await Ops.QueryListAsync("""
            SELECT id,name,provider,endpoint,bucket_name,region,access_key_id,secret_key_ref,prefix,enabled,updated_at_ms
            FROM storage_buckets ORDER BY updated_at_ms DESC, id DESC
            """,
            r => new StorageBucketDto(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.GetString(5),
                r.GetString(6),
                r.GetNullableString(7),
                r.GetString(8),
                r.GetBoolean(9),
                r.GetInt64(10)),
            cancellationToken: Ct);
        return Results.Json(new StorageBucketList(items.ToArray()), KernelJsonContext.Default.StorageBucketList);
    }

    /// <summary>
    /// 新增或编辑对象存储桶逻辑挂载配置
    /// </summary>
    /// <param name="input">挂载表单数据</param>
    /// <returns>持久化后的存储桶 DTO</returns>
    private Task<IResult> SaveStorageBucket(StorageBucketInput input) =>
        Ops.ExecuteInWriteTransactionAsync<IResult>(async (tx, _) =>
        {
            var isCreate = HttpMethods.IsPost(context.Request.Method);
            if (input.Provider == "local")
            {
                input = input with { Endpoint = "local://~/.harbor/oss", AccessKeyId = "local", Region = "local" };
            }
            if (string.IsNullOrWhiteSpace(input.Name) ||
                input.Provider is not ("s3" or "r2" or "minio" or "oss" or "local") ||
                (input.Provider != "local" && !WebUrl(input.Endpoint)) ||
                string.IsNullOrWhiteSpace(input.BucketName) ||
                string.IsNullOrWhiteSpace(input.AccessKeyId))
            {
                return Error();
            }

            var id = AuditTarget = isCreate ? NewId() : TargetId;
            if (!isCreate && string.IsNullOrEmpty(id))
            {
                return Error(404, "not_found");
            }

            var now = Now;
            var region = string.IsNullOrWhiteSpace(input.Region) ? "auto" : input.Region.Trim();
            var prefix = (input.Prefix ?? string.Empty).Trim().Trim('/');
            var secretRef = string.IsNullOrWhiteSpace(input.SecretKeyRef) ? null : input.SecretKeyRef.Trim();

            var affected = await tx.ExecuteAsync(
                isCreate
                    ? """
                      INSERT INTO storage_buckets(
                          id,name,provider,endpoint,bucket_name,region,access_key_id,secret_key_ref,prefix,enabled,created_at_ms,updated_at_ms)
                      VALUES($id,$name,$provider,$endpoint,$bucket,$region,$ak,$secret,$prefix,$enabled,$now,$now)
                      """
                    : """
                      UPDATE storage_buckets
                      SET name=$name,provider=$provider,endpoint=$endpoint,bucket_name=$bucket,region=$region,
                          access_key_id=$ak,secret_key_ref=$secret,prefix=$prefix,enabled=$enabled,updated_at_ms=$now
                      WHERE id=$id
                      """,
                p =>
                {
                    p.AddWithValue("$id", id);
                    p.AddWithValue("$name", input.Name.Trim());
                    p.AddWithValue("$provider", input.Provider);
                    p.AddWithValue("$endpoint", input.Endpoint.Trim());
                    p.AddWithValue("$bucket", input.BucketName.Trim());
                    p.AddWithValue("$region", region);
                    p.AddWithValue("$ak", input.AccessKeyId.Trim());
                    p.AddWithValue("$secret", (object?)secretRef ?? DBNull.Value);
                    p.AddWithValue("$prefix", prefix);
                    p.AddWithValue("$enabled", input.Enabled ? 1 : 0);
                    p.AddWithValue("$now", now);
                },
                Ct);

            if (!isCreate && affected == 0)
            {
                return Error(404, "not_found");
            }

            var dto = new StorageBucketDto(
                id,
                input.Name.Trim(),
                input.Provider,
                input.Endpoint.Trim(),
                input.BucketName.Trim(),
                region,
                input.AccessKeyId.Trim(),
                secretRef,
                prefix,
                input.Enabled,
                now);
            return Results.Json(
                dto,
                KernelJsonContext.Default.StorageBucketDto,
                statusCode: isCreate ? StatusCodes.Status201Created : StatusCodes.Status200OK);
        }, Ct);
}
