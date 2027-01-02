using System.Text.Json.Nodes;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 维护按账号独立的可读代和后台写入代, 只切换索引槽位
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 返回前台操作凭据和覆盖进度, 用字符串保留完整的随机代次
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="ct">取消信号</param>
    /// <returns>已启用的索引状态, 未启用时为空</returns>
    internal Task<JsonObject?> SemanticStateAsync(long account, CancellationToken ct) =>
        db.QuerySingleOrDefaultAsync("""
            SELECT CAST(coalesce(o.building_generation,o.generation) AS TEXT),
                CASE WHEN o.building_generation IS NOT NULL THEN 'building' WHEN o.backup THEN 'backup' ELSE 'active' END,
                count(i.asset),count(w.asset),
                (SELECT count(*) FROM semantic_unreadable u JOIN semantic_assets a ON a.asset=u.asset WHERE a.owner=o.account)
            FROM semantic_settings o LEFT JOIN semantic_writers w ON w.owner=o.account
            LEFT JOIN semantic_vectors i ON i.asset=w.asset AND i.slot=w.slot AND i.owner=w.owner
            WHERE o.account=$account AND o.model=$model GROUP BY o.account
            """, r => new JsonObject
            {
                ["ticket"] = r.GetString(0), ["phase"] = r.GetString(1),
                ["ready"] = r.GetInt64(2), ["total"] = r.GetInt64(3), ["unreadable"] = r.GetInt64(4)
            }, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$model", ClipModel.Profile);
            }, ct);

    /// <summary>
    /// 在同一事务内核验前台快照, 追平条件和账号, 仅重置图文阶段
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="action">请求的索引操作</param>
    /// <param name="ticket">前台读取的写入代次</param>
    /// <param name="ct">取消信号</param>
    /// <returns>状态变更是否成功, 拒绝陈旧或未完成的切换</returns>
    internal Task<bool> ChangeSemanticAsync(long account, string action, string ticket, CancellationToken ct) =>
        db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var transition = action switch
            {
                "rebuild" => "SET building_generation=random() WHERE building_generation IS NULL AND NOT backup",
                "activate" => """
                    SET active=1-active,generation=building_generation,building_generation=NULL,backup=1
                    WHERE building_generation IS NOT NULL AND EXISTS(SELECT 1 FROM semantic_writers WHERE owner=$account)
                    AND NOT EXISTS(SELECT 1 FROM semantic_writers w WHERE w.owner=$account
                      AND NOT EXISTS(SELECT 1 FROM semantic_vectors i WHERE i.owner=w.owner AND i.asset=w.asset AND i.slot=w.slot))
                    """,
                "rollback" => "SET active=1-active,generation=random(),backup=0 WHERE backup",
                "cancelRebuild" => "SET building_generation=NULL,generation=random() WHERE building_generation IS NOT NULL",
                "dropBackup" => "SET backup=0 WHERE backup",
                _ => throw new InvalidDataException()
            };
            // 响应丢失时仅在结果代次和阶段仍相同时重放成功, 后续状态变化不能被旧操作覆盖。
            if (await tx.QueryScalarInt64Async("""
                SELECT count(*) FROM semantic_transitions r JOIN semantic_settings s ON r.account=s.account
                WHERE r.account=$account AND r.action=$action AND r.ticket=$ticket AND s.model=$model
                  AND r.resulting=CAST(coalesce(s.building_generation,s.generation) AS TEXT)
                  AND CASE $action WHEN 'activate' THEN s.backup WHEN 'rebuild' THEN s.building_generation IS NOT NULL
                    ELSE s.building_generation IS NULL AND NOT s.backup END
                """, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$action", action);
                p.AddWithValue("$ticket", ticket);
                p.AddWithValue("$model", ClipModel.Profile);
            }, token) == 1)
            {
                return true;
            }
            if (await tx.ExecuteAsync("UPDATE semantic_settings " + transition +
                " AND account=$account AND model=$model AND CAST(coalesce(building_generation,generation) AS TEXT)=$ticket", p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$model", ClipModel.Profile);
                p.AddWithValue("$ticket", ticket);
            }, token) != 1)
            {
                return false;
            }
            await tx.ExecuteAsync("""
                INSERT INTO semantic_transitions(account,action,ticket,resulting)
                SELECT account,$action,$ticket,CAST(coalesce(building_generation,generation) AS TEXT)
                FROM semantic_settings WHERE account=$account;
                DELETE FROM semantic_transitions WHERE account=$account AND at<unixepoch()-604800;
                """, p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$action", action);
                p.AddWithValue("$ticket", ticket);
            }, token);
            if (action is "cancelRebuild" or "dropBackup" or "rollback")
            {
                await tx.ExecuteAsync("""
                    DELETE FROM semantic_vectors WHERE owner=$account AND slot<>(
                      SELECT active FROM semantic_settings WHERE account=$account)
                    """, p => p.AddWithValue("$account", account), token);
            }
            if (action is "rebuild" or "cancelRebuild" or "rollback")
            {
                await tx.ExecuteAsync("""
                    DELETE FROM semantic_retries WHERE owner=$account;
                    UPDATE renders SET done=(done&~256) | CASE WHEN NOT $rebuild AND EXISTS(
                      SELECT 1 FROM semantic_images i WHERE i.asset=renders.asset AND i.owner=$account)
                      THEN 256 ELSE 0 END WHERE account=$account;
                    """, p =>
                {
                    p.AddWithValue("$account", account);
                    p.AddWithValue("$rebuild", action == "rebuild");
                }, token);
            }
            return true;
        }, ct);
}
