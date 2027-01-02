using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using MistyBerry.HostBridge;
using MistyBerry.Sqlite;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证宿主机 Linux 账户解析, 自动同步, 首管理员选举与 PAM 登录提权流程
/// </summary>
public sealed class LinuxUserSyncTests : IAsyncDisposable
{
    /// <summary>
    /// 当前测试使用的隔离临时目录
    /// </summary>
    private readonly string directory = Directory.CreateTempSubdirectory("mistyberry-linux-users-").FullName;

    /// <summary>
    /// 当前测试启动的微内核实例
    /// </summary>
    private Microsoft.AspNetCore.Builder.WebApplication? app;

    /// <summary>
    /// 内存测试 HTTP 客户端
    /// </summary>
    private HttpClient? client;

    /// <summary>
    /// 释放测试宿主与临时目录
    /// </summary>
    /// <returns>异步清理任务</returns>
    public async ValueTask DisposeAsync()
    {
        client?.Dispose();
        if (app != null)
        {
            await app.DisposeAsync();
        }

        Directory.Delete(directory, true);
    }

    /// <summary>
    /// 验证 passwd, group 与 shadow 文件解析及可登录账号过滤规则
    /// </summary>
    [Fact]
    public void PasswdReaderFiltersAndMapsGroupsAndLockStates()
    {
        var passwd = Path.Combine(directory, "passwd");
        var group = Path.Combine(directory, "group");
        var shadow = Path.Combine(directory, "shadow");
        File.WriteAllText(passwd, """
            root:x:0:0:root:/root:/bin/bash
            daemon:x:1:1:daemon:/usr/sbin:/usr/sbin/nologin
            hope:x:1000:1000:Hope User,,,:/home/hope:/bin/bash
            lockeduser:x:1001:1001:Locked:/home/lockeduser:/bin/zsh
            svc:x:1002:1002:Service:/var/svc:/bin/false
            """);
        File.WriteAllText(group, """
            root:x:0:
            hope:x:1000:
            sudo:x:27:hope
            docker:x:999:hope
            lockeduser:x:1001:
            """);
        File.WriteAllText(shadow, """
            root:*:19000:0:99999:7:::
            hope:$6$hash:19000:0:99999:7:::
            lockeduser:!$6$locked:19000:0:99999:7:::
            """);

        var reader = new LinuxPasswdReader(passwd, group, shadow);
        var loginable = reader.ReadUsers(includeSystemAccounts: false);
        Assert.Equal(["root", "hope", "lockeduser"], loginable.Select(u => u.Username).ToArray());

        var hope = loginable.Single(u => u.Username == "hope");
        Assert.Equal(1000, hope.Uid);
        Assert.Equal(1000, hope.Gid);
        Assert.Equal("hope", hope.PrimaryGroup);
        Assert.Equal(["sudo", "docker"], hope.SupplementaryGroups);
        Assert.False(hope.IsLocked);
        Assert.True(hope.IsLoginCapable);

        var locked = loginable.Single(u => u.Username == "lockeduser");
        Assert.True(locked.IsLocked);

        var root = loginable.Single(u => u.Username == "root");
        Assert.True(root.IsLocked);
    }

