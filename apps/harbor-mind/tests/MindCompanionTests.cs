using System.Text.Json.Nodes;
using MistyBerry.Mind.Server;
using MistyBerry.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Mind.Tests;

/// <summary>
/// 在真实网关, 私库和隔离账号中核对历史重演与盲测选择
/// </summary>
public sealed partial class MindServerTests
{
    /// <summary>
    /// 创建普通随笔来源, 不要求任何对话或外部调用
    /// </summary>
    /// <param name="purpose">记忆用途</param>
    /// <param name="sensitivity">敏感级别</param>
    /// <returns>新建的笔记</returns>
    private Task<JsonObject> ReplaySourceAsync(string purpose = "journal", string sensitivity = "normal") =>
        SendJsonAsync(HttpMethod.Post, "/memories", new JsonObject
        {
            ["kind"] = "fact", ["projectId"] = "alpha", ["title"] = purpose + sensitivity,
            ["purpose"] = purpose, ["sensitivity"] = sensitivity, ["content"] = "正文不进入历史重演", ["ttlHours"] = 1
        }, 201);

    /// <summary>
    /// 以当前项目的状态版本执行一次显式动作
    /// </summary>
    /// <param name="action">动作代码</param>
    /// <param name="body">附加参数</param>
    /// <param name="status">预期状态</param>
    /// <returns>返回的状态或错误</returns>
    private async Task<JsonObject> ReplayActionAsync(string action, JsonObject? body = null, int status = 200)
    {
        var state = await SendJsonAsync(HttpMethod.Get, "/companion?projectId=alpha");
        body ??= new JsonObject();
        body["projectId"] = "alpha";
        body["action"] = action;
        body["version"] = state["version"]!.DeepClone();
        return await SendJsonAsync(HttpMethod.Post, "/companion", body, status);
    }

    /// <summary>
    /// 构造实测样本和两份并发配置
    /// </summary>
    /// <param name="note">已审阅笔记</param>
    /// <param name="incident">故障编号</param>
    /// <returns>待重演的手工授权输入</returns>
    private static JsonObject ReplayInput(JsonObject note, string incident = "OPS-123") => new()
    {
        ["memoryId"] = note["memoryId"]!.ToString(), ["memoryVersion"] = note["version"]!.DeepClone(),
        ["commit"] = "abc1234", ["committed"] = "2026-11-17", ["incident"] = incident, ["occurred"] = "2026-11-18",
        ["samples"] = "80,40,40,80", ["original"] = 1, ["alternative"] = 2, ["deadline"] = 160
    };

    /// <summary>
    /// 校验反事实重演的实测输入, 独立排队时钟, 项目隔离, 版本冲突和纠错事务
    /// </summary>
    /// <returns>历史关联测试任务</returns>
    [Fact]
    public async Task CompanionComparesIndependentQueuesAndChecksScope()
    {
        var note = await ReplaySourceAsync();
        await ReplayActionAsync("replay", ReplayInput(await ReplaySourceAsync("chat")), 409);
        await ReplayActionAsync("replay", ReplayInput(await ReplaySourceAsync("journal", "local_only")), 409);
        var input = ReplayInput(note);
        var result = await ReplayActionAsync("replay", input);
        Assert.Single(result["sources"]!.AsArray());
        Assert.DoesNotContain("正文不进入历史重演", result.ToJsonString());
        var row = Assert.Single(result["rows"]!.AsArray())!;
        Assert.Null(row["pending"]);
        Assert.Equal(240, (int)row["a"]!["duration"]!);
        Assert.Equal(160, (int)row["a"]!["wait"]!);
        Assert.Equal(1, (int)row["a"]!["late"]!);
        Assert.Equal(160, (int)row["b"]!["duration"]!);
        Assert.Equal(80, (int)row["b"]!["wait"]!);
        Assert.Equal(0, (int)row["b"]!["late"]!);
        await SendJsonAsync(HttpMethod.Post, "/companion", input, 409);
        await SendJsonAsync(HttpMethod.Post, "/companion", input, 409, Bob);
        await SendJsonAsync(HttpMethod.Post, "/companion", input, 403, delegatedToken: "background");
        Assert.Empty((await SendJsonAsync(HttpMethod.Get, "/companion?projectId=beta"))["rows"]!.AsArray());
        await ReplayActionAsync("replay", input, 409);
        input["id"] = row["id"]!.ToString();
        input["samples"] = "60;echo test";
        await ReplayActionAsync("correct", input, 400);
        input["samples"] = "100,100";
        var edited = await ReplayActionAsync("correct", input);
        var updated = Assert.Single(edited["rows"]!.AsArray())!;
        Assert.Equal(100, (int)updated["b"]!["duration"]!);
        Assert.NotEqual(row["id"]!.ToString(), updated["id"]!.ToString());
        var removed = await ReplayActionAsync("remove", new JsonObject { ["id"] = updated["id"]!.ToString() });
        Assert.Empty(removed["rows"]!.AsArray());
    }

