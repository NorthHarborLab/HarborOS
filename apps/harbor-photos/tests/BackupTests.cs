using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 使用两个独立数据库模拟账号资料丢失后重新授权并导入整理数据
/// </summary>
public sealed class BackupTests
{
    /// <summary>
    /// 创建已扫描的个人相册和另一个账号, 仅目录相同并不允许跨账号访问
    /// </summary>
    /// <param name="db">临时私库</param>
    /// <param name="source">当前账号的授权代次</param>
    /// <returns>待验证的应用存储和本轮映射</returns>
    private static async Task<(PhotoStore Store, JsonObject Scopes)> PrepareAsync(SqliteDatabase db, string source)
    {
        var grants = JsonNode.Parse("""
            [{"id":"source","root":"/home/private","account":1,"expires":9999999999999},
             {"id":"other","root":"/home/private","account":2,"expires":9999999999999}]
            """)!.AsArray();
        grants[0]!["id"] = source;
        var store = new PhotoStore(db);
        await store.InitializeAsync();
        await store.ReconcileAsync(grants, default);
        await db.ExecuteWriteAsync("""
            UPDATE sources SET completed=1 WHERE id=$source;
            INSERT INTO assets(asset_id,source,path,version,fingerprint) VALUES(7,$source,'private.jpg','7/42',lower(hex(zeroblob(32))));
            INSERT INTO albums(id,account,name) VALUES('foreign',2,'foreign');
            INSERT INTO media_labels(asset,place) VALUES(7,'12,34');
            """, p => p.AddWithValue("$source", source));
        return (store, PhotoStore.BackupScopes(1, grants));
    }

    /// <summary>
    /// 检验备份范围, 预检无副作用, 版本失效或本地冲突时整批拒绝, 确认后仅恢复用户资料
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task BackupRequiresCurrentAccountFolderAndVersion()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            using var original = new SqliteDatabase(Path.Combine(dir.FullName, "original.db"));
            var (library, scopes) = await PrepareAsync(original, "old-grant");
            await original.ExecuteWriteAsync("""
                INSERT INTO annotations(source,path,favorite,tags) VALUES('old-grant','private.jpg',1,'["旅行"]');
                INSERT INTO photo_details(asset,rating,corrected,utc_offset,caption,recognized,picked)
                  VALUES(7,4,987654321,480,'远足','sensitive',1700000000000);
                INSERT INTO albums(id,account,name,cover,ordering) VALUES('book',1,'家庭',7,'rating');
                INSERT INTO albums(id,account,name,rule) VALUES('auto',1,'最爱','★');
                INSERT INTO album_items VALUES('book',7);
                INSERT INTO people(id,account,name,alias,hidden,cover) VALUES('p',1,'甲','小甲',0,'f'),('q',1,'乙',NULL,1,NULL);
                INSERT INTO face_matches(face,asset,person,model,descriptor,crop,confirmed,ignored)
                    VALUES('f',7,'p','test',zeroblob(512),'[0.1,0.1,0.2,0.2]',1,0),
                          ('g',7,'q','manual',NULL,'[0.6,0.6,0.2,0.2]',1,1);
                INSERT INTO face_exclusions VALUES('p','q');
                INSERT INTO place_names VALUES(7,'老家');
                """);
            var data = await library.ExportBackupAsync(1, scopes, default);
            PhotoStore.CheckBackup(1, data);
            foreach (var excluded in new[] { "old-grant", "private", "sensitive", "foreign", "descriptor", "12,34" })
            {
                Assert.DoesNotContain(excluded, data.ToJsonString());
            }
            Assert.Throws<InvalidDataException>(() => PhotoStore.CheckBackup(2, data));
            var invalid = data.DeepClone().AsObject();
            invalid["items"]![0]!["rating"] = 9;
            Assert.Throws<InvalidDataException>(() => PhotoStore.CheckBackup(1, invalid));
            invalid = data.DeepClone().AsObject();
            invalid["items"]![0]!["covers"] = new JsonArray("invalid");
            Assert.Throws<InvalidDataException>(() => PhotoStore.CheckBackup(1, invalid));

