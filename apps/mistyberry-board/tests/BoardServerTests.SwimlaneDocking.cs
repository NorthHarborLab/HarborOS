using System.Net.Http.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;
using MistyBerry.AppSdk.Testing;
using MistyBerry.Board.Server;
using MistyBerry.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace MistyBerry.Board.Tests;

/// <summary>
/// 验证 v0.2.0 增量数据库迁移孤儿卡片吸附, 泳道内垂直重排保版本号, 跨泳道插槽流转与末条泳道保护
/// </summary>
public sealed partial class BoardServerTests
{
    /// <summary>
    /// 验证从仅执行 0001_initial.sql 的 v0.1.0 旧库平滑升级至 0002 时自动吸附孤儿任务并回填确定性 sort_order
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task Migration0001To0002DocksOrphanTasksIntoMatchingOrFirstSwimlaneAndBackfillsSortOrder()
    {
        var upgradeDir = Directory.CreateTempSubdirectory("hboard-upgrade-v1-v2-").FullName;
        try
        {
            var dbPath = Path.Combine(upgradeDir, "board.db");
            var allMigrations = SqliteEmbeddedMigrations.LoadFromAssembly(
                typeof(BoardStore).Assembly,
                "MistyBerry.Board.Server.Migrations.");
            var v1Only = allMigrations.Where(static m => m.Version == 1).ToArray();
            Assert.Single(v1Only);

            await using (var v1Db = new SqliteDatabase(dbPath))
            {
                await v1Db.ApplyMigrationsAsync(v1Only);
                await v1Db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
                {
                    await tx.ExecuteAsync(
                        """
                        INSERT INTO board_workspaces (
                            id, account_id, name, description, status, is_default, tags_json,
                            linked_path, linked_url, created_by, updated_by, revision, created_at_ms, updated_at_ms
                        ) VALUES
                            ('ws_legacy', 101, 'Legacy v0.1 Workspace', '', 'active', 1, '[]', NULL, NULL, 'user:alice', 'user:alice', 1, 1000, 1000),
                            ('ws_empty_lanes', 101, 'No Lanes Legacy Workspace', '', 'active', 0, '[]', NULL, NULL, 'user:alice', 'user:alice', 1, 1001, 1001);
                        """,
                        cancellationToken: ct);

                    await tx.ExecuteAsync(
                        """
                        INSERT INTO board_sections (
                            id, account_id, workspace_id, name, bound_status, color, x, y, width, height, sort_order, revision, created_at_ms, updated_at_ms
                        ) VALUES
                            ('sec_todo', 101, 'ws_legacy', '待办 / Todo', 'todo', 'neutral', 40, 60, 320, 560, 0, 1, 1000, 1000),
                            ('sec_inprog', 101, 'ws_legacy', '进行中 / In Progress', 'in_progress', 'accent', 392, 60, 320, 560, 1, 1, 1000, 1000);
                        """,
                        cancellationToken: ct);

                    // 插入 0.1.0 时代 section_id 为 NULL 的孤儿卡片及同泳道既有卡片, 按 y 与 created_at_ms 验证确定性排序
                    await tx.ExecuteAsync(
                        """
                        INSERT INTO board_tasks (
                            id, account_id, workspace_id, section_id, title, description, status, priority,
                            tags_json, checklist_json, x, y, width, height, color,
                            start_at_ms, due_at_ms, remind_at_ms, reminder_fired_at_ms, estimated_minutes, completed_at_ms,
                            linked_path, linked_url, created_by, updated_by, revision, created_at_ms, updated_at_ms
                        ) VALUES
                            ('tsk_inprog_lower', 101, 'ws_legacy', 'sec_inprog', 'Docked Lower Card', '', 'in_progress', 'medium', '[]', '[]', 412, 340, 280, 140, 'neutral', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 'user:alice', 'user:alice', 3, 1100, 1100),
                            ('tsk_inprog_orphan', 101, 'ws_legacy', NULL, 'Floating Upper Orphan', '', 'in_progress', 'high', '[]', '[]', 960, 90, 520, 140, 'neutral', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 'user:alice', 'user:alice', 2, 1200, 1200),
                            ('tsk_cancelled_orphan', 101, 'ws_legacy', NULL, 'Cancelled Fallback Orphan', '', 'cancelled', 'low', '[]', '[]', -120, 480, 310, 140, 'neutral', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 'user:alice', 'user:alice', 1, 1300, 1300),
                            ('tsk_nolane_orphan', 101, 'ws_empty_lanes', NULL, 'Zero Swimlane Orphan', '', 'todo', 'medium', '[]', '[]', 200, 200, 280, 140, 'neutral', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 'user:alice', 'user:alice', 1, 1400, 1400);
                        """,
                        cancellationToken: ct);
                });
            }

            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.SetMinimumLevel(LogLevel.Error);
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.AddMistyBerryApp(BoardJsonContext.Default);
            builder.Services.AddSingleton(new MistyBerryAppRuntime(upgradeDir, false, 192, "test-upgrade"));
            builder.Services.AddSingleton<IMistyBerryKernelSdkClient>(new FakeMistyBerryKernelSdkClient());
            builder.Services.AddSingleton<Func<DateTimeOffset>>(() => _now);

            await using var upgradedApp = await Server.Program.BuildAsync(builder);
            await upgradedApp.StartAsync();
            try
            {
                using var client = new HttpClient { BaseAddress = new Uri(upgradedApp.Urls.Single()) };
                using var req1 = MistyBerryTestCallerHeaders.ApplyCallerHeaders(
                    new HttpRequestMessage(HttpMethod.Get, "/workspaces/ws_legacy"),
                    Alice);
                using var resp1 = await client.SendAsync(req1);
                resp1.EnsureSuccessStatusCode();
                var snap1 = JsonNode.Parse(await resp1.Content.ReadAsStringAsync())!.AsObject();
                var tasks1 = snap1["tasks"]!.AsArray();
                Assert.Equal(3, tasks1.Count);

                // cancelled 孤儿任务无匹配 bound_status 泳道, 回退吸附至首条泳道 sec_todo 且保留状态
                var cancelled = tasks1.Single(static t => t!["id"]!.ToString() == "tsk_cancelled_orphan")!;
                Assert.Equal("sec_todo", cancelled["sectionId"]!.ToString());
                Assert.Equal("cancelled", cancelled["status"]!.ToString());
                Assert.Equal(0, cancelled["sortOrder"]!.GetValue<int>());
                Assert.Equal(56d, cancelled["x"]!.GetValue<double>());
                Assert.Equal(116d, cancelled["y"]!.GetValue<double>());
                Assert.Equal(288d, cancelled["width"]!.GetValue<double>());

                // in_progress 孤儿任务 (y=90) 吸附至 sec_inprog 并排在既有卡片 (y=340) 之前
                var inProgTasks = tasks1
                    .Where(static t => t!["sectionId"]!.ToString() == "sec_inprog")
                    .ToArray();
                Assert.Equal(2, inProgTasks.Length);
                Assert.Equal("tsk_inprog_orphan", inProgTasks[0]!["id"]!.ToString());
                Assert.Equal(0, inProgTasks[0]!["sortOrder"]!.GetValue<int>());
                Assert.Equal(408d, inProgTasks[0]!["x"]!.GetValue<double>());
                Assert.Equal(116d, inProgTasks[0]!["y"]!.GetValue<double>());
                Assert.Equal(288d, inProgTasks[0]!["width"]!.GetValue<double>());

                Assert.Equal("tsk_inprog_lower", inProgTasks[1]!["id"]!.ToString());
                Assert.Equal(1, inProgTasks[1]!["sortOrder"]!.GetValue<int>());
                Assert.Equal(408d, inProgTasks[1]!["x"]!.GetValue<double>());
                Assert.Equal(272d, inProgTasks[1]!["y"]!.GetValue<double>());
                Assert.Equal(3L, inProgTasks[1]!["revision"]!.GetValue<long>());

                // 原本 0 泳道的工作空间自动补齐默认待办泳道并吸附孤儿卡片
                using var req2 = MistyBerryTestCallerHeaders.ApplyCallerHeaders(
                    new HttpRequestMessage(HttpMethod.Get, "/workspaces/ws_empty_lanes"),
                    Alice);
                using var resp2 = await client.SendAsync(req2);
                resp2.EnsureSuccessStatusCode();
                var snap2 = JsonNode.Parse(await resp2.Content.ReadAsStringAsync())!.AsObject();
                var autoSec = Assert.Single(snap2["sections"]!.AsArray())!;
                var dockedOrphan = Assert.Single(snap2["tasks"]!.AsArray())!;
                Assert.Equal(autoSec["id"]!.ToString(), dockedOrphan["sectionId"]!.ToString());
                Assert.Equal(0, dockedOrphan["sortOrder"]!.GetValue<int>());
            }
            finally
            {
                upgradedApp.Services.GetRequiredService<BoardShutdownCoordinator>().SignalShutdown();
                upgradedApp.Services.GetRequiredService<BoardEventHub>().CompleteAll();
                await upgradedApp.StopAsync();
            }
        }
        finally
        {
            if (Directory.Exists(upgradeDir))
            {
                Directory.Delete(upgradeDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// 验证泳道内垂直重排 (TargetIndex) 精确持久化顺序, 保持兄弟卡片 revision 不变并禁止清空 sectionId
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task IntraSwimlaneVerticalReorderPreservesSiblingRevisionsAndForbidsNullSectionDetach()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var t0 = (await SendJsonAsync(HttpMethod.Post, $"/workspaces/{wsId}/tasks", new JsonObject { ["title"] = "Card Zero" }, 201))["task"]!;
        var t1 = (await SendJsonAsync(HttpMethod.Post, $"/workspaces/{wsId}/tasks", new JsonObject { ["title"] = "Card One" }, 201))["task"]!;
        var t2 = (await SendJsonAsync(HttpMethod.Post, $"/workspaces/{wsId}/tasks", new JsonObject { ["title"] = "Card Two" }, 201))["task"]!;

        var todoSecId = t0["sectionId"]!.ToString();
        var t0Id = t0["id"]!.ToString();
        var t1Id = t1["id"]!.ToString();
        var t2Id = t2["id"]!.ToString();

        Assert.Equal(0, t0["sortOrder"]!.GetValue<int>());
        Assert.Equal(1, t1["sortOrder"]!.GetValue<int>());
        Assert.Equal(2, t2["sortOrder"]!.GetValue<int>());

        // 先编辑 t1 使其 revision 变为 2, 验证后续被动位移不会篡改其版本号
        await SendJsonAsync(
            HttpMethod.Put,
            $"/tasks/{t1Id}",
            new JsonObject { ["expectedRevision"] = 1, ["title"] = "Card One Edited" });

        // 将底部 t2 拖至泳道顶部 targetIndex = 0
        var moveT2ToTop = await SendJsonAsync(
            HttpMethod.Put,
            $"/tasks/{t2Id}",
            new JsonObject
            {
                ["expectedRevision"] = 1,
                ["sectionId"] = todoSecId,
                ["updateSectionId"] = true,
                ["targetIndex"] = 0,
            });
        Assert.Equal(0, moveT2ToTop["task"]!["sortOrder"]!.GetValue<int>());
        Assert.Equal(2L, moveT2ToTop["task"]!["revision"]!.GetValue<long>());

        var reordered = moveT2ToTop["reorderedTasks"]!.AsArray();
        Assert.Equal(3, reordered.Count);
        Assert.Equal(t2Id, reordered[0]!["id"]!.ToString());
        Assert.Equal(t0Id, reordered[1]!["id"]!.ToString());
        Assert.Equal(1L, reordered[1]!["revision"]!.GetValue<long>());
        Assert.Equal(t1Id, reordered[2]!["id"]!.ToString());
        Assert.Equal(2L, reordered[2]!["revision"]!.GetValue<long>());

        // 不重新拉取快照, 直接使用兄弟卡片 t0 的原始 expectedRevision = 1 连续拖拽到底部槽位 2, 必须零 409 冲突成功
        var moveT0ToBottom = await SendJsonAsync(
            HttpMethod.Put,
            $"/tasks/{t0Id}",
            new JsonObject
            {
                ["expectedRevision"] = 1,
                ["targetIndex"] = 2,
            });
        Assert.Equal(2, moveT0ToBottom["task"]!["sortOrder"]!.GetValue<int>());
        Assert.Equal(2L, moveT0ToBottom["task"]!["revision"]!.GetValue<long>());

        // 尝试显式将 sectionId 清空为 null, 必须保持停靠在原泳道内
        var attemptedClear = await SendJsonAsync(
            HttpMethod.Put,
            $"/tasks/{t0Id}",
            new JsonObject
            {
                ["expectedRevision"] = 2,
                ["updateSectionId"] = true,
                ["sectionId"] = null,
            });
        Assert.Equal(todoSecId, attemptedClear["task"]!["sectionId"]!.ToString());
        Assert.Equal(2, attemptedClear["task"]!["sortOrder"]!.GetValue<int>());

        var snap = await SendJsonAsync(HttpMethod.Get, $"/workspaces/{wsId}");
        var snapTasks = snap["tasks"]!.AsArray();
        Assert.Equal([t2Id, t1Id, t0Id], snapTasks.Select(static x => x!["id"]!.ToString()).ToArray());
        Assert.Equal([0, 1, 2], snapTasks.Select(static x => x!["sortOrder"]!.GetValue<int>()).ToArray());
    }

    /// <summary>
    /// 验证跨泳道指定 TargetIndex 精确插入槽位, 紧凑重排源泳道并自动联动状态与完成时间戳
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task CrossSwimlaneMoveWithTargetIndexInsertsExactSlotCompactsSourceAndTransitionsStatus()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var initialSnap = await SendJsonAsync(HttpMethod.Get, $"/workspaces/{wsId}");
        var sections = initialSnap["sections"]!.AsArray();
        var todoSecId = sections.First(static s => s!["boundStatus"]?.ToString() == "todo")!["id"]!.ToString();
        var inProgSecId = sections.First(static s => s!["boundStatus"]?.ToString() == "in_progress")!["id"]!.ToString();
        var doneSecId = sections.First(static s => s!["boundStatus"]?.ToString() == "done")!["id"]!.ToString();

        var s0Id = (await SendJsonAsync(HttpMethod.Post, $"/workspaces/{wsId}/tasks", new JsonObject { ["title"] = "S0" }, 201))["task"]!["id"]!.ToString();
        var s1Id = (await SendJsonAsync(HttpMethod.Post, $"/workspaces/{wsId}/tasks", new JsonObject { ["title"] = "S1" }, 201))["task"]!["id"]!.ToString();
        var s2Id = (await SendJsonAsync(HttpMethod.Post, $"/workspaces/{wsId}/tasks", new JsonObject { ["title"] = "S2" }, 201))["task"]!["id"]!.ToString();

        var d0Id = (await SendJsonAsync(HttpMethod.Post, $"/workspaces/{wsId}/tasks", new JsonObject { ["title"] = "D0", ["status"] = "done" }, 201))["task"]!["id"]!.ToString();
        var d1Id = (await SendJsonAsync(HttpMethod.Post, $"/workspaces/{wsId}/tasks", new JsonObject { ["title"] = "D1", ["status"] = "done" }, 201))["task"]!["id"]!.ToString();

        // 将源泳道中间的 S1 跨泳道拖入 Done 泳道中间槽位 targetIndex = 1, 即使传入越界自由坐标也必须锁定归一化
        var movedToDone = await SendJsonAsync(
            HttpMethod.Put,
            $"/tasks/{s1Id}",
            new JsonObject
            {
                ["expectedRevision"] = 1,
                ["sectionId"] = doneSecId,
                ["updateSectionId"] = true,
                ["targetIndex"] = 1,
                ["x"] = 9999,
                ["y"] = -400,
                ["width"] = 777,
            });
        var movedTask = movedToDone["task"]!.AsObject();
        Assert.Equal(doneSecId, movedTask["sectionId"]!.ToString());
        Assert.Equal(1, movedTask["sortOrder"]!.GetValue<int>());
        Assert.Equal("done", movedTask["status"]!.ToString());
        Assert.Equal(_now.ToUnixTimeMilliseconds(), movedTask["completedAtMs"]!.GetValue<long>());
        Assert.Equal(1112d, movedTask["x"]!.GetValue<double>());
        Assert.Equal(272d, movedTask["y"]!.GetValue<double>());
        Assert.Equal(288d, movedTask["width"]!.GetValue<double>());

        var afterMoveSnap = await SendJsonAsync(HttpMethod.Get, $"/workspaces/{wsId}");
        var allTasks = afterMoveSnap["tasks"]!.AsArray();

        var todoRemaining = allTasks.Where(t => t!["sectionId"]!.ToString() == todoSecId).ToArray();
        Assert.Equal([s0Id, s2Id], todoRemaining.Select(static t => t!["id"]!.ToString()).ToArray());
        Assert.Equal([0, 1], todoRemaining.Select(static t => t!["sortOrder"]!.GetValue<int>()).ToArray());
        Assert.All(todoRemaining, static t => Assert.Equal(1L, t!["revision"]!.GetValue<long>()));

        var doneOrdered = allTasks.Where(t => t!["sectionId"]!.ToString() == doneSecId).ToArray();
        Assert.Equal([d0Id, s1Id, d1Id], doneOrdered.Select(static t => t!["id"]!.ToString()).ToArray());
        Assert.Equal([0, 1, 2], doneOrdered.Select(static t => t!["sortOrder"]!.GetValue<int>()).ToArray());
        Assert.Equal(1L, doneOrdered[0]!["revision"]!.GetValue<long>());
        Assert.Equal(2L, doneOrdered[1]!["revision"]!.GetValue<long>());
        Assert.Equal(1L, doneOrdered[2]!["revision"]!.GetValue<long>());

        // 再将 S1 从 Done 拖至 InProgress 顶部槽位 0, 状态自动变为 in_progress 且清空 completedAtMs
        var movedToInProg = await SendJsonAsync(
            HttpMethod.Put,
            $"/tasks/{s1Id}",
            new JsonObject
            {
                ["expectedRevision"] = 2,
                ["sectionId"] = inProgSecId,
                ["updateSectionId"] = true,
                ["targetIndex"] = 0,
            });
        Assert.Equal("in_progress", movedToInProg["task"]!["status"]!.ToString());
        Assert.Null(movedToInProg["task"]!["completedAtMs"]);
        Assert.Equal(0, movedToInProg["task"]!["sortOrder"]!.GetValue<int>());
    }

    /// <summary>
    /// 验证删除非末条泳道时将其内任务追加迁移至剩余泳道末尾并拒绝删除工作空间的最后一条泳道
    /// </summary>
    /// <returns>断言完成任务</returns>
    [Fact]
    public async Task DeletingSwimlaneMigratesTasksToRemainingSwimlaneAndForbidsDeletingLastSwimlane()
    {
        var wsId = (await SendJsonAsync(HttpMethod.Get, "/workspaces"))["defaultWorkspaceId"]!.ToString();
        var snap = await SendJsonAsync(HttpMethod.Get, $"/workspaces/{wsId}");
        var sections = snap["sections"]!.AsArray();
        var todoSecId = sections[0]!["id"]!.ToString();
        var inProgSecId = sections[1]!["id"]!.ToString();
        var blockedSecId = sections[2]!["id"]!.ToString();
        var doneSecId = sections[3]!["id"]!.ToString();

        var inProgExistingId = (await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject { ["title"] = "Existing InProgress", ["status"] = "in_progress" },
            expectedStatus: 201))["task"]!["id"]!.ToString();

        var todoFirstId = (await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject { ["title"] = "Migrating Todo 1", ["status"] = "todo" },
            expectedStatus: 201))["task"]!["id"]!.ToString();

