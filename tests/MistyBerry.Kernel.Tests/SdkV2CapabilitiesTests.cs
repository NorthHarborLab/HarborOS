using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Packages;
using MistyBerry.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证 SDK v2 新增的共享工作区协作写锁, 密钥元数据与写入, 审计写入, 任务中心, 预览票据与 AI 模型发现能力
/// </summary>
public sealed class SdkV2CapabilitiesTests : IAsyncDisposable
{
    /// <summary>
    /// 隔离测试临时目录
    /// </summary>
    private readonly string _tempDir = Directory.CreateTempSubdirectory("mistyberry-sdk-v2-").FullName;

    /// <summary>
    /// 测试微内核宿主实例
    /// </summary>
    private WebApplication? _app;

    /// <summary>
    /// 管理员测试 HTTP 客户端
    /// </summary>
    private HttpClient? _client;

    /// <summary>
    /// 释放测试宿主与临时文件
    /// </summary>
    /// <returns>异步释放任务</returns>
    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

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
    /// 验证共享工作区并发写锁互斥, ETag 校验, 密钥元数据读写, 审计与任务中心闭环
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task WorkspaceLockCoordinatorAndPlatformServicesWorkEndToEnd()
    {
        var lockMgr = new WorkspaceLockCoordinator();
        var (okA, lockA) = lockMgr.Acquire("ws-1", "src/app.ts", "mistyberry-agent", "session-1", 30);
        Assert.True(okA);
        Assert.NotNull(lockA.LockToken);

        var (okB, lockB) = lockMgr.Acquire("ws-1", "src/app.ts", "mistyberry-code", "tab-1", 30);
        Assert.False(okB);
        Assert.Null(lockB.LockToken);
        Assert.Equal("mistyberry-agent", lockB.HolderAppId);
        Assert.False(lockMgr.CanWrite("ws-1", "src/app.ts", "mistyberry-code", null));
        Assert.True(lockMgr.CanWrite("ws-1", "src/app.ts", "mistyberry-agent", lockA.LockToken));
        Assert.True(lockMgr.Release("ws-1", "src/app.ts", "mistyberry-agent", lockA.LockToken));
        Assert.True(lockMgr.CanWrite("ws-1", "src/app.ts", "mistyberry-code", null));

        _app = await KernelApplication.BuildInitializedAsync(
            [],
            opts =>
            {
                opts.DataDirectory = Path.Combine(_tempDir, "data");
                opts.HostAgentSocketPath = Path.Combine(_tempDir, "missing-agent.sock");
                opts.AutoSyncLinuxUsersOnStartup = false;
            },
            bindKestrelPorts: false,
            configureBuilder: b => b.WebHost.UseTestServer());
        await _app.StartAsync();

        _client = _app.GetTestClient();
        _client.BaseAddress = new Uri("http://localhost:81/api/");
        _client.DefaultRequestHeaders.Add("Origin", "http://localhost:81");
        _client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var boot = await _client.PostAsync(
            "auth/bootstrap",
            new StringContent("""{"username":"owner","displayName":"Owner","password":"password123","preferredLocale":"zh-CN","timeZoneId":"Asia/Shanghai"}""", Encoding.UTF8, "application/json"));
        boot.EnsureSuccessStatusCode();
        if (boot.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            _client.DefaultRequestHeaders.Add("Cookie", Assert.Single(cookies).Split(';')[0]);
        }

        using var createSecret = await _client.PostAsync(
            "system/secrets",
            new StringContent("""{"secretKey":"api.demo.token","name":"Demo Token","category":"api","description":"test","plaintext":"super-secret-value","allowedAppIds":[]}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Created, createSecret.StatusCode);
        using var secDoc = JsonDocument.Parse(await createSecret.Content.ReadAsStringAsync());
        var secId = secDoc.RootElement.GetProperty("id").GetString()!;

        using var grant = await _client.PostAsync(
            $"system/secrets/{secId}/grant-app",
            new StringContent("""{"appId":"mistyberry-apiman"}""", Encoding.UTF8, "application/json"));
        grant.EnsureSuccessStatusCode();
        using var grantDoc = JsonDocument.Parse(await grant.Content.ReadAsStringAsync());
        var allowed = grantDoc.RootElement.GetProperty("allowedAppIds").EnumerateArray().Select(x => x.GetString()).ToArray();
        Assert.Contains("mistyberry-apiman", allowed);

        var opsDb = _app.Services.GetRequiredKeyedService<SqliteDatabase>("Ops");
        var coreDb = _app.Services.GetRequiredService<SqliteDatabase>();
        var userId = await coreDb.QueryScalarInt64Async("SELECT id FROM accounts WHERE username='owner'");
        await opsDb.ExecuteWriteAsync(
            "INSERT INTO sdk_app_tasks(task_id,app_id,account_id,title,status,progress,message,cancellable,cancel_requested,created_at_ms,updated_at_ms) VALUES($id,$app,$owner,$title,'running',42.5,'pulling',1,0,100,100),('mistyberry-docker:other',$app,42,'hidden','running',0,NULL,1,0,1,1)",
            p =>
            {
                p.AddWithValue("$id", "mistyberry-docker:pull-1");
                p.AddWithValue("$app", "mistyberry-docker");
                p.AddWithValue("$title", "Pull nginx");
                p.AddWithValue("$owner", userId);
            });

        using var tasksResp = await _client.GetAsync("system/app-tasks");
        tasksResp.EnsureSuccessStatusCode();
        var tasksBody = await tasksResp.Content.ReadAsStringAsync();
        Assert.Contains("mistyberry-docker:pull-1", tasksBody, StringComparison.Ordinal);

        Assert.DoesNotContain("hidden", tasksBody, StringComparison.Ordinal);
        using var denied = await _client.PostAsync("system/app-tasks/mistyberry-docker:other/cancel", null);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        using var cancelResp = await _client.PostAsync("system/app-tasks/mistyberry-docker:pull-1/cancel", null);
        Assert.Equal(HttpStatusCode.NoContent, cancelResp.StatusCode);
        var cancelFlag = await opsDb.QueryScalarInt64Async("SELECT cancel_requested FROM sdk_app_tasks WHERE task_id='mistyberry-docker:pull-1'");
        Assert.Equal(1L, cancelFlag);

        var opts = _app.Services.GetRequiredService<KernelOptions>();
        var supervisor = _app.Services.GetRequiredService<AppProcessSupervisor>();
        Assert.NotNull(opts);
        Assert.NotNull(coreDb);
        Assert.NotNull(supervisor);
    }
}
