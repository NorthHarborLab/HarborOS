using System.Text;
using System.Text.Json.Nodes;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 用户确认后读取固定版本, 只向文件服务提交受控变更
/// </summary>
internal sealed partial class ImportQueue
{
    /// <summary>
    /// 仅接受可见单张原件和系统选择器独立签发的既有文件写授权
    /// </summary>
    /// <param name="owner">前台用户账号</param>
    /// <param name="input">确认状态, 资产引用和单文件写令牌</param>
    /// <param name="ct">取消信号</param>
    /// <returns>新指纹和原件的同目录备份名称</returns>
    private async Task<JsonObject> WritebackAsync(long owner, JsonObject input, CancellationToken ct)
    {
        var source = input["source"]?.ToString() ?? "";
        var key = input["key"]?.ToString() ?? "";
        var prefix = GalleryApi.Media(source, key);
        if (input["confirmed"]?.GetValue<bool>() != true ||
            input["grantToken"]?.GetValue<string>() is not { Length: 64 } token ||
            !await store.VisibleAsync(source, key, ct))
        {
            throw new UnauthorizedAccessException();
        }
        var grant = await sdk.GetFileGrantInfoAsync(token, ct);
        using var info = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, prefix + "info", ct: ct);
        var metadata = JsonNode.Parse(await info.Content.ReadAsStringAsync(ct));
        if (!grant.CanWrite || grant.IsDirectory || metadata?["name"]?.ToString() != grant.Name ||
            metadata?["type"]?.ToString() != "image/jpeg" || metadata["size"]?.GetValue<long>() is not (>= 12 and <= 134217728 and var size) ||
            grant.SizeBytes != size)
        {
            throw new InvalidDataException();
        }
        var image = new byte[size];
        for (var start = 0; start < size; start += MediaEngine.Chunk)
        {
            using var part = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, prefix + (start / MediaEngine.Chunk), ct: ct);
            var bytes = await part.Content.ReadAsByteArrayAsync(ct);
            if (part.Content.Headers.ContentType?.MediaType != "image/jpeg" || bytes.Length != Math.Min(MediaEngine.Chunk, size - start))
            {
                throw new InvalidDataException();
            }
            bytes.CopyTo(image, start);
        }
        return await store.CommitWritebackAsync(owner, source, key, image, async (patch, stop) =>
        {
            var request = new JsonObject { ["grantToken"] = token, ["patch"] = patch };
            using var body = new StringContent(request.ToJsonString(), Encoding.UTF8, "application/json");
            using var reply = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Post,
                $"replace/{source}/{key}", body, ct: stop);
            return JsonNode.Parse(await reply.Content.ReadAsStringAsync(stop))?.AsObject() ?? throw new InvalidDataException();
        }, ct, input["action"]?.ToString() == "restoreWriteback" ? input : null);
    }
}

