using System.Diagnostics;
using System.Text.Json;
using Harbor.AppSdk;
using Harbor.Kernel.Packages;
using Microsoft.AspNetCore.Http;
using Harbor.Crypto;
using Harbor.Kernel.Contracts;
using Harbor.Packager;
using Harbor.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Harbor.Kernel.Tests;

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
        var stage = Environment.GetEnvironmentVariable("HARBOR_PHOTO_TEST_STAGE")!;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var folder = Directory.CreateDirectory(Path.Combine(home, "harbor-test-" + Guid.NewGuid().ToString("N")));
        var outside = Directory.CreateDirectory(Path.Combine(home, "harbor-move-" + Guid.NewGuid().ToString("N")));
        try
        {
            await StartKernelAsync(new FakeAptHostBridge());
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
                p.AddWithValue("$uid", Harbor.HostBridge.LinuxPeerCredentials.GetCurrentEffectiveUid());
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
            HpkgArchiveBuilder.PackDirectory(Path.Combine(stage, "harbor-photos"), archive, key, pub);
            await SendJsonAsync("system/apps/publishers", JsonSerializer.Serialize(
                new TrustPublisherInput("Photos test", pub), KernelJsonContext.Default.TrustPublisherInput), 201);
            await SendJsonAsync("system/apps/install",
                $$"""{"fileName":"harbor-photos.hpkg","contentBase64":"{{Convert.ToBase64String(archive.ToArray())}}","grantedCapabilities":["db.sqlite","service.local-files.sources","service.local-files.share","tasks.write"]}""", 201);
            Assert.Equal("photos", Assert.Single((await SendJsonAsync(catalog)).EnumerateArray()).GetProperty("key").GetString());
            const string library = "apps/local-files/libraries/photos";
            Assert.Equal(0, (await SendJsonAsync(library)).GetProperty("total").GetInt32());
            var fixture = Convert.FromBase64String(
                "/9j/4AAQSkZJRgABAgAAAQABAAD//gAQTGF2YzYyLjExLjEwMAD/2wBDAAgEBAQEBAUFBQUFBQYGBgYGBgYGBgYGBgYHBwcICAgHBwcGBgcHCAgICAkJCQgICAgJCQoKCgwMCwsODg4RERT/xABLAAEBAAAAAAAAAAAAAAAAAAAACAEBAAAAAAAAAAAAAAAAAAAAABABAAAAAAAAAAAAAAAAAAAAABEBAAAAAAAAAAAAAAAAAAAAAP/AABEIACAAIAMBIgACEQADEQD/2gAMAwEAAhEDEQA/AJ/AAAAAAAB//9k=");
            await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "山.jpg"), fixture);
            var idle = Environment.GetEnvironmentVariable("HARBOR_PHOTO_TEST_IDLE") == "1";
            if (idle)
            {
                await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "remove.jpg"), fixture);
                await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "move.jpg"), fixture);
            }
            var grant = await SendJsonAsync("system/file-grants",
                $$"""{"appId":"harbor-photos","path":"{{folder.FullName}}","isDirectory":true,"backgroundIndex":true}""");
            var id = grant.GetProperty("grantToken").GetString();
            var ops = _app.Services.GetRequiredKeyedService<SqliteDatabase>("Ops");
            Assert.Equal(1, await ops.QueryScalarInt64Async(
                "SELECT count(*) FROM os_event_log WHERE topic='os.sources.changed' AND account_id>0"));
            var dbPath = Path.Combine(_tempDir, "app-data", "harbor-photos", "photos.db");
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
            if (idle)
            {
                Assert.Equal(3, await photos.QueryScalarInt64Async("SELECT count(*) FROM assets"));
                var supervisor = _app.Services.GetRequiredService<AppProcessSupervisor>();
                var started = await supervisor.EnsureRunningAsync("harbor-photos");
                await Task.Delay(TimeSpan.FromSeconds(305));
                using var child = Process.GetProcessById(started.Pid);
                Assert.StartsWith(_tempDir, child.MainModule!.FileName, StringComparison.Ordinal);
                child.Kill();
                await child.WaitForExitAsync();
                File.Delete(Path.Combine(folder.FullName, "remove.jpg"));
                File.Move(Path.Combine(folder.FullName, "move.jpg"), Path.Combine(outside.FullName, "move.jpg"));
                await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "copy.png"), fixture);
                await File.WriteAllBytesAsync(Path.Combine(folder.FullName, "hidden.jpg"), fixture);
                var ignored = Directory.CreateDirectory(Path.Combine(folder.FullName, "private"));
                await File.WriteAllTextAsync(Path.Combine(ignored.FullName, ".harborignore"), "exclude");
                File.Move(Path.Combine(folder.FullName, "hidden.jpg"), Path.Combine(ignored.FullName, "hidden.jpg"));
                name = "山林.jpg";
                File.Move(Path.Combine(folder.FullName, "山.jpg"), Path.Combine(folder.FullName, name));
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(100));
                while (await photos.QueryScalarInt64Async("SELECT count(*) FROM assets WHERE path=$name",
                    p => p.AddWithValue("$name", name)) == 0)
                {
                    await Task.Delay(500, deadline.Token);
                }
                Assert.Equal(2, await photos.QueryScalarInt64Async("SELECT count(*) FROM assets"));
                Assert.Equal(1, await photos.QueryScalarInt64Async("SELECT count(*) FROM assets WHERE path='copy.png'"));
                Assert.NotEqual(started.Pid, (await supervisor.EnsureRunningAsync("harbor-photos")).Pid);
            }
            var status = await SendJsonAsync("apps/harbor-photos/sources");
            Assert.Equal(name == "山.jpg" ? 1 : 2, status[0].GetProperty("count").GetInt32());
            Assert.False(status[0].GetProperty("preview").GetBoolean());
            using var blocked = await SendRawAsync($"apps/harbor-photos/sources/{id}/preview?path={Uri.EscapeDataString(name)}", null, 403);
            var search = $"apps/harbor-photos/sources/{id}/search?q=%E5%B1%B1";
            Assert.Equal(name, (await SendJsonAsync(search))[0].GetString());
            var byExtension = $"apps/harbor-photos/sources/{id}/search?q=jpg";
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
            var caller = new HarborCallerIdentity(account, "admin", Harbor.HostBridge.LinuxPeerCredentials.GetCurrentEffectiveUid(),
                false, false, "test");
            pending.Features.Set(new SourceScope(folder.FullName, id!, null, null, async () =>
            {
                using var revoked = await SendRawAsync($"apps/harbor-photos/sources/{id}", null, 204, "DELETE");
                return await db.QueryScalarInt64Async("SELECT count(*) FROM active_source_grants WHERE id=$id",
                    p => p.AddWithValue("$id", id)) != 0;
            }));
            await _app.Services.GetRequiredService<AppProcessSupervisor>()
                .ProxyHttpAsync(pending, "local-files", "sources/snapshot", caller);
            Assert.Equal(403, pending.Response.StatusCode);
            Assert.Equal(0, result.Length);
            Assert.Empty((await SendJsonAsync("apps/harbor-photos/sources")).EnumerateArray());
            Assert.Equal(0, await photos.QueryScalarInt64Async("SELECT count(*) FROM assets"));
            Assert.Equal(2, await ops.QueryScalarInt64Async(
                "SELECT count(*) FROM os_event_log WHERE topic='os.sources.changed' AND account_id>0"));
            await using (var movie = File.Create(Path.Combine(folder.FullName, "movie.mp4")))
            {
                await movie.WriteAsync("0000ftypisom"u8.ToArray());
                movie.Position = 150L * 1048576;
                movie.WriteByte(77);
            }
            using var background = await SendRawAsync("apps/harbor-photos/settings",
                """{"flags":2,"paused":false,"quota":64}""", 200);
            var replacement = await SendJsonAsync("system/file-grants",
                $$"""{"appId":"harbor-photos","path":"{{folder.FullName}}","isDirectory":true,"backgroundIndex":true,"preview":true,"media":true,"derive":true,"largeVideo":true}""");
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
                WHERE path='山.jpg' AND thumb IS NOT NULL AND done=3 AND scene='night'
                """) == 0)
            {
                await Task.Delay(500, another.Token);
            }
            await VerifyPlaybackAsync(secondId!);
            var preview = $"apps/harbor-photos/sources/{secondId}/preview?path={Uri.EscapeDataString(name)}";
            using var loaded = await SendRawAsync(preview, null);
            Assert.Equal(fixture, Convert.FromBase64String(await loaded.Content.ReadAsStringAsync()));
            await VerifySharingAsync(db, secondId!, Path.Combine(folder.FullName, name), fixture);
            // 两个目录下的同名文件和子目录必须保持独立, 排序后再分页
            var other = await SendJsonAsync("system/file-grants",
                $$"""{"appId":"harbor-photos","path":"{{outside.FullName}}","isDirectory":true,"backgroundIndex":true}""");
            foreach (var root in new[] { folder, outside })
            {
                Directory.CreateDirectory(Path.Combine(root.FullName, "travel"));
                await File.WriteAllTextAsync(Path.Combine(root.FullName, "travel.txt"), "test");
            }
            if (Environment.GetEnvironmentVariable("HARBOR_PHOTO_TEST_VOLUME") == "1")
            {
                using var pause = await SendRawAsync("apps/harbor-photos/settings",
                    """{"flags":2,"paused":true,"quota":64}""");
                var roots = new[] { folder.FullName, outside.FullName };
                var ids = new[] { secondId!, other.GetProperty("grantToken").GetString()! };
                for (var n = 0; n < 2; n++)
                {
                    for (var i = 0; i < 5000; i++)
                    {
                        File.WriteAllBytes(Path.Combine(roots[n], $"test-{i}.jpg"), fixture);
                    }
                    using var refresh = await SendRawAsync($"apps/harbor-photos/sources/{ids[n]}", "{}", 204);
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
                    var page = await SendJsonAsync("apps/harbor-photos/gallery" + (cursor is null ? "" : "?cursor=" + cursor));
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
            using var removed = await SendRawAsync($"apps/harbor-photos/sources/{other.GetProperty("grantToken").GetString()}", null, 204, "DELETE");
            Assert.Equal(2, (await SendJsonAsync(library + "?search=travel")).GetProperty("total").GetInt32());
            Assert.Equal("test", await File.ReadAllTextAsync(Path.Combine(outside.FullName, "travel.txt")));
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, ".harborignore"), "");
            Assert.Equal(0, (await SendJsonAsync(library)).GetProperty("total").GetInt32());
            using var hidden = await SendRawAsync(preview, null, 403);
            await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
            await SendJsonAsync("system/apps/harbor-photos", """{"enabled":false,"grantedCapabilities":[]}""", 200, "PUT");
            Assert.Empty((await SendJsonAsync(catalog)).EnumerateArray());
            using var unavailable = await SendRawAsync(library, null, 404);
            using var places = await SendRawAsync("apps/local-files/places", null);
            var installed = (await SendJsonAsync("system/apps/overview")).GetProperty("installed").EnumerateArray()
                .Single(item => item.GetProperty("appId").GetString() == "harbor-photos");
            Assert.Equal("stopped", installed.GetProperty("runtimeState").GetString());
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM source_grants"));
            using var uninstall = await SendRawAsync("system/apps/harbor-photos", null, 204, "DELETE");
            Assert.Equal(fixture, await File.ReadAllBytesAsync(Path.Combine(folder.FullName, name)));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM installed_apps WHERE app_id='local-files' AND enabled=1"));
            if (Environment.GetEnvironmentVariable("HARBOR_LIBRARY_TEST") == "1")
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
        foreach (var app in new[] { "harbor-agent", "harbor-code" })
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
        await SendJsonAsync("apps/harbor-code/inspect", $$"""{"rootPath":"{{root}}"}""");
        const string page = catalog + "/development?search=travel.txt";
        var merged = await SendJsonAsync(page);
        Assert.Equal(0, merged.GetProperty("unavailable").GetInt32());
        Assert.Equal(1, merged.GetProperty("sources").GetInt32());
        Assert.Equal(1, merged.GetProperty("total").GetInt32());
        await db.ExecuteWriteAsync("UPDATE installed_apps SET enabled=0 WHERE app_id='harbor-agent'");
        Assert.Equal("development", Assert.Single((await SendJsonAsync(catalog)).EnumerateArray()).GetProperty("key").GetString());
        Assert.Equal(1, (await SendJsonAsync(page)).GetProperty("total").GetInt32());
        await db.ExecuteWriteAsync("DELETE FROM app_capability_grants WHERE app_id='local-files' AND capability='service.files.libraries'");
        Assert.Empty((await SendJsonAsync(catalog)).EnumerateArray());
        using var denied = await SendRawAsync(page, null, 404);
    }

    /// <summary>
    /// 通过真实网关连续读取同一大视频首尾区间并验证票据作用域
    /// </summary>
    /// <param name="source">允许大视频的目录</param>
    /// <returns>异步验收任务</returns>
    private async Task VerifyPlaybackAsync(string source)
    {
        const string app = "apps/harbor-photos/";
        var gallery = await SendJsonAsync(app + "gallery");
        var item = gallery.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("path").GetString() == "movie.mp4");
        var path = $"_playback/{source}/{item.GetProperty("key").GetString()}";
        var ticket = await SendJsonAsync(app + "_stream-ticket", $$"""{"path":"/{{path}}"}""");
        var url = app + path + "?__harbor_ticket=" + ticket.GetProperty("ticket").GetString();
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
            INSERT INTO user_app_grants VALUES(501,'harbor-photos',1,1),(502,'harbor-photos',1,1);
            """);
        const string app = "apps/harbor-photos/";
        var gallery = await SendJsonAsync(app + "gallery");
        var item = gallery.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("path").GetString() == Path.GetFileName(original));
        var key = item.GetProperty("key").GetString();
        var reference = $$"""{"source":"{{source}}","key":"{{key}}"}""";
        using var thumbnail = await SendRawAsync(app + $"render/{source}/{key}/thumb", null);
        Assert.Equal("image/jpeg", thumbnail.Content.Headers.ContentType!.MediaType);
        Assert.True((await thumbnail.Content.ReadAsByteArrayAsync()).Length > 20);
        using var created = await SendRawAsync(app + "albums",
            $$"""{"action":"create","name":"旅行","items":[{{reference}}]}""", 204);
        using var analyzed = await SendRawAsync(app + "analysis",
            $$"""{"source":"{{source}}","key":"{{key}}","scene":"sky"}""", 204);
        using var sent = await SendRawAsync(app + "shares",
            $$"""{"source":"{{source}}","key":"{{key}}","recipient":"recipient"}""", 204);
        var entry = Assert.Single((await SendJsonAsync(app + "shares")).EnumerateArray());
        Assert.True(entry.GetProperty("sent").GetBoolean());
        var id = entry.GetProperty("id").GetString();
        var recipient = new HarborCallerIdentity(501, "recipient", 25001, false, false, "recipient");
        var other = new HarborCallerIdentity(502, "other", 25002, false, false, "other");
        var path = $"shares/{id}/0";
        Assert.Equal("[]", await ReadPhotoAsAsync(other, "shares", 200));
        Assert.Contains(id!, await ReadPhotoAsAsync(recipient, "shares", 200));
        Assert.Equal(fixture, Convert.FromBase64String(await ReadPhotoAsAsync(recipient, path, 200)));
        await ReadPhotoAsAsync(other, path, 403);
        await ReadPhotoAsAsync(recipient, $"media/{source}/{key}/0", 403);
        var marker = Path.Combine(Path.GetDirectoryName(original)!, ".nomedia");
        await File.WriteAllTextAsync(marker, "");
        using var hiddenThumb = await SendRawAsync(app + $"render/{source}/{key}/thumb", null, 403);
        await ReadPhotoAsAsync(recipient, path, 403);
        Assert.Equal("[]", await ReadPhotoAsAsync(recipient, "shares", 200));
        File.Delete(marker);
        using var revoked = await SendRawAsync(app + "shares/" + id, null, 204, "DELETE");
        await ReadPhotoAsAsync(recipient, path, 403);
        var book = Assert.Single((await SendJsonAsync(app + "gallery")).GetProperty("albums").EnumerateArray())
            .GetProperty("id").GetString();
        using var published = await SendRawAsync(app + "collections", $$"""{"id":"{{book}}","recipient":"recipient"}""", 204);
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
        using var canceled = await SendRawAsync(app + "collections/" + policy, null, 204, "DELETE");
        await ReadPhotoAsAsync(recipient, path, 403);
        Assert.Equal("[]", await ReadPhotoAsAsync(recipient, "shares", 200));
    }

    /// <summary>
    /// 使用受监管的独立在途用户请求相册, 避免共享所有者会话
    /// </summary>
    /// <param name="caller">受测账号</param>
    /// <param name="path">相册内部路径</param>
    /// <param name="status">期望状态</param>
    /// <returns>响应正文</returns>
    private async Task<string> ReadPhotoAsAsync(HarborCallerIdentity caller, string path, int status)
    {
        var request = new DefaultHttpContext { RequestServices = _app!.Services };
        request.Request.Method = "GET";
        using var result = new MemoryStream();
        request.Response.Body = result;
        await _app.Services.GetRequiredService<AppProcessSupervisor>().ProxyHttpAsync(request, "harbor-photos", path, caller);
        Assert.Equal(status, request.Response.StatusCode);
        return System.Text.Encoding.UTF8.GetString(result.ToArray());
    }
}
