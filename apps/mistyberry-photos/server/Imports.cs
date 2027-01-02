using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 先在应用私有目录接收分片, 再通过用户逐次签发的单文件授权保存校验后的副本
/// </summary>
/// <param name="root">应用数据目录</param>
/// <param name="store">相册私库</param>
/// <param name="sdk">内核套接字客户端</param>
internal sealed partial class ImportQueue(string root, PhotoStore store, MistyBerryKernelSdkClient sdk)
{
    /// <summary>
    /// 串行提交以限制同时持有的原件数和同一摘要的并发写入
    /// </summary>
    private readonly SemaphoreSlim writer = new(1);

    /// <summary>
    /// 注册仅支持前台在途身份的分片和元数据副本接口
    /// </summary>
    /// <param name="app">相册应用</param>
    internal void Map(WebApplication app)
    {
        app.MapPost("/imports", async (HttpContext ctx, CancellationToken ct) =>
        {
            var owner = ctx.Features.Get<MistyBerryCallerIdentity>()!.AccountId;
            if (owner <= 0 || ctx.Request.ContentLength is not (> 0 and <= 262144))
            {
                return Results.BadRequest();
            }
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, PhotoJson.Default.JsonObject, ct)
                ?? throw new ArgumentException();
            await writer.WaitAsync(ct);
            try
            {
                if (input["action"]?.ToString() == "writebackStatus")
                {
                    var status = await store.WritebackStatusAsync(owner, input["source"]!.ToString(), input["key"]!.ToString(), ct);
                    return Results.Json(status, PhotoJson.Default.JsonObject);
                }
                if (input["action"]?.ToString() is "writeback" or "restoreWriteback")
                {
                    var result = await WritebackAsync(owner, input, ct);
                    return Results.Json(result, PhotoJson.Default.JsonObject);
                }
                if (input["action"]?.ToString() == "sidecar")
                {
                    var path = GalleryApi.Media(input["source"]?.ToString(), input["key"]?.ToString());
                    using var checkedFile = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, path + "info", ct: ct);
                    var xml = await store.SidecarAsync(owner, input, ct);
                    if (xml is null)
                    {
                        return Results.NotFound();
                    }
                    await PublishAsync(input, Encoding.UTF8.GetBytes(xml), true, ct);
                    return Results.NoContent();
                }
                var response = await AppendAsync(owner, input, ct);
                return Results.Json(response, PhotoJson.Default.JsonObject);
            }
            finally
            {
                writer.Release();
            }
        });
    }

    /// <summary>
    /// 验证媒体扩展名与实际文件头对应, 目标不接受脚本或任意文档
    /// </summary>
    /// <param name="name">文件选择器确认的目标名</param>
    /// <param name="data">校验过的上传数据</param>
    /// <returns>类型是否匹配</returns>
    internal static bool Matches(string name, ReadOnlySpan<byte> data) =>
        data.Length >= 12 && Path.GetExtension(name).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => data is [255, 216, 255, ..],
            ".png" => data is [137, 80, 78, 71, 13, 10, 26, 10, ..],
            ".webp" => data.StartsWith("RIFF"u8) && data[8..].StartsWith("WEBP"u8),
            ".gif" => data.StartsWith("GIF87a"u8) || data.StartsWith("GIF89a"u8),
            ".mov" or ".mp4" or ".m4v" => data[4..].StartsWith("ftyp"u8),
            ".avif" => data[4..].StartsWith("ftypavif"u8) || data[4..].StartsWith("ftypavis"u8),
            ".heic" or ".heif" => data[4..].StartsWith("ftyp"u8) &&
                (data[8..].StartsWith("hei"u8) || data[8..].StartsWith("hev"u8) ||
                 data[8..].StartsWith("mif1"u8) || data[8..].StartsWith("msf1"u8)),
            ".tif" or ".tiff" or ".dng" or ".nef" or ".arw" or ".cr2" => data is [73, 73, 42, 0, ..] or [77, 77, 0, 42, ..],
            ".webm" or ".mkv" => data is [26, 69, 223, 163, ..],
            ".avi" => data.StartsWith("RIFF"u8) && data[8..].StartsWith("AVI "u8),
            _ => false
        };

    /// <summary>
    /// 仅写入尚不存在的单个文件, 已存在同内容时允许幂等完成上次中断的提交
    /// </summary>
    /// <param name="input">携带短期目标授权的请求</param>
    /// <param name="data">待保存的内容</param>
    /// <param name="sidecar">是否为相册生成的旁车文件</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>保存和校验任务</returns>
    private async Task PublishAsync(JsonObject input, byte[] data, bool sidecar, CancellationToken ct)
    {
        var token = input["grantToken"]?.GetValue<string>() ?? throw new ArgumentException();
        var info = await sdk.GetFileGrantInfoAsync(token, ct);
        if (!info.CanWrite || info.IsDirectory || info.SizeBytes != 0 && info.SizeBytes != data.Length ||
            !(sidecar ? Path.GetExtension(info.Name).Equals(".xmp", StringComparison.OrdinalIgnoreCase) : Matches(info.Name, data)))
        {
            throw new InvalidDataException();
        }
        if (info.SizeBytes == 0)
        {
            try
            {
                await sdk.ReadFileGrantBytesAsync(token, cancellationToken: ct);
                throw new InvalidDataException();
            }
            catch (MistyBerrySdkException ex) when (ex.StatusCode == 404)
            {
                await sdk.WriteFileGrantBytesAsync(token, data, cancellationToken: ct);
            }
        }
        var saved = await sdk.ReadFileGrantBytesAsync(token, cancellationToken: ct);
        if (!data.AsSpan().SequenceEqual(saved))
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>
    /// 从实际暂存长度恢复, 所有内容按账号与摘要隔离且不持久化目标令牌
    /// </summary>
    /// <param name="account">用户账号</param>
    /// <param name="input">操作, 摘要和分片</param>
    /// <param name="ct">取消信号</param>
    /// <returns>服务端进度和是否已校验入库</returns>
    internal async Task<JsonObject> AppendAsync(long account, JsonObject input, CancellationToken ct)
    {
        if (account <= 0)
        {
            throw new UnauthorizedAccessException();
        }
        var folder = Directory.CreateDirectory(Path.Combine(root, "imports", account.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        var action = input["action"]?.ToString();
        if (action is "purge" or "status")
        {
            long total = 0;
            foreach (var part in folder.EnumerateFiles())
            {
                if (action == "purge" || part.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1))
                {
                    part.Delete();
                }
                else
                {
                    total += part.Length;
                }
            }
            return new JsonObject { ["bytes"] = total };
        }
        var size = input["size"]?.GetValue<int>() ?? 0;
        if (input["digest"]?.GetValue<string>() is not { Length: 64 } digest ||
            !digest.All(char.IsAsciiHexDigitLower) || size is < 12 or > 134217728)
        {
            throw new ArgumentException();
        }
        var path = Path.Combine(folder.FullName, digest);
        if (action == "cancel")
        {
            File.Delete(path);
            return new JsonObject();
        }
        if (action == "begin")
        {
            foreach (var part in folder.EnumerateFiles().Where(f => f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1)))
            {
                part.Delete();
            }
            if (input["again"]?.GetValue<bool>() != true && await store.ImportedAsync(account, digest, ct))
            {
                return new JsonObject { ["duplicate"] = true };
            }
        }
        var offset = File.Exists(path) ? new FileInfo(path).Length : 0;
        if (action == "part")
        {
            var bytes = Convert.FromBase64String(input["data"]?.GetValue<string>() ?? "");
            if (input["offset"]?.GetValue<long>() != offset || bytes.Length != Math.Min(131072, size - offset) ||
                bytes.Length == 0 || folder.EnumerateFiles().Sum(f => f.Length) + bytes.Length > 268435456 ||
                offset == 0 && folder.EnumerateFiles().Take(256).Count() >= 256)
            {
                throw new ArgumentException();
            }
            await using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.None);
            await stream.WriteAsync(bytes, ct);
            offset += bytes.Length;
        }
        else if (action == "finish" && offset == size)
        {
            var bytes = await File.ReadAllBytesAsync(path, ct);
            if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != digest)
            {
                File.Delete(path);
                throw new InvalidDataException();
            }
            await PublishAsync(input, bytes, false, ct);
            await store.RememberImportAsync(account, digest, ct);
            File.Delete(path);
        }
        else if (action != "begin" || offset > size)
        {
            throw new ArgumentException();
        }
        return new JsonObject { ["offset"] = offset };
    }
}