    /// <summary>
    /// 验证先密封后选择, 单次揭示, 误判修正和退出后清除
    /// </summary>
    /// <returns>预测学习测试任务</returns>
    [Fact]
    public async Task CompanionSealsPriorLearnsFromMissAndAllowsExit()
    {
        var note = await ReplaySourceAsync();
        await ReplayActionAsync("enable");
        for (var index = 0; index < 2; index++)
        {
            var state = await ReplayActionAsync("replay", ReplayInput(note, $"OPS-{index}"));
            var row = state["rows"]![0]!;
            Assert.True((bool)row["pending"]!);
            Assert.Null(row["predicted"]);
            Assert.Null(row["chosen"]);
            var choice = new JsonObject { ["id"] = row["id"]!.ToString(), ["chosen"] = false };
            _now = _now.AddSeconds(1);
            var revealed = (await ReplayActionAsync("choose", choice))["rows"]![0]!;
            Assert.Equal(index == 0, (bool)revealed["predicted"]!);
            Assert.False((bool)revealed["chosen"]!);
            Assert.True((long)revealed["created"]! < (long)revealed["decided"]!);
            await ReplayActionAsync("choose", choice, 409);
        }
        var db = _app.Services.GetRequiredService<SqliteDatabase>();
        Assert.Equal(2, await db.QueryScalarInt64Async("""
            SELECT count(*) FROM mind_shadow_journal WHERE length(prediction)=40 AND length(decision)=40 AND prediction!=decision;
            """));
        await ReplayActionAsync("replay", ReplayInput(note, "OPS-3"));
        var disabled = await ReplayActionAsync("disable");
        Assert.Null(disabled["rows"]![0]!["pending"]);
        Assert.False((bool)disabled["enabled"]!);
        Assert.Equal(2, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_shadow_journal;"));
        var cleared = await ReplayActionAsync("clearPredictions");
        Assert.Equal(3, cleared["rows"]!.AsArray().Count);
        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_shadow_journal;"));
        Assert.Empty((await ReplayActionAsync("clear"))["rows"]!.AsArray());
    }

    /// <summary>
    /// 确认记忆删除, 到期和撤权隔离所有派生记录
    /// </summary>
    /// <returns>来源失效测试任务</returns>
    [Fact]
    public async Task CompanionForgetsSourceAndRevokedEvidence()
    {
        var note = await ReplaySourceAsync();
        var db = _app.Services.GetRequiredService<SqliteDatabase>();
        await ReplayActionAsync("enable");
        await ReplayActionAsync("replay", ReplayInput(note));
        await SendJsonAsync(HttpMethod.Delete, $"/memories/{note["memoryId"]}?version=1", expectedStatus: 204);
        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_replays;"));
        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_shadow_journal;"));
        var fresh = await ReplaySourceAsync();
        var state = await ReplayActionAsync("replay", ReplayInput(fresh));
        _now = _now.AddHours(2);
        await ReplayActionAsync("choose", new JsonObject { ["id"] = state["rows"]![0]!["id"]!.ToString(), ["chosen"] = true }, 409);
        var store = _app.Services.GetRequiredService<MindStore>();
        await store.SyncLeaseAsync(Alice.AccountId, 100, CancellationToken.None);
        await store.SyncLeaseAsync(Alice.AccountId, -1, CancellationToken.None);
        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_shadow_scopes;"));
        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_shadow_journal;"));
        Assert.Empty((await SendJsonAsync(HttpMethod.Get, "/companion?projectId=alpha"))["rows"]!.AsArray());
    }

    /// <summary>
    /// 密钥缺失时不补猜, 仍可清除, 数据库恢复水位异常时全部拒绝
    /// </summary>
    /// <returns>恢复边界测试任务</returns>
    [Fact]
    public async Task CompanionFailsClosedOnLostKeyAndOldSnapshot()
    {
        var note = await ReplaySourceAsync();
        await ReplayActionAsync("enable");
        var state = await ReplayActionAsync("replay", ReplayInput(note));
        File.Delete(Path.Combine(_dataDir, "mind.db.101.shadow-key"));
        var locked = await SendJsonAsync(HttpMethod.Get, "/companion?projectId=alpha");
        Assert.True((bool)locked["locked"]!);
        Assert.Null(locked["rows"]![0]!["predicted"]);
        await ReplayActionAsync("choose", new JsonObject { ["id"] = state["rows"]![0]!["id"]!.ToString(), ["chosen"] = true }, 409);
        await ReplayActionAsync("clearPredictions");
        await ReplayActionAsync("enable");
        await File.WriteAllTextAsync(Path.Combine(_dataDir, "mind.db.101.checkpoint"), "newer-revision");
        await SendJsonAsync(HttpMethod.Get, "/companion?projectId=alpha", expectedStatus: 409);
        await SendJsonAsync(HttpMethod.Post, "/companion", new JsonObject { ["action"] = "clear" }, 409);
    }

    /// <summary>
    /// 只接受合法日期和数值, 修改笔记后立即移除重演, 错误证据不进入预测
    /// </summary>
    /// <returns>来源版本和输入范围测试任务</returns>
    [Fact]
    public async Task CompanionRejectsInvalidEvidenceAndSourceCorrections()
    {
        var note = await ReplaySourceAsync();
        await ReplayActionAsync("enable");
        foreach (var (key, value) in new (string, JsonNode)[]
        {
            ("alternative", 1), ("original", 65), ("deadline", 0), ("commit", "../main"),
            ("committed", "2026-11-19"), ("occurred", "2026-02-31"), ("incident", "https://outside.invalid"),
            ("samples", string.Join(',', Enumerable.Repeat(1, 65))), ("samples", "5,3600001")
        })
        {
            var invalid = ReplayInput(note);
            invalid[key] = value;
            await ReplayActionAsync("replay", invalid, 400);
        }
        var db = _app.Services.GetRequiredService<SqliteDatabase>();
        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_replays;"));
        var first = await ReplayActionAsync("replay", ReplayInput(note));
        var second = await ReplayActionAsync("replay", ReplayInput(note, "OPS-124"));
        await db.ExecuteWriteAsync("""
            UPDATE mind_shadow_journal SET prediction=(SELECT prediction FROM mind_shadow_journal WHERE replay_id=$other)
            WHERE replay_id=$target;
            """, p =>
        {
            p.AddWithValue("$target", first["rows"]![0]!["id"]!.ToString());
            p.AddWithValue("$other", second["rows"]![0]!["id"]!.ToString());
        });
        var locked = await SendJsonAsync(HttpMethod.Get, "/companion?projectId=alpha");
        Assert.True((bool)locked["locked"]!);
        Assert.Null(locked["rows"]![1]!["predicted"]);
        await SendJsonAsync(HttpMethod.Post, "/memories", new JsonObject
        {
            ["projectId"] = "alpha", ["action"] = "correct", ["kind"] = "fact", ["title"] = "新标题",
            ["memoryId"] = note["memoryId"]!.ToString(), ["expectedVersion"] = 1, ["content"] = "修订版", ["purpose"] = "journal"
        }, 201);
        await ReplayActionAsync("replay", ReplayInput(note), 409);
        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_replays;"));
        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM mind_shadow_journal;"));
    }
}
