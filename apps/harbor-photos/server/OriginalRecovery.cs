using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace MistyBerry.Photos.Server;

/// <summary>
/// JPEG 恢复只允许经原同目录备份校验的反向元数据更新, 不接受任意替换内容或文件路径
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 客户端只需知道应从本人选中的备份截取哪个片段, 不泄露摘要和其他照片信息
    /// </summary>
    /// <param name="owner">当前账号</param>
    /// <param name="source">目录代次</param>
    /// <param name="key">当前文件指纹</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>与当前版本匹配的写回事务摘要, 没有记录返回空对象</returns>
    internal async Task<JsonObject> WritebackStatusAsync(long owner, string source, string key, CancellationToken ct) =>
        await db.QuerySingleOrDefaultAsync("""
            SELECT j.phase,j.operation,j.backup,j.start,j.removed,j.original_size FROM jpeg_recovery j
              JOIN visible_assets a ON a.asset_id=j.asset JOIN sources s ON a.source=s.id
            WHERE s.account=$owner AND j.account=$owner AND s.id=$source AND a.fingerprint=$key
              AND s.media AND s.preview AND s.expires>unixepoch('subsec')*1000
              AND CASE j.phase WHEN 'writing' THEN j.original_key WHEN 'restored' THEN j.restored_key ELSE j.updated_key END=$key
            """, r => new JsonObject
        {
            ["phase"] = r.GetString(0), ["operation"] = r.GetString(1), ["backup"] = r.IsNull(2) ? null : r.GetString(2),
            ["start"] = r.GetInt32(3), ["removed"] = r.GetInt32(4), ["size"] = r.GetInt32(5)
        }, p =>
        {
            p.AddWithValue("$owner", owner);
            p.AddWithValue("$source", source);
            p.AddWithValue("$key", key);
        }, ct) ?? new JsonObject();

    /// <summary>
    /// 必须先核验当前完整字节和恢复后完整摘要, 备份文件名和此前的单文件授权不能代替本次用户授权
    /// </summary>
    /// <param name="owner">发起恢复的账号</param>
    /// <param name="asset">已核验的资产</param>
    /// <param name="key">写回后的精确指纹</param>
    /// <param name="current">已复核的当前 JPEG 字节</param>
    /// <param name="recovery">用户本次指定的操作编号和原备份中的元数据片段</param>
    /// <param name="ct">取消信号</param>
    /// <returns>可由原有受限文件替换服务验证的单段反向变更</returns>
    private async Task<JsonObject> RecoveryPatchAsync(long owner, long asset, string key, byte[] current,
        JsonObject recovery, CancellationToken ct)
    {
        var operation = recovery["operation"]?.GetValue<string>();
        if (!Guid.TryParseExact(operation, "N", out _) ||
            recovery["segment"]?.GetValue<string>() is not { Length: <= 87384 } payload)
        {
            throw new ArgumentException();
        }
        var row = await db.QuerySingleOrDefaultAsync("""
            SELECT original_digest,updated_digest,original_size,start,removed,inserted FROM jpeg_recovery
            WHERE account=$owner AND asset=$asset AND operation=$operation AND updated_key=$key AND phase IN ('written','restoring')
            """, r => new
        {
            Before = r.GetString(0), After = r.GetString(1), Size = r.GetInt32(2),
            Offset = r.GetInt32(3), Removed = r.GetInt32(4), Inserted = r.GetInt32(5)
        }, p =>
        {
            p.AddWithValue("$owner", owner);
            p.AddWithValue("$asset", asset);
            p.AddWithValue("$operation", operation);
            p.AddWithValue("$key", key);
        }, ct) ?? throw new UnauthorizedAccessException();
        var previous = Convert.FromBase64String(payload);
        if (previous.Length != row.Removed || current.Length - row.Inserted + row.Removed != row.Size ||
            Convert.ToHexStringLower(SHA256.HashData(current)) != row.After)
        {
            throw new InvalidDataException();
        }
        var offset = row.Offset;
        var remove = row.Inserted;
        // 无旧 XMP 时保留前一个未变字节, 沿用文件服务对非空插入片段的限制。
        if (previous.Length == 0)
        {
            previous = [current[--offset]];
            remove++;
        }
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        digest.AppendData(current.AsSpan(0, offset));
        digest.AppendData(previous);
        digest.AppendData(current.AsSpan(offset + remove));
        if (Convert.ToHexStringLower(digest.GetHashAndReset()) != row.Before)
        {
            throw new InvalidDataException();
        }
        return new JsonObject
        {
            ["offset"] = offset, ["remove"] = remove, ["insert"] = Convert.ToBase64String(previous),
            ["before"] = row.After, ["after"] = row.Before
        };
    }

    /// <summary>
    /// 调用外部文件交换前提交意图, 回执丢失时保留可核对状态, 不存储传入片段和选择器凭据
    /// </summary>
    /// <param name="owner">当前账号</param>
    /// <param name="asset">本次更新的资产</param>
    /// <param name="key">更新前指纹</param>
    /// <param name="operation">本次写回操作编号</param>
    /// <param name="restore">是否为同笔操作的恢复阶段</param>
    /// <param name="size">写回前字节数</param>
    /// <param name="patch">已核验的有界元数据更新</param>
    /// <param name="ct">提交前的取消信号</param>
    /// <returns>意图持久化任务</returns>
    private async Task RecordWritebackAsync(long owner, long asset, string key, string operation, bool restore,
        int size, JsonObject patch, CancellationToken ct)
    {
        var inserted = Convert.FromBase64String(patch["insert"]!.ToString()).Length;
        if (!restore && inserted >= 65537 && patch["remove"]!.GetValue<int>() == 0)
        {
            throw new InvalidDataException();
        }
        if (await db.ExecuteWriteAsync(restore ? """
            UPDATE jpeg_recovery SET phase='restoring' WHERE account=$owner AND asset=$asset AND operation=$operation
              AND updated_key=$key AND phase IN ('written','restoring')
            """ : """
            INSERT OR REPLACE INTO jpeg_recovery(asset,account,operation,phase,original_key,
              original_digest,updated_digest,original_size,start,removed,inserted)
            VALUES($asset,$owner,$operation,'writing',$key,$before,$after,$size,$start,$removed,$inserted)
            """, p =>
        {
            p.AddWithValue("$owner", owner);
            p.AddWithValue("$asset", asset);
            p.AddWithValue("$operation", operation);
            p.AddWithValue("$key", key);
            if (!restore)
            {
                p.AddWithValue("$before", patch["before"]!.ToString());
                p.AddWithValue("$after", patch["after"]!.ToString());
                p.AddWithValue("$size", size);
                p.AddWithValue("$start", patch["offset"]!.GetValue<int>());
                p.AddWithValue("$removed", patch["remove"]!.GetValue<int>());
                p.AddWithValue("$inserted", inserted);
            }
        }, ct) != 1)
        {
            throw new UnauthorizedAccessException();
        }
    }
}
