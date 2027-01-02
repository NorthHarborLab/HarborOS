using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 按账号存储客户端封装的密钥和不可变密文分片
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 读取封装头或校验主密钥派生的操作凭证
    /// </summary>
    /// <param name="account">登录账号</param>
    /// <param name="proof">可选操作凭证</param>
    /// <param name="ct">取消信号</param>
    /// <returns>密钥封装头</returns>
    internal async Task<string?> VaultHeaderAsync(long account, string? proof, CancellationToken ct)
    {
        var value = await db.QuerySingleOrDefaultAsync("SELECT header,verifier FROM vault_keys WHERE account=$account",
            r => new { Header = r.GetString(0), Hash = r.GetBytes(1) }, p => p.AddWithValue("$account", account), ct);
        if (proof is not null && (value is null || !CryptographicOperations.FixedTimeEquals(value.Hash,
            SHA256.HashData(Encoding.UTF8.GetBytes(proof)))))
        {
            throw new UnauthorizedAccessException();
        }
        return value?.Header;
    }

    /// <summary>
    /// 只允许首次创建或已解锁后的封装更新
    /// </summary>
    /// <param name="account">登录账号</param>
    /// <param name="header">加密封装</param>
    /// <param name="proof">客户端操作凭证</param>
    /// <param name="create">是否首次创建</param>
    /// <param name="ct">取消信号</param>
    /// <returns>更新数量</returns>
    internal Task<int> VaultKeyAsync(long account, string header, string proof, bool create, CancellationToken ct)
    {
        if (header.Length is < 100 or > 2048 || proof.Length != 64 || !proof.All(char.IsAsciiHexDigit))
        {
            throw new ArgumentException();
        }
        return db.ExecuteWriteAsync(create ? "INSERT OR IGNORE INTO vault_keys VALUES($account,$header,$hash)" :
            "UPDATE vault_keys SET header=$header WHERE account=$account AND verifier=$hash", p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$header", header);
            p.AddWithValue("$hash", SHA256.HashData(Encoding.UTF8.GetBytes(proof)));
        }, ct);
    }

    /// <summary>
    /// 分页读取已提交的加密描述
    /// </summary>
    /// <param name="account">登录账号</param>
    /// <param name="offset">起始位置</param>
    /// <param name="ct">取消信号</param>
    /// <returns>已封存的条目</returns>
    internal async Task<JsonArray> VaultListAsync(long account, int offset, CancellationToken ct)
    {
        var items = await db.QueryListAsync("""
            SELECT id,meta,total FROM vault_items WHERE account=$account AND ready=1
            ORDER BY created DESC,id LIMIT 24 OFFSET $offset
            """, r => new JsonObject { ["id"] = r.GetString(0), ["meta"] = r.GetString(1), ["total"] = r.GetInt32(2) }, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$offset", offset);
        }, ct);
        return new JsonArray([.. items]);
    }

    /// <summary>
    /// 开始临时写入, 回收超过一天的未完成密文
    /// </summary>
    /// <param name="account">登录账号</param>
    /// <param name="id">随机条目标识</param>
    /// <param name="meta">加密描述</param>
    /// <param name="total">分片数量</param>
    /// <param name="ct">取消信号</param>
    /// <returns>创建结果</returns>
    internal async Task<bool> VaultStartAsync(long account, string id, string meta, int total, CancellationToken ct)
    {
        if (total is < 1 or > 16384 || meta.Length is < 40 or > 180000 || Convert.FromBase64String(meta).Length < 28)
        {
            throw new ArgumentException();
        }
        await db.ExecuteWriteAsync("DELETE FROM vault_items WHERE account=$account AND ready=0 AND created<unixepoch()-86400",
            p => p.AddWithValue("$account", account), ct);
        var inserted = await db.ExecuteWriteAsync("INSERT OR IGNORE INTO vault_items(account,id,meta,total) VALUES($account,$id,$meta,$total)", p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$id", id);
            p.AddWithValue("$meta", meta);
            p.AddWithValue("$total", total);
        }, ct);
        return inserted == 1 && await db.QuerySingleOrDefaultAsync(
            "SELECT meta FROM vault_items WHERE account=$account AND id=$id AND ready=0", row => row.GetString(0), p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$id", id);
            }, ct) == meta;
    }

    /// <summary>
    /// 写入未提交版本的唯一分片并回读实际持久化内容
    /// </summary>
    /// <param name="account">登录账号</param>
    /// <param name="id">密文条目</param>
    /// <param name="part">从零开始的序号</param>
    /// <param name="bytes">写入内容, 空引用表示只读</param>
    /// <param name="ct">取消信号</param>
    /// <returns>持久化密文</returns>
    internal async Task<string> VaultPartAsync(long account, string id, int part, byte[]? bytes, CancellationToken ct)
    {
        if (bytes is not null && (bytes.Length is < 29 or > 131100 || await db.ExecuteWriteAsync("""
            INSERT OR IGNORE INTO vault_parts SELECT account,id,$part,$bytes FROM vault_items
              WHERE account=$account AND id=$id AND ready=0 AND $part>=0 AND $part<total
              AND ($part=total-1 OR length($bytes)=131100)
            """, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$id", id);
            p.AddWithValue("$part", part);
            p.AddWithValue("$bytes", bytes);
        }, ct) != 1))
        {
            throw new InvalidDataException();
        }
        return await db.QuerySingleOrDefaultAsync("SELECT data FROM vault_parts WHERE account=$account AND id=$id AND part=$part",
            r => Convert.ToBase64String(r.GetBytes(0)), p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$id", id);
            p.AddWithValue("$part", part);
        }, ct) ?? throw new InvalidDataException();
    }

    /// <summary>
    /// 原子发布完整密文并移除对应原件的可检索数据, 恢复独立密文时无需绑定原件
    /// </summary>
    /// <param name="account">登录账号</param>
    /// <param name="id">密文条目</param>
    /// <param name="size">已验证的原始字节数</param>
    /// <param name="source">可选来源</param>
    /// <param name="key">可选版本</param>
    /// <param name="ct">取消信号</param>
    /// <returns>提交是否成功</returns>
    internal Task<bool> VaultCommitAsync(long account, string id, long size, string? source, string? key, CancellationToken ct) =>
        WithVersionLockAsync(() => db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            if (await tx.ExecuteAsync("""
                UPDATE vault_items SET ready=1 WHERE id=$id AND account=$account AND ready=0
                  AND total=(SELECT count(*) FROM vault_parts WHERE account=$account AND id=$id)
                  AND $size=(SELECT sum(length(data)-28) FROM vault_parts WHERE account=$account AND id=$id)
                """, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$id", id);
                p.AddWithValue("$size", size);
            }, token) != 1)
            {
                return false;
            }
            if (source is null && key is null)
            {
                return true;
            }
            if (await tx.ExecuteAsync("""
                INSERT OR IGNORE INTO sealed_versions SELECT s.account,a.fingerprint,a.physical,a.version
                FROM assets a JOIN sources s ON s.id=a.source WHERE a.source=$source AND a.fingerprint=$key
                AND s.account=$account AND s.expires>unixepoch('subsec')*1000
                """, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$source", source);
                p.AddWithValue("$key", key);
            }, token) != 1)
            {
                throw new InvalidDataException();
            }
            await tx.ExecuteAsync("""
                DELETE FROM annotations WHERE (source,path) IN (SELECT a.source,a.path FROM assets a JOIN sources s ON a.source=s.id
                 JOIN sealed_versions x ON x.account=s.account WHERE s.account=$account AND x.fingerprint=$key
                 AND (a.fingerprint=x.fingerprint OR (x.physical=a.physical AND x.version=a.version)));
                DELETE FROM assets WHERE asset_id IN (SELECT a.asset_id FROM assets a JOIN sources s ON a.source=s.id
                 JOIN sealed_versions x ON x.account=s.account WHERE s.account=$account AND x.fingerprint=$key
                 AND (a.fingerprint=x.fingerprint OR (x.physical=a.physical AND x.version=a.version)));
                """, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$key", key);
            }, token);
            return true;
        }, ct), ct);
}

