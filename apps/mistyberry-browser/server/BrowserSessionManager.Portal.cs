using System.Net.Sockets;
using System.Security.Cryptography;
using System.Globalization;
using System.Text.Json;
using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 隔离桌面发出的文件选择或书签变更, 不接受宿主路径及账号
/// </summary>
/// <param name="Kind">事件类别</param>
/// <param name="Id">门户请求随机编号或 Chrome 书签标识</param>
/// <param name="Multiple">网页是否接受多文件</param>
/// <param name="Title">书签标题</param>
/// <param name="Url">书签地址</param>
internal sealed record PortalEvent(string Kind, string Id, bool Multiple = false, string? Title = null, string? Url = null);

/// <summary>
/// 仅向原始文件选择对话框交付已核验的上传文件
/// </summary>
/// <param name="Id">必须与当前待处理请求相同的随机编号</param>
/// <param name="Files">由服务端生成的上传目录相对路径, 空数组表示取消</param>
internal sealed record PortalReply(string Id, string[] Files);

/// <summary>
/// 当前客户端明确选中的文件批次
/// </summary>
/// <param name="Keys">本次请求中已上传的文件编号</param>
internal sealed record PortalSelection(string[] Keys);

/// <summary>
/// 会话内的原生文件选择与书签事件, 个人模式无需调试协议
/// </summary>
internal sealed partial class BrowserSessionManager
{
    /// <summary>
    /// 设备分块传输只持有首次独占创建的文件句柄, 后续分块不再按路径打开文件
    /// </summary>
    /// <param name="Request">本次文件选择请求</param>
    /// <param name="Key">服务端分配的随机文件编号</param>
    /// <param name="Name">已验证的单段文件名</param>
    /// <param name="Total">设备声明的总字节数</param>
    /// <param name="Output">只写的会话内文件句柄</param>
    private sealed record PartialUpload(string Request, string Key, string Name, long Total, FileStream Output);

    /// <summary>
    /// 单会话顺序包通道, 限制每个事件的大小, 不使用主机全局桌面总线
    /// </summary>
    private sealed class Portal : IDisposable
    {
        /// <summary>
        /// 仅连接内核准备的桥接目录下的固定地址
        /// </summary>
        internal Socket Channel { get; } = new(AddressFamily.Unix, SocketType.Seqpacket, ProtocolType.Unspecified);

        /// <summary>
        /// 在会话锁内按选择请求及不透明文件编号核对已暂存内容
        /// </summary>
        internal Dictionary<string, (string Request, string Path)> Staged { get; } = [];

        /// <summary>
        /// 当前会话全部上传的累计字节数
        /// </summary>
        internal long Bytes { get; set; }

        /// <summary>
        /// 断开时释放阻塞的读取任务
        /// </summary>
        public void Dispose()
        {
            Channel.Dispose();
            Pending?.Output.Dispose();
        }

        /// <summary>
        /// 会话锁内最多一个未写完的设备文件
        /// </summary>
        internal PartialUpload? Pending { get; set; }
    }

