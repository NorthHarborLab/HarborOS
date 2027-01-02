using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using MistyBerry.Kernel.Contracts;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 提供可暂停和恢复的源归档下载
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 全局最多允许四项归档传输, 即使每项均为最大包也不会超出下载目录配额
    /// </summary>
    private const int DownloadLimit = 4;

    /// <summary>
    /// 同一账号同一应用跨软件源互斥, 不同数据目录分开核算空间
    /// </summary>
    /// <param name="Root">当前内核的下载目录</param>
    /// <param name="Account">当前账号</param>
    /// <param name="App">应用标识</param>
    private sealed record DownloadTarget(string Root, string Account, string App);

    /// <summary>
    /// 文件关闭前保留完整归档所需的预算, 避免其他任务清理其在途分片
    /// </summary>
    /// <param name="Path">当前下载文件的绝对路径</param>
    /// <param name="Size">预留字节数</param>
    private sealed record DownloadReservation(string Path, long Size)
    {
        /// <summary>
        /// 文件关闭和预算释放后唤醒等待者
        /// </summary>
        internal TaskCompletionSource Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>
    /// 只对分配, 回收和释放互斥, 网络等待和文件读写不占用全局锁
    /// </summary>
    private static readonly Dictionary<DownloadTarget, DownloadReservation> ActiveDownloads = [];

    /// <summary>
    /// 同应用争用和总量达到上限时在锁外等待, 排队请求不占用传输名额
    /// </summary>
    /// <param name="target">下载互斥范围</param>
    /// <param name="source">已验证的软件源</param>
    /// <param name="item">选定的归档版本</param>
    /// <returns>调用方应在文件关闭后释放的预留</returns>
    private async Task<DownloadReservation> ReserveDownload(
        DownloadTarget target, PackageSourceDto source, MistyBerryRepositoryPackageItemDto item)
    {
        while (true)
        {
            Task wait;
            lock (ActiveDownloads)
            {
                Ct.ThrowIfCancellationRequested();
                if (ActiveDownloads.TryGetValue(target, out var running))
                {
                    wait = running.Released.Task;
                }
                else if (ActiveDownloads.Count >= DownloadLimit)
                {
                    wait = Task.WhenAny(ActiveDownloads.Values.Select(slot => slot.Released.Task));
                }
                else
                {
                    var slot = new DownloadReservation(DownloadPath(target, source, item), item.SizeBytes);
                    ActiveDownloads.Add(target, slot);
                    return slot;
                }
            }

            await wait.WaitAsync(Ct);
        }
    }

    /// <summary>
    /// 为每个账号和源清理过期或已换版的文件并限制总缓存大小
    /// </summary>
    /// <param name="target">同账号应用的传输范围</param>
    /// <param name="source">本机配置</param>
    /// <param name="item">已选择的版本与摘要</param>
    /// <returns>由内核分配的私有路径</returns>
    private static string DownloadPath(DownloadTarget target, PackageSourceDto source, MistyBerryRepositoryPackageItemDto item)
    {
        var root = Directory.CreateDirectory(target.Root);
        var identity = $"{target.Account}\n{source.Id}\n{target.App}";
        var key = $"{source.Url}\n{source.IndexKeyId}\n{item.PublisherKeyId}\n{item.Version}\n{item.Sha256}";
        var prefix = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity))) + "-";
        var name = prefix + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key))) + ".part";
        var reserved = ActiveDownloads.Where(pair => pair.Key.Root == target.Root).Select(pair => pair.Value).ToArray();
        var budget = 4L * PackageLimit - item.SizeBytes - reserved.Sum(slot => slot.Size);
        var expiry = DateTime.UtcNow.AddDays(-2);
        foreach (var file in root.EnumerateFiles("*.part").OrderByDescending(f => f.LastWriteTimeUtc))
        {
            if (reserved.Any(slot => slot.Path == file.FullName))
            {
                continue;
            }

            if (file.LinkTarget != null || file.LastWriteTimeUtc < expiry)
            {
                file.Delete();
                continue;
            }

            var cost = Math.Max(file.Length, 64 * 1024);
            if (file.Length > PackageLimit ||
                file.Name == name && file.Length > item.SizeBytes ||
                file.Name != name && (file.Name.StartsWith(prefix, StringComparison.Ordinal) || cost > budget))
            {
                file.Delete();
            }
            else if (file.Name != name)
            {
                budget -= cost;
            }
        }

        return Path.Combine(root.FullName, name);
    }

    /// <summary>
    /// 检查响应区间后保存完整分片, 不支持分段的服务器只能返回从头开始的完整归档
    /// </summary>
    /// <param name="url">已经过同源检查的地址</param>
    /// <param name="file">当前归档的独占文件流</param>
    /// <param name="size">索引声明的归档长度</param>
    /// <returns>分片落盘任务</returns>
    private async Task ReadArchiveRange(Uri url, FileStream file, long size)
    {
        var offset = file.Length;
        long skip = 0;
        var end = Math.Min(size, offset + 4 * 1024 * 1024) - 1;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Range = new RangeHeaderValue(offset, end);
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (response.StatusCode == HttpStatusCode.OK)
        {
            // 源若不支持分段, 跳过已落盘前缀, 整包中断时仍能保留上一轮成功的分片。
            skip = offset;
            end = size - 1;
        }
        else if (response.StatusCode != HttpStatusCode.PartialContent ||
            response.Content.Headers.ContentRange is not { Unit: "bytes" } range ||
            range.From != offset || range.To != end || range.Length != size)
        {
            throw new InvalidDataException();
        }

        var length = end - offset + 1;
        if (response.Content.Headers.ContentLength is long declared && declared != length + skip)
        {
            throw new InvalidDataException();
        }

        await using var content = await response.Content.ReadAsStreamAsync(timeout.Token);
        file.Position = offset;
        var buffer = new byte[64 * 1024];
        try
        {
            while (skip > 0)
            {
                var chunk = (int)Math.Min(skip, buffer.Length);
                await content.ReadExactlyAsync(buffer.AsMemory(0, chunk), timeout.Token);
                skip -= chunk;
            }

            while (length > 0)
            {
                var chunk = (int)Math.Min(length, buffer.Length);
                await content.ReadExactlyAsync(buffer.AsMemory(0, chunk), timeout.Token);
                await file.WriteAsync(buffer.AsMemory(0, chunk), timeout.Token);
                length -= chunk;
            }

            if (await content.ReadAsync(buffer.AsMemory(0, 1), timeout.Token) != 0)
            {
                throw new InvalidDataException();
            }

            await file.FlushAsync(timeout.Token);
        }
        catch
        {
            file.SetLength(offset);
            throw;
        }
    }

    /// <summary>
    /// 按需下载一片或直接完成安装所需的所有分片, 完成时复核磁盘内容
    /// </summary>
    /// <param name="source">选定的软件源</param>
    /// <param name="item">已验证的索引条目</param>
    /// <param name="single">是否只处理一次请求</param>
    /// <returns>进度以及安装时使用的归档, 摘要不符时进度为空</returns>
    private async Task<(SourceDownloadDto? Progress, byte[]? Bytes)> DownloadArchive(
        PackageSourceDto source, MistyBerryRepositoryPackageItemDto item, bool single)
    {
        var url = SourceUri(source, item.DownloadUrl ?? Uri.EscapeDataString(item.FileName));
        var root = Path.GetFullPath(Path.Combine(options.DataDirectory, "package-downloads"));
        var target = new DownloadTarget(root, User.Profile.Id, item.AppId);
        var slot = await ReserveDownload(target, source, item);
        try
        {
            await using var file = new FileStream(slot.Path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 65536, true);
            while (file.Length < item.SizeBytes)
            {
                await ReadArchiveRange(url, file, item.SizeBytes);
                if (single && file.Length < item.SizeBytes)
                {
                    return (new SourceDownloadDto(file.Length, item.SizeBytes, false), null);
                }
            }

            file.Position = 0;
            var digest = await SHA256.HashDataAsync(file, Ct);
            if (!string.Equals(Convert.ToHexStringLower(digest), item.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                file.SetLength(0);
                return (null, null);
            }

            byte[]? bytes = null;
            if (!single)
            {
                file.Position = 0;
                bytes = new byte[file.Length];
                await file.ReadExactlyAsync(bytes, Ct);
            }

            return (new SourceDownloadDto(file.Length, item.SizeBytes, true), bytes);
        }
        finally
        {
            lock (ActiveDownloads)
            {
                ActiveDownloads.Remove(target);
            }

            slot.Released.SetResult();
        }
    }
}
