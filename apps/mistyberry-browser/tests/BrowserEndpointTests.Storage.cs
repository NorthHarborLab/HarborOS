using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using MistyBerry.Browser.Server;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Browser.Tests;

/// <summary>
/// 验证短时授权, 检疫导出和已登录个人会话仓的持久化生命周期
/// </summary>
public sealed partial class BrowserEndpointTests
{
    /// <summary>
    /// 内网仅在当前会话内生效, 同仓协作与之后重开的个人会话均不继承
    /// </summary>
    /// <returns>前台授权, 撤销, 销毁及内网边界检查任务</returns>
    [Fact]
    public async Task IntranetAccessEndsWithSession()
    {
        var profile = await ProfileAsync();
        var id = await StartAsync(profile);
        var peer = await StartAsync(profile, "collaboration");
        var path = "/sessions/" + id;
        var sudo = Caller with { SudoActive = true };
        await RequestAsync(path + "/intranet", new JsonObject(), 403);
        await RequestAsync(path + "/intranet", new JsonObject(), 403, sudo, dispatch: true);
        Assert.True((await RequestAsync(path + "/intranet", new JsonObject(), caller: sudo))["intranetAllowed"]!.GetValue<bool>());
        Assert.False((await RequestAsync("/sessions/" + peer))["intranetAllowed"]!.GetValue<bool>());
        await RequestAsync(path + "/intranet", status: 404, caller: Other, delete: true);
        Assert.False((await RequestAsync(path + "/intranet", delete: true))["intranetAllowed"]!.GetValue<bool>());
        await RequestAsync(path + "/intranet", new JsonObject(), caller: sudo);
        await RequestAsync(path, delete: true);
        var fresh = await StartAsync(profile);
        Assert.False((await RequestAsync("/sessions/" + fresh))["intranetAllowed"]!.GetValue<bool>());
        var store = _app.Services.GetRequiredService<BrowserStore>();
        await using var proxy = new EgressProxyServer(Path.Combine(_root, "test.sock"), Caller.AccountId, profile, null, store, _sdk);
        proxy.SetIntranet(true);
        foreach (var ip in new[] { "10.8.1.19", "192.168.0.2", "172.16.2.1", "fd00::2" })
        {
            Assert.NotNull((await proxy.ResolveAndAuthorizeTargetAsync(ip, 19872, "test", default)).ValidatedIp);
        }
        foreach (var ip in new[] { "127.0.0.1", "169.254.169.254", "100.100.100.200", "::1" })
        {
            Assert.Null((await proxy.ResolveAndAuthorizeTargetAsync(ip, 443, "test", default)).ValidatedIp);
        }
        Assert.Null((await proxy.ResolveAndAuthorizeTargetAsync("10.0.0.1", 22, "test", default)).ValidatedIp);
        proxy.SetIntranet(false);
        Assert.Null((await proxy.ResolveAndAuthorizeTargetAsync("10.0.0.1", 80, "test", default)).ValidatedIp);
        Assert.Contains(_sdk.AuditEntries, item => item.Action == "egress.intranet_authorized");
    }

