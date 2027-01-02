using MistyBerry.Mind.Server;
using MistyBerry.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Mind.Tests;

/// <summary>
/// 用迁移后的应用私库核验记忆更新, 冲突, 关联和旧快照隔离
/// </summary>
public sealed partial class MindServerTests
{
    /// <summary>
    /// 验证不同来源补充证据, 重放不重复计数, 纠错和删除使旧来源失效
    /// </summary>
    /// <returns>回执与并发验证任务</returns>
    [Fact]
    public async Task MemoryEvents_RejectStaleWritesAndDoNotResurrectCorrectedContent()
    {
        var store = _app.Services.GetRequiredService<MindStore>();
        var account = Alice.AccountId;
        var ct = CancellationToken.None;
        var input = new MindUpsertMemoryRequest("preference", "语言", "中文", ProjectId: "工作");
        var original = await store.UpsertMemoryAsync(account, input, "manual-crystal", false);
        var first = await store.MemoryRevisionAsync(account, ct);
        var second = await store.CommitChatMemoryAsync(account, input, "explicit-chat:two", first, ct);
        Assert.NotNull(second);
        Assert.Equal(2, second.EvidenceCount);
        Assert.Equal(original.Version, second.Version);
        var revision = await store.MemoryRevisionAsync(account, ct);
        var replay = await store.CommitChatMemoryAsync(account, input, "explicit-chat:two", revision, ct);
        Assert.Equal(2, replay?.EvidenceCount);
        var correct = input with
        {
            MemoryId = original.MemoryId, ExpectedVersion = original.Version, Action = "correct", Content = "英文"
        };
        var edited = await store.UpsertMemoryAsync(account, correct, "manual-crystal", false);
        Assert.Equal(2, edited.Version);
        Assert.Null(await store.CommitChatMemoryAsync(account, input, "suggestion:old", revision, ct));
        await Assert.ThrowsAsync<MindApiException>(() => store.UpsertMemoryAsync(account, correct, "manual-crystal", false));
        Assert.False(await store.ForgetMemoryAsync(account, original.MemoryId, ct, original.Version));
        Assert.True(await store.ForgetMemoryAsync(account, edited.MemoryId, ct, edited.Version));
        Assert.Null(await store.CommitChatMemoryAsync(account, input, "explicit-chat:two", await store.MemoryRevisionAsync(account, ct), ct));
        Assert.Empty(await store.ListMemoriesAsync(account, false));
        var db = _app.Services.GetRequiredService<SqliteDatabase>();
        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_memory_versions;"));
        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_memory_evidence;"));
    }

    /// <summary>
    /// 验证锁定时不可确认替换, 解锁后确认生成新版本, 跨项目与用途互不干扰
    /// </summary>
    /// <returns>冲突确认和作用域验证任务</returns>
    [Fact]
    public async Task MemoryConflicts_RequireUserConfirmationAndRespectScopeAndLocks()
    {
        var store = _app.Services.GetRequiredService<MindStore>();
        var account = Alice.AccountId;
        var input = new MindUpsertMemoryRequest("preference", "语言", "中文", Locked: true, ProjectId: "甲");
        var active = await store.UpsertMemoryAsync(account, input, "manual-crystal", false);
        var other = input with { Content = "英文", Locked = false };
        await store.UpsertMemoryAsync(account, other with { ProjectId = "乙" }, "manual-crystal", false);
        await store.UpsertMemoryAsync(account, other with { Purpose = "journal" }, "manual-crystal", false);
        var pending = await store.UpsertMemoryAsync(account, other, "manual-crystal", false);
        Assert.Equal("pending", pending.Status);
        Assert.Equal(active.MemoryId, pending.ConflictWith);
        var confirm = other with { MemoryId = pending.MemoryId, ExpectedVersion = pending.Version, Action = "confirm" };
        await Assert.ThrowsAsync<MindApiException>(() => store.UpsertMemoryAsync(account, confirm, "manual-crystal", false));
        await store.UpsertMemoryAsync(account, input with
        {
            Action = "correct", MemoryId = active.MemoryId, ExpectedVersion = active.Version, Locked = false
        }, "manual-crystal", false);
        var updated = await store.UpsertMemoryAsync(account, confirm with { Content = "不得偷换内容" }, "manual-crystal", false);
        Assert.Equal(active.MemoryId, updated.MemoryId);
        Assert.Equal("英文", updated.Content);
        Assert.Equal(3, updated.Version);
        var current = await store.ListMemoriesAsync(account, false);
        Assert.Equal(3, current.Length);
        Assert.All(current, item => Assert.Equal("active", item.Status));
    }

