using Harbor.HostBridge;
using Harbor.Kernel.Configuration;
using Harbor.Kernel.Core;
using Harbor.Kernel.SystemTools;
using Harbor.Sqlite;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Harbor.Kernel.Tests;

/// <summary>
/// 验证 Harbor File 的 .gitignore 忽略规则匹配、索引忽略持久化以及名称/类型/大小排序
/// </summary>
public sealed class LocalFilesIgnoreAndSortTests : IDisposable
{
    /// <summary>
    /// 隔离测试根目录
    /// </summary>
    private readonly string _tempDir = Directory.CreateTempSubdirectory("harbor-lf-ignore-").FullName;

    /// <summary>
    /// 释放临时测试目录
    /// </summary>
    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// 验证 GitIgnoreMatcher 支持默认规则、锚定路径、双星通配、感叹号反选与目录内 .gitignore
    /// </summary>
    [Fact]
    public void GitIgnoreMatcherHandlesDefaultsNegationAnchorsAndNestedIgnoreFiles()
    {
        var defaults = GitIgnoreMatcher.Parse(GitIgnoreMatcher.DefaultIgnoreRulesText);
        Assert.True(defaults.IsIgnored("node_modules", isDirectory: true));
        Assert.True(defaults.IsIgnored("apps/web/node_modules/vue/index.js", isDirectory: false));
        Assert.True(defaults.IsIgnored(".git/config", isDirectory: false));
        Assert.True(defaults.IsIgnored("draft.tmp", isDirectory: false));
        Assert.False(defaults.IsIgnored("src/index.ts", isDirectory: false));

        var custom = GitIgnoreMatcher.Parse("""
            # 注释
            /dist/
            **/cache/**
            *.tmp
            !important.tmp
            """);
        Assert.True(custom.IsIgnored("dist", isDirectory: true));
        Assert.True(custom.IsIgnored("dist/app.js", isDirectory: false));
        Assert.False(custom.IsIgnored("sub/dist", isDirectory: true));
        Assert.True(custom.IsIgnored("a/b/cache/item.bin", isDirectory: false));
        Assert.True(custom.IsIgnored("note.tmp", isDirectory: false));
        Assert.False(custom.IsIgnored("important.tmp", isDirectory: false));

        var subDir = Path.Combine(_tempDir, "proj");
        Directory.CreateDirectory(subDir);
        File.WriteAllText(Path.Combine(subDir, ".gitignore"), "*.log\n!keep.log\n");
        var extended = custom.ExtendForDirectory(subDir, "proj", respectGitignore: true);
        Assert.True(extended.IsIgnored("proj/debug.log", isDirectory: false));
        Assert.False(extended.IsIgnored("proj/keep.log", isDirectory: false));
        Assert.False(extended.IsIgnored("other/debug.log", isDirectory: false));
    }

    /// <summary>
    /// 验证目录索引保存忽略规则、扫描时跳过忽略子树并支持按名称/类型/大小排序检索
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task IndexServiceAppliesIgnoreRulesAndSortsSearchResults()
    {
        var homeDir = Path.Combine(_tempDir, "home");
        var dataDir = Path.Combine(_tempDir, "data");
        Directory.CreateDirectory(Path.Combine(homeDir, "docs"));
        Directory.CreateDirectory(Path.Combine(homeDir, "node_modules", "pkg"));
        Directory.CreateDirectory(dataDir);

        File.WriteAllText(Path.Combine(homeDir, "docs", "alpha.txt"), "1234567890");
        File.WriteAllText(Path.Combine(homeDir, "docs", "beta.md"), "12345");
        File.WriteAllText(Path.Combine(homeDir, "docs", "zeta.csv"), "1");
        File.WriteAllText(Path.Combine(homeDir, "docs", "temp.tmp"), "ignore-me");
        File.WriteAllText(Path.Combine(homeDir, "node_modules", "pkg", "index.js"), "should-be-ignored");

        using var service = new LocalFileSqliteIndexService(new KernelOptions { DataDirectory = dataDir });
        await service.SaveIgnoreSettingsAsync(homeDir, "node_modules/\n*.tmp\n", respectGitignore: true);
        await service.TriggerScanAsync(homeDir, Path.Combine(homeDir));

        var status = await service.GetStatus(homeDir);
        Assert.Equal(true, status["respectGitignore"]?.GetValue<bool>());
        var root = status["roots"]!.AsArray()[0]!.AsObject();
        Assert.True(root["ignoredEntries"]!.GetValue<long>() >= 2);
        Assert.Equal(3, root["totalFiles"]!.GetValue<long>());

        var bySizeDesc = await service.Search(homeDir, "", homeDir, "file", null, null, null, true, 1, 20, "size", "desc");
        var sizeNames = bySizeDesc["items"]!.AsArray().Select(n => n!["name"]!.ToString()).ToArray();
        Assert.Equal(["alpha.txt", "beta.md", "zeta.csv"], sizeNames);

        var byKindAsc = await service.Search(homeDir, "", homeDir, "file", null, null, null, true, 1, 20, "kind", "asc");
        var kindNames = byKindAsc["items"]!.AsArray().Select(n => n!["name"]!.ToString()).ToArray();
        Assert.Equal(["zeta.csv", "beta.md", "alpha.txt"], kindNames);

        var byNameDesc = await service.Search(homeDir, "", homeDir, "file", null, null, null, true, 1, 20, "name", "desc");
        var descNames = byNameDesc["items"]!.AsArray().Select(n => n!["name"]!.ToString()).ToArray();
        Assert.Equal(["zeta.csv", "beta.md", "alpha.txt"], descNames);
    }

