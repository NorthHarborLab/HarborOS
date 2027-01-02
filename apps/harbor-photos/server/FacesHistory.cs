using MistyBerry.Sqlite;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 保留最近一次人物纠错涉及的标注, 授权收回或永久删除观测时同时失效
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 在修改前记录两个相关人物的关系和人工选择, 从不复制图片或描述向量
    /// </summary>
    /// <param name="tx">当前纠错事务</param>
    /// <param name="account">标注所属账号</param>
    /// <param name="from">原人物编号</param>
    /// <param name="to">可选的目标人物编号</param>
    /// <param name="created">本次拆分创建的人物编号, 供撤销时清理</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>暂存任务</returns>
    private static Task CaptureFacesAsync(SqliteWriteSession tx, long account, string from, string to, string? created, CancellationToken ct) =>
        tx.ExecuteAsync("""
            INSERT OR REPLACE INTO face_undo(account,persons,marks,exclusions,created,original)
            SELECT $account,
              (SELECT json_group_array(json_array(id,name,alias,hidden,cover)) FROM people
               WHERE account=$account AND id IN ($from,$to)),
              (SELECT json_group_array(json_array(x.face,x.person,x.confirmed,x.ignored,x.crop,x.suggestion)) FROM face_matches x
               JOIN people p ON p.id=x.person WHERE p.account=$account AND (x.person=$from OR x.suggestion=$from)),
              (SELECT json_group_array(json_array(first,second)) FROM face_exclusions
               WHERE first=$from OR second=$from),$created,$from
            """, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$from", from);
            p.AddWithValue("$to", to);
            p.AddWithValue("$created", (object?)created ?? DBNull.Value);
        }, ct);

    /// <summary>
    /// 原地撤销上一次人工编辑, 只允许当前账号仍获准处理的观测参与恢复
    /// </summary>
    /// <param name="tx">同一写事务</param>
    /// <param name="account">发起撤销的账号</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>有有效历史且全部还原时为真</returns>
    private static async Task<bool> UndoFacesAsync(SqliteWriteSession tx, long account, CancellationToken ct)
    {
        var valid = await tx.QueryScalarInt64Async("""
            SELECT count(*) FROM face_undo u WHERE account=$account
              AND json_array_length(marks)=(SELECT count(*) FROM json_each(u.marks) m
                JOIN face_matches x ON x.face=m.value->>0 JOIN assets a ON x.asset=a.asset_id
                JOIN sources s ON a.source=s.id AND s.account=$account AND s.expires>unixepoch('subsec')*1000)
            """, p => p.AddWithValue("$account", account), ct);
        if (valid == 0)
        {
            return false;
        }
        await tx.ExecuteAsync("""
            INSERT INTO people(id,account,name,alias,hidden,cover)
              SELECT m.value->>0,$account,m.value->>1,m.value->>2,m.value->>3,m.value->>4
              FROM face_undo u,json_each(u.persons) m WHERE u.account=$account
            ON CONFLICT(id) DO UPDATE SET name=excluded.name,alias=excluded.alias,hidden=excluded.hidden,
              cover=excluded.cover WHERE people.account=$account;
            UPDATE face_matches SET person=m.value->>1,confirmed=m.value->>2,ignored=m.value->>3,
              crop=m.value->>4,suggestion=m.value->>5
              FROM face_undo u,json_each(u.marks) m WHERE u.account=$account AND face=m.value->>0;
            DELETE FROM face_exclusions WHERE first=(SELECT original FROM face_undo WHERE account=$account)
              OR second=(SELECT original FROM face_undo WHERE account=$account);
            INSERT OR IGNORE INTO face_exclusions(first,second) SELECT m.value->>0,m.value->>1
              FROM face_undo u,json_each(u.exclusions) m WHERE u.account=$account
              AND EXISTS(SELECT 1 FROM people WHERE account=$account AND id=m.value->>0)
              AND EXISTS(SELECT 1 FROM people WHERE account=$account AND id=m.value->>1);
            DELETE FROM people WHERE account=$account AND id=(SELECT created FROM face_undo WHERE account=$account)
              AND NOT EXISTS(SELECT 1 FROM face_matches WHERE person=people.id);
            DELETE FROM face_undo WHERE account=$account;
            """, p => p.AddWithValue("$account", account), ct);
        return true;
    }
}