    /// <summary>
    /// 验证双向关系的账号, 敏感度与有效期约束, 撤权后清理派生内容并使在途任务过期
    /// </summary>
    /// <returns>关系和授权验证任务</returns>
    [Fact]
    public async Task MemoryRelations_ExpireAndCannotCrossPermissionBoundaries()
    {
        var store = _app.Services.GetRequiredService<MindStore>();
        var account = Alice.AccountId;
        var ct = CancellationToken.None;
        var note = new MindUpsertMemoryRequest("fact", "代号", "云港");
        var first = await store.UpsertMemoryAsync(account, note, "explicit-chat:one", false);
        var companion = note with { Title = "位置", Content = "海边", RelatedIds = [first.MemoryId] };
        await Assert.ThrowsAsync<MindApiException>(() => store.UpsertMemoryAsync(Bob.AccountId, companion, "manual-crystal", false));
        await Assert.ThrowsAsync<MindApiException>(() => store.UpsertMemoryAsync(account, companion with
        {
            Sensitivity = "local_only"
        }, "manual-crystal", false));
        var related = await store.UpsertMemoryAsync(account, companion with { TtlHours = 1 }, "manual-crystal", false);
        Assert.Equal(first.MemoryId, Assert.Single(related.RelatedIds!));
        var before = await store.ListMemoriesAsync(account, false);
        Assert.Equal(related.MemoryId, Assert.Single(before.Single(x => x.MemoryId == first.MemoryId).RelatedIds!));
        _now = _now.AddHours(1);
        Assert.Empty(Assert.Single(await store.ListMemoriesAsync(account, false)).RelatedIds!);
        await store.UpsertMemoryAsync(account, companion, "media:asset", false);
        await store.SyncLeaseAsync(account, 1, ct);
        var revision = await store.MemoryRevisionAsync(account, ct);
        await store.SyncLeaseAsync(account, -1, ct);
        Assert.Null(await store.CommitChatMemoryAsync(account, companion, "suggestion:event", revision, ct));
        Assert.Empty(Assert.Single(await store.ListMemoriesAsync(account, false)).RelatedIds!);
        var db = _app.Services.GetRequiredService<SqliteDatabase>();
        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_memory_edges;"));
    }

    /// <summary>
    /// 验证只恢复旧数据库时独立水位阻断已遗忘内容读取与旧事件回写
    /// </summary>
    /// <returns>独立文件快照恢复任务</returns>
    [Fact]
    public async Task MemoryRestore_HidesOldDatabaseAndRejectsStaleWrite()
    {
        var path = Path.Combine(_dataDir, "memory-restore.db");
        var old = Path.Combine(_dataDir, "old-memory.db");
        var account = Alice.AccountId;
        var request = new MindUpsertMemoryRequest("fact", "代号", "不再使用");
        MindMemoryItemDto saved;
        long revision;
        await using (var db = new SqliteDatabase(path))
        {
            await db.ApplyMigrationsAsync(SqliteEmbeddedMigrations.LoadFromAssembly(
                typeof(MindStore).Assembly, "MistyBerry.Mind.Server.Migrations."));
            var store = new MindStore(db);
            saved = await store.UpsertMemoryAsync(account, request, "manual-crystal", false);
            revision = await store.MemoryRevisionAsync(account, CancellationToken.None);
        }
        File.Copy(path, old);
        await using (var db = new SqliteDatabase(path))
        {
            Assert.True(await new MindStore(db).ForgetMemoryAsync(account, saved.MemoryId));
        }
        File.Copy(old, path, true);
        await using var restored = new SqliteDatabase(path);
        Assert.Equal(1, await restored.QueryScalarInt64Async("SELECT count(*) FROM mind_memories;"));
        var reader = new MindStore(restored);
        Assert.Empty(await reader.ListMemoriesAsync(account, false));
        Assert.Null(await reader.CommitChatMemoryAsync(account, request, "suggestion:delayed", revision, CancellationToken.None));
        var ex = await Assert.ThrowsAsync<MindApiException>(() => reader.UpsertMemoryAsync(account, request, "manual-crystal", false));
        Assert.Equal("memory_restore_mismatch", ex.ErrorCode);
    }

    /// <summary>
    /// 在来源有效期边界同时隐藏冲突与派生随笔, 清理后拒绝使用过时确认
    /// </summary>
    /// <returns>跨记录期限与清理验证任务</returns>
    [Fact]
    public async Task MemoryExpiry_HidesPendingConflictsAndNotesBeforePhysicalCleanup()
    {
        var store = _app.Services.GetRequiredService<MindStore>();
        var db = _app.Services.GetRequiredService<SqliteDatabase>();
        var account = Alice.AccountId;
        var input = new MindUpsertMemoryRequest("fact", "现场", "晴天", TtlHours: 1);
        var original = await store.UpsertMemoryAsync(account, input, "manual-crystal", false);
        var conflict = await store.UpsertMemoryAsync(account, input with
        {
            Content = "雨天", TtlHours = null
        }, "manual-crystal", false);
        await db.ExecuteWriteAsync("""
            INSERT INTO mind_sanctuary_notes(note_id,account_id,category,title,body,source_ref,created_at_ms)
                VALUES('derived',$a,'observation','天气','晴天',$src,1);
            """, p =>
        {
            p.AddWithValue("$a", account);
            p.AddWithValue("$src", $"memory:{original.MemoryId}");
        });
        Assert.Contains(await store.ListSanctuaryNotesAsync(account, false), x => x.NoteId == "derived");
        _now = _now.AddHours(1);
        Assert.Empty(await store.ListMemoriesAsync(account, false));
        Assert.DoesNotContain(await store.ListSanctuaryNotesAsync(account, false), x => x.NoteId == "derived");
        await Assert.ThrowsAsync<MindApiException>(() => store.UpsertMemoryAsync(account, input with
        {
            MemoryId = conflict.MemoryId, ExpectedVersion = conflict.Version, Action = "confirm"
        }, "manual-crystal", false));
        await store.UpsertMemoryAsync(account, input with { Title = "新记录" }, "manual-crystal", false);
        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_sanctuary_notes WHERE note_id='derived';"));
        Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_memory_evidence;"));
    }
}
