using System.Text;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 为已核销的访客委托提供无元数据预览及隔离的单向收件区
/// </summary>
internal static partial class GalleryApi
{
    /// <summary>
    /// 分片拼合和审核另存共用一个槽位, 避免多个大原件同时驻留
    /// </summary>
    private static readonly SemaphoreSlim Originals = new(1, 1);

    /// <summary>
    /// 核销单次用途票据, 不接收用户会话, 任意路径, 自由调用参数或授权头
    /// </summary>
    /// <param name="ctx">受控的后台请求</param>
    /// <param name="store">当前相册私库</param>
    /// <param name="sdk">本机套接字客户端</param>
    /// <returns>经过处理的单帧或不含任何私库信息的收件回执</returns>
    internal static async Task<IResult> ReceiveTransferAsync(HttpContext ctx, PhotoStore store, MistyBerryKernelSdkClient sdk)
    {
        var request = ctx.Request;
        var headers = request.Headers;
        if (!HttpMethods.IsPost(request.Method) || request.QueryString.HasValue ||
            headers.ContainsKey(MistyBerryAppHost.HeaderAccountId) || headers.ContainsKey(MistyBerryAppHost.HeaderTraceId) ||
            headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken) ||
            headers["X-MistyBerry-Transfer"].ToString() is not { Length: > 0 and < 768 } token ||
            request.ContentLength is not (>= 0 and <= 8388608))
        {
            return Results.StatusCode(403);
        }
        var ct = ctx.RequestAborted;
        using var content = new StringContent(new JsonObject { ["ticket"] = token }.ToJsonString(), Encoding.UTF8, "application/json");
        using var result = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Post, "links/redeem", content, ct: ct);
        var grant = JsonNode.Parse(await result.Content.ReadAsStringAsync(ct))!.AsObject();
        var source = grant["source"]!.ToString();
        if (grant["key"]?.ToString() is { } key)
        {
            if (request.ContentLength != 0 || !await store.VisibleAsync(source, key, ct))
            {
                throw new UnauthorizedAccessException();
            }
            var engine = ctx.RequestServices.GetRequiredService<MediaEngine>();
            // 匿名访问不抢占桌面操作, 等待内核前台优先窗口结束后再申请后台派生
            for (var retry = 0; ; retry++)
            {
                try
                {
                    var bytes = await engine.RenderAsync(Media(source, key), null, true, ct);
                    if (!await store.VisibleAsync(source, key, ct))
                    {
                        throw new UnauthorizedAccessException();
                    }
                    return Results.Bytes(bytes!, "image/jpeg");
                }
                catch (MistyBerrySdkException ex) when (ex.StatusCode == 429 && retry < 5)
                {
                    await Task.Delay(TimeSpan.FromSeconds(retry + 1), ct);
                }
            }
        }
        var data = new byte[(int)request.ContentLength.Value];
        await request.Body.ReadExactlyAsync(data, ct);
        if (grant["backup"]?.GetValue<bool>() == true)
        {
            await Originals.WaitAsync(ct);
            try
            {
                return Results.StatusCode(await store.ReceiveBackupAsync(grant, data, ct));
            }
            finally
            {
                Originals.Release();
            }
        }
        var type = UploadType(data);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var image = await MediaEngine.FrameAsync(data, type, 4096, false, deadline.Token);
        return await store.ReceiveAsync(grant, image, ct) ? Results.NoContent() : Results.StatusCode(403);
    }

    /// <summary>
    /// 根据文件头限制可交给解码器的输入格式, 不信任访问者提供的文件名和内容类型
    /// </summary>
    /// <param name="data">大小受限的访客上传正文</param>
    /// <returns>对应本机受限解码器的媒体类型</returns>
    internal static string UploadType(ReadOnlySpan<byte> data)
    {
        if (data is [255, 216, 255, ..])
        {
            return "image/jpeg";
        }
        if (data is [137, 80, 78, 71, 13, 10, 26, 10, ..])
        {
            return "image/png";
        }
        if (data.Length >= 12 && data[..4].SequenceEqual("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8))
        {
            return "image/webp";
        }
        throw new InvalidDataException();
    }

    /// <summary>
    /// 仅将来自当前账号的完整授权列表作为撤销完成依据, 请求错误不能视作授权清空
    /// </summary>
    /// <param name="sdk">当前账号的内核服务客户端</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>核验成功的内核链接清单</returns>
    private static async Task<JsonObject> ReadLinksAsync(MistyBerryKernelSdkClient sdk, CancellationToken ct)
    {
        using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, "links", ct: ct);
        response.EnsureSuccessStatusCode();
        var data = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!.AsObject();
        if (data["items"] is not JsonArray rows || rows.Any(row => !Guid.TryParseExact(row?["id"]?.ToString(), "N", out _)))
        {
            throw new InvalidDataException();
        }
        return data;
    }

    /// <summary>
    /// 注册需要发布者在途身份的外链管理, 审核和单文件另存操作
    /// </summary>
    /// <param name="app">应用主机</param>
    /// <param name="store">私有收件库</param>
    /// <param name="sources">目录授权客户端</param>
    /// <param name="sdk">内核服务客户端</param>
    private static void MapTransfers(WebApplication app, PhotoStore store, SourceClient sources, MistyBerryKernelSdkClient sdk)
    {
        app.MapGet("/links", async (HttpContext ctx, CancellationToken ct) =>
        {
            var data = await ReadLinksAsync(sdk, ct);
            await store.ReconcileRevocationsAsync(Account(ctx), data["items"]!.AsArray(), ct);
            var grants = await sources.ListAsync(ct);
            data["folders"] = new JsonArray([.. grants.Where(g => g?["allowPublish"]?.GetValue<bool>() == true)
                .Select(g => g!["id"]!.DeepClone())]);
            await store.ExpireBackupsAsync(ct);
            data["inbox"] = await store.InboxAsync(Account(ctx), data["folders"]!.AsArray(), ct);
            return Results.Json(data, PhotoJson.Default.JsonObject);
        });
        app.MapPost("/links", async (HttpContext ctx, CancellationToken ct) =>
        {
            var input = await InputAsync(ctx);
            if (input["kind"]?.ToString() == "view")
            {
                var path = Media(input["source"]?.ToString(), input["key"]?.ToString());
                if (!await store.VisibleAsync(input["source"]!.ToString(), input["key"]!.ToString(), ct))
                {
                    throw new UnauthorizedAccessException();
                }
                using var checkedFile = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, path + "info", ct: ct);
            }
            using var body = new StringContent(input.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Post, "links", body, ct: ct);
            return Results.Text(await response.Content.ReadAsStringAsync(ct), "application/json");
        });
        app.MapDelete("/links/{id:guid}", async (HttpContext ctx, string id, CancellationToken ct) =>
        {
            var account = Account(ctx);
            var data = await ReadLinksAsync(sdk, ct);
            if (await store.StartRevocationAsync(account, id, data["items"]!.AsArray(), ct))
            {
                using var response = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Delete, "links/" + id, ct: ct);
                response.EnsureSuccessStatusCode();
                data = await ReadLinksAsync(sdk, ct);
            }
            var active = data["items"]!.AsArray();
            await store.ReconcileRevocationsAsync(account, active, CancellationToken.None);
            return active.Any(row => row!["id"]!.ToString() == id) ? Results.Conflict() : Results.NoContent();
        });
        app.MapMethods("/inbox/{id:guid}", ["GET", "POST", "DELETE"], async (HttpContext ctx, string id, CancellationToken ct) =>
        {
            var writing = !HttpMethods.IsGet(ctx.Request.Method);
            if (writing)
            {
                await Originals.WaitAsync(ct);
            }
            try
            {
                var account = Account(ctx);
                var grants = await sources.ListAsync(ct);
                var files = new JsonArray([.. grants.Where(g => g?["allowPublish"]?.GetValue<bool>() == true)
                    .Select(g => g!["id"]!.DeepClone())]);
                var bytes = await store.ReviewAsync(account, id, files, ct, HttpMethods.IsPost(ctx.Request.Method));
                if (bytes is null)
                {
                    return Results.StatusCode(403);
                }
                if (HttpMethods.IsGet(ctx.Request.Method))
                {
                    return Results.Bytes(bytes, "image/jpeg");
                }
                if (HttpMethods.IsPost(ctx.Request.Method))
                {
                    var input = await InputAsync(ctx);
                    var grant = input["grantToken"]?.ToString();
                    if (string.IsNullOrWhiteSpace(grant))
                    {
                        return Results.BadRequest();
                    }
                    var info = await sdk.GetFileGrantInfoAsync(grant, ct);
                    var extension = Path.GetExtension(info.Name).ToLowerInvariant();
                    var expected = PhotoStore.BackupFormat(bytes).Extension;
                    if (!info.CanWrite || info.IsDirectory || info.SizeBytes != 0 ||
                        extension != expected && !(extension == ".jpeg" && expected == ".jpg"))
                    {
                        return Results.BadRequest();
                    }
                    try
                    {
                        await sdk.ReadFileGrantBytesAsync(grant, cancellationToken: ct);
                        return Results.Conflict();
                    }
                    catch (MistyBerrySdkException ex) when (ex.StatusCode == 404)
                    {
                        await sdk.WriteFileGrantBytesAsync(grant, bytes, cancellationToken: ct);
                    }
                    if ((await sdk.GetFileGrantInfoAsync(grant, ct)).SizeBytes != bytes.Length)
                    {
                        throw new InvalidDataException();
                    }
                }
                await store.DiscardAsync(account, id, ct);
                return Results.NoContent();
            }
            finally
            {
                if (writing)
                {
                    Originals.Release();
                }
            }
        });
    }
}

