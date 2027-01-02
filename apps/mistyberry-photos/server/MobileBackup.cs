using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 将移动设备只写分片隔离在关联账号的待审核私库中
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 清除已到期的回执, 超过一天没有继续上传的残片和过期撤回记录
    /// </summary>
    /// <param name="ct">取消信号</param>
    /// <returns>清理任务</returns>
    internal Task<int> ExpireBackupsAsync(CancellationToken ct) => db.ExecuteWriteAsync("""
        DELETE FROM backup_parts WHERE expires<=unixepoch('subsec')*1000 OR received IS NOT NULL AND touched<unixepoch()-86400;
        DELETE FROM backup_revoked WHERE expires<=unixepoch();
        """, null, ct);

    /// <summary>
    /// 仅在内核核验授权所有者并撤回链接后调用, 防止并发请求重建分片
    /// </summary>
    /// <param name="link">已经撤回的链接编号</param>
    /// <param name="ct">取消信号</param>
    /// <returns>清理任务</returns>
    internal Task<int> RevokeBackupAsync(string link, CancellationToken ct) => db.ExecuteWriteAsync("""
        INSERT OR REPLACE INTO backup_revoked VALUES($link,unixepoch()+120);
        DELETE FROM backup_parts WHERE link=$link;
        """, p => p.AddWithValue("$link", link), ct);

    /// <summary>
    /// 按固定帧头和顺序偏移接收单个分片, 完成时核对原件摘要并在写事务外生成审核图
    /// </summary>
    /// <param name="grant">本次匿名单用票据绑定的只写授权</param>
    /// <param name="frame">原件分片及其二进制头部</param>
    /// <param name="ct">取消信号</param>
    /// <returns>不包含文件状态或内容的协议状态码</returns>
    internal async Task<int> ReceiveBackupAsync(JsonObject grant, byte[] frame, CancellationToken ct)
    {
        if (grant["backup"]?.GetValue<bool>() != true || grant["key"] is not null)
        {
            return 403;
        }
        var account = grant["account"]!.GetValue<long>();
        var source = grant["source"]!.ToString();
        var link = grant["id"]!.ToString();
        var expires = grant["expires"]!.GetValue<long>();
        if (frame.Length == 20 && frame.AsSpan(0, 4).SequenceEqual("HBK0"u8))
        {
            var scope = SHA256.HashData(Encoding.ASCII.GetBytes(source));
            return frame.AsSpan(4).SequenceEqual(scope.AsSpan(0, 16)) && await db.QueryScalarInt64Async("""
                SELECT count(*) FROM sources WHERE id=$source AND account=$account
                AND min(expires,$expires)>unixepoch('subsec')*1000
                AND NOT EXISTS(SELECT 1 FROM backup_revoked WHERE link=$link)
                """, p =>
            {
                p.AddWithValue("$source", source);
                p.AddWithValue("$account", account);
                p.AddWithValue("$expires", expires);
                p.AddWithValue("$link", link);
            }, ct) == 1 ? 204 : 403;
        }
        const int step = 1048576;
        if (frame.Length is <= 60 or > 60 + step || !frame.AsSpan(0, 4).SequenceEqual("HBK1"u8))
        {
            return 422;
        }
        var upload = Convert.ToHexString(frame.AsSpan(4, 16));
        var digest = Convert.ToHexString(frame.AsSpan(20, 32));
        var total = BinaryPrimitives.ReadInt32BigEndian(frame.AsSpan(52));
        var offset = BinaryPrimitives.ReadInt32BigEndian(frame.AsSpan(56));
        if (total is < 1 or > 67108864 || offset < 0 || offset >= total || offset % step != 0 ||
            frame.Length - 60 != Math.Min(total - offset, step))
        {
            return 422;
        }
        await ExpireBackupsAsync(ct);
        byte[]? bytes = null;
        var status = await db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            if (await tx.QueryScalarInt64Async("""
                SELECT count(*) FROM sources WHERE id=$source AND account=$account
                AND min(expires,$expires)>unixepoch('subsec')*1000
                AND NOT EXISTS(SELECT 1 FROM backup_revoked WHERE link=$link)
                """, p =>
            {
                p.AddWithValue("$source", source);
                p.AddWithValue("$account", account);
                p.AddWithValue("$expires", expires);
                p.AddWithValue("$link", link);
            }, token) != 1)
            {
                return 403;
            }
            if (offset == 0)
            {
                await tx.ExecuteAsync("""
                    INSERT OR IGNORE INTO backup_parts(source,link,upload,digest,total,expires,touched,received)
                    SELECT $source,$link,$upload,$digest,$total,$expires,unixepoch(),0
                    WHERE (SELECT count(*)<100 AND coalesce(sum(bytes),0)+$total+524288<=536870912
                           FROM backup_storage WHERE account=$account)
                    """, p =>
                {
                    p.AddWithValue("$source", source);
                    p.AddWithValue("$account", account);
                    p.AddWithValue("$link", link);
                    p.AddWithValue("$upload", upload);
                    p.AddWithValue("$digest", digest);
                    p.AddWithValue("$total", total);
                    p.AddWithValue("$expires", expires);
                }, token);
            }
            var part = await tx.QuerySingleOrDefaultAsync("""
                SELECT digest,total,received FROM backup_parts WHERE source=$source AND link=$link AND upload=$upload
                """, r => new { Hash = r.GetString(0), Size = r.GetInt64(1), Offset = r.IsNull(2) ? -1 : r.GetInt32(2) }, p =>
            {
                p.AddWithValue("$source", source);
                p.AddWithValue("$link", link);
                p.AddWithValue("$upload", upload);
            }, token);
            if (part is null)
            {
                return offset == 0 ? 429 : 409;
            }
            if (part.Hash != digest || part.Size != total)
            {
                return 422;
            }
            if (part.Offset < 0)
            {
                return 204;
            }
            if (offset > part.Offset)
            {
                return 409;
            }
            if (offset < part.Offset)
            {
                return await tx.QueryScalarInt64Async("""
                    SELECT count(*) FROM backup_chunks WHERE link=$link AND upload=$upload AND offset=$offset AND data=$slice
                    """, p =>
                {
                    p.AddWithValue("$link", link);
                    p.AddWithValue("$upload", upload);
                    p.AddWithValue("$offset", offset);
                    p.AddWithValue("$slice", frame[60..]);
                }, token) == 1 ? 204 : 422;
            }
            if (offset + frame.Length - 60 == total)
            {
                bytes = new byte[total];
                var joined = await tx.QueryListAsync("""
                    SELECT offset,data FROM backup_chunks WHERE link=$link AND upload=$upload ORDER BY offset
                    """, r =>
                {
                    r.GetBytes(1).CopyTo(bytes, r.GetInt32(0));
                    return 1;
                }, p =>
                {
                    p.AddWithValue("$link", link);
                    p.AddWithValue("$upload", upload);
                }, token);
                if (joined.Count != offset / step)
                {
                    throw new InvalidDataException();
                }
                frame.AsSpan(60).CopyTo(bytes.AsSpan(offset));
                return 204;
            }
            await tx.ExecuteAsync("""
                INSERT INTO backup_chunks VALUES($link,$upload,$offset,$slice);
                UPDATE backup_parts SET received=$offset+1048576,touched=unixepoch()
                WHERE link=$link AND upload=$upload;
                """, p =>
            {
                p.AddWithValue("$slice", frame[60..]);
                p.AddWithValue("$offset", offset);
                p.AddWithValue("$link", link);
                p.AddWithValue("$upload", upload);
            }, token);
            return 204;
        }, ct);
        if (bytes is null)
        {
            return status;
        }
        try
        {
            if (Convert.ToHexString(SHA256.HashData(bytes)) != digest)
            {
                throw new InvalidDataException();
            }
            var (type, extension) = BackupFormat(bytes);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            var preview = type == "video/mp4"
                ? await MediaEngine.MovieCoverAsync(bytes[..Math.Min(8 * step, bytes.Length)], bytes.Length, 480,
                    (index, _) => Task.FromResult(bytes.AsSpan((int)index * step, Math.Min(step, bytes.Length - (int)index * step)).ToArray()), deadline.Token)
                : await MediaEngine.FrameAsync(bytes, type, 480, false, deadline.Token);
            if (preview.Length is < 1 or > 524288)
            {
                throw new InvalidDataException();
            }
            return await db.ExecuteInWriteTransactionAsync(async (tx, token) =>
            {
                var inserted = await tx.ExecuteAsync("""
                    INSERT INTO transfer_inbox(id,source,link,received,image,original,extension)
                    SELECT $id,b.source,b.link,unixepoch('subsec')*1000,$preview,$bytes,$extension
                    FROM backup_parts b JOIN sources s ON b.source=s.id
                    WHERE b.source=$source AND s.account=$account AND b.link=$link AND b.upload=$upload
                      AND b.digest=$digest AND b.total=length($bytes) AND b.received=$offset
                      AND min(b.expires,s.expires)>unixepoch('subsec')*1000
                    """, p =>
                {
                    p.AddWithValue("$id", Guid.NewGuid().ToString("N"));
                    p.AddWithValue("$preview", preview);
                    p.AddWithValue("$bytes", bytes);
                    p.AddWithValue("$extension", extension);
                    p.AddWithValue("$source", source);
                    p.AddWithValue("$account", account);
                    p.AddWithValue("$link", link);
                    p.AddWithValue("$upload", upload);
                    p.AddWithValue("$digest", digest);
                    p.AddWithValue("$offset", offset);
                }, token);
                if (inserted == 1)
                {
                    await tx.ExecuteAsync("""
                        UPDATE backup_parts SET received=NULL WHERE link=$link AND upload=$upload;
                        DELETE FROM backup_chunks WHERE link=$link AND upload=$upload;
                        """, p =>
                    {
                        p.AddWithValue("$link", link);
                        p.AddWithValue("$upload", upload);
                    }, token);
                    return 204;
                }
                return 409;
            }, ct);
        }
        catch (Exception ex) when (ex is InvalidDataException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            await db.ExecuteWriteAsync("""
                DELETE FROM backup_parts WHERE link=$link AND upload=$upload AND digest=$digest AND received IS NOT NULL
                """, p =>
            {
                p.AddWithValue("$link", link);
                p.AddWithValue("$upload", upload);
                p.AddWithValue("$digest", digest);
            }, ct);
            return 422;
        }
    }

    /// <summary>
    /// 从实际文件头区分允许保留的原件, 媒体名和扩展名不由访客提供
    /// </summary>
    /// <param name="bytes">已校验完整性的原件</param>
    /// <returns>固定解码器类型和另存扩展名</returns>
    internal static (string Type, string Extension) BackupFormat(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 16 && bytes.Slice(4, 4).SequenceEqual("ftyp"u8))
        {
            var size = BinaryPrimitives.ReadInt32BigEndian(bytes);
            if (size < 16 || size > bytes.Length)
            {
                throw new InvalidDataException();
            }
            return Encoding.ASCII.GetString(bytes.Slice(8, 4)) switch
            {
                "heic" or "heix" or "hevc" or "hevx" => ("image/heic", ".heic"),
                "mif1" or "msf1" => ("image/heif", ".heif"),
                "avif" or "avis" => ("image/avif", ".avif"),
                "qt  " => ("video/mp4", ".mov"),
                "isom" or "iso2" or "iso4" or "iso5" or "iso6" or "mp41" or "mp42" or "avc1" or "M4V " => ("video/mp4", ".mp4"),
                _ => throw new InvalidDataException()
            };
        }
        return GalleryApi.UploadType(bytes) switch
        {
            "image/jpeg" => ("image/jpeg", ".jpg"),
            "image/png" => ("image/png", ".png"),
            "image/webp" => ("image/webp", ".webp"),
            _ => throw new InvalidDataException()
        };
    }
}