        var todoSecondId = (await SendJsonAsync(
            HttpMethod.Post,
            $"/workspaces/{wsId}/tasks",
            new JsonObject { ["title"] = "Migrating Todo 2", ["status"] = "todo" },
            expectedStatus: 201))["task"]!["id"]!.ToString();

        // 删除 todo 泳道后无其他 todo 绑定泳道, 两条任务应按原序追加至首条剩余泳道 in_progress 末尾并同步状态
        await SendJsonAsync(HttpMethod.Delete, $"/sections/{todoSecId}");

        var afterFirstDelete = await SendJsonAsync(HttpMethod.Get, $"/workspaces/{wsId}");
        var migratedTasks = afterFirstDelete["tasks"]!.AsArray();
        Assert.Equal(3, migratedTasks.Count);
        Assert.All(migratedTasks, t =>
        {
            Assert.Equal(inProgSecId, t!["sectionId"]!.ToString());
            Assert.Equal("in_progress", t!["status"]!.ToString());
        });
        Assert.Equal(
            [inProgExistingId, todoFirstId, todoSecondId],
            migratedTasks.Select(static t => t!["id"]!.ToString()).ToArray());
        Assert.Equal(
            [0, 1, 2],
            migratedTasks.Select(static t => t!["sortOrder"]!.GetValue<int>()).ToArray());

        // 继续删除 blocked 与 done 泳道直至仅剩最后一条 in_progress 泳道
        await SendJsonAsync(HttpMethod.Delete, $"/sections/{blockedSecId}");
        await SendJsonAsync(HttpMethod.Delete, $"/sections/{doneSecId}");

        var zhErr = await SendJsonAsync(
            HttpMethod.Delete,
            $"/sections/{inProgSecId}",
            expectedStatus: 400,
            acceptLanguage: "zh-CN");
        Assert.Equal("cannot_delete_last_section", zhErr["code"]!.ToString());

        var enErr = await SendJsonAsync(
            HttpMethod.Delete,
            $"/sections/{inProgSecId}",
            expectedStatus: 400,
            acceptLanguage: "en-US");
        Assert.Equal("cannot_delete_last_section", enErr["code"]!.ToString());
        Assert.Contains("last remaining swimlane", enErr["message"]!.ToString(), StringComparison.OrdinalIgnoreCase);

        var finalSnap = await SendJsonAsync(HttpMethod.Get, $"/workspaces/{wsId}");
        Assert.Single(finalSnap["sections"]!.AsArray());
        Assert.Equal(3, finalSnap["tasks"]!.AsArray().Count);
    }
}
