using System.Security.Cryptography;
using System.Text;
using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 通过显式单文件授权在宿主与沙箱之间交换数据, 不向桌面泄露宿主路径
/// </summary>
internal sealed partial class BrowserSessionManager
{
    /// <summary>
    /// 每个下载检疫区允许列出和导出的最大总字节数, 包括未完成文件
    /// </summary>
    private const long QuarantineLimit = 256L * 1024 * 1024;

    /// <summary>
    /// 单次文件授权传输的字节上限, 与内核写入端点的请求上限一致
    /// </summary>
    private const int TransferLimit = 128 * 1024 * 1024;

    /// <summary>
    /// 生成超出授权传输或检疫存储上限的拒绝响应
    /// </summary>
    /// <returns>不包含文件内容的错误</returns>
    private static BrowserApiException TooLarge() => new(413, "file_limit_exceeded",
        "文件传输或下载检疫区超出限额", "File transfer or download quarantine limit exceeded");

    /// <summary>
    /// 核验在途调用方的单文件授权, 拒绝目录及不可写的导出目标
    /// </summary>
    /// <param name="sdk">绑定本次请求追踪编号的客户端</param>
    /// <param name="token">由文件选择器签发的临时令牌</param>
    /// <param name="write">导出时要求可写</param>
    /// <param name="ct">中断内核查询的信号</param>
    /// <returns>内核核验过的文件元数据</returns>
    private static async Task<MistyBerrySdkFileGrantInfo> RequireFileAsync(
        IMistyBerryKernelSdkClient sdk, string token, bool write, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new BrowserApiException(400, "file_grant_required", "缺少文件授权", "A file grant is required");
        }
        var info = await sdk.GetFileGrantInfoAsync(token, ct);
        if (info.IsDirectory || (write && !info.CanWrite))
        {
            throw new BrowserApiException(403, "invalid_file_grant", "文件授权不符合操作要求",
                "The file grant does not allow this operation");
        }
        return info;
    }

    /// <summary>
    /// 两种文件来源均只接受安全的单段文件名
    /// </summary>
    /// <param name="name">用户选择的原始文件名</param>
    private static void ValidateUploadName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.Contains('/') ||
            name.Contains('\\') || name.Any(char.IsControl) || Encoding.UTF8.GetByteCount(name) > 255)
        {
            throw new BrowserApiException(400, "invalid_file_name", "文件名无效", "Invalid file name");
        }
    }

    /// <summary>
    /// 将单个授权文件独占写入当前会话的上传槽, 同名文件不覆盖
    /// </summary>
    /// <param name="caller">拥有会话与文件授权的用户</param>
    /// <param name="id">目标会话标识</param>
    /// <param name="request">只读文件授权</param>
    /// <param name="ct">取消授权读取与复制的信号</param>
    /// <returns>包含沙箱内路径和实际字节数的回执</returns>
    public Task<BrowserUploadResultDto> UploadAsync(
        MistyBerryCallerIdentity caller, string id, BrowserUploadRequest request, CancellationToken ct) =>
        RunAsync(Find(caller, id), async session =>
        {
            if (session.Proxy.Scout is not null)
            {
                throw ScoutReader.Invalid();
            }
            var sdk = _sdk.WithCallerTrace(caller.TraceId);
            var info = await RequireFileAsync(sdk, request.FileGrantToken, false, ct);
            if (info.SizeBytes is null or < 0 or > TransferLimit)
            {
                throw TooLarge();
            }
            var name = info.Name;
            ValidateUploadName(name);
            var bytes = await sdk.ReadFileGrantBytesAsync(request.FileGrantToken, cancellationToken: ct);
            if (bytes.Length > TransferLimit)
            {
                throw TooLarge();
            }
            using var folder = BridgeFiles.OpenDirectory(session.Bridge, "uploads");
            await using (var output = BridgeFiles.CreateUpload(folder, name))
            {
                await output.WriteAsync(bytes, ct);
            }
            session.Touch();
            return new BrowserUploadResultDto(id, name, "/sandbox/uploads/" + name, bytes.Length, BrowserStore.FormatIso(_store.NowMs()));
        }, ct);

    /// <summary>
    /// 以固定目录句柄枚举下载文件, 跳过链接和临时文件, 编号绑定名称与内容摘要
    /// </summary>
    /// <param name="session">已持有操作锁的会话</param>
    /// <param name="ct">取消枚举与摘要计算的信号</param>
    /// <returns>已完成文件与当前检疫区占用快照</returns>
    private static async Task<BrowserDownloadListDto> ScanDownloadsAsync(Session session, CancellationToken ct)
    {
        using var folder = BridgeFiles.OpenDirectory(session.Bridge, "downloads");
        var items = new List<BrowserDownloadDto>();
        long used = 0;
        foreach (var path in Directory.EnumerateFileSystemEntries($"/proc/self/fd/{folder.DangerousGetHandle()}"))
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path);
            await using var file = BridgeFiles.OpenDownload(folder, name);
            if (file is null)
            {
                continue;
            }
            var size = file.Length;
            if (size > QuarantineLimit - used)
            {
                throw TooLarge();
            }
            used += size;
            if (name.StartsWith('.') || name.EndsWith(".crdownload", StringComparison.OrdinalIgnoreCase) ||
                name.Contains('\\') || name.Any(char.IsControl))
            {
                continue;
            }
            var digest = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, ct));
            if (file.Position != size || file.Length != size)
            {
                continue;
            }
            var key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name + ":" + digest)));
            var mime = Path.GetExtension(name).ToLowerInvariant() switch
            {
                ".pdf" => "application/pdf",
                ".txt" => "text/plain",
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".zip" => "application/zip",
                _ => "application/octet-stream",
            };
            items.Add(new BrowserDownloadDto(key, name, size, mime, null, digest,
                session.Exported.Contains(key) ? "exported" : "quarantined",
                File.GetLastWriteTimeUtc(file.SafeFileHandle).ToString("O")));
        }
        return new BrowserDownloadListDto(items, used, QuarantineLimit);
    }

    /// <summary>
    /// 返回账号所持会话的检疫快照, 不向宿主文件系统自动写入任何下载
    /// </summary>
    /// <param name="caller">当前已认证用户</param>
    /// <param name="id">会话标识</param>
    /// <param name="ct">取消快照读取的信号</param>
    /// <returns>当前可导出的文件列表和空间占用</returns>
    public Task<BrowserDownloadListDto> ListDownloadsAsync(MistyBerryCallerIdentity caller, string id, CancellationToken ct) =>
        RunAsync(Find(caller, id), session => ScanDownloadsAsync(session, ct), ct);

    /// <summary>
    /// 重新校验文件标识与实际写出字节的摘要, 仅在保存授权写入成功后标记已导出
    /// </summary>
    /// <param name="caller">拥有会话和目标文件授权的用户</param>
    /// <param name="id">会话标识</param>
    /// <param name="downloadId">列表返回的检疫文件标识, 不作为路径使用</param>
    /// <param name="request">用户选择的单文件保存授权</param>
    /// <param name="ct">取消文件校验或内核写入的信号</param>
    /// <returns>成功写出的字节数与时间</returns>
    public Task<BrowserDownloadExportResultDto> ExportDownloadAsync(
        MistyBerryCallerIdentity caller, string id, string downloadId, BrowserDownloadExportRequest request, CancellationToken ct) =>
        RunAsync(Find(caller, id), async session =>
        {
            if (session.Proxy.Scout is not null)
            {
                throw ScoutReader.Invalid();
            }
            var item = (await ScanDownloadsAsync(session, ct)).Items.FirstOrDefault(f => f.Id == downloadId)
                ?? throw new BrowserApiException(404, "download_not_found", "检疫文件不存在或已变更",
                    "Download was not found or has changed");
            if (item.SizeBytes > TransferLimit)
            {
                throw TooLarge();
            }
            var sdk = _sdk.WithCallerTrace(caller.TraceId);
            await RequireFileAsync(sdk, request.SaveGrantToken, true, ct);
            using var folder = BridgeFiles.OpenDirectory(session.Bridge, "downloads");
            await using var file = BridgeFiles.OpenDownload(folder, item.FileName);
            var bytes = new byte[item.SizeBytes];
            if (file is null || file.Length != item.SizeBytes ||
                await file.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken: ct) != bytes.Length ||
                file.Length != item.SizeBytes || Convert.ToHexStringLower(SHA256.HashData(bytes)) != item.Sha256)
            {
                throw new BrowserApiException(409, "download_changed", "检疫文件已变更", "Download changed during export");
            }
            await sdk.WriteFileGrantBytesAsync(request.SaveGrantToken, bytes, cancellationToken: ct);
            session.Exported.Add(item.Id);
            session.Touch();
            return new BrowserDownloadExportResultDto(item.Id, item.FileName, bytes.Length, BrowserStore.FormatIso(_store.NowMs()));
        }, ct);
}