    /// <summary>
    /// 验证本机文件列表执行器按名称、类型、大小与修改时间升序和降序排序
    /// </summary>
    [Fact]
    public void HostLocalFileExecutorSortsEntriesByNameKindSizeAndModified()
    {
        var homeDir = Path.Combine(_tempDir, "list-home");
        Directory.CreateDirectory(homeDir);
        Directory.CreateDirectory(Path.Combine(homeDir, "dir-b"));
        Directory.CreateDirectory(Path.Combine(homeDir, "dir-a"));

        var fileC = Path.Combine(homeDir, "c.txt");
        var fileA = Path.Combine(homeDir, "a.json");
        var fileB = Path.Combine(homeDir, "b.md");
        File.WriteAllText(fileC, "1");
        File.WriteAllText(fileA, "1234567890");
        File.WriteAllText(fileB, "12345");
        File.SetLastWriteTimeUtc(fileC, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(fileA, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(fileB, new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc));

        string[] ListNames(string sortBy, string sortOrder) =>
            new HostLocalFileExecutor(new HostFileOperationRequest
            {
                Operation = HostFileOperationKind.List,
                HomeDirectory = homeDir,
                Path = homeDir,
                SortBy = sortBy,
                SortOrder = sortOrder,
                Page = 1,
                PageSize = 20,
            }).Execute().List!.Items.Select(i => i.Name).ToArray();

        Assert.Equal(["dir-a", "dir-b", "a.json", "b.md", "c.txt"], ListNames("name", "asc"));
        Assert.Equal(["dir-b", "dir-a", "c.txt", "b.md", "a.json"], ListNames("name", "desc"));
        Assert.Equal(["dir-a", "dir-b", "c.txt", "b.md", "a.json"], ListNames("size", "asc"));
        Assert.Equal(["dir-a", "dir-b", "a.json", "b.md", "c.txt"], ListNames("size", "desc"));
        Assert.Equal(["dir-a", "dir-b", "a.json", "b.md", "c.txt"], ListNames("kind", "asc"));
        Assert.Equal(["dir-a", "dir-b", "c.txt", "b.md", "a.json"], ListNames("kind", "desc"));
        Assert.Equal(["dir-a", "dir-b", "b.md", "a.json", "c.txt"], ListNames("modifiedAt", "desc"));
    }

    /// <summary>
    /// 验证 CronScheduleParser 支持 Quartz 五六七段表达式、时区换算与非法双问号拦截
    /// </summary>
    [Fact]
    public void CronScheduleParserSupportsQuartzExpressionsAndTimeZones()
    {
        Assert.True(CronScheduleParser.TryResolveTimeZone("Asia/Shanghai", out var shanghai));
        Assert.False(CronScheduleParser.TryResolveTimeZone("Not/A_Zone", out _));

        var afterUtc = new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);
        Assert.True(CronScheduleParser.TryComputeNextZonedUtc("0 30 3 * * ?", shanghai, afterUtc, out var dailyNext));
        Assert.Equal(new DateTimeOffset(2026, 12, 26, 19, 30, 0, TimeSpan.Zero), dailyNext);

        Assert.True(CronScheduleParser.TryComputeNextZonedUtc("0 0 3 ? * MON", shanghai, afterUtc, out var monNext));
        var monLocal = TimeZoneInfo.ConvertTime(monNext, shanghai);
        Assert.Equal(DayOfWeek.Monday, monLocal.DayOfWeek);
        Assert.Equal(3, monLocal.Hour);

        Assert.True(CronScheduleParser.TryComputeNextZonedUtc("0 0 2 L * ?", shanghai, afterUtc, out var lastDayNext));
        var lastDayLocal = TimeZoneInfo.ConvertTime(lastDayNext, shanghai);
        Assert.Equal(31, lastDayLocal.Day);
        Assert.Equal(12, lastDayLocal.Month);

        Assert.True(CronScheduleParser.TryComputeNextZonedUtc("30 3 * * *", shanghai, afterUtc, out var fiveFieldNext));
        Assert.Equal(dailyNext, fiveFieldNext);

        Assert.False(CronScheduleParser.TryComputeNextZonedUtc("0 0 2 ? * ?", shanghai, afterUtc, out _));
        Assert.False(CronScheduleParser.TryComputeNextZonedUtc("invalid cron", shanghai, afterUtc, out _));
    }

