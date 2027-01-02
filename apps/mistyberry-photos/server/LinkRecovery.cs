using System.Text.Json.Nodes;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 核对内核的实际外链列表和本机未完成的撤销, 不保存链接地址和访问凭据
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 首次仅允许撤销本人仍持有的链接, 重试只能复核相同账号的已确认操作
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="id">内核签发的链接编号</param>
    /// <param name="active">内核返回的当前账号有效链接</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>仍需请求内核撤销时为真</returns>
    internal async Task<bool> StartRevocationAsync(long account, string id, JsonArray active, CancellationToken ct)
    {
        if (account <= 0 || !Guid.TryParseExact(id, "N", out _))
        {
            throw new UnauthorizedAccessException();
        }
        if (active.Any(row => row!["id"]!.ToString() == id))
        {
            await db.ExecuteWriteAsync("INSERT OR IGNORE INTO link_revocations(account,link) VALUES($owner,$id)", p =>
            {
                p.AddWithValue("$owner", account);
                p.AddWithValue("$id", id);
            }, ct);
            return true;
        }
        if (await db.QueryScalarInt64Async("SELECT count(*) FROM link_revocations WHERE account=$owner AND link=$id", p =>
        {
            p.AddWithValue("$owner", account);
            p.AddWithValue("$id", id);
        }, ct) != 1)
        {
            throw new UnauthorizedAccessException();
        }
        return false;
    }

    /// <summary>
    /// 内核回复丢失后从本人实际授权表确认链接消失, 在同一事务补做上传隔离与分片回收
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="active">本账号完整有效链接快照</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>完成核对的异步任务</returns>
    internal Task ReconcileRevocationsAsync(long account, JsonArray active, CancellationToken ct)
    {
        var ids = new JsonArray([.. active.Select(row => (JsonNode)JsonValue.Create(row!["id"]!.GetValue<string>())!)]);
        return db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            await tx.ExecuteAsync("""
                INSERT OR REPLACE INTO backup_revoked
                  SELECT link,unixepoch()+120 FROM link_revocations WHERE account=$owner AND completed=0
                  AND link NOT IN (SELECT value FROM json_each($ids));
                DELETE FROM backup_parts WHERE link IN (
                  SELECT link FROM link_revocations WHERE account=$owner AND completed=0
                  AND link NOT IN (SELECT value FROM json_each($ids)))
                  AND source IN (SELECT id FROM sources WHERE account=$owner);
                UPDATE link_revocations SET completed=unixepoch() WHERE account=$owner AND completed=0
                  AND link NOT IN (SELECT value FROM json_each($ids));
                DELETE FROM link_revocations WHERE account=$owner AND completed>0 AND completed<unixepoch()-604800;
                """, p =>
            {
                p.AddWithValue("$owner", account);
                p.AddWithValue("$ids", ids.ToJsonString());
            }, token);
            return true;
        }, ct);
    }
}
