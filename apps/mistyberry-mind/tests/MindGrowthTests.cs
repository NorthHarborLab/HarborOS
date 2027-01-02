using System.Text.Json.Nodes;
using MistyBerry.Mind.Server;
using MistyBerry.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Mind.Tests;

/// <summary>
/// 验证成长面板的授权, 时钟, 隔离和真实投递副作用
/// </summary>
public sealed partial class MindServerTests
{
    /// <summary>
    /// 读取指定项目本轮可见的资料
    /// </summary>
    /// <returns>面板快照</returns>
    private Task<JsonObject> GrowthReportAsync() => SendJsonAsync(HttpMethod.Get, "/growth?projectId=alpha");

    /// <summary>
    /// 按本轮版本提交一次前台决定
    /// </summary>
    /// <param name="action">动作名称</param>
    /// <param name="data">选择和版本</param>
    /// <param name="status">预期响应</param>
    /// <returns>请求任务</returns>
    private async Task GrowthActionAsync(string action, JsonObject data, int status = 204)
    {
        data["action"] = action;
        data["confirmed"] = true;
        data["projectId"] = "alpha";
        data["revision"] = (await GrowthReportAsync())["revision"]!.DeepClone();
        await SendJsonAsync(HttpMethod.Post, "/growth", data, status);
    }

    /// <summary>
    /// 文件摘录只允许用户修改校正值, 禁止跨项目访问或后台决定
    /// </summary>
    /// <returns>档案测试任务</returns>
    [Fact]
    public async Task GrowthFileKeepsOriginalAndChecksRevision()
    {
        var row = new JsonObject { ["choice"] = "file", ["day"] = "2026-12-03", ["excerpt"] = "原文", ["title"] = "标题", ["text"] = "第一版" };
        await SendJsonAsync(HttpMethod.Post, "/growth", row, 403);
        await GrowthActionAsync("save", row);
        await SendJsonAsync(HttpMethod.Post, "/growth", row, 409);
        await SendJsonAsync(HttpMethod.Post, "/growth", row, 403, delegatedToken: "background");
        var id = Assert.Single((await GrowthReportAsync())["items"]!.AsArray())!["id"]!.ToString();
        Assert.Empty((await SendJsonAsync(HttpMethod.Get, "/growth?projectId=alpha", caller: Bob))["items"]!.AsArray());
        Assert.Empty((await SendJsonAsync(HttpMethod.Get, "/growth"))["items"]!.AsArray());
        row["id"] = id;
        row["excerpt"] = "篡改";
        row["text"] = "校正版";
        await GrowthActionAsync("save", row);
        await GrowthActionAsync("star", new() { ["id"] = id });
        var saved = Assert.Single((await GrowthReportAsync())["items"]!.AsArray())!;
        Assert.Equal("原文", saved["excerpt"]!.ToString());
        Assert.Equal("校正版", saved["body"]!.ToString());
        Assert.Equal(1, (int)saved["star"]!);
        await GrowthActionAsync("delete", new() { ["id"] = id });
        Assert.Empty((await GrowthReportAsync())["items"]!.AsArray());
    }

    /// <summary>
    /// 归档后收藏立即撤销, 超期和删除后禁止回滚
    /// </summary>
    /// <returns>记忆测试任务</returns>
    [Fact]
    public async Task GrowthArchiveExpiresAndNeverResurrects()
    {
        var store = _app.Services.GetRequiredService<MindStore>();
        var memory = await store.UpsertMemoryAsync(Alice.AccountId, new("preference", "偏好", "浅色", ProjectId: "alpha"), null, false);
        var row = new JsonObject { ["choice"] = "clip", ["id"] = memory.MemoryId, ["version"] = memory.Version };
        await GrowthActionAsync("save", row);
        Assert.Single((await GrowthReportAsync())["items"]!.AsArray());
        await GrowthActionAsync("archive", row);
        Assert.Empty((await GrowthReportAsync())["items"]!.AsArray());
        await GrowthActionAsync("restore", row, 409);
        row["version"] = memory.Version + 1;
        await GrowthActionAsync("restore", row);
        row["version"] = memory.Version + 2;
        await GrowthActionAsync("archive", row);
        row["version"] = memory.Version + 3;
        _now = _now.AddDays(7);
        await GrowthActionAsync("restore", row, 409);
        await GrowthActionAsync("purge", row);
        await GrowthActionAsync("restore", row, 409);
    }

