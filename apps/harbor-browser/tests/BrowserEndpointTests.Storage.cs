using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Harbor.Browser.Server;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Harbor.Browser.Tests;

/// <summary>
/// 验证短时授权, 检疫导出和已登录个人会话仓的持久化生命周期
/// </summary>
public sealed partial class BrowserEndpointTests
{
    /// <summary>
    /// 只有提权后可签发授权, 匹配必须同时满足账号, 会话仓, 网段, 端口与有效期
    /// </summary>
    /// <returns>真实存储与出站代理的联动验证任务</returns>
    [Fact]
    public async Task IntranetGrantRequiresSudoAndExpiresAtExactDeadline()
    {
        var profile = await ProfileAsync();
        var admin = Caller with { IsAdmin = true };
        var sudo = admin with { SudoActive = true };
        var input = new JsonObject
        {
            ["profileId"] = profile, ["hostOrCidr"] = "100.64.0.0/10",
            ["allowedPorts"] = new JsonArray(8443, 443, 443), ["ttlMinutes"] = 1, ["reason"] = "Lab host",
        };
        const string route = "/intranet-grants";
        var denied = await RequestAsync(route, input, 403, admin);
        Assert.Equal("sudo_elevation_required", denied["code"]!.ToString());
        Assert.Empty((await RequestAsync("/state"))["intranetGrants"]!.AsArray());
        foreach (var invalid in new[] { 0, 1441 })
        {
            input["ttlMinutes"] = invalid;
            var error = await RequestAsync(route, input, 400, sudo);
            Assert.Equal("invalid_grant_ttl", error["code"]!.ToString());
        }
        input["ttlMinutes"] = 1;
        var grant = await RequestAsync(route, input, caller: sudo);
        Assert.Equal("[443,8443]", grant["allowedPorts"]!.ToJsonString());
        var store = _app.Services.GetRequiredService<BrowserStore>();
        var ip = IPAddress.Parse("100.93.15.2");
        Assert.Null(await store.MatchActiveIntranetGrantAsync(Other.AccountId, profile, "test", ip, 443));
        Assert.Null(await store.MatchActiveIntranetGrantAsync(Caller.AccountId, "wrong", "test", ip, 443));
        Assert.Null(await store.MatchActiveIntranetGrantAsync(Caller.AccountId, profile, "test", ip, 80));
        Assert.Null(await store.MatchActiveIntranetGrantAsync(Caller.AccountId, profile, "test", IPAddress.Parse("10.0.0.1"), 443));
        await using var proxy = new EgressProxyServer(Path.Combine(_root, "test.sock"), Caller.AccountId, profile, null, store, _sdk);
        var allowed = await proxy.ResolveAndAuthorizeTargetAsync(ip.ToString(), 8443, "test", default);
        Assert.Equal(ip, allowed.ValidatedIp);
        var blocked = await proxy.ResolveAndAuthorizeTargetAsync("100.100.100.200", 443, "test", default);
        Assert.Null(blocked.ValidatedIp);
        Assert.Equal("ssrf_blocked_address", blocked.ReasonCode);
        _now = _now.AddMilliseconds(59999);
        Assert.Equal(grant["id"]!.ToString(), await store.MatchActiveIntranetGrantAsync(Caller.AccountId, profile, "test", ip, 443));
        _now = _now.AddMilliseconds(1);
        Assert.Null((await proxy.ResolveAndAuthorizeTargetAsync(ip.ToString(), 443, "test", default)).ValidatedIp);
        Assert.Empty((await RequestAsync("/state"))["intranetGrants"]!.AsArray());
        input["ttlMinutes"] = 1440;
        var fresh = await RequestAsync(route, input, caller: sudo);
        await RequestAsync(route + "/" + fresh["id"], status: 404, caller: Other, delete: true);
        await RequestAsync(route + "/" + fresh["id"], delete: true);
        Assert.Null(await store.MatchActiveIntranetGrantAsync(Caller.AccountId, profile, "test", ip, 443));
        Assert.Contains(_sdk.AuditEntries, item => item.Action == "egress.intranet_authorized");
        Assert.DoesNotContain(_sdk.AuditEntries, item => item.Detail?.Contains("Lab host", StringComparison.Ordinal) == true);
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
    /// 个人仓独占运行, 空闲回收时加密并清理明文, 主脑按仓恢复后删除时同时移除密文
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
        var reopened = Sandbox.GetBridgePath(Sandbox.RecordedStartRequests.Last().UnitId);
        Assert.Equal("test-cookie", await File.ReadAllTextAsync(Path.Combine(reopened, "profile", "Cookies")));
        await RequestAsync("/profiles/" + profileId, delete: true);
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
        const string path = "/_harbor/hooks/shutdown";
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