    /// <summary>
    /// 检查文件授权读写, 拒绝链接和临时文件, 同名文件改变后旧标识不得导出
    /// </summary>
    /// <returns>临时桥接目录与模拟内核字节往返的验证任务</returns>
    [Fact]
    public async Task FileTransfersUseExplicitGrantsAndPinDownloadContent()
    {
        var id = await StartAsync();
        var path = "/sessions/" + id;
        var bridge = Sandbox.GetBridgePath(Assert.Single(Sandbox.RecordedStartRequests).UnitId);
        var bytes = "test data"u8.ToArray();
        _sdk.SetFileGrant("source", "doc.txt", bytes, false);
        _sdk.SetFileGrant("target", "saved.txt", [], true);
        _sdk.SetFileGrant("unsafe", "../outside", bytes, false);
        var upload = new JsonObject { ["fileGrantToken"] = "source" };
        await RequestAsync(path + "/upload", upload, 404, Other);
        var staged = await RequestAsync(path + "/upload", upload);
        Assert.Equal("/sandbox/uploads/doc.txt", staged["sandboxPath"]!.ToString());
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(bridge, "uploads", "doc.txt")));
        await RequestAsync(path + "/upload", upload, 409);
        await RequestAsync(path + "/upload", new JsonObject { ["fileGrantToken"] = "unsafe" }, 400);
        Assert.False(File.Exists(Path.Combine(bridge, "outside")));
        var file = Path.Combine(bridge, "downloads", "data.txt");
        await File.WriteAllBytesAsync(file, bytes);
        File.CreateSymbolicLink(file + ".link", file);
        await File.WriteAllBytesAsync(file + ".crdownload", bytes);
        var list = await RequestAsync(path + "/downloads");
        var item = Assert.Single(list["items"]!.AsArray())!;
        Assert.Equal(2 * bytes.Length, list["usedBytes"]!.GetValue<long>());
        Assert.Equal(256 * 1024 * 1024, list["limitBytes"]!.GetValue<long>());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), item["sha256"]!.ToString());
        var export = path + "/downloads/" + item["id"] + "/export";
        await RequestAsync(export, new JsonObject { ["saveGrantToken"] = "source" }, 403);
        var save = new JsonObject { ["saveGrantToken"] = "target" };
        await RequestAsync(export, save, 404, Other);
        Assert.True((await RequestAsync(export, save))["exported"]!.GetValue<bool>());
        Assert.Equal(bytes, await _sdk.ReadFileGrantBytesAsync("target"));
        Assert.Equal("exported", (await RequestAsync(path + "/downloads"))["items"]![0]!["status"]!.ToString());
        await File.WriteAllTextAsync(file, "different");
        await RequestAsync(export, save, 404);
        Assert.Equal(bytes, await _sdk.ReadFileGrantBytesAsync("target"));
        using (var large = File.Create(file))
        {
            large.SetLength(256L * 1024 * 1024 + 1);
        }
        await RequestAsync(path + "/downloads", status: 413);
    }

    /// <summary>
    /// 登录仓按模式独占运行, 空闲回收后分开恢复个人与协作密文, 删除仓时清理两份归档
    /// </summary>
    /// <returns>受控时钟下的封存与恢复验证任务</returns>
    [Fact]
    public async Task AuthenticatedProfileSealsOnIdleAndRestoresOnlyForItsOwner()
    {
        var profile = await RequestAsync("/profiles", new JsonObject { ["kind"] = "authenticated", ["name"] = "Personal" });
        var profileId = profile["id"]!.ToString();
        var id = await StartAsync(profileId);
        var launch = new JsonObject { ["profileId"] = profileId };
        await RequestAsync("/sessions", launch, 409);
        await RequestAsync("/sessions", launch, 404, Other);
        var unit = Assert.Single(Sandbox.RecordedStartRequests);
        var bridge = Sandbox.GetBridgePath(unit.UnitId);
        await File.WriteAllTextAsync(Path.Combine(bridge, "profile", "Cookies"), "test-cookie");
        var sessions = _app.Services.GetRequiredService<BrowserSessionManager>();
        _now = _now.AddSeconds(299);
        await sessions.ReapIdleSessionsOnceAsync();
        Assert.True(Directory.Exists(bridge));
        _now = _now.AddSeconds(1);
        await sessions.ReapIdleSessionsOnceAsync();
        Assert.False(Directory.Exists(bridge));
        await RequestAsync("/sessions/" + id, status: 404);
        var vault = Path.Combine(_root, "vaults", Caller.AccountId.ToString(), profileId + ".vault");
        Assert.True(File.Exists(vault));
        var secret = await _sdk.GetSecretAsync(ProfileVaultCrypto.SecretVaultMasterKeyName);
        Assert.Equal(32, Convert.FromBase64String(secret.Plaintext).Length);
        _sdk.SetSecret(secret.SecretKey, "invalid");
        var invalid = await RequestAsync("/sessions", launch, 503);
        Assert.Equal("vault_key_invalid", invalid["code"]!.ToString());
        Assert.Equal("invalid", (await _sdk.GetSecretAsync(secret.SecretKey)).Plaintext);
        _sdk.SetSecret(secret.SecretKey, secret.Plaintext);
        var observation = await RequestAsync("/mcp-service/observe", new JsonObject
        {
            ["profileId"] = profileId, ["profileKind"] = "authenticated", ["action"] = "snapshot",
        }, dispatch: true);
        Assert.Equal(profileId, observation["profileId"]!.ToString());
        Assert.NotEqual(id, observation["sessionId"]!.ToString());
        var reopened = Sandbox.GetBridgePath(Assert.Single(Sandbox.RecordedStartRequests).UnitId);
        Assert.False(File.Exists(Path.Combine(reopened, "profile", "Cookies")));
        await File.WriteAllTextAsync(Path.Combine(reopened, "profile", "Cookies"), "collaboration-cookie");
        await RequestAsync("/sessions", launch);
        var personal = Sandbox.RecordedStartRequests.Select(item => Sandbox.GetBridgePath(item.UnitId)).Single(path => path != reopened);
        Assert.Equal("test-cookie", await File.ReadAllTextAsync(Path.Combine(personal, "profile", "Cookies")));
        await RequestAsync("/sessions/" + observation["sessionId"], delete: true);
        var collabVault = Path.Combine(_root, "vaults", Caller.AccountId.ToString(), profileId + ".collaboration.vault");
        Assert.True(File.Exists(collabVault));
        launch["mode"] = "collaboration";
        await RequestAsync("/sessions", launch);
        var restored = Sandbox.RecordedStartRequests.Select(item => Sandbox.GetBridgePath(item.UnitId)).Single(path => path != personal);
        Assert.Equal("collaboration-cookie", await File.ReadAllTextAsync(Path.Combine(restored, "profile", "Cookies")));
        await RequestAsync("/profiles/" + profileId, delete: true);
        Assert.False(File.Exists(collabVault));
        Assert.False(Directory.Exists(restored));
        Assert.False(Directory.Exists(personal));
        Assert.False(Directory.Exists(reopened));
        Assert.False(File.Exists(vault));
    }

    /// <summary>
    /// 普通代理请求不能冒充生命周期回调, 内核无账号关机请求会排空会话并拒绝重新启动
    /// </summary>
    /// <returns>关机回调与资源回收验证任务</returns>
    [Fact]
    public async Task OnlyLifecycleHookCanDrainTheApplication()
    {
        const string path = "/_mistyberry/hooks/shutdown";
        var profile = await ProfileAsync();
        await StartAsync(profile);
        var unit = Assert.Single(Sandbox.RecordedStartRequests);
        await RequestAsync(path, new JsonObject(), 403);
        using var shutdown = await _http.PostAsync(path, null);
        Assert.True(shutdown.IsSuccessStatusCode);
        Assert.False(Sandbox.BridgeDirectoryExists(unit.UnitId));
        await RequestAsync("/sessions", new JsonObject { ["profileId"] = profile }, 503);
    }
}
