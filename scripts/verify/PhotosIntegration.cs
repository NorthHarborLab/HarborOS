using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Gateway;
using MistyBerry.Kernel.Packages;
using Microsoft.AspNetCore.Http;
using MistyBerry.Crypto;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Packager;
using MistyBerry.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 在已构建的原生候选上验证文件委托和后台扫描
/// </summary>
public sealed partial class M3PackageRuntimeTests
{
    /// <summary>
    /// 只在指定候选目录的集成环境执行真实双进程验收
    /// </summary>
    /// <returns>异步验收任务</returns>
    [Fact]
    public async Task NativePhotoDirectoryRoundTrip()
    {
        var stage = Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_TEST_STAGE")!;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folder = Directory.CreateDirectory(Path.Combine(home, "mistyberry-test-" + Guid.NewGuid().ToString("N")));
        var outside = Directory.CreateDirectory(Path.Combine(home, "mistyberry-move-" + Guid.NewGuid().ToString("N")));
        try
        {
            // 固定传感器采样, 保留真实前台让位与冷却逻辑, 避免并行编译导致主机热抑制
            await StartKernelAsync(new FakeAptHostBridge(), tidalGate:
                new MistyBerry.HostBridge.TidalExecutionGate(telemetryOverride: () => (10, 40)));
            var db = _app!.Services.GetRequiredService<SqliteDatabase>();
            var files = Path.Combine(stage, "local-files");
            var fileManifest = await File.ReadAllTextAsync(Path.Combine(files, "manifest.json"));
            await db.ExecuteWriteAsync("""
                UPDATE accounts SET linux_uid=$uid,home_directory=$home WHERE username='admin';
                INSERT INTO installed_apps(app_id,name,active_version,enabled,has_backend,publisher_key_id,
                    manifest_json,installed_at_ms,updated_at_ms)
                VALUES('local-files','Files',json_extract($m,'$.version'),1,1,'test',$m,1,1)
                  ON CONFLICT(app_id) DO UPDATE SET manifest_json=$m,active_version=excluded.active_version,
                      has_backend=1,enabled=1;
                INSERT OR IGNORE INTO app_capability_grants(app_id,capability,approved_by,approved_at_ms)
                SELECT 'local-files','service.files.libraries',id,1 FROM accounts WHERE username='admin';
                INSERT OR REPLACE INTO app_versions(app_id,version,public_web_dir,private_server_dir,manifest_json,installed_at_ms)
                VALUES('local-files',json_extract($m,'$.version'),$web,$server,$m,1);
                """, p =>
            {
                p.AddWithValue("$uid", MistyBerry.HostBridge.LinuxPeerCredentials.GetCurrentEffectiveUid());
                p.AddWithValue("$home", home);
                p.AddWithValue("$m", fileManifest);
                p.AddWithValue("$web", Path.Combine(files, "web"));
                p.AddWithValue("$server", Path.Combine(files, "server"));
            });
            await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
            const string catalog = "apps/local-files/libraries";
            Assert.Empty((await SendJsonAsync(catalog)).EnumerateArray());
            var realPlaces = (await SendJsonAsync("apps/local-files/places")).GetProperty("places");
            Assert.Equal("home", Assert.Single(realPlaces.EnumerateArray()).GetProperty("id").GetString());
            var (pub, key) = PackageSigner.GenerateKeyPair();
            using var archive = new MemoryStream();
            MbpkgArchiveBuilder.PackDirectory(Path.Combine(stage, "mistyberry-photos"), archive, key, pub);
            await SendJsonAsync("system/apps/publishers", JsonSerializer.Serialize(
                new TrustPublisherInput("Photos test", pub), KernelJsonContext.Default.TrustPublisherInput), 201);
            var baseline = Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_TEST_BASELINE");
            if (!string.IsNullOrWhiteSpace(baseline))
            {
                using var previous = new MemoryStream();
                MbpkgArchiveBuilder.PackDirectory(baseline, previous, key, pub);
                await SendJsonAsync("system/apps/install",
                    $$"""{"fileName":"mistyberry-photos.mbpkg","contentBase64":"{{Convert.ToBase64String(previous.ToArray())}}","grantedCapabilities":["db.sqlite","service.local-files.sources","service.local-files.share","tasks.write"]}""", 201);
                var oldSettings = await SendJsonAsync("apps/mistyberry-photos/settings", """{"quota":67,"flags":0}""");
                Assert.Equal(67, oldSettings.GetProperty("quota").GetInt32());
            }
            await SendJsonAsync("system/apps/install",
                $$"""{"fileName":"mistyberry-photos.mbpkg","contentBase64":"{{Convert.ToBase64String(archive.ToArray())}}","grantedCapabilities":["db.sqlite","service.local-files.sources","service.local-files.share","tasks.write"]}""", 201);
            if (!string.IsNullOrWhiteSpace(baseline))
            {
                var migrated = await SendJsonAsync("apps/mistyberry-photos/settings");
                Assert.Equal(67, migrated.GetProperty("quota").GetInt32());
                Assert.Equal(0, migrated.GetProperty("flags").GetInt32());
                Assert.Empty((await SendJsonAsync("apps/mistyberry-photos/sources")).EnumerateArray());
            }
            Assert.Equal("photos", Assert.Single((await SendJsonAsync(catalog)).EnumerateArray()).GetProperty("key").GetString());
            const string library = "apps/local-files/libraries/photos";
            Assert.Equal(0, (await SendJsonAsync(library)).GetProperty("total").GetInt32());
            var fixture = Convert.FromBase64String(
                "/9j/4AAQSkZJRgABAgAAAQABAAD//gAQTGF2YzYyLjExLjEwMAD/2wBDAAgEBAQEBAUFBQUFBQYGBgYGBgYGBgYGBgYHBwcICAgHBwcGBgcHCAgICAkJCQgICAgJCQoKCgwMCwsODg4RERT/xABLAAEBAAAAAAAAAAAAAAAAAAAACAEBAAAAAAAAAAAAAAAAAAAAABABAAAAAAAAAAAAAAAAAAAAABEBAAAAAAAAAAAAAAAAAAAAAP/AABEIACAAIAMBIgACEQADEQD/2gAMAwEAAhEDEQA/AJ/AAAAAAAB//9k=");
            await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "山.jpg"), fixture);
            var idle = Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_TEST_IDLE") == "1";
            var restart = idle || Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_TEST_RESTART") == "1";
            if (restart)
            {
                await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "remove.jpg"), fixture);
                await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "move.jpg"), fixture);
            }
            if (Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_TEST_IMPORT") == "1")
            {
                await VerifyImportAsync(outside.FullName, fixture);
            }
            var grant = await SendJsonAsync("system/file-grants",
                $$"""{"appId":"mistyberry-photos","path":"{{folder.FullName}}","isDirectory":true,"backgroundIndex":true}""");
            var id = grant.GetProperty("grantToken").GetString();
            var ops = _app.Services.GetRequiredKeyedService<SqliteDatabase>("Ops");
            Assert.Equal(1, await ops.QueryScalarInt64Async(
                "SELECT count(*) FROM os_event_log WHERE topic='os.sources.changed' AND account_id>0"));
            var dbPath = Path.Combine(_tempDir, "app-data", "mistyberry-photos", "photos.db");
            using var photos = new SqliteDatabase(dbPath, readOnly: true);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(55));
            while (!File.Exists(dbPath) || await photos.QueryScalarInt64Async(
                "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='assets'") == 0 ||
                await photos.QueryScalarInt64Async("SELECT count(*) FROM assets") == 0)
            {
                await Task.Delay(500, timeout.Token);
            }
            var name = "山.jpg";
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM sqlite_master WHERE name IN ('features','model_work')"));
            Assert.Equal(2, await photos.QueryScalarInt64Async("SELECT count(*) FROM sqlite_master WHERE name IN ('features','model_work')"));
            if (restart)
            {
                Assert.Equal(3, await photos.QueryScalarInt64Async("SELECT count(*) FROM assets"));
                var initialAsset = await photos.QueryScalarInt64Async(
                    "SELECT coalesce(max(asset_id),0) FROM assets WHERE path=$path AND physical IS NOT NULL",
                    p => p.AddWithValue("$path", name));
                var supervisor = _app.Services.GetRequiredService<AppProcessSupervisor>();
                var started = await supervisor.EnsureRunningAsync("mistyberry-photos");
                if (idle)
                {
                    await Task.Delay(TimeSpan.FromSeconds(305));
                }
                using var child = Process.GetProcessById(started.Pid);
                Assert.StartsWith(_tempDir, child.MainModule!.FileName, StringComparison.Ordinal);
                child.Kill();
                await child.WaitForExitAsync();
                File.Delete(Path.Combine(folder.FullName, "remove.jpg"));
                File.Move(Path.Combine(folder.FullName, "move.jpg"), Path.Combine(outside.FullName, "move.jpg"));
                await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "copy.png"), fixture);
                await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "hidden.jpg"), fixture);
                var ignored = Directory.CreateDirectory(Path.Combine(folder.FullName, "private"));
                await File.WriteAllTextAsync(Path.Combine(ignored.FullName, ".mistyberryignore"), "exclude");
                File.Move(Path.Combine(folder.FullName, "hidden.jpg"), Path.Combine(ignored.FullName, "hidden.jpg"));
                name = "山林.jpg";
                File.Move(Path.Combine(folder.FullName, "山.jpg"), Path.Combine(folder.FullName, name));
                // 只读取监管器快照和私库回执, 不能调用应用接口唤醒进程并掩盖自动重启问题
                var elapsed = Stopwatch.StartNew();
                var traceAt = 0L;
                while (await photos.QueryScalarInt64Async("SELECT count(*) FROM assets WHERE path=$name",
                    p => p.AddWithValue("$name", name)) == 0)
                {
                    if (elapsed.ElapsedMilliseconds >= traceAt)
                    {
                        var state = await photos.QueryScalarStringAsync("""
                            SELECT json_object('epoch',epoch,'failures',failures,
                              'dueIn',due-CAST(unixepoch('subsec')*1000 AS INTEGER),
                              'leaseIn',max(0,lease-CAST(unixepoch('subsec')*1000 AS INTEGER)),
                              'assets',(SELECT count(*) FROM assets WHERE source=s.id))
                            FROM sources s WHERE s.id=$id
                            """, p => p.AddWithValue("$id", id));
                        var running = supervisor.GetSessionSnapshot("mistyberry-photos");
                        var detail = $"重启后等待 {elapsed.ElapsedMilliseconds} ms, 进程 {running?.Pid}, 来源 {state}";
                        Console.WriteLine(detail);
                        Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(100), detail);
                        traceAt += 10000;
                    }
                    await Task.Delay(500);
                }
                Assert.Equal(2, await photos.QueryScalarInt64Async("SELECT count(*) FROM assets"));
                Assert.Equal(1, await photos.QueryScalarInt64Async("SELECT count(*) FROM assets WHERE path='copy.png'"));
                if (initialAsset != 0)
                {
                    Assert.Equal(initialAsset, await photos.QueryScalarInt64Async("SELECT asset_id FROM assets WHERE path=$path",
                        p => p.AddWithValue("$path", name)));
                }
                Assert.NotEqual(started.Pid, Assert.IsType<RunningAppSession>(supervisor.GetSessionSnapshot("mistyberry-photos")).Pid);
                Console.WriteLine($"常驻进程自行恢复并完成对账, 耗时 {elapsed.ElapsedMilliseconds} ms");
            }
            var status = await SendJsonAsync("apps/mistyberry-photos/sources");
            Assert.Equal(name == "山.jpg" ? 1 : 2, status[0].GetProperty("count").GetInt32());
            Assert.False(status[0].GetProperty("preview").GetBoolean());
            using var blocked = await SendRawAsync($"apps/mistyberry-photos/sources/{id}/preview?path={Uri.EscapeDataString(name)}", null, 403);
            var search = $"apps/mistyberry-photos/sources/{id}/search?q=%E5%B1%B1";
            Assert.Equal(name, (await SendJsonAsync(search))[0].GetString());
            var byExtension = $"apps/mistyberry-photos/sources/{id}/search?q=jpg";
            Assert.Equal(name, (await SendJsonAsync(byExtension))[0].GetString());
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, ".nomedia"), "");
            Assert.Empty((await SendJsonAsync(search)).EnumerateArray());
            File.Delete(Path.Combine(folder.FullName, ".nomedia"));
            // 在文件进程已响应且内核尚未交付的窗口撤销委托
            var pending = new DefaultHttpContext { RequestServices = _app.Services };
            pending.Request.Method = "GET";
            using var result = new MemoryStream();
            pending.Response.Body = result;
            var account = await db.QueryScalarInt64Async("SELECT id FROM accounts WHERE username='admin'");
            var caller = new MistyBerryCallerIdentity(account, "admin", MistyBerry.HostBridge.LinuxPeerCredentials.GetCurrentEffectiveUid(),
                false, false, "test");
            pending.Features.Set(new SourceScope(folder.FullName, id!, null, null, async () =>
            {
                using var revoked = await SendRawAsync($"apps/mistyberry-photos/sources/{id}", null, 204, "DELETE");
                return await db.QueryScalarInt64Async("SELECT count(*) FROM active_source_grants WHERE id=$id",
                    p => p.AddWithValue("$id", id)) != 0;
            }));
            await _app.Services.GetRequiredService<AppProcessSupervisor>()
                .ProxyHttpAsync(pending, "local-files", "sources/snapshot", caller);
            Assert.Equal(403, pending.Response.StatusCode);
            Assert.Equal(0, result.Length);
            Assert.Empty((await SendJsonAsync("apps/mistyberry-photos/sources")).EnumerateArray());
            Assert.Equal(0, await photos.QueryScalarInt64Async("SELECT count(*) FROM assets"));
            Assert.Equal(2, await ops.QueryScalarInt64Async(
                "SELECT count(*) FROM os_event_log WHERE topic='os.sources.changed' AND account_id>0"));
            await using (var movie = File.Create(Path.Combine(folder.FullName, "movie.mp4")))
            {
                await movie.WriteAsync("0000ftypisom"u8.ToArray());
                movie.Position = 150L * 1048576;
                movie.WriteByte(77);
            }
            var privacyTest = Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_TEST_PRIVACY") == "1";
            if (privacyTest)
            {
                var sample = new ProcessStartInfo("ffmpeg") { UseShellExecute = false };
                foreach (var arg in new[] { "-nostdin", "-v", "error", "-f", "lavfi", "-i", "testsrc2=s=320x240:d=3",
                    "-threads", "1", "-c:v", "mpeg4", Path.Combine(folder.FullName, "privacy.mp4") })
                {
                    sample.ArgumentList.Add(arg);
                }
                using var encoder = Process.Start(sample)!;
                await encoder.WaitForExitAsync();
                Assert.Equal(0, encoder.ExitCode);
            }
            using var background = await SendRawAsync("apps/mistyberry-photos/settings",
                """{"flags":2,"paused":false,"quota":64}""", 200);
            var replacement = await SendJsonAsync("system/file-grants",
                $$"""{"appId":"mistyberry-photos","path":"{{folder.FullName}}","isDirectory":true,"backgroundIndex":true,"preview":true,"media":true,"derive":true,"largeVideo":true}""");
            Assert.NotEqual(id, replacement.GetProperty("grantToken").GetString());
            using var stale = await SendRawAsync(search, null, 403);
            var secondId = replacement.GetProperty("grantToken").GetString();
            using var another = new CancellationTokenSource(TimeSpan.FromSeconds(55));
            while (await photos.QueryScalarInt64Async("SELECT count(*) FROM assets WHERE source=$id",
                p => p.AddWithValue("$id", secondId)) == 0)
            {
                await Task.Delay(500, another.Token);
            }
            while (await photos.QueryScalarInt64Async("""
                SELECT count(*) FROM renders JOIN media_labels USING(asset) JOIN assets ON asset=asset_id
                WHERE path=$path AND thumb IS NOT NULL AND done=3 AND scene='night'
                """, p => p.AddWithValue("$path", name)) == 0)
            {
                Assert.False(another.IsCancellationRequested, $"重授权后未能为 {name} 生成缩略图和场景");
                await Task.Delay(500);
            }
            if (Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_TEST_AGENT") is { } agent)
            {
                await VerifyPhotoSearchAsync(db, agent, secondId!, name, folder.FullName);
            }
            await VerifyPlaybackAsync(secondId!);
            await VerifySemanticAndWritebackAsync(photos, folder.FullName, secondId!, name, fixture);
            if (privacyTest)
            {
                const string route = "apps/mistyberry-photos/privacy";
                var media = (await SendJsonAsync("apps/mistyberry-photos/gallery")).GetProperty("items").EnumerateArray();
                var fixtureKey = media.Single(row => row.GetProperty("path").GetString() == "movie.mp4").GetProperty("key").GetString();
                await SendJsonAsync(route, $$"""{"items":[{"source":"{{secondId}}","key":"{{fixtureKey}}"}],"decision":"ordinary"}""");
                await SendJsonAsync(route, """{"options":{"flags":5,"threshold":95,"words":[]}}""");
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(80));
                while (await photos.QueryScalarInt64Async("""
                    SELECT count(*) FROM assets a JOIN privacy_checks c ON c.asset=a.asset_id
                    WHERE a.path IN ($name,'privacy.mp4') AND c.state='safe'
                    """, p => p.AddWithValue("$name", name)) < 2)
                {
                    var failures = await photos.QueryScalarStringAsync("""
                        SELECT group_concat(a.path||'/'||d.failure) FROM assets a JOIN photo_details d ON d.asset=a.asset_id
                        WHERE a.path IN ($name,'privacy.mp4')
                        """, p => p.AddWithValue("$name", name));
                    Assert.False(deadline.IsCancellationRequested, $"隐私图片与视频检测未完成 {failures}");
                    await Task.Delay(500);
                }
                await SendJsonAsync(route, """{"options":{"flags":0,"threshold":55,"words":[]}}""");
            }
            var preview = $"apps/mistyberry-photos/sources/{secondId}/preview?path={Uri.EscapeDataString(name)}";
            using var loaded = await SendRawAsync(preview, null);
            Assert.Equal(fixture, Convert.FromBase64String(await loaded.Content.ReadAsStringAsync()));
            await VerifySharingAsync(db, secondId!, Path.Combine(folder.FullName, name), fixture);
            // 两个目录下的同名文件和子目录必须保持独立, 排序后再分页
            var other = await SendJsonAsync("system/file-grants",
                $$"""{"appId":"mistyberry-photos","path":"{{outside.FullName}}","isDirectory":true,"backgroundIndex":true}""");
            foreach (var root in new[] { folder, outside })
            {
                Directory.CreateDirectory(Path.Combine(root.FullName, "travel"));
                await File.WriteAllTextAsync(Path.Combine(root.FullName, "travel.txt"), "test");
            }
            if (Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_TEST_VOLUME") == "1")
            {
                using var pause = await SendRawAsync("apps/mistyberry-photos/settings",
                    """{"flags":2,"paused":true,"quota":64}""");
                var roots = new[] { folder.FullName, outside.FullName };
                var ids = new[] { secondId!, other.GetProperty("grantToken").GetString()! };
                for (var n = 0; n < 2; n++)
                {
                    for (var i = 0; i < 5000; i++)
                    {
                        File.WriteAllBytes(Path.Combine(roots[n], $"test-{i}.jpg"), fixture);
                    }
                    using var refresh = await SendRawAsync($"apps/mistyberry-photos/sources/{ids[n]}", "{}", 204);
                }
                using var indexing = new CancellationTokenSource(TimeSpan.FromMinutes(2));
                while (await photos.QueryScalarInt64Async("SELECT count(*) FROM assets WHERE path LIKE 'test-%'") != 10000)
                {
                    await Task.Delay(500, indexing.Token);
                }
                var seen = new HashSet<string>();
                var watch = Stopwatch.StartNew();
                string? cursor = null;
                do
                {
                    var page = await SendJsonAsync("apps/mistyberry-photos/gallery" + (cursor is null ? "" : "?cursor=" + cursor));
                    foreach (var asset in page.GetProperty("items").EnumerateArray())
                    {
                        var relative = asset.GetProperty("path").GetString()!;
                        if (relative.StartsWith("test-", StringComparison.Ordinal))
                        {
                            Assert.True(seen.Add(asset.GetProperty("source").GetString() + relative));
                        }
                    }
                    cursor = page.GetProperty("next").GetString();
                } while (cursor is not null);
                Assert.Equal(10000, seen.Count);
                Console.WriteLine($"双目录万项分页读取与核权耗时 {watch.ElapsedMilliseconds} ms");
            }
            var dirs = await SendJsonAsync(library + "?search=travel&pageSize=2");
            Assert.Equal(4, dirs.GetProperty("total").GetInt32());
            Assert.Equal(2, dirs.GetProperty("sources").GetInt32());
            var rows = dirs.GetProperty("items");
            Assert.Equal(2, rows.GetArrayLength());
            Assert.All(rows.EnumerateArray(), row => Assert.Equal("directory", row.GetProperty("entryKind").GetString()));
            Assert.NotEqual(rows[0].GetProperty("path").GetString(), rows[1].GetProperty("path").GetString());
            var filesPage = await SendJsonAsync(library + "?search=travel&pageSize=2&page=2");
            Assert.Equal(2, filesPage.GetProperty("items").GetArrayLength());
            Assert.All(filesPage.GetProperty("items").EnumerateArray(), row => Assert.Equal("travel.txt", row.GetProperty("name").GetString()));
            await File.WriteAllTextAsync(Path.Combine(outside.FullName, ".nomedia"), "");
            Assert.Equal(2, (await SendJsonAsync(library + "?search=travel")).GetProperty("total").GetInt32());
            File.Delete(Path.Combine(outside.FullName, ".nomedia"));
            using var removed = await SendRawAsync($"apps/mistyberry-photos/sources/{other.GetProperty("grantToken").GetString()}", null, 204, "DELETE");
            Assert.Equal(2, (await SendJsonAsync(library + "?search=travel")).GetProperty("total").GetInt32());
            Assert.Equal("test", await File.ReadAllTextAsync(Path.Combine(outside.FullName, "travel.txt")));
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, ".mistyberryignore"), "");
            Assert.Equal(0, (await SendJsonAsync(library)).GetProperty("total").GetInt32());
            using var hidden = await SendRawAsync(preview, null, 403);
            await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
            await SendJsonAsync("system/apps/mistyberry-photos", """{"enabled":false,"grantedCapabilities":[]}""", 200, "PUT");
            Assert.Empty((await SendJsonAsync(catalog)).EnumerateArray());
            using var unavailable = await SendRawAsync(library, null, 404);
            using var places = await SendRawAsync("apps/local-files/places", null);
            var installed = (await SendJsonAsync("system/apps/overview")).GetProperty("installed").EnumerateArray()
                .Single(item => item.GetProperty("appId").GetString() == "mistyberry-photos");
            Assert.Equal("stopped", installed.GetProperty("runtimeState").GetString());
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM source_grants"));
            using var uninstall = await SendRawAsync("system/apps/mistyberry-photos", null, 204, "DELETE");
            Assert.Equal(fixture, await File.ReadAllBytesAsync(Path.Combine(folder.FullName, name)));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM installed_apps WHERE app_id='local-files' AND enabled=1"));
            if (Environment.GetEnvironmentVariable("MISTYBERRY_LIBRARY_TEST") == "1")
            {
                await VerifyDevelopmentLibrariesAsync(db, stage, outside.FullName);
            }
        }
        finally
        {
            folder.Delete(true);
            outside.Delete(true);
        }
    }

    /// <summary>
    /// 在隔离内核中登记两个原生工作区提供者, 验证目录合并和单方退场
    /// </summary>
    /// <param name="db">独立测试核心库</param>
    /// <param name="stage">已审核的原生候选目录</param>
    /// <param name="root">测试账号主目录内的工作区</param>
    /// <returns>联调任务</returns>
    private async Task VerifyDevelopmentLibrariesAsync(SqliteDatabase db, string stage, string root)
    {
        foreach (var app in new[] { "mistyberry-agent", "mistyberry-code" })
        {
            var dir = Path.Combine(stage, app);
            var manifest = await File.ReadAllTextAsync(Path.Combine(dir, "manifest.json"));
            await db.ExecuteWriteAsync("""
                INSERT INTO installed_apps(app_id,name,active_version,enabled,has_backend,publisher_key_id,
                    manifest_json,installed_at_ms,updated_at_ms)
                VALUES($id,$id,json_extract($m,'$.version'),1,1,'test',$m,1,1);
                INSERT INTO app_capability_grants(app_id,capability,approved_by,approved_at_ms)
                SELECT $id,'workspaces.read',id,1 FROM accounts WHERE username='admin';
                INSERT INTO app_versions(app_id,version,public_web_dir,private_server_dir,manifest_json,installed_at_ms)
                VALUES($id,json_extract($m,'$.version'),$web,$server,$m,1);
                """, p =>
            {
                p.AddWithValue("$id", app);
                p.AddWithValue("$m", manifest);
                p.AddWithValue("$web", Path.Combine(dir, "web"));
                p.AddWithValue("$server", Path.Combine(dir, "server"));
            });
        }
        const string catalog = "apps/local-files/libraries";
        var keys = (await SendJsonAsync(catalog)).EnumerateArray().Select(x => x.GetProperty("key").GetString());
        Assert.Equal(["development", "work"], keys);
        Assert.Equal(0, (await SendJsonAsync(catalog + "/work")).GetProperty("sources").GetInt32());
        await SendJsonAsync("apps/mistyberry-code/inspect", $$"""{"rootPath":"{{root}}"}""");
        const string page = catalog + "/development?search=travel.txt";
        var merged = await SendJsonAsync(page);
        Assert.Equal(0, merged.GetProperty("unavailable").GetInt32());
        Assert.Equal(1, merged.GetProperty("sources").GetInt32());
        Assert.Equal(1, merged.GetProperty("total").GetInt32());
        await db.ExecuteWriteAsync("UPDATE installed_apps SET enabled=0 WHERE app_id='mistyberry-agent'");
        Assert.Equal("development", Assert.Single((await SendJsonAsync(catalog)).EnumerateArray()).GetProperty("key").GetString());
        Assert.Equal(1, (await SendJsonAsync(page)).GetProperty("total").GetInt32());
        await db.ExecuteWriteAsync("DELETE FROM app_capability_grants WHERE app_id='local-files' AND capability='service.files.libraries'");
        Assert.Empty((await SendJsonAsync(catalog)).EnumerateArray());
        using var denied = await SendRawAsync(page, null, 404);
    }

    /// <summary>
    /// 从真实在途应用入口申请票据, 测试打开时再校验, 能力撤销及单次消费
    /// </summary>
    /// <param name="db">测试内核数据库</param>
    /// <param name="agent">已审核的调用包暂存目录</param>
    /// <param name="source">有效媒体来源</param>
    /// <param name="name">授权目录下的样本名</param>
    /// <param name="directory">仅含测试样本的授权目录</param>
    /// <returns>异步验收任务</returns>
    private async Task VerifyPhotoSearchAsync(SqliteDatabase db, string agent, string source, string name, string directory)
    {
        var manifest = await File.ReadAllTextAsync(Path.Combine(agent, "manifest.json"));
        await db.ExecuteWriteAsync("""
            INSERT INTO installed_apps(app_id,name,active_version,enabled,has_backend,publisher_key_id,manifest_json,installed_at_ms,updated_at_ms)
              VALUES('mistyberry-agent','Agent',json_extract($m,'$.version'),1,1,'test',$m,1,1);
            INSERT INTO app_versions(app_id,version,public_web_dir,private_server_dir,manifest_json,installed_at_ms)
              VALUES('mistyberry-agent',json_extract($m,'$.version'),$web,$server,$m,1);
            INSERT INTO app_capability_grants(app_id,capability,approved_by,approved_at_ms)
              SELECT 'mistyberry-agent',c.value,a.id,1 FROM accounts a JOIN json_each($m,'$.capabilities') c
              WHERE a.username='admin' AND c.value IN ('mcp.invoke','mcp.tickets','service.mistyberry-photos.media-search',
                'service.local-files.discovery','tasks.write','workspaces.read');
            """, p =>
        {
            p.AddWithValue("$m", manifest);
            p.AddWithValue("$web", Path.Combine(agent, "web"));
            p.AddWithValue("$server", Path.Combine(agent, "server"));
        });
        await VerifyAgentFilesAsync(db, directory, name);
        const string route = "apps/mistyberry-agent/photos/search";
        var requestId = Guid.NewGuid().ToString("N");
        var body = $$"""{"requestId":"{{requestId}}","query":"{{name}}"}""";
        var found = await SendJsonAsync(route, body);
        var reference = Assert.Single(found.EnumerateObject());
        Assert.Equal("reference", reference.Name);
        var receipt = await SendJsonAsync("apps/mistyberry-agent/receipts/" + requestId);
        Assert.Equal("succeeded", receipt.GetProperty("status").GetString());
        Assert.Equal(reference.Value.GetString(), receipt.GetProperty("reference").GetString());
        Assert.DoesNotContain(name, receipt.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(found.GetRawText(), (await SendJsonAsync(route, body)).GetRawText());
        var results = "apps/mistyberry-photos/results/" + reference.Value.GetString();
        var opened = await SendJsonAsync(results, "{}");
        Assert.Equal(source, Assert.Single(opened.GetProperty("items").EnumerateArray()).GetProperty("source").GetString());
        using var duplicate = await SendRawAsync(results, "{}", 404);
        var nextBody = body.Replace(requestId, Guid.NewGuid().ToString("N"), StringComparison.Ordinal);
        var revoked = (await SendJsonAsync(route, nextBody)).GetProperty("reference").GetString();
        await db.ExecuteWriteAsync("DELETE FROM app_capability_grants WHERE app_id='mistyberry-agent' AND capability='service.mistyberry-photos.media-search'");
        using var closed = await SendRawAsync("apps/mistyberry-photos/results/" + revoked, "{}", 403);
        using var cleanup = await SendRawAsync("system/apps/mistyberry-agent", null, 204, "DELETE");
    }

    /// <summary>
    /// 经原生 Agent 和文件管理验证选择器授权, 参数绑定, 单次定位, 撤权及只读任务查询
    /// </summary>
    /// <param name="db">隔离内核的授权库</param>
    /// <param name="directory">本次临时测试目录</param>
    /// <param name="name">已存放的测试文件名</param>
    /// <returns>跨套接字的真实处理器验证</returns>
    private async Task VerifyAgentFilesAsync(SqliteDatabase db, string directory, string name)
    {
        const string checks = "apps/mistyberry-agent/checks/";
        var grant = await SendJsonAsync("system/file-grants",
            $$"""{"appId":"mistyberry-agent","path":"{{directory}}","isDirectory":true,"writable":false}""");
        var token = grant.GetProperty("grantToken").GetString()!;
        var found = await SendJsonAsync(checks + "files.search",
            $$"""{"grantToken":"{{token}}","query":"{{name}}","limit":2}""");
        Assert.DoesNotContain(directory, found.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(token, found.GetRawText(), StringComparison.Ordinal);
        var item = Assert.Single(found.GetProperty("items").EnumerateArray());
        Assert.Equal(name, item.GetProperty("name").GetString());
        Assert.False(item.TryGetProperty("key", out _));
        var request = $$"""{"reference":"{{item.GetProperty("reference").GetString()}}"}""";
        var stat = await SendJsonAsync(checks + "files.stat", request);
        var path = Path.Combine(directory, name);
        Assert.Equal(new FileInfo(path).Length, stat.GetProperty("size").GetInt64());
        Assert.False(stat.TryGetProperty("path", out _));
        var location = await SendJsonAsync(checks + "files.locate", request);
        Assert.Equal("reveal-path", location.GetProperty("intent").GetString());
        var payload = location.GetProperty("payload").GetRawText();
        Assert.DoesNotContain(directory, payload, StringComparison.Ordinal);
        const string reveal = "apps/local-files/discovery/reveal";
        Assert.Equal(path, (await SendJsonAsync(reveal, payload)).GetProperty("path").GetString());
        using var consumed = await SendRawAsync(reveal, payload, 403);
        var task = await SendJsonAsync("apps/mistyberry-agent/tasks/workspace-check", "{}");
        var taskId = task.GetProperty("taskId").GetString();
        var status = await SendJsonAsync(checks + "tasks.get", $$"""{"taskId":"{{taskId}}"}""");
        Assert.Equal("completed", status.GetProperty("status").GetString());
        Assert.False(status.TryGetProperty("message", out _));
        using var refused = await SendRawAsync(checks + "tasks.cancel", "{}", 404);
        await db.ExecuteWriteAsync("""
            DELETE FROM app_capability_grants WHERE app_id='mistyberry-agent' AND capability='service.local-files.discovery'
            """);
        using var denied = await SendRawAsync(checks + "files.stat", request, 403);
    }

    /// <summary>
    /// 通过真实原生服务和单文件授权验证上传校验, 回读和幂等跳过
    /// </summary>
    /// <param name="root">隔离的用户工作目录</param>
    /// <param name="fixture">本地有效样片</param>
    /// <returns>异步验收任务</returns>
    private async Task VerifyImportAsync(string root, byte[] fixture)
    {
        const string route = "apps/mistyberry-photos/imports";
        var target = Path.Combine(root, "backup.jpg");
        var file = await SendJsonAsync("system/file-grants",
            $$"""{"appId":"mistyberry-photos","path":"{{target}}","writable":true}""");
        var digest = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(fixture));
        var start = $$"""{"action":"begin","digest":"{{digest}}","size":{{fixture.Length}}}""";
        Assert.Equal(0, (await SendJsonAsync(route, start)).GetProperty("offset").GetInt64());
        var part = $$"""{"action":"part","digest":"{{digest}}","size":{{fixture.Length}},"offset":0,"data":"{{Convert.ToBase64String(fixture)}}"}""";
        Assert.Equal(fixture.Length, (await SendJsonAsync(route, part)).GetProperty("offset").GetInt64());
        var grant = file.GetProperty("grantToken").GetString();
        var finish = $$"""{"action":"finish","digest":"{{digest}}","size":{{fixture.Length}},"grantToken":"{{grant}}"}""";
        await SendJsonAsync(route, finish);
        Assert.Equal(fixture, await File.ReadAllBytesAsync(target));
        Assert.True((await SendJsonAsync(route, start)).GetProperty("duplicate").GetBoolean());
        File.Delete(target);
    }

    /// <summary>
    /// 通过真实网关连续读取同一大视频首尾区间并验证票据作用域
    /// </summary>
    /// <param name="source">允许大视频的目录</param>
    /// <returns>异步验收任务</returns>
    private async Task VerifyPlaybackAsync(string source)
    {
        const string app = "apps/mistyberry-photos/";
        var gallery = await SendJsonAsync(app + "gallery");
        var item = gallery.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("path").GetString() == "movie.mp4");
        var path = $"_playback/{source}/{item.GetProperty("key").GetString()}";
        var ticket = await SendJsonAsync(app + "_stream-ticket", $$"""{"path":"/{{path}}"}""");
        var url = app + path + "?__mistyberry_ticket=" + ticket.GetProperty("ticket").GetString();
        foreach (var start in new[] { 0L, 150L * 1048576 })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(start, start);
            request.Headers.Add("Sec-Fetch-Dest", "video");
            using var response = await _client!.SendAsync(request);
            Assert.Equal(206, (int)response.StatusCode);
            Assert.Equal(start, response.Content.Headers.ContentRange!.From);
            Assert.Equal(new byte[] { start == 0 ? (byte)48 : (byte)77 }, await response.Content.ReadAsByteArrayAsync());
        }
        using var denied = await SendRawAsync(url.Replace("_playback", "render", StringComparison.Ordinal), null, 401);
        using var invalid = new HttpRequestMessage(HttpMethod.Get, url);
        invalid.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(200L * 1048576, null);
        invalid.Headers.Add("Sec-Fetch-Dest", "video");
        using var invalidResponse = await _client!.SendAsync(invalid);
        Assert.Equal(416, (int)invalidResponse.StatusCode);
    }

    /// <summary>
    /// 验证相册原件委托, 接收账号隔离与发布者撤回
    /// </summary>
    /// <param name="db">内核数据库</param>
    /// <param name="source">有效授权代次</param>
    /// <param name="original">原件路径</param>
    /// <param name="fixture">预期媒体字节</param>
    /// <returns>异步验收任务</returns>
    private async Task VerifySharingAsync(SqliteDatabase db, string source, string original, byte[] fixture)
    {
        await db.ExecuteWriteAsync("""
            INSERT INTO accounts(id,username,display_name,password_hash,linux_uid,is_admin,created_at_ms,updated_at_ms)
            VALUES(501,'recipient','Recipient','-',25001,0,1,1),(502,'other','Other','-',25002,0,1,1);
            INSERT INTO user_app_grants VALUES(501,'mistyberry-photos',1,1),(502,'mistyberry-photos',1,1);
            """);
        const string app = "apps/mistyberry-photos/";
        var gallery = await SendJsonAsync(app + "gallery");
        var item = gallery.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("path").GetString() == Path.GetFileName(original));
        var key = item.GetProperty("key").GetString();
        var reference = $$"""{"source":"{{source}}","key":"{{key}}"}""";
        using var thumbnail = await SendRawAsync(app + $"render/{source}/{key}/thumb", null);
        Assert.Equal("image/jpeg", thumbnail.Content.Headers.ContentType!.MediaType);
        Assert.True((await thumbnail.Content.ReadAsByteArrayAsync()).Length > 20);
        using var created = await SendRawAsync(app + "albums",
            $$"""{"action":"create","name":"旅行","items":[{{reference}}]}""", 204);
        var checksum = await SendJsonAsync(app + $"backup-hash/{source}/{key}", "{}");
        Assert.Equal(fixture.Length, checksum.GetProperty("size").GetInt64());
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(fixture)),
            checksum.GetProperty("digest").GetString());
        var backup = await SendJsonAsync(app + "backup/export", "{}");
        Assert.Contains(backup.GetProperty("items").EnumerateArray(), row => row.GetProperty("key").GetString() == key);
        var report = await SendJsonAsync(app + "backup/preview", backup.GetRawText());
        Assert.Equal(0, report.GetProperty("missing").GetInt32());
        Assert.Equal(0, report.GetProperty("unavailable").GetInt32());
        Assert.True(report.GetProperty("conflicts").GetInt32() > 0);
        using var analyzed = await SendRawAsync(app + "analysis",
            $$"""{"source":"{{source}}","key":"{{key}}","scene":"sky"}""", 204);
        using var sent = await SendRawAsync(app + "shares",
            $$"""{"source":"{{source}}","key":"{{key}}","recipient":"recipient","download":true}""", 204);
        var entry = Assert.Single((await SendJsonAsync(app + "shares")).EnumerateArray());
        Assert.True(entry.GetProperty("sent").GetBoolean());
        var id = entry.GetProperty("id").GetString();
        var recipient = new MistyBerryCallerIdentity(501, "recipient", 25001, false, false, "recipient");
        var other = new MistyBerryCallerIdentity(502, "other", 25002, false, false, "other");
        var path = $"shares/{id}/0";
        Assert.Equal("[]", await ReadPhotoAsAsync(other, "shares", 200));
        Assert.Contains(id!, await ReadPhotoAsAsync(recipient, "shares", 200));
        Assert.Equal(fixture, Convert.FromBase64String(await ReadPhotoAsAsync(recipient, path, 200)));
        await ReadPhotoAsAsync(other, path, 403);
        await ReadPhotoAsAsync(recipient, $"media/{source}/{key}/0", 403);
        await ReadPhotoAsAsync(recipient, $"backup-hash/{source}/{key}", 403, "{}");
        Assert.False(entry.TryGetProperty("guard", out _));
        var isolated = await SendJsonAsync(app + "privacy", $$"""{"decision":"ignore","items":[{{reference}}],"tab":"ignore"}""");
        Assert.Single(isolated.GetProperty("items").EnumerateArray());
        await ReadPhotoAsAsync(recipient, path, 403);
        Assert.Equal("[]", await ReadPhotoAsAsync(recipient, "shares", 200));
        await SendJsonAsync(app + "privacy", $$"""{"decision":"ordinary","items":[{{reference}}]}""");
        Assert.Equal(fixture, Convert.FromBase64String(await ReadPhotoAsAsync(recipient, path, 200)));
        const string restricted = """{"role":"commenter","download":false,"expires":0}""";
        const string comment = """{"text":"Test review"}""";
        await ReadPhotoAsAsync(recipient, $"shares/{id}/policy", 403, restricted);
        await ReadPhotoAsAsync(recipient, $"shares/{id}/notes", 403, comment);
        using var restrictedShare = await SendRawAsync(app + $"shares/{id}/policy", restricted, 204);
        await ReadPhotoAsAsync(recipient, path, 403);
        await ReadPhotoAsAsync(recipient, $"render/shared/{id}/hd", 200);
        Assert.Contains("Test review", await ReadPhotoAsAsync(recipient, $"shares/{id}/notes", 200, comment));
        await ReadPhotoAsAsync(other, $"shares/{id}/notes", 403);
        var note = Assert.Single((await SendJsonAsync(app + $"shares/{id}/notes")).EnumerateArray());
        Assert.False(note.GetProperty("mine").GetBoolean());
        using var viewer = await SendRawAsync(app + $"shares/{id}/policy",
            """{"role":"viewer","download":true,"expires":0}""", 204);
        await ReadPhotoAsAsync(recipient, $"shares/{id}/notes", 403, comment);
        Assert.Equal(fixture, Convert.FromBase64String(await ReadPhotoAsAsync(recipient, path, 200)));
        using var invalidExpiry = await SendRawAsync(app + $"shares/{id}/policy", """{"role":"viewer","download":true,"expires":1}""", 400);
        var marker = Path.Combine(Path.GetDirectoryName(original)!, ".nomedia");
        await File.WriteAllTextAsync(marker, "");
        using var hiddenThumb = await SendRawAsync(app + $"render/{source}/{key}/thumb", null, 403);
        await ReadPhotoAsAsync(recipient, path, 403);
        Assert.Equal("[]", await ReadPhotoAsAsync(recipient, "shares", 200));
        File.Delete(marker);
        using var revoked = await SendRawAsync(app + "shares/" + id, null, 204, "DELETE");
        await ReadPhotoAsAsync(recipient, path, 403);
        await ReadPhotoAsAsync(recipient, $"shares/{id}/notes", 403);
        await VerifyExternalTransfersAsync(db, recipient, source, key!, fixture, Path.GetDirectoryName(original)!);
        using var safe = await SendRawAsync(app + "shares",
            $$"""{"source":"{{source}}","key":"{{key}}","recipient":"recipient"}""", 204);
        var limited = Assert.Single((await SendJsonAsync(app + "shares")).EnumerateArray());
        var limitedId = limited.GetProperty("id").GetString();
        Assert.False(limited.GetProperty("download").GetBoolean());
        await ReadPhotoAsAsync(recipient, $"shares/{limitedId}/0", 403);
        using var end = await SendRawAsync(app + "shares/" + limitedId, null, 204, "DELETE");
        var book = Assert.Single((await SendJsonAsync(app + "gallery")).GetProperty("albums").EnumerateArray())
            .GetProperty("id").GetString();
        using var published = await SendRawAsync(app + "collections", $$"""{"id":"{{book}}","recipient":"recipient","download":true}""", 204);
        var policy = Assert.Single((await SendJsonAsync(app + "collections")).EnumerateArray()).GetProperty("id").GetString();
        var page = await SendJsonAsync(app + "shares?side=sent&page=0");
        Assert.False(page.GetProperty("more").GetBoolean());
        var member = Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("id").GetString();
        path = $"shares/{member}/0";
        Assert.Equal(fixture, Convert.FromBase64String(await ReadPhotoAsAsync(recipient, path, 200)));
        await ReadPhotoAsAsync(other, path, 403);
        using var detached = await SendRawAsync(app + "albums",
            $$"""{"action":"remove","id":"{{book}}","items":[{{reference}}]}""", 204);
        await ReadPhotoAsAsync(recipient, path, 403);
        using var attached = await SendRawAsync(app + "albums",
            $$"""{"action":"add","id":"{{book}}","items":[{{reference}}]}""", 204);
        var updated = Assert.Single((await SendJsonAsync(app + "shares")).EnumerateArray()).GetProperty("id").GetString();
        Assert.NotEqual(member, updated);
        path = $"shares/{updated}/0";
        Assert.Equal(fixture, Convert.FromBase64String(await ReadPhotoAsAsync(recipient, path, 200)));
        using var restrictedGroup = await SendRawAsync(app + $"collections/{policy}/policy", restricted, 204);
        await ReadPhotoAsAsync(recipient, path, 403);
        await ReadPhotoAsAsync(recipient, $"render/shared/{updated}/thumb", 200);
        await db.ExecuteWriteAsync("UPDATE source_collections SET expires=1 WHERE id=$id", p => p.AddWithValue("$id", policy));
        Assert.Equal("[]", await ReadPhotoAsAsync(recipient, "shares", 200));
        await ReadPhotoAsAsync(recipient, $"render/shared/{updated}/thumb", 403);
        using var expired = await SendRawAsync(app + $"collections/{policy}/policy", restricted, 403);
        using var canceled = await SendRawAsync(app + "collections/" + policy, null, 204, "DELETE");
        await ReadPhotoAsAsync(recipient, path, 403);
        Assert.Equal("[]", await ReadPhotoAsAsync(recipient, "shares", 200));
        using var smart = await SendRawAsync(app + "albums",
            """{"action":"create","name":"选集","rule":"★ tag:旅行 type:photo -folder:private","items":[]}""", 204);
        var auto = (await SendJsonAsync(app + "gallery")).GetProperty("albums").EnumerateArray()
            .Single(a => a.GetProperty("name").GetString() == "选集").GetProperty("id").GetString();
        using var live = await SendRawAsync(app + "collections",
            $$"""{"id":"{{auto}}","recipient":"recipient","zone":"UTC","role":"viewer","download":false,"expires":0}""", 204);
        Assert.Equal("[]", await ReadPhotoAsAsync(recipient, "shares", 200));
        using var tagged = await SendRawAsync(app + "organize",
            $$"""{"action":"tag","name":"旅行","items":[{{reference}}]}""", 204);
        using var star = await SendRawAsync(app + "organize",
            $$"""{"action":"favorite","value":true,"items":[{{reference}}]}""", 204);
        using var list = JsonDocument.Parse(await ReadPhotoAsAsync(recipient, "shares", 200));
        var automatic = Assert.Single(list.RootElement.EnumerateArray());
        Assert.False(automatic.TryGetProperty("proof", out _));
        var automaticId = automatic.GetProperty("id").GetString();
        await ReadPhotoAsAsync(recipient, $"shares/{automaticId}/0", 403);
        await ReadPhotoAsAsync(recipient, $"render/shared/{automaticId}/hd", 200);
        await ReadPhotoAsAsync(other, $"render/shared/{automaticId}/thumb", 403);
        using var unstar = await SendRawAsync(app + "organize",
            $$"""{"action":"favorite","value":false,"items":[{{reference}}]}""", 204);
        await ReadPhotoAsAsync(recipient, $"render/shared/{automaticId}/hd", 403);
        Assert.Equal("[]", await ReadPhotoAsAsync(recipient, "shares", 200));
        using var newRule = await SendRawAsync(app + "appearance",
            $$"""{"id":"{{auto}}","rule":"tag:旅行"}""", 204);
        using var second = JsonDocument.Parse(await ReadPhotoAsAsync(recipient, "shares", 200));
        var changedId = Assert.Single(second.RootElement.EnumerateArray()).GetProperty("id").GetString();
        Assert.NotEqual(automaticId, changedId);
        using var deleted = await SendRawAsync(app + "albums", $$"""{"action":"delete","id":"{{auto}}"}""", 204);
        await ReadPhotoAsAsync(recipient, $"render/shared/{changedId}/hd", 403);
        Assert.Equal("[]", await ReadPhotoAsAsync(recipient, "shares", 200));
        using var finalShare = await SendRawAsync(app + "shares",
            $$"""{"source":"{{source}}","key":"{{key}}","recipient":"recipient","download":true}""", 204);
        var finalId = Assert.Single((await SendJsonAsync(app + "shares")).EnumerateArray()).GetProperty("id").GetString();
        var proof = new string('a', 64);
        if (Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_TEST_VAULT_BROWSER") == "1")
        {
            await SendJsonAsync(app + "privacy", $$"""{"decision":"manual","items":[{{reference}}]}""");
            await VerifyBrowserVaultAsync(source, key!, checksum.GetProperty("digest").GetString()!);
        }
        else
        {
            var envelope = new string('x', 128);
            var vaultId = Guid.NewGuid().ToString("N");
            var vault = app + "vault";
            await SendJsonAsync(vault, $$"""{"action":"create","proof":"{{proof}}","header":"{{envelope}}"}""");
            await SendJsonAsync(vault, $$"""{"action":"start","proof":"{{proof}}","id":"{{vaultId}}","meta":"{{envelope}}","total":1}""");
            var packet = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(fixture.Length + 28));
            var echoed = await SendJsonAsync(vault,
                $$"""{"action":"part","proof":"{{proof}}","id":"{{vaultId}}","part":0,"data":"{{packet}}"}""");
            Assert.Equal(packet, echoed.GetProperty("data").GetString());
            var commit = $$"""
                {"action":"commit","proof":"{{proof}}","id":"{{vaultId}}","source":"{{source}}","key":"{{key}}",
                 "size":{{fixture.Length}},"digest":"{{checksum.GetProperty("digest").GetString()}}"}
                """;
            await SendJsonAsync(vault, commit);
            Assert.Single((await SendJsonAsync(vault, $$"""{"action":"list","proof":"{{proof}}"}""")).GetProperty("items").EnumerateArray());
        }
        await ReadPhotoAsAsync(recipient, $"shares/{finalId}/0", 403);
        using var sealedThumb = await SendRawAsync(app + $"render/{source}/{key}/thumb", null, 403);
        using var sealedPart = await SendRawAsync(app + $"media/{source}/{key}/0", null, 403);
        await ReadPhotoAsAsync(recipient, "vault", 403, $$"""{"action":"list","proof":"{{proof}}"}""");
        Assert.DoesNotContain((await SendJsonAsync(app + "gallery")).GetProperty("items").EnumerateArray(),
            row => row.GetProperty("key").GetString() == key);
        Assert.Equal(fixture, await File.ReadAllBytesAsync(original));
    }

    /// <summary>
    /// 使用隔离的内核配置与真实应用套接字验证外部授权, 只写收件及撤权
    /// </summary>
    /// <param name="db">内核测试数据库</param>
    /// <param name="other">无收件权限的账号</param>
    /// <param name="source">已有目录授权</param>
    /// <param name="key">已索引媒体指纹</param>
    /// <param name="fixture">测试图片</param>
    /// <param name="folder">隔离的用户测试目录</param>
    /// <returns>异步测试任务</returns>
    private async Task VerifyExternalTransfersAsync(SqliteDatabase db, MistyBerryCallerIdentity other, string source, string key, byte[] fixture, string folder)
    {
        const string links = "apps/mistyberry-photos/links";
        var options = _app!.Services.GetRequiredService<KernelOptions>();
        var oldOrigin = options.ExternalShareOrigin;
        var view = $$"""{"kind":"view","source":"{{source}}","key":"{{key}}","days":1,"code":true}""";
        var drop = $$"""{"kind":"drop","source":"{{source}}","days":1,"code":false}""";
        try
        {
            options.ExternalShareOrigin = null;
            using var disabled = await SendRawAsync(links, view, 403);
            options.ExternalShareOrigin = "https://transfers.test";
            using var privateFolder = await SendRawAsync(links, view, 403);
            await db.ExecuteWriteAsync("UPDATE source_grants SET allow_publish=1 WHERE id=$id", p => p.AddWithValue("$id", source));
            var browser = Environment.GetEnvironmentVariable("MISTYBERRY_PHOTO_TEST_TLS") == "1";
            var opened = await SendJsonAsync(links, view);
            Assert.Equal("/public-transfer", new Uri(opened.GetProperty("url").GetString()!).AbsolutePath);
            var secret = new Uri(opened.GetProperty("url").GetString()!).Fragment.Split('/')[1];
            var code = opened.GetProperty("code").GetString()!;
            Assert.Equal(12, code.Length);
            var ticket = _app.Services.GetRequiredService<OneTimeTicketStore>().IssueTicket("external-transfer/mistyberry-photos",
                opened.GetProperty("id").GetString()!, TimeSpan.FromSeconds(10));
            var proxy = _app.Services.GetRequiredService<AppProcessSupervisor>();
            using var preview = await proxy.TransferAsync("mistyberry-photos", ticket, [], default);
            Assert.NotNull(preview);
            Assert.Equal(System.Net.HttpStatusCode.OK, preview.StatusCode);
            Assert.Equal("image/jpeg", preview.Content.Headers.ContentType!.MediaType);
            using var replay = await proxy.TransferAsync("mistyberry-photos", ticket, [], default);
            Assert.Equal(System.Net.HttpStatusCode.Forbidden, replay!.StatusCode);
            await TransferForTestAsync(options, secret, [], 404);
            await TransferForTestAsync(options, secret + code, [], 404, "https://other.test");
            await TransferForTestAsync(options, secret + code, [], 200);
            if (browser)
            {
                await VerifyTransferBrowserAsync(options, opened, "preview", []);
            }
            using var revoked = await SendRawAsync(links + "/" + opened.GetProperty("id").GetString(), null, 204, "DELETE");
            await TransferForTestAsync(options, secret + code, [], 404);
            if (browser)
            {
                await VerifyTransferBrowserAsync(options, opened, "revoked", []);
            }
            var collect = await SendJsonAsync(links, drop);
            var upload = new Uri(collect.GetProperty("url").GetString()!).Fragment.Split('/')[1];
            await TransferForTestAsync(options, upload, [], 404);
            await TransferForTestAsync(options, upload, "ignored"u8.ToArray(), 404);
            if (browser)
            {
                await VerifyTransferBrowserAsync(options, collect, "collect", fixture);
            }
            else
            {
                await TransferForTestAsync(options, upload, fixture, 204);
            }
            var entry = Assert.Single((await SendJsonAsync(links)).GetProperty("inbox").EnumerateArray());
            var incoming = "inbox/" + entry.GetProperty("id").GetString();
            await ReadPhotoAsAsync(other, incoming, 403);
            using var image = await SendRawAsync("apps/mistyberry-photos/" + incoming, null, 200);
            Assert.Equal("image/jpeg", image.Content.Headers.ContentType!.MediaType);
            using var rejected = await SendRawAsync("apps/mistyberry-photos/" + incoming, null, 204, "DELETE");
            Assert.Empty((await SendJsonAsync(links)).GetProperty("inbox").EnumerateArray());
            var target = Path.Combine(folder, "approved.jpg");
            await TransferForTestAsync(options, upload, fixture, 204);
            var accepted = Assert.Single((await SendJsonAsync(links)).GetProperty("inbox").EnumerateArray());
            var review = "apps/mistyberry-photos/inbox/" + accepted.GetProperty("id").GetString();
            Assert.False(File.Exists(target));
            var save = await SendJsonAsync("system/file-grants",
                $$"""{"appId":"mistyberry-photos","path":"{{target}}","writable":true}""");
            var write = save.GetProperty("grantToken").GetString();
            using var approved = await SendRawAsync(review, $$"""{"grantToken":"{{write}}"}""", 204);
            Assert.Equal(await image.Content.ReadAsByteArrayAsync(), await File.ReadAllBytesAsync(target));
            File.Delete(target);
            Assert.Empty((await SendJsonAsync(links)).GetProperty("inbox").EnumerateArray());
            using var stopped = await SendRawAsync(links + "/" + collect.GetProperty("id").GetString(), null, 204, "DELETE");
            await TransferForTestAsync(options, upload, fixture, 404);
            await VerifyPhotoBackupAsync(options, other, source, fixture, folder);
            var last = await SendJsonAsync(links, drop);
            var token = new Uri(last.GetProperty("url").GetString()!).Fragment.Split('/')[1];
            await db.ExecuteWriteAsync("UPDATE external_transfers SET expires=1 WHERE id=$id",
                p => p.AddWithValue("$id", last.GetProperty("id").GetString()));
            await TransferForTestAsync(options, token, fixture, 404);
            Assert.Empty((await SendJsonAsync(links)).GetProperty("inbox").EnumerateArray());
        }
        finally
        {
            options.ExternalShareOrigin = oldOrigin;
            await db.ExecuteWriteAsync("UPDATE source_grants SET allow_publish=0 WHERE id=$id", p => p.AddWithValue("$id", source));
        }
    }

    /// <summary>
    /// 用临时回环证书和独立的浏览器或手机客户端验证外链, 代理只转发无查询参数的指定路径到当前测试内核
    /// </summary>
    /// <param name="options">供测试内核识别请求来源的实际配置</param>
    /// <param name="link">本轮创建的隔离链接与访问码, 仅从管道传入客户端脚本</param>
    /// <param name="mode">预览, 撤销, 收件或手机备份场景</param>
    /// <param name="photo">收件或手机备份场景使用的合成图片</param>
    /// <returns>短时本机客户端验收任务</returns>
    private async Task VerifyTransferBrowserAsync(KernelOptions options, JsonElement link, string mode, byte[] photo)
    {
        using var key = RSA.Create(2048);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("transfers.test");
        var request = new CertificateRequest("CN=transfers.test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(names.Build());
        var now = DateTimeOffset.UtcNow;
        using var cert = request.CreateSelfSigned(now.AddMinutes(-1), now.AddMinutes(10));
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, server => server.UseHttps(cert)));
        await using var proxy = builder.Build();
        proxy.Run(async incoming =>
        {
            var req = incoming.Request;
            if (req.Host.Host != "transfers.test" || req.Path != "/public-transfer" || req.QueryString.HasValue ||
                req.Method is not ("GET" or "POST") || req.ContentLength is > 8388608 ||
                (req.Method == "POST" && req.ContentLength is null))
            {
                incoming.Response.StatusCode = 404;
                return;
            }
            using var body = new MemoryStream();
            await req.Body.CopyToAsync(body, incoming.RequestAborted);
            body.Position = 0;
            var response = await _app!.GetTestServer().SendAsync(ctx =>
            {
                ctx.Connection.LocalPort = options.ShellPort;
                ctx.Connection.RemoteIpAddress = IPAddress.Loopback;
                ctx.Request.Scheme = "http";
                ctx.Request.Method = req.Method;
                ctx.Request.Host = req.Host;
                ctx.Request.Path = req.Path;
                ctx.Request.Headers["X-Forwarded-Proto"] = "https";
                foreach (var header in new[] { "Origin", "X-Transfer-Key", "Cookie", "Authorization", "Content-Type" })
                {
                    if (req.Headers.TryGetValue(header, out var value))
                    {
                        ctx.Request.Headers[header] = value;
                    }
                }
                ctx.Request.ContentLength = body.Length;
                ctx.Request.Body = body;
            }, incoming.RequestAborted);
            incoming.Response.StatusCode = response.Response.StatusCode;
            foreach (var header in response.Response.Headers)
            {
                incoming.Response.Headers[header.Key] = header.Value;
            }
            await using var stream = response.Response.Body;
            await stream.CopyToAsync(incoming.Response.Body, incoming.RequestAborted);
        });
        await proxy.StartAsync();
        var mobile = mode is "backup" or "backup-revoked";
        var root = Path.GetFullPath("../../../../../apps/mistyberry-photos", AppContext.BaseDirectory);
        var start = new ProcessStartInfo(mobile ? "python3" : "node")
        {
            UseShellExecute = false, RedirectStandardInput = true
        };
        if (mobile)
        {
            start.ArgumentList.Add("-I");
            start.ArgumentList.Add("-B");
        }
        start.ArgumentList.Add(Path.Combine(root, mobile ? "mobile/tests/interop_tls.py" : "benchmarks/transfer-tls.mjs"));
        using var process = Process.Start(start) ?? throw new InvalidOperationException();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try
        {
            var port = new Uri(proxy.Urls.Single()).Port;
            var pin = Convert.ToBase64String(SHA256.HashData(key.ExportSubjectPublicKeyInfo()));
            var command = new System.Text.Json.Nodes.JsonObject
            {
                ["port"] = port, ["pin"] = pin, ["mode"] = mode, ["url"] = link.GetProperty("url").GetString(),
                ["code"] = link.TryGetProperty("code", out var code) ? code.GetString() : null,
                ["photo"] = Convert.ToBase64String(photo),
                ["certificate"] = mobile ? cert.ExportCertificatePem() : null
            };
            await process.StandardInput.WriteLineAsync(command.ToJsonString().AsMemory(), timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            Assert.Equal(0, process.ExitCode);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
            await proxy.StopAsync();
        }
    }

    /// <summary>
    /// 通过受控外链入口传输固定测试图片, 不传递桌面身份
    /// </summary>
    /// <param name="options">隔离主机配置</param>
    /// <param name="secret">测试令牌</param>
    /// <param name="body">上传正文或空预览请求</param>
    /// <param name="status">预期状态</param>
    /// <param name="origin">请求来源</param>
    /// <returns>异步断言任务</returns>
    private async Task TransferForTestAsync(KernelOptions options, string secret, byte[] body, int status, string origin = "https://transfers.test")
    {
        var ctx = new DefaultHttpContext { RequestServices = _app!.Services };
        ctx.Connection.LocalPort = options.ShellPort;
        ctx.Request.Scheme = "https";
        ctx.Request.Host = new HostString("transfers.test");
        ctx.Request.Path = "/public-transfer";
        ctx.Request.Method = "POST";
        ctx.Request.Headers.Origin = origin;
        ctx.Request.Headers["X-Transfer-Key"] = secret;
        ctx.Request.ContentLength = body.Length;
        using var payload = new MemoryStream(body);
        using var result = new MemoryStream();
        ctx.Request.Body = payload;
        ctx.Response.Body = result;
        await ExternalTransfers.HandleAsync(ctx, options);
        Assert.Equal(status, ctx.Response.StatusCode);
        if (status == 200)
        {
            Assert.Equal("image/jpeg", ctx.Response.ContentType);
            Assert.True(result.Length > 20);
        }
        else
        {
            Assert.Equal(0, result.Length);
        }
    }

    /// <summary>
    /// 使用受监管的独立在途用户请求相册, 避免共享所有者会话
    /// </summary>
    /// <param name="caller">受测账号</param>
    /// <param name="path">相册内部路径</param>
    /// <param name="status">期望状态</param>
    /// <param name="body">非空时提交在途账号的管理或讨论操作</param>
    /// <returns>响应正文</returns>
    private async Task<string> ReadPhotoAsAsync(MistyBerryCallerIdentity caller, string path, int status, string? body = null)
    {
        var request = new DefaultHttpContext { RequestServices = _app!.Services };
        request.Request.Method = body is null ? "GET" : "POST";
        using var payload = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(body ?? ""));
        if (body is not null)
        {
            request.Request.Body = payload;
            request.Request.ContentType = "application/json";
            request.Request.ContentLength = payload.Length;
        }
        using var result = new MemoryStream();
        request.Response.Body = result;
        await _app.Services.GetRequiredService<AppProcessSupervisor>().ProxyHttpAsync(request, "mistyberry-photos", path, caller);
        Assert.Equal(status, request.Response.StatusCode);
        return System.Text.Encoding.UTF8.GetString(result.ToArray());
    }
}