    /// <summary>
    /// 验证回收站自动清理策略接口读写、乐观并发冲突与到期定时清理
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task LocalTrashPolicyEndpointsAndScheduledCleanupWork()
    {
        await using var app = await KernelApplication.BuildInitializedAsync(
            [],
            opts =>
            {
                opts.DataDirectory = Path.Combine(_tempDir, "kernel-data");
                opts.HostAgentSocketPath = Path.Combine(_tempDir, "missing-agent.sock");
            },
            bindKestrelPorts: false,
            configureBuilder: b => b.WebHost.UseTestServer());
        await app.StartAsync();

        var client = app.GetTestClient();
        client.BaseAddress = new Uri("http://localhost:81/api/");

        var bootstrapContent = new StringContent(
            """{"username":"admin","displayName":"OS Admin","password":"password123"}""",
            Encoding.UTF8,
            "application/json");
        using var bootstrapResp = await client.PostAsync("auth/bootstrap", bootstrapContent);
        Assert.Equal(HttpStatusCode.OK, bootstrapResp.StatusCode);
        var cookie = Assert.Single(bootstrapResp.Headers.GetValues("Set-Cookie")).Split(';')[0];
        client.DefaultRequestHeaders.Add("Cookie", cookie);

        using var initialResp = await client.GetAsync("storage/local-files/trash/policy");
        Assert.Equal(HttpStatusCode.OK, initialResp.StatusCode);
        using var initialDoc = JsonDocument.Parse(await initialResp.Content.ReadAsStringAsync());
        Assert.True(initialDoc.RootElement.GetProperty("enabled").GetBoolean());
        Assert.Equal(30, initialDoc.RootElement.GetProperty("retentionDays").GetInt32());
        Assert.Equal("cron", initialDoc.RootElement.GetProperty("scheduleKind").GetString());
        Assert.Equal("0 30 3 * * ?", initialDoc.RootElement.GetProperty("cronExpression").GetString());
        Assert.False(string.IsNullOrWhiteSpace(initialDoc.RootElement.GetProperty("nextRunAt").GetString()));

        var updateBody = """{"enabled":true,"retentionDays":7,"scheduleKind":"interval","intervalSeconds":3600,"cronExpression":null,"timeZoneId":"Asia/Shanghai","revision":"0"}""";
        using var updateResp = await client.PutAsync(
            "storage/local-files/trash/policy",
            new StringContent(updateBody, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);
        using var updateDoc = JsonDocument.Parse(await updateResp.Content.ReadAsStringAsync());
        var rev = updateDoc.RootElement.GetProperty("revision").GetString()!;
        Assert.Equal(7, updateDoc.RootElement.GetProperty("retentionDays").GetInt32());
        Assert.Equal("interval", updateDoc.RootElement.GetProperty("scheduleKind").GetString());

        var staleBody = """{"enabled":true,"retentionDays":15,"scheduleKind":"cron","intervalSeconds":86400,"cronExpression":"0 30 3 * * ?","timeZoneId":"Asia/Shanghai","revision":"999999"}""";
        using var staleResp = await client.PutAsync(
            "storage/local-files/trash/policy",
            new StringContent(staleBody, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Conflict, staleResp.StatusCode);

        using var reloadResp = await client.GetAsync("storage/local-files/trash/policy");
        Assert.Equal(HttpStatusCode.OK, reloadResp.StatusCode);
        using var reloadDoc = JsonDocument.Parse(await reloadResp.Content.ReadAsStringAsync());
        Assert.Equal(7, reloadDoc.RootElement.GetProperty("retentionDays").GetInt32());
        Assert.Equal(rev, reloadDoc.RootElement.GetProperty("revision").GetString());

        var coreDb = app.Services.GetRequiredService<SqliteDatabase>();
        var opsDb = app.Services.GetRequiredKeyedService<SqliteDatabase>("Ops");
        var fileOps = app.Services.GetRequiredService<FileOperations>();
        var scheduler = app.Services.GetRequiredService<CronSchedulerService>();
        var accountId = await coreDb.QuerySingleOrDefaultAsync("SELECT id FROM accounts LIMIT 1", r => r.GetString(0));
        Assert.NotNull(accountId);

        var homeDir = Path.Combine(_tempDir, "trash-home");
        var expiredSlot = Path.Combine(homeDir, ".harbor", "trash", "expired-slot");
        var freshSlot = Path.Combine(homeDir, ".harbor", "trash", "fresh-slot");
        Directory.CreateDirectory(expiredSlot);
        Directory.CreateDirectory(freshSlot);
        File.WriteAllText(Path.Combine(expiredSlot, "old.txt"), "old");
        File.WriteAllText(Path.Combine(freshSlot, "new.txt"), "new");
        Directory.SetLastWriteTimeUtc(expiredSlot, DateTime.UtcNow.AddDays(-10));
        Directory.SetLastWriteTimeUtc(freshSlot, DateTime.UtcNow.AddDays(-1));

        fileOps.Records[(accountId!, "trash", "expired-slot")] = new JsonObject
        {
            ["id"] = "expired-slot",
            ["originalPath"] = Path.Combine(homeDir, "old.txt"),
            ["deletedAt"] = DateTimeOffset.UtcNow.AddDays(-10).ToString("O"),
            ["isDirectory"] = false,
        };
        fileOps.Records[(accountId!, "trash", "fresh-slot")] = new JsonObject
        {
            ["id"] = "fresh-slot",
            ["originalPath"] = Path.Combine(homeDir, "new.txt"),
            ["deletedAt"] = DateTimeOffset.UtcNow.AddDays(-1).ToString("O"),
            ["isDirectory"] = false,
        };

        await opsDb.ExecuteWriteAsync(
            "UPDATE local_trash_policies SET home_directory=$home,next_run_ms=$due WHERE account_id=$id",
            p =>
            {
                p.AddWithValue("$home", homeDir);
                p.AddWithValue("$due", DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeMilliseconds());
                p.AddWithValue("$id", accountId!);
            });

        await scheduler.RunTrashPoliciesAsync(CancellationToken.None);
        Assert.False(Directory.Exists(expiredSlot));
        Assert.True(Directory.Exists(freshSlot));
        Assert.False(fileOps.Records.ContainsKey((accountId!, "trash", "expired-slot")));
        Assert.True(fileOps.Records.ContainsKey((accountId!, "trash", "fresh-slot")));

        var lastStatus = await opsDb.QuerySingleOrDefaultAsync(
            "SELECT last_status FROM local_trash_policies WHERE account_id=$id",
            r => r.GetNullableString(0),
            p => p.AddWithValue("$id", accountId!));
        Assert.Equal("success", lastStatus);

        using var placesResp = await client.GetAsync("storage/local-files/places");
        Assert.Equal(HttpStatusCode.OK, placesResp.StatusCode);
        using var placesDoc = JsonDocument.Parse(await placesResp.Content.ReadAsStringAsync());
        var userHome = placesDoc.RootElement.GetProperty("homePath").GetString()!;
        Directory.CreateDirectory(userHome);
        File.WriteAllText(Path.Combine(userHome, "small.txt"), "1");
        File.WriteAllText(Path.Combine(userHome, "large.txt"), "123456789012345");
        var encodedHome = Uri.EscapeDataString(userHome);
        using var sortDescResp = await client.GetAsync($"storage/local-files/entries?path={encodedHome}&page=1&pageSize=50&sortBy=size&sortOrder=desc");
        Assert.Equal(HttpStatusCode.OK, sortDescResp.StatusCode);
        using var sortDescDoc = JsonDocument.Parse(await sortDescResp.Content.ReadAsStringAsync());
        var sortedNames = sortDescDoc.RootElement.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("name").GetString()!).ToArray();
        Assert.Equal(["large.txt", "small.txt"], sortedNames);

        using var sortAscResp = await client.GetAsync($"storage/local-files/entries?path={encodedHome}&page=1&pageSize=50&sortBy=size&sortOrder=asc");
        Assert.Equal(HttpStatusCode.OK, sortAscResp.StatusCode);
        using var sortAscDoc = JsonDocument.Parse(await sortAscResp.Content.ReadAsStringAsync());
        var sortedAscNames = sortAscDoc.RootElement.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("name").GetString()!).ToArray();
        Assert.Equal(["small.txt", "large.txt"], sortedAscNames);
    }
}
