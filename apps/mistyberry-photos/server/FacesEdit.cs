using System.Text.Json.Nodes;
using MistyBerry.Sqlite;

namespace MistyBerry.Photos.Server;

/// <summary>
/// 以不可复用的人脸编号管理手工标记, 身份和排除关系
/// </summary>
internal sealed partial class PhotoStore
{
    /// <summary>
    /// 确保操作涉及的人物有且仅有属于当前账号的有效资产
    /// </summary>
    /// <param name="tx">当前相册事务</param>
    /// <param name="account">个人相册账号</param>
    /// <param name="id">人物编号</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>当前账号存在对应的有效人物时为真</returns>
    private static async Task<bool> HasPersonAsync(SqliteWriteSession tx, long account, string id, CancellationToken ct) =>
        await tx.QueryScalarInt64Async("""
            SELECT count(*) FROM people p WHERE p.id=$id AND p.account=$account AND EXISTS(
              SELECT 1 FROM face_matches WHERE person=p.id
            ) AND NOT EXISTS(
              SELECT 1 FROM face_matches x JOIN assets a ON a.asset_id=x.asset JOIN sources s ON s.id=a.source
              WHERE x.person=p.id AND (s.account!=$account OR s.expires<=unixepoch('subsec')*1000))
            """, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$id", id);
        }, ct) == 1;

    /// <summary>
    /// 手动框选不创建可用于生物特征比对的向量, 仅写入明确指向的有效版本
    /// </summary>
    /// <param name="tx">本次整理事务</param>
    /// <param name="account">操作账号</param>
    /// <param name="input">含当前照片引用和归一化框的请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>照片和可选目标均可用且写入成功时为真</returns>
    private static async Task<bool> AddFaceAsync(SqliteWriteSession tx, long account, JsonObject input, CancellationToken ct)
    {
        var id = input["target"]?.ToString() ?? "";
        var name = input["name"]?.ToString().Trim() ?? "";
        if (id.Length > 0 && !await HasPersonAsync(tx, account, id, ct))
        {
            return false;
        }
        var crop = FaceCrop(input["crop"]);
        var asset = await tx.QueryScalarInt64Async("""
            SELECT coalesce(max(a.asset_id),0) FROM assets a JOIN sources s ON s.id=a.source
            WHERE a.source=$source AND a.fingerprint=$key AND s.account=$account AND s.expires>unixepoch('subsec')*1000
              AND (SELECT count(*) FROM face_matches WHERE asset=a.asset_id)<128
            """, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$source", input["source"]?.ToString() ?? "");
            p.AddWithValue("$key", input["key"]?.ToString() ?? "");
        }, ct);
        if (asset == 0)
        {
            return false;
        }
        await tx.ExecuteAsync("""
            DELETE FROM face_undo WHERE account=$account;
            INSERT OR IGNORE INTO people(id,account,name) VALUES($id,$account,nullif($name,''));
            INSERT INTO face_matches(face,asset,person,model,crop,confirmed)
              VALUES($face,$asset,$id,'manual',$crop,1);
            """, p =>
        {
            p.AddWithValue("$face", Guid.NewGuid().ToString("N"));
            p.AddWithValue("$id", id.Length > 0 ? id : Guid.NewGuid().ToString("N"));
            p.AddWithValue("$account", account);
            p.AddWithValue("$name", name);
            p.AddWithValue("$asset", asset);
            p.AddWithValue("$crop", crop);
        }, ct);
        return true;
    }

    /// <summary>
    /// 在相同的写事务中核验来源和目标, 再按独立人脸编号或选中的照片集合进行更正
    /// </summary>
    /// <param name="tx">与收藏标签共享的整理事务</param>
    /// <param name="account">操作账号</param>
    /// <param name="input">动作, 目标和版本引用</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>有权修改且操作完成时为真</returns>
    private static async Task<bool> EditFacesAsync(SqliteWriteSession tx, long account, JsonObject input, CancellationToken ct)
    {
        var action = input["action"]?.ToString();
        if (action == "undo")
        {
            return await UndoFacesAsync(tx, account, ct);
        }
        if (action == "draw")
        {
            return await AddFaceAsync(tx, account, input, ct);
        }
        var from = input["id"]?.ToString() ?? "";
        var to = input["target"]?.ToString() ?? "";
        var face = input["face"]?.ToString() ?? "";
        var alias = input["alias"]?.ToString().Trim() ?? "";
        if (alias.Length > 80 || alias.Any(char.IsControl) || !await HasPersonAsync(tx, account, from, ct))
        {
            return false;
        }
        if (action is "move" or "merge" or "reject")
        {
            if (from == to || !await HasPersonAsync(tx, account, to, ct))
            {
                return false;
            }
        }
        else
        {
            to = action == "split" ? Guid.NewGuid().ToString("N") : "";
        }
        if (action == "merge" && await tx.QueryScalarInt64Async("""
            SELECT count(*) FROM face_exclusions WHERE first=min($from,$to) AND second=max($from,$to)
            """, p =>
        {
            p.AddWithValue("$from", from);
            p.AddWithValue("$to", to);
        }, ct) != 0 && input["override"]?.GetValue<bool>() != true)
        {
            return false;
        }
        var crop = action == "crop" ? FaceCrop(input["crop"]) : "[]";
        var items = (input["items"] as JsonArray ?? []).ToJsonString();
        var marks = (input["faces"] as JsonArray ?? []).ToJsonString();
        var name = input["name"]?.ToString().Trim() ?? "";
        var profile = action switch
        {
            "profile" => "name=nullif($name,''),alias=nullif($alias,'')",
            "hide" => "hidden=1",
            "show" => "hidden=0",
            "cover" when face.Length > 0 => "cover=$face",
            _ => null
        };
        if (action is "cover" or "crop" && (face.Length == 0 ||
            await tx.QueryScalarInt64Async("SELECT count(*) FROM face_matches WHERE face=$face AND person=$from AND ignored=0", p =>
            {
                p.AddWithValue("$face", face);
                p.AddWithValue("$from", from);
            }, ct) == 0))
        {
            return false;
        }
        await CaptureFacesAsync(tx, account, from, to, action == "split" ? to : null, ct);
        if (profile is not null)
        {
            await tx.ExecuteAsync($"UPDATE people SET {profile} WHERE account=$account AND id=$from", p =>
            {
                p.AddWithValue("$from", from);
                p.AddWithValue("$account", account);
                p.AddWithValue("$name", name);
                p.AddWithValue("$alias", alias);
                p.AddWithValue("$face", face);
            }, ct);
            return true;
        }
        if (action == "reject")
        {
            await tx.ExecuteAsync("""
                INSERT OR IGNORE INTO face_exclusions VALUES(min($from,$to),max($from,$to));
                UPDATE face_matches SET suggestion=NULL WHERE (person=$from AND suggestion=$to) OR (person=$to AND suggestion=$from);
                """, p =>
            {
                p.AddWithValue("$from", from);
                p.AddWithValue("$to", to);
            }, ct);
            return true;
        }
        if (action == "split")
        {
            await tx.ExecuteAsync("INSERT INTO people(id,account,name) VALUES($to,$account,nullif($name,''))", p =>
            {
                p.AddWithValue("$account", account);
                p.AddWithValue("$to", to);
                p.AddWithValue("$name", name);
            }, ct);
        }
        var statement = action switch
        {
            "merge" => "UPDATE face_matches SET person=$to,confirmed=1,suggestion=NULL",
            "split" or "move" => "UPDATE face_matches SET person=$to,confirmed=1,suggestion=NULL,ignored=0",
            "crop" => "UPDATE face_matches SET crop=$crop,confirmed=1,suggestion=NULL",
            "confirm" => "UPDATE face_matches SET confirmed=1,suggestion=NULL",
            "dismiss" => "UPDATE face_matches SET ignored=1,confirmed=1,suggestion=NULL",
            "restore" => "UPDATE face_matches SET ignored=0,confirmed=1",
            "ignore" => "DELETE FROM face_matches",
            _ => throw new ArgumentException()
        };
        var changed = await tx.ExecuteAsync(statement + """
             WHERE person=$from AND ($all OR face=$face OR face IN (SELECT value FROM json_each($marks))
               OR asset IN (SELECT a.asset_id FROM json_each($items) i
                  JOIN assets a ON a.source=i.value->>'source' AND a.fingerprint=i.value->>'key'
                  JOIN sources s ON s.id=a.source AND s.account=$account AND s.expires>unixepoch('subsec')*1000))
            """, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$crop", crop);
            p.AddWithValue("$from", from);
            p.AddWithValue("$to", to);
            p.AddWithValue("$all", action == "merge");
            p.AddWithValue("$items", items);
            p.AddWithValue("$marks", marks);
            p.AddWithValue("$face", face);
        }, ct);
        if (changed == 0)
        {
            throw new ArgumentException();
        }
        await tx.ExecuteAsync("""
            UPDATE people SET cover=NULL WHERE id=$from AND NOT EXISTS(
              SELECT 1 FROM face_matches WHERE person=$from AND face=people.cover AND ignored=0);
            DELETE FROM people WHERE id=$from AND NOT EXISTS(SELECT 1 FROM face_matches WHERE person=$from);
            """, p => p.AddWithValue("$from", from), ct);
        return true;
    }
}
