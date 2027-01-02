using MistyBerry.AppSdk;

namespace MistyBerry.Code.Server;

/// <summary>
/// 管理共享工作区登记及通过内核写入的文件
/// </summary>
internal static class WorkspaceFileService
{
    /// <summary>
    /// 内核允许的单次写入字节上限
    /// </summary>
    private const int MaxFileBytes = 8 * 1024 * 1024;

    /// <summary>
    /// 一次递归复制允许的文件和目录总数
    /// </summary>
    private const int MaxEntries = 1000;

    /// <summary>
    /// 一次复制允许的总字节数
    /// </summary>
    private const int MaxCopyBytes = 64 * 1024 * 1024;

    /// <summary>
    /// 禁止作为复制源的宿主机路径
    /// </summary>
    private static readonly string[] ProtectedPaths = ["/proc", "/sys", "/dev", "/etc/shadow", "/root/.ssh"];

    /// <summary>
    /// 仅注销指定共享工作区并保留磁盘内容
    /// </summary>
    /// <param name="sdk">内核客户端</param>
    /// <param name="workspaceIdOrRootPath">工作区标识或根目录</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已注销的工作区信息</returns>
    internal static async Task<CodeDeleteWorkspaceResultDto> DeleteWorkspaceAsync(
        IMistyBerryKernelSdkClient sdk, string workspaceIdOrRootPath, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceIdOrRootPath);
        var root = Path.IsPathFullyQualified(workspaceIdOrRootPath)
            ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspaceIdOrRootPath))
            : null;
        var list = await sdk.ListSharedWorkspacesAsync(ct);
        var ws = list.Items.FirstOrDefault(item => item.Id == workspaceIdOrRootPath ||
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(item.RootPath)) == root)
            ?? throw new ArgumentException("工作区不存在");
        await sdk.DeleteSharedWorkspaceAsync(ws.Id, ct);
        return new(true, ws.Id, ws.RootPath);
    }

    /// <summary>
    /// 校验上传内容及覆盖策略并写入工作区
    /// </summary>
    /// <param name="sdk">内核客户端</param>
    /// <param name="ws">共享工作区</param>
    /// <param name="request">操作请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>上传文件的实际大小和更新时间</returns>
    internal static async Task<CodeUploadFileResultDto> UploadFileAsync(
        IMistyBerryKernelSdkClient sdk, MistyBerrySdkSharedWorkspace ws, CodeUploadFileRequest request, CancellationToken ct)
    {
        var name = request.FileName;
        if (string.IsNullOrWhiteSpace(name) || name == "." || name.Contains("..", StringComparison.Ordinal) ||
            name.IndexOfAny(['/', '\\', '\0']) >= 0)
        {
            throw new ArgumentException("文件名无效");
        }

        var path = Destination(ws, request.RelativeDirectory, name, request.Overwrite);
        var content = request.ContentBase64;
        if (content is null || content.Length > (MaxFileBytes + 2) / 3 * 4)
        {
            throw new ArgumentException("上传内容为空或超过大小限制");
        }

        try
        {
            if (Convert.FromBase64String(content).Length > MaxFileBytes)
            {
                throw new ArgumentException("文件超过大小限制");
            }
        }
        catch (FormatException ex)
        {
            throw new ArgumentException("无效的 Base64 内容", ex);
        }

        var result = await sdk.WriteSharedWorkspaceFileAsync(ws.Id,
            new MistyBerrySdkSharedWorkspaceWriteRequest(path, content, IsBase64: true, CreateParents: true), ct);
        return new(result.RelativePath, result.SizeBytes, DateTimeOffset.FromUnixTimeMilliseconds(result.ModifiedAtMs).ToString("O"));
    }

    /// <summary>
    /// 在写入前检查整个复制计划并保留选中目录的内部结构
    /// </summary>
    /// <param name="sdk">内核客户端</param>
    /// <param name="ws">共享工作区</param>
    /// <param name="request">操作请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>已写入的文件清单</returns>
    internal static async Task<CodeCopyFromHostResultDto> CopyFromHostAsync(
        IMistyBerryKernelSdkClient sdk, MistyBerrySdkSharedWorkspace ws, CodeCopyFromHostRequest request, CancellationToken ct)
    {
        if (!Path.IsPathFullyQualified(request.SourceRootPath) || request.SourceRelativePaths is not { Length: > 0 and <= MaxEntries })
        {
            throw new ArgumentException("源目录或选中路径无效");
        }

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.SourceRootPath));
        CheckSource(root);
        var pending = new Queue<(string Source, string Relative)>();
        var files = new List<(string Source, string Target, int Length)>();
        var directories = new List<string>();
        var targets = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        foreach (var relative in request.SourceRelativePaths)
        {
            var source = ResolveChild(root, relative);
            pending.Enqueue((source, Path.GetFileName(source)));
        }

        while (pending.TryDequeue(out var item))
        {
            ct.ThrowIfCancellationRequested();
            CheckSource(item.Source);
            var isDirectory = Directory.Exists(item.Source);
            var target = Destination(ws, request.TargetDirectory, item.Relative, request.Overwrite, isDirectory);
            if (!targets.Add(target))
            {
                throw new ArgumentException("复制目标重名");
            }

            if (isDirectory)
            {
                directories.Add(target);
                foreach (var child in Directory.EnumerateFileSystemEntries(item.Source))
                {
                    if (pending.Count + targets.Count >= MaxEntries)
                    {
                        throw new ArgumentException("复制条目过多");
                    }

                    var name = Path.GetFileName(child);
                    if (name.Contains('\\'))
                    {
                        throw new ArgumentException("源文件名包含路径分隔符");
                    }

                    pending.Enqueue((child, Path.Combine(item.Relative, name)));
                }

                continue;
            }

            var info = new FileInfo(item.Source);
            if (!info.Exists || info.Length > MaxFileBytes || total + info.Length > MaxCopyBytes)
            {
                throw new ArgumentException("源文件不存在或超过复制大小限制");
            }

            total += info.Length;
            files.Add((item.Source, target, (int)info.Length));
        }

        foreach (var directory in directories)
        {
            if (!Directory.Exists(ResolveChild(ws.RootPath, directory)))
            {
                await sdk.MutateSharedWorkspaceEntryAsync(ws.Id, new MistyBerrySdkSharedWorkspaceEntryRequest("mkdir", directory), ct);
            }
        }

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            CheckSource(file.Source);
            var bytes = new byte[file.Length];
            var info = new FileInfo(file.Source);
            if (!info.Exists || info.Length != file.Length)
            {
                throw new ArgumentException("复制期间源文件大小发生变化");
            }

            if (file.Length > 0)
            {
                using (var stream = info.OpenRead())
                {
                    await stream.ReadExactlyAsync(bytes, ct);
                }
            }

            var target = Destination(ws, null, file.Target, request.Overwrite);
            await sdk.WriteSharedWorkspaceFileAsync(ws.Id, new MistyBerrySdkSharedWorkspaceWriteRequest(
                target, Convert.ToBase64String(bytes), IsBase64: true, CreateParents: true), ct);
        }

        return new(files.Select(file => file.Target).ToArray(), files.Count);
    }

    /// <summary>
    /// 检查目标类型和文件覆盖权限
    /// </summary>
    /// <param name="ws">共享工作区</param>
    /// <param name="directory">目录路径</param>
    /// <param name="relativePath">相对路径</param>
    /// <param name="overwrite">是否允许覆盖</param>
    /// <param name="isDirectory">是否为目录</param>
    /// <returns>工作区相对路径</returns>
    private static string Destination(MistyBerrySdkSharedWorkspace ws, string? directory, string relativePath, bool overwrite, bool isDirectory = false)
    {
        var path = ResolveChild(ws.RootPath, Path.Combine(directory ?? "", relativePath));
        if (File.Exists(path) && (!overwrite || isDirectory) || !isDirectory && Directory.Exists(path))
        {
            throw new ArgumentException("目标已存在或类型不匹配");
        }

        return Path.GetRelativePath(ws.RootPath, path);
    }

    /// <summary>
    /// 规范化子路径并拒绝越界及沿途的符号链接
    /// </summary>
    /// <param name="rootPath">工作区根目录</param>
    /// <param name="relativePath">相对路径</param>
    /// <param name="allowLeafLink">是否允许末级符号链接</param>
    /// <returns>绝对子路径</returns>
    internal static string ResolveChild(string rootPath, string relativePath, bool allowLeafLink = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        // Git 在 Unix 上返回的反斜杠属于文件名, 不能改写成其他文件的路径
        var relative = allowLeafLink && !OperatingSystem.IsWindows() ? relativePath : relativePath.Replace('\\', '/');
        if (Path.IsPathRooted(relative) || relative.Split('/').Contains(".."))
        {
            throw new ArgumentException("路径必须位于根目录内");
        }

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(relative, root));
        if (path == root)
        {
            throw new ArgumentException("路径不能指向根目录");
        }

        CheckLinks(allowLeafLink ? Path.GetDirectoryName(path)! : path);
        return path;
    }

    /// <summary>
    /// 阻止读取受保护的宿主机文件和子目录
    /// </summary>
    /// <param name="path">文件路径</param>
    private static void CheckSource(string path)
    {
        if (ProtectedPaths.Any(prefix => path == prefix || path.StartsWith(prefix + "/", StringComparison.Ordinal)))
        {
            throw new UnauthorizedAccessException("禁止复制受保护路径");
        }

        CheckLinks(path);
    }

    /// <summary>
    /// 从末级逐层检查链接以防止经由父目录越界
    /// </summary>
    /// <param name="path">文件路径</param>
    private static void CheckLinks(string path)
    {
        for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            if (new FileInfo(current).LinkTarget is not null)
            {
                throw new UnauthorizedAccessException("路径包含符号链接");
            }
        }
    }
}
