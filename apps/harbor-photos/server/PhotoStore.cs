using System.Text.Json.Nodes;
using Harbor.Sqlite;

namespace Harbor.Photos.Server;

/// <summary>
/// 绑定一次领取的目录任务
/// </summary>
/// <param name="Id">授权代次</param>
/// <param name="Epoch">租约序号</param>
/// <param name="Account">拥有账号</param>
/// <param name="Cursor">最近已提交的文件游标</param>
internal sealed record ScanLease(string Id, long Epoch, long Account, string Cursor);

/// <summary>
/// 维护相册私有目录队列和只读资产引用
/// </summary>
/// <param name="db">相册专用数据库</param>
internal sealed partial class PhotoStore(SqliteDatabase db)
{
    /// <summary>
    /// 当前 SQLite 运行时是否支持三字符全文匹配
    /// </summary>
    internal bool FullText { get; private set; }

    /// <summary>
    /// 应用内唯一的特征缓存
    /// </summary>
    internal FeatureIndex Features { get; } = new(db);

    /// <summary>
    /// 初始化可恢复的任务和原件引用表
    /// </summary>
    /// <param name="enableFullText">是否尝试启用全文索引</param>
    /// <returns>初始化任务</returns>
    internal async Task InitializeAsync(bool enableFullText = true)
    {
        await db.ApplyMigrationsAsync(SqliteEmbeddedMigrations.LoadFromAssembly(
            typeof(PhotoStore).Assembly, "Harbor.Photos.Server.Migrations."));
        FullText = false;
        if (enableFullText)
        {
            try
            {
                await db.ExecuteInWriteTransactionAsync(async (tx, token) =>
                {
                    await tx.ExecuteAsync("""
                        CREATE VIRTUAL TABLE IF NOT EXISTS path_search USING fts5(
                          path,content='assets',content_rowid='asset_id',tokenize='trigram'
                        );
                        """, null, token);
                    if (await tx.QueryScalarInt64Async(
                        "SELECT count(*) FROM sqlite_schema WHERE name='index_path'", null, token) == 0)
                    {
                        await tx.ExecuteAsync("""
                            INSERT INTO path_search(path_search) VALUES('rebuild');
                            CREATE TRIGGER index_path AFTER INSERT ON assets BEGIN
                              INSERT INTO path_search(rowid,path) VALUES(NEW.asset_id,NEW.path);
                            END;
                            CREATE TRIGGER remove_path AFTER DELETE ON assets BEGIN
                              INSERT INTO path_search(path_search,rowid,path) VALUES('delete',OLD.asset_id,OLD.path);
                            END;
                            """, null, token);
                    }
                });
                FullText = true;
                return;
            }
            catch (Microsoft.Data.Sqlite.SqliteException ex) when (
                ex.Message.Contains("no such module: fts5", StringComparison.Ordinal) ||
                ex.Message.Contains("no such tokenizer: trigram", StringComparison.Ordinal))
            {
                // 运行时缺少分词能力时保留精确子串查询
            }
        }
        await db.ExecuteWriteAsync("DROP TRIGGER IF EXISTS index_path; DROP TRIGGER IF EXISTS remove_path;");
    }