    /// <summary>
    /// 时间锁到期后实际暂停普通提醒, 紧急投递不受影响且可补偿
    /// </summary>
    /// <returns>审批测试任务</returns>
    [Fact]
    public async Task GrowthQuietEnforcesWaitEmergencyAndUndo()
    {
        var store = _app.Services.GetRequiredService<MindStore>();
        await GrowthReportAsync();
        var db = _app.Services.GetRequiredService<SqliteDatabase>();
        await db.ExecuteWriteAsync("""
            INSERT INTO mind_delivery(account_id,event_id,signal,metric,title,summary,priority) VALUES($a,77,'test',1,'提醒','内容',1);
            """, p => p.AddWithValue("$a", Alice.AccountId));
        await GrowthActionAsync("propose", new() { ["choice"] = "专注调试" });
        var request = Assert.Single((await GrowthReportAsync())["actions"]!.AsArray())!;
        Assert.Equal(1, (int)request["evidence"]!);
        var action = new JsonObject { ["id"] = request["id"]!.ToString() };
        await GrowthActionAsync("approve", action, 409);
        _now = _now.AddMinutes(3);
        await GrowthActionAsync("approve", action);
        Assert.Empty(await store.PendingAsync(Alice.AccountId, default));
        await db.ExecuteWriteAsync("UPDATE mind_delivery SET priority=5;");
        Assert.Single(await store.PendingAsync(Alice.AccountId, default));
        await db.ExecuteWriteAsync("UPDATE mind_delivery SET priority=1;");
        await GrowthActionAsync("undo", action);
        Assert.Single(await store.PendingAsync(Alice.AccountId, default));
        action["choice"] = "提前恢复";
        await GrowthActionAsync("reflect", action);
        await GrowthActionAsync("undo", action, 409);
    }

    /// <summary>
    /// 按天限制整理批次, 只消费一次反馈, 撤权时删除衍生资料
    /// </summary>
    /// <returns>闲时整理测试任务</returns>
    [Fact]
    public async Task GrowthIdleResumesWithFeedbackAndRevocation()
    {
        await GrowthReportAsync();
        var account = Alice.AccountId;
        var store = _app.Services.GetRequiredService<MindStore>();
        await store.SyncLeaseAsync(account, 1, default);
        await store.UpsertMemoryAsync(account, new("fact", "任务", "需要修复吗？", ProjectId: "alpha"), null, false);
        await store.UpsertMemoryAsync(account, new("fact", "记录", "其他资料", ProjectId: "alpha"), null, false);
        await GrowthActionAsync("focus", new() { ["hours"] = 24 });
        await GrowthActionAsync("allowance", new() { ["limit"] = 2 });
        await store.GrowthIdleAsync(account, _sdk, "lease", default);
        Assert.Empty((await GrowthReportAsync())["items"]!.AsArray());
        _sdk.Presence = new("idle", 120, false, _now.ToUnixTimeMilliseconds());
        await store.GrowthIdleAsync(account, _sdk, "lease", default);
        var digest = Assert.Single((await GrowthReportAsync())["items"]!.AsArray())!;
        Assert.Equal("question", digest["title"]!.ToString());
        _now = _now.AddMinutes(1);
        await store.GrowthIdleAsync(account, _sdk, "lease", default);
        Assert.Single((await GrowthReportAsync())["items"]!.AsArray());
        var rating = new JsonObject { ["id"] = digest["id"]!.ToString(), ["target"] = "digest", ["choice"] = "saved" };
        await GrowthActionAsync("rate", rating);
        await GrowthActionAsync("rate", rating, 409);
        await store.GrowthIdleAsync(account, _sdk, "lease", default);
        var report = await GrowthReportAsync();
        Assert.Equal(2, report["items"]!.AsArray().Count);
        Assert.Equal(2, (int)report["used"]!);
        Assert.Single(report["drift"]!.AsArray());
        await store.SyncLeaseAsync(account, -1, default);
        var revoked = await GrowthReportAsync();
        Assert.Empty(revoked["items"]!.AsArray());
        Assert.Empty(revoked["drift"]!.AsArray());
        Assert.Equal(0, (int)revoked["limit"]!);
    }

    /// <summary>
    /// 只对已获准的故障样本进行断网回归, 隔离不可用时拒绝执行
    /// </summary>
    /// <returns>演练任务</returns>
    [Fact]
    public async Task GrowthGymRequiresBudgetAndBoundReplay()
    {
        var store = _app.Services.GetRequiredService<MindStore>();
        await GrowthReportAsync();
        await store.SyncLeaseAsync(Alice.AccountId, 1, default);
        await ReplayActionAsync("replay", ReplayInput(await ReplaySourceAsync()));
        var item = Assert.Single((await GrowthReportAsync())["cases"]!.AsArray())!;
        var task = new JsonObject { ["id"] = item["id"]!.ToString(), ["choice"] = "lock" };
        await GrowthActionAsync("gym", task, 409);
        await GrowthActionAsync("allowance", new() { ["limit"] = 1 });
        await GrowthActionAsync("gym", task);
        _sdk.Presence = new("idle", 120, false, _now.ToUnixTimeMilliseconds());
        await store.GrowthIdleAsync(Alice.AccountId, _sdk, "lease", default);
        var result = Assert.Single((await GrowthReportAsync())["cases"]!.AsArray())!;
        Assert.Contains(result["state"]!.ToString(), new[] { "passed", "unavailable" });
        if (Environment.GetEnvironmentVariable("MIND_REQUIRE_GYM") == "1")
        {
            Assert.Equal("passed", result["state"]!.ToString());
            Assert.Equal("passed", await new GymJob("test", "timeout", "40,80,40", 100, 0).RunAsync(default));
            Assert.Equal("passed", await new GymJob("test", "budget", "40,80,40", 100, 0).RunAsync(default));
            Assert.Equal("notReproduced", await new GymJob("test", "timeout", "40,80,40", 200, 0).RunAsync(default));
        }
    }

