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
            await StartKernelAsync();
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
            var (pub, key) = PackageSigner.GenerateKeyPair();
            using var archive = new MemoryStream();
            HpkgArchiveBuilder.PackDirectory(Path.Combine(stage, "harbor-photos"), archive, key, pub);
            await SendJsonAsync("system/apps/publishers", JsonSerializer.Serialize(
                new TrustPublisherInput("Photos test", pub), KernelJsonContext.Default.TrustPublisherInput), 201);
            await SendJsonAsync("system/apps/install",
                $$"""{"fileName":"harbor-photos.hpkg","contentBase64":"{{Convert.ToBase64String(archive.ToArray())}}","grantedCapabilities":["db.sqlite","service.local-files.sources","tasks.write"]}""", 201);
            var fixture = new byte[] { 255, 216, 255, 224, 1, 2, 3, 4, 5, 6, 255, 217 };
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
            var replacement = await SendJsonAsync("system/file-grants",
                $$"""{"appId":"harbor-photos","path":"{{folder.FullName}}","isDirectory":true,"backgroundIndex":true,"preview":true}""");
            Assert.NotEqual(id, replacement.GetProperty("grantToken").GetString());
            using var stale = await SendRawAsync(search, null, 403);
            var secondId = replacement.GetProperty("grantToken").GetString();
            using var another = new CancellationTokenSource(TimeSpan.FromSeconds(55));
            while (await photos.QueryScalarInt64Async("SELECT count(*) FROM assets WHERE source=$id",
                p => p.AddWithValue("$id", secondId)) == 0)
            {
                await Task.Delay(500, another.Token);
            }
            var preview = $"apps/harbor-photos/sources/{secondId}/preview?path={Uri.EscapeDataString(name)}";
            using var loaded = await SendRawAsync(preview, null);
            Assert.Equal(fixture, Convert.FromBase64String(await loaded.Content.ReadAsStringAsync()));
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, ".harborignore"), "");
            using var hidden = await SendRawAsync(preview, null, 403);
            await SendJsonAsync("auth/sudo", """{"password":"password123"}""");
            await SendJsonAsync("system/apps/harbor-photos", """{"enabled":false,"grantedCapabilities":[]}""", 200, "PUT");
            var installed = (await SendJsonAsync("system/apps/overview")).GetProperty("installed").EnumerateArray()
                .Single(item => item.GetProperty("appId").GetString() == "harbor-photos");
            Assert.Equal("stopped", installed.GetProperty("runtimeState").GetString());
            Assert.Equal(0, await db.QueryScalarInt64Async("SELECT count(*) FROM source_grants"));
            using var uninstall = await SendRawAsync("system/apps/harbor-photos", null, 204, "DELETE");
            Assert.Equal(fixture, await File.ReadAllBytesAsync(Path.Combine(folder.FullName, name)));
            Assert.Equal(1, await db.QueryScalarInt64Async("SELECT count(*) FROM installed_apps WHERE app_id='local-files' AND enabled=1"));
        }
        finally
        {
            folder.Delete(true);
            outside.Delete(true);
        }
    }
}