/// <summary>
/// 记录已回读核实的导入摘要并生成不含人脸和位置的旁车文件
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 查找同一账号的已完成上传, 不向其他账号披露重复信息
    /// </summary>
    /// <param name="account">用户编号</param>
    /// <param name="digest">原件摘要</param>
    /// <param name="ct">取消信号</param>
    /// <returns>是否有已校验的导入凭据</returns>
    internal async Task<bool> ImportedAsync(long account, string digest, CancellationToken ct) =>
        await db.QueryScalarInt64Async("SELECT count(*) FROM import_receipts WHERE account=$account AND digest=$digest", p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$digest", digest);
        }, ct) > 0;

    /// <summary>
    /// 保存成功凭据, 不保存文件名及路径
    /// </summary>
    /// <param name="account">用户编号</param>
    /// <param name="digest">原件摘要</param>
    /// <param name="ct">取消信号</param>
    /// <returns>变更行数</returns>
    internal Task<int> RememberImportAsync(long account, string digest, CancellationToken ct) =>
        db.ExecuteWriteAsync("INSERT OR REPLACE INTO import_receipts VALUES($account,$digest,unixepoch())", p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$digest", digest);
        }, ct);

    /// <summary>
    /// 仅将当前版本已保存的标题, 评分, 拍摄时间和标签写入标准元数据旁车
    /// </summary>
    /// <param name="account">用户编号</param>
    /// <param name="input">媒体版本</param>
    /// <param name="ct">取消请求</param>
    /// <returns>可由外部编辑器导入的元数据</returns>
    internal Task<string?> SidecarAsync(long account, JsonObject input, CancellationToken ct) =>
        db.QuerySingleOrDefaultAsync("""
            SELECT coalesce(d.rating,0),coalesce(d.caption,''),coalesce(n.tags,'[]'),coalesce(d.corrected,d.camera_time,m.taken)
            FROM visible_assets a JOIN sources s ON s.id=a.source LEFT JOIN annotations n ON n.source=a.source AND n.path=a.path
            LEFT JOIN photo_details d ON d.asset=a.asset_id LEFT JOIN media_labels m ON m.asset=a.asset_id
            WHERE s.account=$account AND s.expires>unixepoch('subsec')*1000 AND a.source=$source AND a.fingerprint=$key
            """, r =>
        {
            var caption = System.Security.SecurityElement.Escape(r.GetString(1));
            var tags = string.Concat(JsonNode.Parse(r.GetString(2))!.AsArray().Select(tag =>
                $"<rdf:li>{System.Security.SecurityElement.Escape(tag!.ToString())}</rdf:li>"));
            var time = r.IsNull(3) ? "" : $"<xmp:CreateDate>{DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(3)):O}</xmp:CreateDate>";
            return $"""
                <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
                <rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/" xmlns:dc="http://purl.org/dc/elements/1.1/">
                <xmp:Rating>{r.GetInt32(0)}</xmp:Rating>{time}
                <dc:description><rdf:Alt><rdf:li xml:lang="x-default">{caption}</rdf:li></rdf:Alt></dc:description>
                <dc:subject><rdf:Bag>{tags}</rdf:Bag></dc:subject></rdf:Description></rdf:RDF></x:xmpmeta>
                """;
        }, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$source", input["source"]?.ToString() ?? "");
            p.AddWithValue("$key", input["key"]?.ToString() ?? "");
        }, ct);
}