/// <summary>
/// 串行复核隐私和用户修订, 限定只有受控元数据变更可延续原件的手工整理关系
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 先取得进程内门再进入短事务, 任何数据库会话都不得反向等待
    /// </summary>
    private readonly SemaphoreSlim versionLock = new(1, 1);

    /// <summary>
    /// 串行执行可见性决策, 封存, 扫描切换和写回的最终提交
    /// </summary>
    /// <typeparam name="T">操作结果类型</typeparam>
    /// <param name="action">已排除并发版本切换的操作</param>
    /// <param name="ct">等待期间的取消信号</param>
    /// <returns>操作返回值</returns>
    private async Task<T> WithVersionLockAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await versionLock.WaitAsync(ct);
        try
        {
            return await action();
        }
        finally
        {
            versionLock.Release();
        }
    }

    /// <summary>
    /// 用于提交前复核身份与用户修订的只读快照
    /// </summary>
    /// <param name="Asset">资产编号</param>
    /// <param name="Path">授权范围内的相对路径</param>
    /// <param name="Version">原件时间和字节数</param>
    /// <param name="Rating">已保存星级</param>
    /// <param name="Caption">用户说明</param>
    /// <param name="Tags">关键词数组文本</param>
    /// <param name="Corrected">修正后拍摄时刻的毫秒数</param>
    /// <param name="Offset">拍摄时区的分钟偏移</param>
    private sealed record SavedFields(long Asset, string Path, string Version, int Rating, string Caption,
        string Tags, long? Corrected, int Offset);

    /// <summary>
    /// 仅从当前账号仍可见且允许读取原件的资产生成变更输入
    /// </summary>
    /// <param name="owner">授权账号</param>
    /// <param name="source">授权代次</param>
    /// <param name="key">当前版本</param>
    /// <param name="ct">取消信号</param>
    /// <returns>已保存的用户修订</returns>
    private async Task<SavedFields> SavedFieldsAsync(long owner, string source, string key, CancellationToken ct) =>
        await db.QuerySingleOrDefaultAsync("""
            SELECT a.asset_id,a.path,a.version,coalesce(d.rating,0),coalesce(d.caption,''),coalesce(n.tags,'[]'),
                   d.corrected,coalesce(d.utc_offset,0)
            FROM visible_assets a JOIN sources s ON s.id=a.source
            LEFT JOIN annotations n ON n.source=a.source AND n.path=a.path
            LEFT JOIN photo_details d ON d.asset=a.asset_id
            WHERE s.account=$account AND s.preview AND s.media AND s.expires>unixepoch('subsec')*1000
              AND a.source=$source AND a.fingerprint=$key AND NOT a.video
              AND NOT EXISTS(SELECT 1 FROM sealed_versions x WHERE x.account=s.account AND
                (x.fingerprint=a.fingerprint OR x.physical=a.physical AND x.version=a.version))
            """, r => new SavedFields(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetString(4),
                r.GetString(5), r.IsNull(6) ? null : r.GetInt64(6), r.GetInt32(7)), p =>
        {
            p.AddWithValue("$account", owner);
            p.AddWithValue("$source", source);
            p.AddWithValue("$key", key);
        }, ct) ?? throw new UnauthorizedAccessException();

    /// <summary>
    /// 核实当前可见资产后提交唯一一次交换, 使在途旧扫描无法覆盖已确认的新版本
    /// </summary>
    /// <param name="owner">授权账号</param>
    /// <param name="source">授权代次</param>
    /// <param name="key">写入前指纹</param>
    /// <param name="image">从授权媒体分片读取的完整字节</param>
    /// <param name="replace">仅提交一段受限变更的文件服务调用</param>
    /// <param name="ct">交换前的取消信号</param>
    /// <param name="recovery">为空表示写回, 非空时只执行已核验的同版本恢复</param>
    /// <returns>备份名及新指纹, 无变更时返回当前指纹</returns>
    internal async Task<JsonObject> CommitWritebackAsync(long owner, string source, string key, byte[] image,
        Func<JsonObject, CancellationToken, Task<JsonObject>> replace, CancellationToken ct, JsonObject? recovery = null)
    {
        var fields = await SavedFieldsAsync(owner, source, key, ct);
        if (Path.GetExtension(fields.Path).ToLowerInvariant() is not (".jpg" or ".jpeg") ||
            !fields.Version.EndsWith("/" + image.Length, StringComparison.Ordinal))
        {
            throw new InvalidDataException();
        }
        var tags = JsonNode.Parse(fields.Tags)!.AsArray().Select(v => v!.ToString()).ToArray();
        var patch = recovery != null ? await RecoveryPatchAsync(owner, fields.Asset, key, image, recovery, ct) :
            JpegWriteback.Patch(image, fields.Rating, fields.Caption, tags, fields.Corrected is { } instant
            ? DateTimeOffset.FromUnixTimeMilliseconds(instant).ToOffset(TimeSpan.FromMinutes(fields.Offset)) : null);
        if (patch is null)
        {
            return new JsonObject { ["key"] = key, ["unchanged"] = true };
        }
        var expected = image.Length - patch["remove"]!.GetValue<int>() + Convert.FromBase64String(patch["insert"]!.ToString()).Length;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(16));
        return await WithVersionLockAsync(async () =>
        {
            if (fields != await SavedFieldsAsync(owner, source, key, timeout.Token))
            {
                throw new InvalidDataException();
            }
            var operation = recovery?["operation"]?.ToString() ?? Guid.NewGuid().ToString("N");
            await RecordWritebackAsync(owner, fields.Asset, key, operation, recovery != null, image.Length, patch, timeout.Token);
            // 在 SQLite 事务之外等待文件服务, 对方也会逐项复核版本, 账号和过期时间
            var row = await replace(patch, timeout.Token);
            if (row["path"]?.ToString() != fields.Path || row["key"]?.ToString() is not { Length: 64 } next ||
                key == next || !next.All(char.IsAsciiHexDigit) || row["size"]?.GetValue<long>() != expected ||
                row["modified"]?.GetValue<long>() is not (> 0 and var modified) || row["backup"]?.ToString() is not { } backup ||
                Path.GetFileName(backup) != backup || !backup.EndsWith(".bak", StringComparison.Ordinal))
            {
                throw new InvalidDataException();
            }
            await db.ExecuteInWriteTransactionAsync(async (tx, stop) =>
            {
                if (await tx.QueryScalarInt64Async("""
                    SELECT count(*) FROM visible_assets a JOIN sources s ON s.id=a.source
                    WHERE a.asset_id=$asset AND s.account=$account AND a.source=$source AND a.fingerprint=$key
                    AND a.path=$path AND a.version=$version AND s.preview AND s.media AND s.expires>unixepoch('subsec')*1000
                    """, p =>
                {
                    p.AddWithValue("$asset", fields.Asset);
                    p.AddWithValue("$account", owner);
                    p.AddWithValue("$source", source);
                    p.AddWithValue("$key", key);
                    p.AddWithValue("$path", fields.Path);
                    p.AddWithValue("$version", fields.Version);
                }, stop) != 1)
                {
                    throw new UnauthorizedAccessException();
                }
                if (await tx.ExecuteAsync(recovery == null ? """
                    UPDATE jpeg_recovery SET phase='written',updated_key=$next,backup=$backup
                    WHERE operation=$operation AND asset=$asset AND phase='writing'
                    """ : """
                    UPDATE jpeg_recovery SET phase='restored',restored_key=$next,restored_backup=$backup
                    WHERE operation=$operation AND asset=$asset AND phase='restoring'
                    """, p =>
                {
                    p.AddWithValue("$operation", operation);
                    p.AddWithValue("$asset", fields.Asset);
                    p.AddWithValue("$next", next);
                    p.AddWithValue("$backup", backup);
                }, stop) != 1)
                {
                    throw new InvalidDataException();
                }
                // 确认交换后不再受浏览器取消影响, 像素完全相同, 已有特征和人工确认仍属于同一资产
                await tx.ExecuteAsync("""
                    PRAGMA defer_foreign_keys=ON;
                    UPDATE features SET version=$version WHERE source=$source AND path=$path;
                    UPDATE model_work SET version=$version,epoch=epoch+1,lease=0 WHERE source=$source AND path=$path;
                    UPDATE assets SET version=$version,fingerprint=$next,physical=$physical,pending_key=NULL,legacy_completed=0
                      WHERE asset_id=$asset;
                    UPDATE sources SET revision=revision+1,epoch=epoch+1,due=0,lease=0,failures=0,cursor='start' WHERE id=$source;
                    DELETE FROM pending_entries WHERE source=$source;
                    DELETE FROM pending_removed WHERE source=$source;
                    """, p =>
                {
                    p.AddWithValue("$source", source);
                    p.AddWithValue("$asset", fields.Asset);
                    p.AddWithValue("$path", fields.Path);
                    p.AddWithValue("$next", next);
                    p.AddWithValue("$version", $"{modified}/{expected}");
                    p.AddWithValue("$physical", (object?)row["identity"]?.ToString() ?? DBNull.Value);
                }, stop);
            }, CancellationToken.None);
            Features.Clear();
            return new JsonObject { ["key"] = next, ["backup"] = backup, ["operation"] = operation };
        }, timeout.Token);
    }
}