    /// <summary>
    /// 验证自动同步宿主机 Linux 用户, 选举管理员并委托 PAM 登录与提权
    /// </summary>
    /// <returns>异步测试任务</returns>
    [Fact]
    public async Task AutoSyncsLinuxUsersAndAuthenticatesViaPamBridge()
    {
        var bridge = new FakeLinuxHostBridge(
        [
            new HostLinuxUserRecord("root", 0, 0, "root", [], [], "root", "/root", "/bin/bash", IsLocked: true, IsLoginCapable: true),
            new HostLinuxUserRecord("hope", 1000, 1000, "hope", [27], ["sudo"], "Hope,,,", "/home/hope", "/bin/bash", IsLocked: false, IsLoginCapable: true),
        ], "hope", "LinuxSecret!1");

        app = await KernelApplication.BuildInitializedAsync([], o =>
        {
            o.DataDirectory = directory;
            o.WebRootDirectory = Path.Combine(directory, "shell");
            o.AutoSyncLinuxUsersOnStartup = true;
        }, false, b =>
        {
            b.Services.AddSingleton<IMistyBerryHostBridge>(bridge);
            b.WebHost.UseTestServer();
        });
        await app.StartAsync();
        client = app.GetTestClient();
        client.BaseAddress = new Uri("http://127.0.0.1:81/api/");
        client.DefaultRequestHeaders.Add("Origin", "http://127.0.0.1:81");

        using var statusDoc = JsonDocument.Parse(await client.GetStringAsync("auth/bootstrap-status"));
        Assert.True(statusDoc.RootElement.GetProperty("initialized").GetBoolean());

        using var badLogin = await client.PostAsync("auth/login",
            new StringContent("""{"username":"hope","password":"wrong"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, badLogin.StatusCode);

        using var loginRes = await client.PostAsync("auth/login",
            new StringContent("""{"username":"hope","password":"LinuxSecret!1"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(System.Net.HttpStatusCode.OK, loginRes.StatusCode);
        var cookie = Assert.Single(loginRes.Headers.GetValues("Set-Cookie")).Split(';')[0];
        client.DefaultRequestHeaders.Add("Cookie", cookie);

        using var meDoc = JsonDocument.Parse(await loginRes.Content.ReadAsStringAsync());
        Assert.Equal("hope", meDoc.RootElement.GetProperty("username").GetString());
        Assert.Equal(1000u, meDoc.RootElement.GetProperty("linuxUid").GetUInt32());
        Assert.Equal(1000u, meDoc.RootElement.GetProperty("linuxGid").GetUInt32());
        Assert.Equal("/home/hope", meDoc.RootElement.GetProperty("homeDirectory").GetString());
        Assert.Equal("/bin/bash", meDoc.RootElement.GetProperty("loginShell").GetString());
        Assert.True(meDoc.RootElement.GetProperty("isAdmin").GetBoolean());
        Assert.True(meDoc.RootElement.GetProperty("allowSudo").GetBoolean());
        Assert.True(meDoc.RootElement.GetProperty("hostAgentConnected").GetBoolean());

        using var sudoRes = await client.PostAsync("auth/sudo",
            new StringContent("""{"password":"LinuxSecret!1"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(System.Net.HttpStatusCode.OK, sudoRes.StatusCode);
        using var sudoDoc = JsonDocument.Parse(await sudoRes.Content.ReadAsStringAsync());
        Assert.True(sudoDoc.RootElement.GetProperty("sudoActive").GetBoolean());

        bridge.Users.Add(new HostLinuxUserRecord("alice", 1001, 1001, "alice", [], [], "Alice", "/home/alice", "/bin/bash", IsLocked: false, IsLoginCapable: true));
        using var syncRes = await client.PostAsync("system/users/sync-linux", null);
        Assert.Equal(System.Net.HttpStatusCode.OK, syncRes.StatusCode);
        using var syncDoc = JsonDocument.Parse(await syncRes.Content.ReadAsStringAsync());
        Assert.Equal(3, syncDoc.RootElement.GetProperty("syncedCount").GetInt32());
        Assert.Equal(1, syncDoc.RootElement.GetProperty("createdCount").GetInt32());

        var db = app.Services.GetRequiredService<SqliteDatabase>();
        Assert.Equal(3, await db.QueryScalarInt64Async("SELECT COUNT(*) FROM accounts WHERE linux_uid IS NOT NULL"));
    }

    /// <summary>
    /// 模拟宿主机特权守护进程以验证 Linux 用户同步和 PAM 认证
    /// </summary>
    /// <param name="users">模拟用户清单</param>
    /// <param name="validUser">允许登录的用户名</param>
    /// <param name="validPassword">正确密码</param>
    private sealed class FakeLinuxHostBridge(List<HostLinuxUserRecord> users, string validUser, string validPassword) : IMistyBerryHostBridge
    {
        /// <summary>
        /// 获取当前模拟的宿主机用户集合
        /// </summary>
        public List<HostLinuxUserRecord> Users { get; } = users;

        /// <summary>
        /// 始终模拟套接字在线
        /// </summary>
        public bool IsSocketPresent => true;

        /// <summary>
        /// 返回模拟守护进程状态
        /// </summary>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>状态快照</returns>
        public Task<HostAgentStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new HostAgentStatus("test", 1, 0, "Linux", 1000));

        /// <summary>
        /// 模拟执行 host.users.list 与 host.pam.auth 调用
        /// </summary>
        /// <typeparam name="TResult">返回类型</typeparam>
        /// <param name="operation">操作名</param>
        /// <param name="payloadJson">请求载荷</param>
        /// <param name="resultTypeInfo">源生成元数据</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>模拟结果</returns>
        public Task<TResult> InvokeAsync<TResult>(
            string operation,
            string? payloadJson,
            JsonTypeInfo<TResult> resultTypeInfo,
            CancellationToken cancellationToken = default)
        {
            string json;
            if (operation == "host.users.list")
            {
                json = JsonSerializer.Serialize(Users.ToArray(), HostBridgeJsonContext.Default.HostLinuxUserRecordArray);
            }
            else if (operation == "host.pam.auth")
            {
                var req = JsonSerializer.Deserialize(payloadJson!, HostBridgeJsonContext.Default.HostLinuxPasswordPayload)!;
                var ok = string.Equals(req.Username, validUser, StringComparison.Ordinal) && string.Equals(req.Password, validPassword, StringComparison.Ordinal);
                var result = ok ? HostOperationResult.Ok() : HostOperationResult.Fail("pam_auth_failed", "Authentication failure");
                json = JsonSerializer.Serialize(result, HostBridgeJsonContext.Default.HostOperationResult);
            }
            else
            {
                throw new InvalidOperationException($"Unexpected op: {operation}");
            }

            return Task.FromResult(JsonSerializer.Deserialize(json, resultTypeInfo)!);
        }
    }
}
