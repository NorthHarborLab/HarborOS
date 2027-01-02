using System.Diagnostics;
using System.Text.Json.Nodes;
using MistyBerry.Sqlite;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MistyBerry.Photos.Server.Tests;

/// <summary>
/// 在临时私库中执行真实进程中断和写入故障演练
/// </summary>
internal static class CrashProbe
{
    /// <summary>
    /// 在指定事务边界强制终止自身, 由独立进程接管
    /// </summary>
    /// <param name="phase">目标故障位置</param>
    /// <param name="at">当前程序位置</param>
    private static void Interrupt(string phase, string at)
    {
        if (phase == at)
        {
            Console.WriteLine($"interrupt={at}");
            Console.Out.Flush();
            Process.GetCurrentProcess().Kill();
        }
    }

    /// <summary>
    /// 仅对测试沙箱中的相册副本执行故障矩阵
    /// </summary>
    /// <param name="args">故障阶段</param>
    /// <returns>演练任务</returns>
    public static async Task Main(string[] args)
    {
        var phase = args.Single();
        var dir = Environment.GetEnvironmentVariable("MISTYBERRY_CRASH_DIR")!;
        Assert.Equal("/fault", dir);
        var file = Path.Combine(dir, "photos.db");
        var grants = JsonNode.Parse("""[{"id":"s","account":1,"expires":9999999999999}]""")!.AsArray();
        var items = JsonNode.Parse("""[{"path":"测试.jpg","modified":1,"size":1}]""")!.AsArray();
        using var db = new SqliteDatabase(file, 100);
        var store = new PhotoStore(db);
        var migrations = SqliteEmbeddedMigrations.LoadFromAssembly(typeof(PhotoStore).Assembly, "MistyBerry.Photos.Server.Migrations.");
        if (phase == "upgrading")
        {
            // 用 0.7.6 的表结构写入授权, 避免由新版本的核对逻辑提前访问新增字段
            await db.ApplyMigrationsAsync(migrations.Take(17).ToArray());
            await db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
            {
                await tx.ExecuteAsync("INSERT INTO sources(id,account,expires,lineage) VALUES('s',1,9999999999999,'s')", cancellationToken: ct);
            });
            await db.ExecuteInWriteTransactionAsync(async (tx, ct) =>
            {
                await tx.ExecuteAsync(migrations[17].Sql, cancellationToken: ct);
                Assert.Equal(1, await tx.QueryScalarInt64Async("SELECT count(*) FROM semantic_profiles", cancellationToken: ct));
                Interrupt(phase, "upgrading");
            });
        }
        if (phase == "recover" && (await File.ReadAllTextAsync("/tmp/log")).Contains("interrupt=upgrading", StringComparison.Ordinal))
        {
            Assert.Equal(17, await db.QueryScalarInt64Async("SELECT count(*) FROM _schema_migrations"));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM sources"));
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM sqlite_schema WHERE name='semantic_profiles'"));
        }
        await store.InitializeAsync();
        Assert.Equal(migrations.Count, await db.QueryScalarInt64Async("SELECT count(*) FROM _schema_migrations"));
        Interrupt(phase, "before");
        await store.ReconcileAsync(grants, default, 1, 2);
        Interrupt(phase, "queued");
        var now = phase == "recover" ? 40000L : 1L;
        var lease = await store.ClaimAsync(now, default);
        Interrupt(phase, "running");
        if (phase == "full")
        {
            using (var fill = new FileStream("/fault/fill", FileMode.CreateNew, FileAccess.Write))
            {
                var block = new byte[4096];
                Assert.Throws<IOException>(() =>
                {
                    for (var i = 0; i < 2048; i++)
                    {
                        fill.Write(block);
                    }
                    fill.Flush();
                });
                // 预留共享内存和 WAL 头, 让故障发生在数据页写入期间
                fill.SetLength(fill.Length - 65536);
            }
            for (var i = 0; i < 3000; i++)
            {
                var item = items[0]!.DeepClone();
                item["path"] = $"photo-{i}.jpg";
                items.Add(item);
            }
            var failure = await Assert.ThrowsAsync<SqliteException>(() =>
                store.CompleteAsync(lease!, items, now + 1, default, "committed"));
            Console.WriteLine($"full={failure.SqliteExtendedErrorCode}");
            Assert.Equal(13, failure.SqliteErrorCode);
            File.Delete("/fault/fill");
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM assets"));
            Assert.Equal("start", await db.QueryScalarStringAsync("SELECT cursor FROM sources"));
            return;
        }
        if (lease is not null)
        {
            Assert.True(await store.CompleteAsync(lease, items, now + 1, default, "committed"));
        }
        Interrupt(phase, "committed");
        var first = new FeatureSpace(1, "s", "image", new string('a', 64), 3);
        var second = first with { Model = new string('b', 64) };
        var index = store.Features;
        if (phase is "rebuilding" or "switched")
        {
            var time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach (var space in new[] { first, second })
            {
                Assert.Equal(1, await index.ScheduleAsync(space, default));
                var job = Assert.IsType<ModelLease>(await index.TakeAsync(space, time, default));
                Assert.Equal(1, await index.PutAsync(space, job, [3, 2, 1], default));
                if (space == second)
                {
                    Interrupt(phase, "rebuilding");
                }
                Assert.Equal(1, await index.ActivateAsync(space, default));
            }
            Interrupt(phase, "switched");
        }
        if (await db.QueryScalarInt64Async("SELECT count(*) FROM active_models") > 0)
        {
            var expected = await File.ReadAllTextAsync("/tmp/log");
            var active = expected.Contains("interrupt=switched", StringComparison.Ordinal) ? second : first;
            Assert.Single(await index.SearchAsync(active, [3, 2, 1], 20, items, default));
            Assert.Empty(await index.SearchAsync(active == first ? second : first, [3, 2, 1], 20, items, default));
            Assert.Equal(1, await index.ActivateAsync(first, default));
            Assert.Single(await index.SearchAsync(first, [3, 2, 1], 20, items, default));
            Assert.Empty(await index.SearchAsync(second, [3, 2, 1], 20, items, default));
        }
        Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM assets"));
        Assert.Equal("committed", await db.QueryScalarStringAsync("SELECT cursor FROM sources"));
        Assert.Null(await store.ClaimAsync(now + 2, default));
        await store.ReconcileAsync([], default, 100, 105);
        await store.ReconcileAsync(grants, default, 1, 2);
        Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM assets"));
        Assert.Equal(1, await db.QueryScalarInt64Async("SELECT resyncs FROM progress"));
        Assert.Equal("ok", await db.QueryScalarStringAsync("PRAGMA integrity_check"));
        Console.WriteLine("recovered");
    }
}