    /// <summary>
    /// 跨八个模拟日采样, 校验八类状态只保留一周并在撤权时清空
    /// </summary>
    /// <returns>滚动趋势测试任务</returns>
    [Fact]
    public async Task GrowthTrendsRollOverAndProtectLockedSources()
    {
        var store = _app.Services.GetRequiredService<MindStore>();
        var account = Alice.AccountId;
        await GrowthReportAsync();
        await store.SyncLeaseAsync(account, 1, default);
        for (var i = 0; i < 8; i++)
        {
            _now = _now.AddDays(1);
            await store.GetSomaSnapshotAsync(account, false);
            await store.GetSomaSnapshotAsync(account, false);
        }
        var history = (await GrowthReportAsync())["daily"]!.AsArray();
        Assert.Equal(56, history.Count);
        Assert.All(history, day => Assert.Equal(1, (int)day!["count"]!));
        var locked = await store.UpsertMemoryAsync(account, new("fact", "保护", "锁定内容", Locked: true, ProjectId: "alpha"), null, false);
        var selected = new JsonObject { ["id"] = locked.MemoryId, ["choice"] = "clip", ["version"] = locked.Version };
        await GrowthActionAsync("archive", selected, 409);
        await GrowthActionAsync("save", selected, 409);
        await store.SyncLeaseAsync(account, -1, default);
        Assert.Empty((await GrowthReportAsync())["daily"]!.AsArray());
    }

    /// <summary>
    /// 核验签批过期和驳回后不能再次执行
    /// </summary>
    /// <returns>时限测试任务</returns>
    [Fact]
    public async Task GrowthExpiredApprovalAndRejectedCannotExecute()
    {
        await GrowthActionAsync("propose", new() { ["choice"] = "专注" });
        var old = new JsonObject { ["id"] = (await GrowthReportAsync())["actions"]![0]!["id"]!.ToString() };
        _now = _now.AddDays(1);
        await GrowthActionAsync("approve", old, 409);
        await GrowthActionAsync("propose", new() { ["choice"] = "调试" });
        var second = new JsonObject { ["id"] = (await GrowthReportAsync())["actions"]![0]!["id"]!.ToString() };
        await GrowthActionAsync("reject", second);
        _now = _now.AddMinutes(4);
        await GrowthActionAsync("approve", second, 409);
        Assert.Equal(0, (long)(await GrowthReportAsync())["quiet"]!);
    }

    /// <summary>
    /// 只在用户选定的凭据和像素范围内预览, 可在有本地识别包的宿主上要求实际识别
    /// </summary>
    /// <returns>图像摘录验证任务</returns>
    [Fact]
    public async Task GrowthLocalOcrRejectsMismatchedPixelsAndNeverSavesPreview()
    {
        const string path = "/growth/recognize";
        var input = new JsonObject { ["width"] = 300, ["height"] = 90, ["pixels"] = "AA==", ["confirmed"] = true };
        await SendJsonAsync(HttpMethod.Post, path, input, 400);
        await SendJsonAsync(HttpMethod.Post, path, input, 403, delegatedToken: "background");
        if (Environment.GetEnvironmentVariable("MIND_REQUIRE_OCR") == "1")
        {
            var image = Enumerable.Repeat((byte)255, 300 * 90).ToArray();
            string[] glyphs = ["11111001000010000100001000010000100", "11111100001000011110100001000011111",
                "01111100001000001110000010000111110", "11111001000010000100001000010000100"];
            for (var index = 0; index < glyphs.Length; index++)
            {
                for (var y = 0; y < 56; y++)
                {
                    for (var x = 0; x < 40; x++)
                    {
                        if (glyphs[index][y / 8 * 5 + x / 8] == '1')
                        {
                            image[(y + 17) * 300 + 45 + index * 54 + x] = 0;
                        }
                    }
                }
            }
            input["pixels"] = Convert.ToBase64String(image);
            var result = await SendJsonAsync(HttpMethod.Post, path, input);
            Assert.Contains("TEST", result["text"]!.ToString().Replace(" ", ""), StringComparison.OrdinalIgnoreCase);
            Assert.Empty((await GrowthReportAsync())["items"]!.AsArray());
        }
    }
}