/// <summary>
/// 为私密相册提供密文传输与最终原件核验
/// </summary>
internal static partial class GalleryApi
{
    /// <summary>
    /// 注册按当前登录账号隔离的密文接口
    /// </summary>
    /// <param name="app">应用主机</param>
    /// <param name="store">相册存储</param>
    /// <param name="sources">实时授权</param>
    /// <param name="sdk">文件服务客户端</param>
    private static void MapVault(WebApplication app, PhotoStore store, SourceClient sources, MistyBerryKernelSdkClient sdk)
    {
        app.MapPost("/vault", async (HttpContext ctx, CancellationToken ct) =>
        {
            var account = Account(ctx);
            if (account <= 0 || ctx.Request.ContentLength is null or > 262144)
            {
                throw new UnauthorizedAccessException();
            }
            var input = await InputAsync(ctx);
            var action = input["action"]?.ToString();
            var proof = input["proof"]?.ToString() ?? "";
            var header = await store.VaultHeaderAsync(account, action is "header" or "create" ? null : proof, ct);
            var result = new JsonObject();
            if (action == "header")
            {
                result["header"] = header;
                result["account"] = account.ToString();
            }
            else if (action is "create" or "rewrap")
            {
                if (await store.VaultKeyAsync(account, input["header"]?.ToString() ?? "", proof, action == "create", ct) != 1)
                {
                    return Results.Conflict();
                }
            }
            else if (action == "list")
            {
                result["items"] = await store.VaultListAsync(account, input["offset"]?.GetValue<int>() ?? 0, ct);
            }
            else if (input["id"]?.ToString() is not { } id || !Guid.TryParseExact(id, "N", out _))
            {
                return Results.BadRequest();
            }
            else if (action == "start")
            {
                if (!await store.VaultStartAsync(account, id, input["meta"]?.ToString() ?? "", input["total"]?.GetValue<int>() ?? 0, ct))
                {
                    return Results.Conflict();
                }
            }
            else if (action == "part")
            {
                result["data"] = await store.VaultPartAsync(account, id, input["part"]?.GetValue<int>() ?? -1,
                    input["data"] is null ? null : Convert.FromBase64String(input["data"]!.ToString()), ct);
            }
            else if (action == "commit")
            {
                var source = input["source"]?.ToString();
                var key = input["key"]?.ToString();
                var size = input["size"]?.GetValue<long>() ?? 0;
                if (source is not null || key is not null)
                {
                    var hash = await BackupHashAsync(account, source ?? "", key ?? "", sources.ListAsync,
                        (path, token) => sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Get, path,
                            completionOption: HttpCompletionOption.ResponseHeadersRead, ct: token), ct);
                    if (hash["digest"]!.ToString() != input["digest"]?.ToString() || hash["size"]!.GetValue<long>() != size)
                    {
                        return Results.Conflict();
                    }
                    using var body = new StringContent(new JsonObject { ["source"] = source, ["key"] = key }.ToJsonString(),
                        Encoding.UTF8, "application/json");
                    using var revoked = await sdk.InvokeAppServiceAsync("local-files", "sources", HttpMethod.Post,
                        "shares/restrict", body, ct: ct);
                }
                if (!await store.VaultCommitAsync(account, id, size, source, key, ct))
                {
                    return Results.Conflict();
                }
            }
            else
            {
                return Results.BadRequest();
            }
            return Results.Json(result, PhotoJson.Default.JsonObject);
        });
    }
}