    /// <summary>
    /// 处理当前桌面的事件, 按连接归属决定写入的账号和会话仓
    /// </summary>
    /// <param name="session">绑定的非探索会话</param>
    /// <param name="portal">当前会话专用连接</param>
    /// <returns>通道结束或会话关闭时完成</returns>
    private async Task WatchPortalAsync(Session session, Portal portal)
    {
        var buffer = new byte[32768];
        try
        {
            while (await portal.Channel.ReceiveAsync(buffer, SocketFlags.None) is > 0 and var size)
            {
                var message = JsonSerializer.Deserialize(buffer.AsSpan(0, size), BrowserJsonContext.Default.PortalEvent);
                if (message?.Id is not { Length: 32 or 36 } id)
                {
                    continue;
                }

                if (message.Kind is "choose" or "closed" && id.Length == 32 && id.All(char.IsAsciiHexDigitLower))
                {
                    var opening = message.Kind == "choose";
                    session.Update(state => opening || state.PickerId == id
                        ? state with { PickerId = opening ? id : null, PickerMultiple = opening && message.Multiple }
                        : state, activity: false);
                }
                else if (message.Kind is "bookmark" or "removed" && Guid.TryParseExact(id, "D", out var guid) &&
                    await _store.SyncChromeBookmarkAsync(session.Profile, session.Collaboration, guid, message))
                {
                    session.Update(state => state with { BookmarkRevision = state.BookmarkRevision + 1 }, activity: false);
                }
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException or IOException or JsonException)
        {
            if (!session.Closed)
            {
                _logger?.LogWarning("桌面文件与书签通道已断开 {ErrorType}", ex.GetType().Name);
            }
        }
        finally
        {
            if (!session.Closed)
            {
                session.Update(state => state with { PickerId = null, PickerMultiple = false }, activity: false);
            }
        }
    }

    /// <summary>
    /// 禁止过期, 取消, 切换会话后的文件交付
    /// </summary>
    /// <param name="session">持有操作锁的当前会话</param>
    /// <param name="request">本次文件选择编号</param>
    /// <returns>仍等待此请求的门户</returns>
    private static Portal RequirePicker(Session session, string request) =>
        session.Portal is { } portal && session.State.PickerId == request && !string.IsNullOrEmpty(request)
            ? portal : throw new BrowserApiException(409, "picker_closed", "文件选择请求已结束", "The file request has ended");

    /// <summary>
    /// 只接受此页面正等待的文件, 设备内容直接流式复制, 系统文件按单文件令牌读取
    /// </summary>
    /// <param name="caller">已验证的前台账号</param>
    /// <param name="id">会话标识</param>
    /// <param name="request">本次选择编号</param>
    /// <param name="grant">来自桌面文件管理器的一次授权</param>
    /// <param name="device">来自用户设备的请求流</param>
    /// <param name="ct">取消传输的信号</param>
    /// <returns>只供本次文件选择使用的暂存回执</returns>
    public Task<BrowserUploadResultDto> StagePickedAsync(MistyBerryCallerIdentity caller, string id, string request,
        BrowserUploadRequest? grant, HttpRequest? device, CancellationToken ct) =>
        RunAsync(Find(caller, id), async session =>
        {
            var portal = RequirePicker(session, request);
            string name;
            long length;
            long total;
            Stream source;
            var limit = Math.Min(TransferLimit, QuarantineLimit - portal.Bytes);
            if (grant is not null)
            {
                var sdk = _sdk.WithCallerTrace(caller.TraceId);
                var info = await RequireFileAsync(sdk, grant.FileGrantToken, false, ct);
                if (info.SizeBytes is not long size || size < 0 || size > limit)
                {
                    throw TooLarge();
                }
                name = info.Name;
                ValidateUploadName(name);
                var bytes = await sdk.ReadFileGrantBytesAsync(grant.FileGrantToken, cancellationToken: ct);
                total = length = bytes.Length;
                source = new MemoryStream(bytes, writable: false);
            }
            else
            {
                name = device!.Query["name"].ToString();
                ValidateUploadName(name);
                length = device.ContentLength ?? -1;
                source = device.Body;
                total = device.Query.ContainsKey("total") ? ParseFileSize(device, "total") : length;
            }

            var offset = device?.Query.ContainsKey("offset") == true ? ParseFileSize(device, "offset") : 0;
            if (length < 0 || length > limit || total > TransferLimit || offset > total ||
                length > total - offset || (length == 0 && total != 0) || portal.Staged.Count >= 256)
            {
                throw TooLarge();
            }
            RequirePicker(session, request);
            if (offset == 0)
            {
                if (total > limit || device?.Query.ContainsKey("key") == true)
                {
                    throw TooLarge();
                }
                portal.Pending?.Output.Dispose();
                portal.Pending = null;
                var key = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
                using var folder = BridgeFiles.OpenDirectory(session.Bridge, "uploads");
                using var sub = BridgeFiles.NewUploadDirectory(folder, key);
                portal.Pending = new PartialUpload(request, key, name, total, BridgeFiles.CreateUpload(sub, name));
            }
            if (portal.Pending is not { } file || file.Request != request || file.Name != name || file.Total != total ||
                file.Output.Position != offset || (offset != 0 && file.Key != device!.Query["key"].ToString()))
            {
                throw new BrowserApiException(409, "upload_conflict", "上传进度不匹配", "Upload offset mismatch");
            }
            var complete = false;
            try
            {
                portal.Bytes += length;
                await source.CopyToAsync(file.Output, ct);
                if (file.Output.Position != offset + length)
                {
                    throw TooLarge();
                }
                RequirePicker(session, request);
                if (offset + length == total)
                {
                    await file.Output.FlushAsync(ct);
                    portal.Staged.Add(file.Key, (request, file.Key + "/" + name));
                }
                complete = true;
                session.Touch();
                return new BrowserUploadResultDto(id, name, file.Key, offset + length, BrowserStore.FormatIso(_store.NowMs()));
            }
            finally
            {
                if (!complete || offset + length == total)
                {
                    portal.Pending = null;
                    await file.Output.DisposeAsync();
                }
            }
        }, ct);

    /// <summary>
    /// 读取客户端声明的十进制非负文件长度或分块位置
    /// </summary>
    /// <param name="request">当前设备请求</param>
    /// <param name="field">查询字段名称</param>
    /// <returns>通过格式校验的字节数</returns>
    private static long ParseFileSize(HttpRequest request, string field) =>
        long.TryParse(request.Query[field].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value : throw TooLarge();

    /// <summary>
    /// 仅允许交付本次请求明确点选的暂存编号, 空数组通知 Chrome 取消
    /// </summary>
    /// <param name="caller">发起选择的桌面用户</param>
    /// <param name="id">会话标识</param>
    /// <param name="request">临时文件选择编号</param>
    /// <param name="selection">此客户端已上传的文件编号</param>
    /// <param name="ct">交付前的取消信号</param>
    /// <returns>清除本次请求后的会话状态</returns>
    public Task<BrowserSessionDto> FinishPickerAsync(MistyBerryCallerIdentity caller, string id, string request,
        PortalSelection selection, CancellationToken ct) =>
        RunAsync(Find(caller, id), async session =>
        {
            var portal = RequirePicker(session, request);
            if (selection.Keys is not { Length: <= 16 } keys || (!session.State.PickerMultiple && keys.Length > 1) ||
                keys.Any(key => key is null || !portal.Staged.TryGetValue(key, out var file) || file.Request != request) ||
                keys.Distinct().Count() != keys.Length)
            {
                throw new BrowserApiException(400, "invalid_selection", "所选文件无效", "Invalid file selection");
            }
            var reply = new PortalReply(request, keys.Select(key => portal.Staged[key].Path).ToArray());
            var bytes = JsonSerializer.SerializeToUtf8Bytes(reply, BrowserJsonContext.Default.PortalReply);
            await portal.Channel.SendAsync(bytes, SocketFlags.None, ct);
            portal.Pending?.Output.Dispose();
            portal.Pending = null;
            portal.Staged.Clear();
            return session.Update(state => state.PickerId == request ? state with { PickerId = null, PickerMultiple = false } : state);
        }, ct);
}