/// <summary>
/// 将匿名来件与自动入库, 来源索引及授权目录分开管理
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 将核销票据绑定的来件放入待审核区, 按账号原子限制数量和总量
    /// </summary>
    /// <param name="grant">内核核销返回的收件委托</param>
    /// <param name="jpeg">已重新编码并移除定位元数据的图片</param>
    /// <param name="ct">取消信号</param>
    /// <returns>是否接受来件</returns>
    internal async Task<bool> ReceiveAsync(JsonObject grant, byte[] jpeg, CancellationToken ct) =>
        await db.ExecuteWriteAsync("""
            INSERT INTO transfer_inbox(id,source,link,received,image)
            SELECT $id,s.id,$link,unixepoch('subsec')*1000,$image FROM sources s
            WHERE s.id=$source AND s.account=$account AND min(s.expires,$expires)>unixepoch('subsec')*1000
            AND (SELECT count(*)<100 AND coalesce(sum(length(i.image)),0)+length($image)<=67108864
                 FROM transfer_inbox i JOIN sources f ON f.id=i.source WHERE f.account=$account AND i.original IS NULL)
            """, p =>
        {
            p.AddWithValue("$id", Guid.NewGuid().ToString("N"));
            p.AddWithValue("$link", grant["id"]!.ToString());
            p.AddWithValue("$account", grant["account"]!.GetValue<long>());
            p.AddWithValue("$expires", grant["expires"]!.GetValue<long>());
            p.AddWithValue("$source", grant["source"]!.ToString());
            p.AddWithValue("$image", jpeg);
        }, ct) == 1;

    /// <summary>
    /// 仅在途账号能看到仍具委托的待审核来件
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="sources">实时目录委托清单</param>
    /// <param name="ct">取消信号</param>
    /// <returns>不含来件正文的审核清单</returns>
    internal async Task<JsonArray> InboxAsync(long account, JsonArray sources, CancellationToken ct)
    {
        var items = await db.QueryListAsync("""
            SELECT i.id,i.received,coalesce(length(i.original),length(i.image)),i.extension FROM transfer_inbox i JOIN sources s ON i.source=s.id
            WHERE s.account=$account AND s.id IN (SELECT value FROM json_each($sources)) AND s.expires>unixepoch('subsec')*1000
            ORDER BY i.received DESC
            """, r => new JsonObject
            {
                ["id"] = r.GetString(0), ["received"] = r.GetInt64(1), ["size"] = r.GetInt64(2),
                ["extension"] = r.IsNull(3) ? null : r.GetString(3)
            },
            p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$sources", sources.ToJsonString());
            }, ct);
        return new JsonArray([.. items]);
    }

    /// <summary>
    /// 按账号与授权代次读取一张待审核图片
    /// </summary>
    /// <param name="account">在途账号</param>
    /// <param name="id">来件编号</param>
    /// <param name="sources">当前有效的收件授权</param>
    /// <param name="ct">取消信号</param>
    /// <param name="saving">仅审核通过后的单文件另存请求可使用原件</param>
    /// <returns>图片内容或拒绝</returns>
    internal Task<byte[]?> ReviewAsync(long account, string id, JsonArray sources, CancellationToken ct, bool saving = false) =>
        db.QuerySingleOrDefaultAsync("""
            SELECT CASE WHEN $saving THEN coalesce(i.original,i.image) ELSE i.image END FROM transfer_inbox i JOIN sources s ON s.id=i.source
            WHERE s.account=$account AND i.id=$id AND s.expires>unixepoch('subsec')*1000
              AND s.id IN (SELECT value FROM json_each($sources))
            """, r => r.GetBytes(0), p =>
        {
            p.AddWithValue("$saving", saving);
            p.AddWithValue("$account", account);
            p.AddWithValue("$sources", sources.ToJsonString());
            p.AddWithValue("$id", id);
        }, ct);

    /// <summary>
    /// 仅来件所有者可以丢弃待审核的单项
    /// </summary>
    /// <param name="account">当前用户</param>
    /// <param name="id">来件编号</param>
    /// <param name="ct">取消信号</param>
    /// <returns>移除行数</returns>
    internal Task<int> DiscardAsync(long account, string id, CancellationToken ct) =>
        db.ExecuteWriteAsync("""
            DELETE FROM transfer_inbox WHERE id=$id AND source IN (SELECT id FROM sources WHERE account=$account)
            """, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$account", account);
        }, ct);
}