    /// <summary>
    /// 按权威许可快照增删目录, 清理记录与级联删除同一事务提交
    /// </summary>
    /// <param name="grants">内核返回的应用授权全集</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>对账任务</returns>
    /// <param name="first">首个保留的事件序号</param>
    /// <param name="last">快照前的事件水位</param>
    internal async Task ReconcileAsync(JsonArray grants, CancellationToken ct, long first = 0, long last = 0)
    {
        var changed = await db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var previous = await tx.QueryScalarInt64Async("SELECT coalesce(max(position),0) FROM progress", cancellationToken: token);
            if (last > 0 && previous > last)
            {
                return 0;
            }
            if (last > 0)
            {
                await tx.ExecuteAsync("""
                    INSERT INTO progress VALUES(1,$last,0,unixepoch('subsec')*1000)
                    ON CONFLICT(id) DO UPDATE SET position=$last,updated=excluded.updated,
                      resyncs=resyncs+CASE WHEN position<$first-1 THEN 1 ELSE 0 END
                    """, p =>
                {
                    p.AddWithValue("$last", last);
                    p.AddWithValue("$first", first);
                }, token);
            }
            return await tx.ExecuteAsync("""
            INSERT INTO cleanup SELECT id,unixepoch('subsec')*1000 FROM sources
              WHERE id NOT IN (SELECT value->>'id' FROM json_each($grants))
              ON CONFLICT DO NOTHING;
            DELETE FROM sources WHERE id IN (SELECT id FROM cleanup);
            INSERT INTO sources(id,account,expires,derive,large_video)
              SELECT value->>'id',value->>'account',value->>'expires',coalesce(value->>'derive',0),coalesce(value->>'largeVideo',0) FROM json_each($grants)
              WHERE value->>'id' NOT IN (SELECT id FROM cleanup)
              ON CONFLICT(id) DO UPDATE SET derive=excluded.derive,large_video=excluded.large_video
              WHERE derive!=excluded.derive OR large_video!=excluded.large_video;
            """, p => p.AddWithValue("$grants", grants.ToJsonString()), token);
        }, ct);
        if (changed > 0)
        {
            Features.Clear();
        }
    }

    /// <summary>
    /// 原子领取到期任务并隔离连续失败任务
    /// </summary>
    /// <param name="now">当前毫秒时间</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>有界租约或空</returns>
    internal Task<ScanLease?> ClaimAsync(long now, CancellationToken ct) =>
        db.ExecuteInWriteTransactionAsync((tx, token) => tx.QuerySingleOrDefaultAsync("""
            UPDATE sources SET epoch=epoch+1,lease=$now+30000
              WHERE id=(SELECT id FROM sources WHERE due<=$now AND lease<=$now
                AND expires>$now AND failures<5 ORDER BY due,id LIMIT 1)
              RETURNING id,epoch,account,cursor
            """, r => new ScanLease(r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.GetString(3)),
            p => p.AddWithValue("$now", now), token), ct);

    /// <summary>
    /// 只有当前仍有效的领取者能续租, 不得复活旧工作器
    /// </summary>
    /// <param name="job">目录任务</param>
    /// <param name="now">续租毫秒时间</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>是否成功续租</returns>
    internal async Task<bool> RenewAsync(ScanLease job, long now, CancellationToken ct) =>
        await db.ExecuteWriteAsync("""
            UPDATE sources SET lease=min(expires,$now+30000)
            WHERE id=$id AND account=$account AND epoch=$epoch AND lease>$now AND expires>$now
            """, p =>
        {
            p.AddWithValue("$id", job.Id);
            p.AddWithValue("$account", job.Account);
            p.AddWithValue("$now", now);
            p.AddWithValue("$epoch", job.Epoch);
        }, ct) == 1;

    /// <summary>
    /// 在同一事务中验证租约, 合并版本变化并确认处理进度
    /// </summary>
    /// <param name="job">领取的任务</param>
    /// <param name="files">完整的相对路径快照</param>
    /// <param name="now">当前毫秒时间</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="cursor">成功后提交的清单位置</param>
    /// <param name="removed">删除指纹集合, 空引用表示完整快照</param>
    /// <returns>本次提交是否有效</returns>
    internal Task<bool> CompleteAsync(ScanLease job, JsonArray files, long now, CancellationToken ct,
        string? cursor = null, JsonArray? removed = null) =>
        db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var changed = await tx.ExecuteAsync("""
                UPDATE sources SET cursor=$cursor,completed=$now,queued=$now+60000,due=$now+60000,lease=0,failures=0
                WHERE id=$id AND epoch=$epoch AND account=$account AND lease>$now AND expires>$now
                """, p =>
            {
                p.AddWithValue("$now", now);
                p.AddWithValue("$id", job.Id);
                p.AddWithValue("$account", job.Account);
                p.AddWithValue("$cursor", cursor ?? "start");
                p.AddWithValue("$epoch", job.Epoch);
            }, token);
            if (changed == 0)
            {
                return false;
            }
            await tx.ExecuteAsync("""
                CREATE TEMP TABLE incoming(path TEXT PRIMARY KEY,version TEXT NOT NULL,fingerprint TEXT);
                INSERT INTO incoming SELECT value->>'path',(value->>'modified') || '/' || (value->>'size'),value->>'key'
                  FROM json_each($files);
                DELETE FROM assets WHERE source=$id AND (
                  fingerprint IN (SELECT value FROM json_each($removed)) OR
                  ($removed IS NULL AND NOT EXISTS(
                    SELECT 1 FROM incoming WHERE incoming.path=assets.path AND incoming.version=assets.version
                  ))
                );
                INSERT OR IGNORE INTO assets(source,path,version,fingerprint) SELECT $id,path,version,fingerprint FROM incoming;
                """, p =>
            {
                p.AddWithValue("$id", job.Id);
                p.AddWithValue("$files", files.ToJsonString());
                p.AddWithValue("$removed", (object?)removed?.ToJsonString() ?? DBNull.Value);
            }, token);
            return true;
        }, ct);

    /// <summary>
    /// 失败时保留已提交的检查点并执行有界指数退避
    /// </summary>
    /// <param name="job">领取的任务</param>
    /// <param name="now">当前毫秒时间</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>状态写入任务</returns>
    internal Task FailAsync(ScanLease job, long now, CancellationToken ct) => db.ExecuteWriteAsync("""
        UPDATE sources SET lease=0,due=$now+(5000 << failures),failures=failures+1
          WHERE id=$id AND epoch=$epoch AND lease>$now;
        """, p =>
    {
        p.AddWithValue("$id", job.Id);
        p.AddWithValue("$epoch", job.Epoch);
        p.AddWithValue("$now", now);
    }, ct);

    /// <summary>
    /// 主动要求重新扫描或撤销本账号目录
    /// </summary>
    /// <param name="id">授权代次</param>
    /// <param name="account">拥有账号</param>
    /// <param name="remove">是否永久撤销</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>写入任务</returns>
    internal async Task ChangeAsync(string id, long account, bool remove, CancellationToken ct)
    {
        await db.ExecuteWriteAsync(remove ? """
            INSERT OR IGNORE INTO cleanup SELECT id,unixepoch('subsec')*1000 FROM sources WHERE id=$id AND account=$account;
            DELETE FROM sources WHERE id=$id AND account=$account;
            """ : """
            UPDATE sources SET queued=unixepoch('subsec')*1000,due=0,failures=0,lease=0,epoch=epoch+1 WHERE id=$id AND account=$account;
            UPDATE model_work SET due=0,failures=0 WHERE source=$id AND failures>=5 AND EXISTS(
              SELECT 1 FROM sources WHERE id=$id AND account=$account);
            """, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$account", account);
        }, ct);
        if (remove)
        {
            Features.Clear();
        }
    }

    /// <summary>
    /// 以已授权原件快照复核版本后按名称和目录排名
    /// </summary>
    /// <param name="account">当前账号</param>
    /// <param name="id">目录授权代次</param>
    /// <param name="text">名称或目录片段</param>
    /// <param name="visible">当前可见原件清单</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="semantic">已获分析授权的同空间查询特征</param>
    /// <returns>最多二十个有效相对路径</returns>
    internal async Task<JsonArray> FindAsync(long account, string id, string text, JsonArray visible, CancellationToken ct,
        (FeatureSpace Space, float[] Input)? semantic = null)
    {
        var useFullText = FullText && text.EnumerateRunes().Take(3).Count() == 3 && !text.Contains('\0');
        var filter = useFullText
            ? "a.asset_id IN (SELECT rowid FROM path_search WHERE path_search MATCH $query)"
            : "instr(lower(a.path),lower($query))>0";
        var paths = await db.QueryListAsync($"""
            SELECT a.path FROM json_each($visible) v
            JOIN assets a ON a.source=$id AND a.path=v.value->>'path'
              AND a.version=(v.value->>'modified') || '/' || (v.value->>'size')
            JOIN sources s ON s.id=a.source AND s.account=$account AND s.expires>unixepoch('subsec')*1000
            WHERE {filter}
            ORDER BY a.path
            """, r => r.GetString(0), p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$account", account);
            p.AddWithValue("$query", useFullText ? '"' + text.Replace("\"", "\"\"") + '"' : text);
            p.AddWithValue("$visible", visible.ToJsonString());
        }, ct);
        var names = paths.Where(path => Path.GetFileName(path).Contains(text, StringComparison.OrdinalIgnoreCase));
        var related = semantic is { } query && query.Space.Account == account && query.Space.Source == id
            ? await Features.SearchAsync(query.Space, query.Input, 100, visible, ct)
            : [];
        var results = FeatureIndex.Fuse(20, names, paths, related.Select(hit => hit.Id));
        return new JsonArray([.. results.Select(path => (JsonNode)path)]);
    }

    /// <summary>
    /// 仅允许当前账号使用其索引中的文件指纹
    /// </summary>
    /// <param name="id">目录代次</param>
    /// <param name="account">当前用户</param>
    /// <param name="path">索引相对路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>文件指纹或空</returns>
    internal Task<string?> PreviewKeyAsync(string id, long account, string path, CancellationToken ct) =>
        db.QueryScalarStringAsync("""
            SELECT fingerprint FROM assets JOIN sources ON source=id
            WHERE id=$id AND account=$account AND path=$path AND expires>unixepoch('subsec')*1000
            """, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$account", account);
            p.AddWithValue("$path", path);
        }, ct);

    /// <summary>
    /// 只向当前授权账号展示处理回执
    /// </summary>
    /// <param name="account">当前用户</param>
    /// <param name="grants">实时授权清单</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>目录处理状态</returns>
    internal async Task<JsonArray> StatusAsync(long account, JsonArray grants, CancellationToken ct)
    {
        var rows = await db.QueryListAsync("""
            SELECT g.value->>'id',g.value->>'root',g.value->>'expires',coalesce(s.completed,0),
              coalesce(s.failures,0),(SELECT count(*) FROM assets WHERE source=s.id),coalesce(g.value->>'preview',0),
              coalesce(s.queued<=unixepoch('subsec')*1000,1),
              coalesce(max(0,CAST(unixepoch('subsec')*1000 AS INTEGER)-s.queued),0),
              coalesce((SELECT resyncs FROM progress WHERE id=1),0),coalesce(g.value->>'media',0),coalesce(g.value->>'derive',0),coalesce(g.value->>'largeVideo',0)
              FROM json_each($grants) g LEFT JOIN sources s ON s.id=g.value->>'id' AND s.account=$account
              WHERE g.value->>'account'=$account ORDER BY g.value->>'root'
            """, r => new JsonObject
        {
            ["id"] = r.GetString(0),
            ["root"] = r.GetString(1),
            ["expires"] = r.GetInt64(2),
            ["completed"] = r.GetInt64(3),
            ["failures"] = r.GetInt64(4),
            ["count"] = r.GetInt64(5),
            ["preview"] = r.GetBoolean(6),
            ["media"] = r.GetBoolean(10),
            ["derive"] = r.GetBoolean(11),
            ["largeVideo"] = r.GetBoolean(12),
            ["pending"] = r.GetBoolean(7),
            ["pendingMs"] = r.GetInt64(8),
            ["resyncs"] = r.GetInt64(9)
        }, p =>
        {
            p.AddWithValue("$account", account);
            p.AddWithValue("$grants", grants.ToJsonString());
        }, ct);
        return new JsonArray([.. rows]);
    }
}
