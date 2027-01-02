using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 以合成内容验证隐私规则, 账号隔离与密文提交
/// </summary>
public sealed class PrivacyTests
{
    /// <summary>
    /// 隐私文字仅在普通索引独立启用且照片通过当前规则时提交, 已提交的文字不得重复排队
    /// </summary>
    /// <param name="enabled">是否同时启用普通文字识别</param>
    /// <param name="risk">模拟隐私风险位集</param>
    /// <param name="stale">是否在计算期间更换检测规则</param>
    /// <returns>核对文字落盘, 完成位和后续排队结果的任务</returns>
    [Theory]
    [InlineData(true, 0, false)]
    [InlineData(false, 0, false)]
    [InlineData(true, 16, false)]
    [InlineData(true, 0, true)]
    public async Task TextReuseRequiresCurrentClearanceAndSearchConsent(bool enabled, int risk, bool stale)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            await store.ReconcileAsync(JsonNode.Parse("""
                [{"id":"a","account":1,"expires":9999999999999,"derive":true,"preview":true,"media":true}]
                """)!.AsArray(), default);
            var files = JsonNode.Parse("""[{"path":"test.jpg","key":"x","modified":5,"size":12}]""")!.AsArray();
            Assert.True(await store.CompleteAsync(Assert.IsType<ScanLease>(await store.ClaimAsync(1, default)), files, 2, default));
            var policy = JsonNode.Parse("""{"flags":2,"words":["internal"],"threshold":55}""")!.AsObject();
            await store.ConfigurePrivacyAsync(1, policy, default);
            await store.SettingsAsync(1, new JsonObject { ["flags"] = enabled ? 64 : 0, ["quota"] = 16, ["paused"] = false }, default);
            var job = Assert.IsType<RenderJob>(await store.NextAsync(default));
            Assert.Equal(128, job.Flags);
            if (stale)
            {
                await store.ConfigurePrivacyAsync(1, policy, default);
            }
            Assert.Equal(stale ? 0 : 1, await store.SavePrivacyAsync(job, risk, default, "example"));
            var saved = enabled && risk == 0 && !stale;
            Assert.Equal(saved ? 1 : 0, await db.QueryScalarInt64Async("SELECT count(*) FROM photo_details WHERE recognized IS NOT NULL"));
            Assert.Equal(saved ? 64 : 0, await db.QueryScalarInt64Async("SELECT done FROM renders"));
            if (saved)
            {
                var thumbnail = Assert.IsType<RenderJob>(await store.NextAsync(default));
                Assert.Equal(1, thumbnail.Flags);
                await store.SaveRenderAsync(thumbnail, [1], false, default);
                Assert.Null(await store.NextAsync(default));
                Assert.Equal(65, await db.QueryScalarInt64Async("SELECT done FROM renders"));
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 只匹配敏感字段和校验通过的合成号码
    /// </summary>
    [Fact]
    public void LocalRulesDoNotExposeText()
    {
        Assert.Equal(0, MediaEngine.TextRisk("sea 4111111111111112", []));
        Assert.Equal(30, MediaEngine.TextRisk("身 份 证 4111-1111-1111-1111 code 验证码 Project", new JsonArray("project")));
        Assert.Equal(2, MediaEngine.TextRisk("Passport", []));
        Assert.Equal(8, MediaEngine.TextRisk("Recovery code", []));
    }

    /// <summary>
    /// 检测中, 命中, 旧任务迟到和人工覆盖均须隔离账号及版本
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task ReviewGatesSearchAlbumsAndQueue()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            var grants = JsonNode.Parse("""[{"id":"a","account":1,"expires":9999999999999,"derive":true,"preview":true,"media":true}]""")!.AsArray();
            await store.ReconcileAsync(grants, default);
            var files = JsonNode.Parse("""[{"path":"private.jpg","key":"x","modified":5,"size":12}]""")!.AsArray();
            Assert.True(await store.CompleteAsync(Assert.IsType<ScanLease>(await store.ClaimAsync(1, default)), files, 2, default));
            Assert.True(await store.VisibleAsync("a", "x", default));
            var options = JsonNode.Parse("""{"flags":7,"words":["project"],"threshold":55}""")!.AsObject();
            await store.ConfigurePrivacyAsync(1, options, default);
            Assert.False(await store.VisibleAsync("a", "x", default));
            var initial = await store.SettingsAsync(1, new JsonObject { ["paused"] = true }, default);
            Assert.True(initial["paused"]!.GetValue<bool>());
            Assert.Equal(1, initial["privacyTotal"]!.GetValue<long>());
            Assert.Equal(1, initial["privacyPending"]!.GetValue<long>());
            Assert.Equal(0, initial["thumbTotal"]!.GetValue<long>());
            var edited = await store.SettingsAsync(1, new JsonObject { ["flags"] = 64, ["quota"] = 8192 }, default);
            Assert.True(edited["paused"]!.GetValue<bool>());
            Assert.True((await store.ReviewAsync(1, "", 0, default))["paused"]!.GetValue<bool>());
            Assert.False((await store.ReviewAsync(2, "", 0, default))["paused"]!.GetValue<bool>());
            Assert.Null(await store.NextAsync(default));
            var resumed = await store.SettingsAsync(1, new JsonObject { ["paused"] = false }, default);
            Assert.False(resumed["paused"]!.GetValue<bool>());
            Assert.Equal(8192, resumed["quota"]!.GetValue<long>());
            Assert.Equal(64, resumed["flags"]!.GetValue<long>());
            var old = Assert.IsType<RenderJob>(await store.NextAsync(default));
            Assert.Equal(128, old.Flags);
            await store.ConfigurePrivacyAsync(1, options, default);
            await store.SavePrivacyAsync(old, 0, default);
            Assert.False(await store.VisibleAsync("a", "x", default));
            var job = Assert.IsType<RenderJob>(await store.NextAsync(default));
            await store.SavePrivacyAsync(job, 3, default);
            var reviewed = await store.SettingsAsync(1, null, default);
            Assert.Equal(1, reviewed["privacyReview"]!.GetValue<long>());
            Assert.Equal(0, reviewed["privacyPending"]!.GetValue<long>());
            Assert.Equal(0, reviewed["ocrTotal"]!.GetValue<long>());
            Assert.Null(await store.NextAsync(default));
            Assert.Empty((await store.PageAsync(1, null, grants, default)).Rows);
            Assert.Empty(await store.DiscoverAsync(1, "private", default));
            Assert.Empty((await store.ReviewAsync(2, "review", 0, default))["items"]!.AsArray());
            var rows = (await store.ReviewAsync(1, "review", 0, default))["items"]!.AsArray();
            Assert.Equal(3, Assert.Single(rows)!["risk"]!.GetValue<int>());
            Assert.Equal(0, await store.DecideAsync(2, rows, "ordinary", default));
            await store.DecideAsync(1, rows, "ignore", default);
            await store.ConfigurePrivacyAsync(1, options, default);
            Assert.False(await store.VisibleAsync("a", "x", default));
            await store.DecideAsync(1, rows, "ordinary", default);
            Assert.Single((await store.PageAsync(1, null, grants, default)).Rows);
            await store.DecideAsync(1, rows, "reset", default);
            Assert.False(await store.VisibleAsync("a", "x", default));
            await store.SavePrivacyAsync(Assert.IsType<RenderJob>(await store.NextAsync(default)), 0, default);
            Assert.True(await store.VisibleAsync("a", "x", default));
        }
        finally
        {
            root.Delete(true);
        }
    }

    /// <summary>
    /// 截断或串号不会发布密文, 核验成功后普通缓存与重扫均不泄露
    /// </summary>
    /// <returns>异步验证任务</returns>
    [Fact]
    public async Task VaultRequiresCompleteImmutableParts()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            using var db = new SqliteDatabase(Path.Combine(root.FullName, "photos.db"));
            var store = new PhotoStore(db);
            await store.InitializeAsync();
            var grants = JsonNode.Parse("""[{"id":"a","account":1,"expires":9999999999999,"derive":true}]""")!.AsArray();
            await store.ReconcileAsync(grants, default);
            var files = JsonNode.Parse("""[{"path":"test.jpg","key":"x","modified":5,"size":12}]""")!.AsArray();
            Assert.True(await store.CompleteAsync(Assert.IsType<ScanLease>(await store.ClaimAsync(1, default)), files, 2, default));
            var job = new RenderJob(1, "a", "x", 0);
            await store.SaveRenderAsync(job, [1, 2, 3], false, default);
            var proof = new string('a', 64);
            var header = new string('h', 128);
            Assert.Equal(1, await store.VaultKeyAsync(1, header, proof, true, default));
            Assert.Equal(0, await store.VaultKeyAsync(1, header, new string('b', 64), false, default));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => store.VaultHeaderAsync(2, proof, default));
            Assert.Equal(header, await store.VaultHeaderAsync(1, proof, default));
            Assert.True(await store.VaultStartAsync(1, "item", new string('a', 64), 1, default));
            Assert.False(await store.VaultCommitAsync(1, "item", 12, "a", "x", default));
            Assert.True(await store.VisibleAsync("a", "x", default));
            var bytes = new byte[40];
            Assert.Equal(Convert.ToBase64String(bytes), await store.VaultPartAsync(1, "item", 0, bytes, default));
            await Assert.ThrowsAsync<InvalidDataException>(() => store.VaultPartAsync(1, "item", 0, bytes, default));
            await Assert.ThrowsAsync<InvalidDataException>(() => store.VaultPartAsync(2, "item", 0, null, default));
            Assert.False(await store.VaultCommitAsync(1, "item", 11, "a", "x", default));
            await Assert.ThrowsAsync<InvalidDataException>(() => store.VaultCommitAsync(1, "item", 12, "a", "y", default));
            Assert.Empty(await store.VaultListAsync(1, 0, default));
            Assert.True(await store.VaultCommitAsync(1, "item", 12, "a", "x", default));
            Assert.Single(await store.VaultListAsync(1, 0, default));
            Assert.Empty(await store.VaultListAsync(2, 0, default));
            Assert.Null(await store.CachedAsync(job, false, default));
            Assert.False(await store.VisibleAsync("a", "x", default));
            await db.ExecuteWriteAsync("INSERT INTO assets(source,path,version,fingerprint) VALUES('a','test.jpg','5/12','x')");
            Assert.False(await store.VisibleAsync("a", "x", default));
        }
        finally
        {
            root.Delete(true);
        }
    }
}