            using var fresh = new SqliteDatabase(Path.Combine(dir.FullName, "restored.db"));
            var (store, renewed) = await PrepareAsync(fresh, "new-grant");
            var plan = await store.RestoreBackupAsync(1, data, renewed, 0, false, default);
            Assert.Equal(0, plan["missing"]!.GetValue<long>());
            Assert.Equal(0, plan["conflicts"]!.GetValue<long>());
            Assert.False(plan["restored"]!.GetValue<bool>());
            Assert.False((await store.RestoreBackupAsync(1, data, new JsonObject(), 0, true, default))["restored"]!.GetValue<bool>());
            Assert.False((await store.RestoreBackupAsync(1, data, renewed, 1, true, default))["restored"]!.GetValue<bool>());
            await fresh.ExecuteWriteAsync("UPDATE assets SET fingerprint='changed'");
            Assert.False((await store.RestoreBackupAsync(1, data, renewed, 0, true, default))["restored"]!.GetValue<bool>());
            await fresh.ExecuteWriteAsync("""
                UPDATE assets SET fingerprint=lower(hex(zeroblob(32)));
                INSERT INTO photo_details(asset,rating) VALUES(7,2);
                """);
            Assert.False((await store.RestoreBackupAsync(1, data, renewed, 0, true, default))["restored"]!.GetValue<bool>());
            Assert.Equal(2, await fresh.QueryScalarInt64Async("SELECT rating FROM photo_details"));
            Assert.Equal(0, await fresh.QueryScalarInt64Async("SELECT count(*) FROM albums WHERE account=1"));
            await fresh.ExecuteWriteAsync("UPDATE photo_details SET rating=0");
            Assert.True((await store.RestoreBackupAsync(1, data, renewed, 0, true, default))["restored"]!.GetValue<bool>());
            Assert.Equal(1, await fresh.QueryScalarInt64Async("SELECT count(*) FROM annotations WHERE favorite AND tags='[\"旅行\"]'"));
            Assert.Equal(1, await fresh.QueryScalarInt64Async("SELECT count(*) FROM photo_details WHERE rating=4 AND caption='远足' AND corrected=987654321 AND picked=1700000000000"));
            Assert.Equal(1, await fresh.QueryScalarInt64Async("SELECT count(*) FROM albums WHERE account=1 AND name='家庭' AND id<>'book' AND cover=7 AND ordering='rating'"));
            Assert.Equal(1, await fresh.QueryScalarInt64Async("SELECT count(*) FROM albums WHERE account=1 AND rule='★'"));
            Assert.Equal(2, await fresh.QueryScalarInt64Async("SELECT count(*) FROM face_matches WHERE descriptor IS NULL AND model='manual'"));
            Assert.Equal(1, await fresh.QueryScalarInt64Async("SELECT count(*) FROM people p JOIN face_matches m ON p.cover=m.face WHERE p.alias='小甲'"));
            Assert.Equal(1, await fresh.QueryScalarInt64Async("SELECT count(*) FROM face_exclusions"));
            Assert.Equal(1, await fresh.QueryScalarInt64Async("SELECT count(*) FROM place_names WHERE name='老家'"));
            Assert.False((await store.RestoreBackupAsync(1, data, renewed, 0, true, default))["restored"]!.GetValue<bool>());
        }
        finally
        {
            dir.Delete(true);
        }
    }

    /// <summary>
    /// 无论内核还是应用先刷新授权, 均不得导出缺少暂时隔离成员的不完整备份
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task ExportRejectsStaleGrantsAndQuarantinedEntries()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(folder.FullName, "photos.db"));
            var (store, current) = await PrepareAsync(db, "original");
            var renewed = new JsonObject { [current.Single().Key] = "renewed" };
            await Assert.ThrowsAsync<InvalidDataException>(() => store.ExportBackupAsync(1, renewed, default));
            await Assert.ThrowsAsync<InvalidDataException>(() => store.ExportBackupAsync(1, new JsonObject(), default));
            await db.ExecuteWriteAsync("UPDATE sources SET completed=0 WHERE id='original'");
            await Assert.ThrowsAsync<InvalidDataException>(() => store.ExportBackupAsync(1, current, default));
            await db.ExecuteWriteAsync("""
                UPDATE sources SET completed=1 WHERE id='original';
                UPDATE assets SET pending_key=fingerprint,fingerprint=NULL WHERE source='original';
                """);
            await Assert.ThrowsAsync<InvalidDataException>(() => store.ExportBackupAsync(1, current, default));
            await db.ExecuteWriteAsync("UPDATE assets SET fingerprint=pending_key,pending_key=NULL WHERE source='original'");
            Assert.NotNull(await store.ExportBackupAsync(1, current, default));
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
