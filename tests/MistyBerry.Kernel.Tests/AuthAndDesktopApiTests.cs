using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MistyBerry.Crypto;
using MistyBerry.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证局域网认证和个人桌面完整请求链
/// </summary>
public sealed class AuthAndDesktopApiTests : IAsyncDisposable
{
    /// <summary>
    /// 隔离的测试目录
    /// </summary>
    private readonly string directory = Directory.CreateTempSubdirectory("mistyberry-auth-").FullName;

    /// <summary>
    /// 为当前测试启动的隔离内核实例
    /// </summary>
    private WebApplication app = null!;

    /// <summary>
    /// 局域网客户端
    /// </summary>
    private HttpClient client = null!;

    /// <summary>
    /// 数据库检查入口
    /// </summary>
    private SqliteDatabase Db => app.Services.GetRequiredService<SqliteDatabase>();

    /// <summary>
    /// 首位管理员凭据
    /// </summary>
    private const string Admin = """{"username":"root","displayName":"管理员","password":"password1"}""";

    /// <summary>
    /// 普通用户配置
    /// </summary>
    private const string Member = """
        {"username":"alex","password":"password2","displayName":"Alex","isAdmin":false,"allowSudo":false,
         "linuxUid":1001,"grantedAppIds":["local-files","host-terminal"]}
        """;

    /// <summary>
    /// 启动真实内核管道
    /// </summary>
    /// <param name="bootstrap">是否初始化管理员</param>
    /// <returns>启动任务</returns>
    private async Task Start(bool bootstrap = true)
    {
        app = await KernelApplication.BuildInitializedAsync([], o =>
        {
            o.DataDirectory = directory;
            o.WebRootDirectory = Path.Combine(directory, "shell");
        }, false, b => b.WebHost.UseTestServer());
        await app.StartAsync();
        client = app.GetTestClient();
        client.BaseAddress = new Uri("http://192.168.1.50:81/api/");
        client.DefaultRequestHeaders.Add("Origin", "http://192.168.1.50:81");
        if (bootstrap)
        {
            await Send("auth/bootstrap", Admin);
        }
    }

    /// <summary>
    /// 释放测试实例与临时数据
    /// </summary>
    /// <returns>清理任务</returns>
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
    /// 发送请求并模拟浏览器保存会话
    /// </summary>
    /// <param name="path">相对地址</param>
    /// <param name="body">请求内容</param>
    /// <param name="status">预期状态</param>
    /// <param name="put">是否替换资源</param>
    /// <returns>响应数据</returns>
    private async Task<JsonElement> Send(string path, string? body = null, int status = 200, bool put = false)
    {
        using var request = new HttpRequestMessage(put ? HttpMethod.Put : body == null ? HttpMethod.Get : HttpMethod.Post, path);
        if (body != null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request);
        Assert.Equal(status, (int)response.StatusCode);
        if (response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            var cookie = Assert.Single(values);
            Assert.StartsWith("mistyberry_session=", cookie);
            Assert.DoesNotContain("secure", cookie, StringComparison.OrdinalIgnoreCase);
            client.DefaultRequestHeaders.Remove("Cookie");
            if (status != 204)
            {
                Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("max-age=604800", cookie, StringComparison.OrdinalIgnoreCase);
                client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
            }
        }

        if (status == 204)
        {
            return default;
        }

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    /// <summary>
    /// 提取客户端令牌
    /// </summary>
    private string Token => client.DefaultRequestHeaders.GetValues("Cookie").Single().Split('=')[1];

    /// <summary>
    /// 验证首次初始化和局域网登录凭据
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task BootstrapAndLanLogin()
    {
        await Start(false);
        Assert.False((await Send("auth/bootstrap-status")).GetProperty("initialized").GetBoolean());
        var first = await Send("auth/bootstrap", Admin);
        Assert.True(first.GetProperty("isAdmin").GetBoolean());
        Assert.True((await Send("auth/bootstrap-status")).GetProperty("initialized").GetBoolean());
        Assert.Equal("auth_already_bootstrapped", (await Send("auth/bootstrap", Admin, 409)).GetProperty("code").GetString());
        await Send("auth/logout", "", 204);
        await Send("auth/me", status: 401);
        await Send("auth/login", Admin);
        Assert.Equal(32, Base64UrlCodec.Decode(Token).Length);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Token))),
            await Db.QueryScalarStringAsync("SELECT token_hash FROM sessions WHERE revoked_at_ms IS NULL"));
        Assert.Equal(first.GetProperty("id").GetString(), (await Send("auth/me")).GetProperty("id").GetString());
    }

    /// <summary>
    /// 验证错误信息与目录在两种语言下的选择和软件包地址
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task LocalizesErrorsAndCatalog()
    {
        await Start(false);
        client.DefaultRequestHeaders.Add("Accept-Language", "en-US");
        Assert.Equal("Please sign in first.", (await Send("auth/me", status: 401)).GetProperty("message").GetString());
        client.DefaultRequestHeaders.AcceptLanguage.Clear();
        client.DefaultRequestHeaders.Add("Accept-Language", "zh-CN");
        Assert.Equal("请先登录", (await Send("auth/me", status: 401)).GetProperty("message").GetString());
        await Send("auth/bootstrap", Admin);
        var zh = (await Send("desktop/catalog")).GetProperty("items");
        Assert.Equal(22, zh.GetArrayLength());
        Assert.Equal("通知中心", zh[0].GetProperty("name").GetString());
        Assert.Equal("http://192.168.1.50:82/system-packages/notification-center/1.0.28/index.html", zh[0].GetProperty("entryUrl").GetString());
        Assert.False(zh[0].TryGetProperty("permissionMode", out _));
        Assert.False(zh[0].TryGetProperty("aiManagement", out _));
        Assert.False(zh[0].TryGetProperty("mbpkgBackend", out _));
        await Db.ExecuteWriteAsync("""
            INSERT INTO installed_apps(app_id,name,active_version,publisher_key_id,manifest_json,installed_at_ms,updated_at_ms)
            VALUES('demo','示例','1.0','test',
            '{"id":"demo","name":"示例","webEntry":"index.html","locales":{"en-US":{"name":"Demo","description":"Example"}}}',1,1)
            """);
        client.DefaultRequestHeaders.AcceptLanguage.Clear();
        client.DefaultRequestHeaders.Add("Accept-Language", "en-US");
        var en = (await Send("desktop/catalog")).GetProperty("items");
        Assert.Equal("Notifications", en[0].GetProperty("name").GetString());
        Assert.Equal("Demo", en[22].GetProperty("name").GetString());
        Assert.Equal("http://192.168.1.50:82/packages/demo/1.0/index.html", en[22].GetProperty("entryUrl").GetString());
        Assert.Equal("通知中心", (await Send("desktop/catalog?locale=zh-CN")).GetProperty("items")[0].GetProperty("name").GetString());
    }

    /// <summary>
    /// 验证用户软件开关和最后管理员保护
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task GrantsAndLastAdministrator()
    {
        await Start();
        var root = (await Send("auth/me")).GetProperty("id").GetString();
        await Send("system/users", Member, 201);
        await Send("system/users", Member, 409);
        Assert.Equal(21, (await Send("system/users")).GetProperty("assignableApps").GetArrayLength());
        foreach (var change in new[] { "\"isAdmin\":false,\"status\":\"active\"", "\"isAdmin\":true,\"status\":\"disabled\"" })
        {
            var body = "{\"displayName\":\"Root\",\"allowSudo\":true,\"grantedAppIds\":[]," + change + "}";
            Assert.Equal("user_last_admin_protected", (await Send($"system/users/{root}", body, 409, true)).GetProperty("code").GetString());
        }

        await Send("auth/login", Member);
        var ids = (await Send("desktop/catalog")).GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("id").GetString()!).ToArray();
        Assert.Equal(["notification-center", "local-files", "host-terminal"], ids);
        await Send("system/users", status: 403);
        await Send("auth/sudo", Member, 403);
    }

    /// <summary>
    /// 验证动态口令登录和短时提权
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task TotpAndSudo()
    {
        await Start();
        var setup = await Send("auth/totp/setup", "");
        var secret = setup.GetProperty("secretBase32").GetString()!;
        Assert.Contains(secret, setup.GetProperty("otpauthUri").GetString());
        var code = TotpVerifier.ComputeCode(secret, DateTimeOffset.UtcNow);
        await Send("auth/totp/enable", $"{{\"code\":\"{code}\"}}");
        await Send("auth/totp/setup", "", 409);
        await Send("auth/logout", "", 204);
        Assert.Equal("mfa_totp_required", (await Send("auth/login", Admin, 401)).GetProperty("code").GetString());
        await Send("auth/login", Admin[..^1] + ",\"totpCode\":\"bad\"}", 401);
        var credentials = Admin[..^1] + $",\"totpCode\":\"{code}\"}}";
        Assert.True((await Send("auth/login", credentials)).GetProperty("totpEnabled").GetBoolean());
        await Send("auth/sudo", Admin, 401);
        Assert.True((await Send("auth/sudo", credentials)).GetProperty("sudoActive").GetBoolean());
        Assert.False((await Send("auth/totp/disable", Admin)).GetProperty("totpEnabled").GetBoolean());
    }

    /// <summary>
    /// 验证存储密文和重启复用及修订与隔离
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task StorageSurvivesRestartAndIsIsolated()
    {
        await Start();
        const string path = "desktop/storage/mutate";
        const string batch = """{"mutations":[{"appId":"memos","key":"note","valueJson":"[123456789]"}]}""";
        await Send("system/users", Member, 201);
        await Send(path, batch);
        var envelope = await Db.QuerySingleOrDefaultAsync("SELECT envelope FROM desktop_storage", row => row.GetBytes(0));
        Assert.DoesNotContain("123456789", Encoding.UTF8.GetString(envelope!));
        var token = Token;
        client.Dispose();
        await app.DisposeAsync();
        await Start(false);
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        var entry = (await Send("desktop/storage")).GetProperty("entries")[0];
        Assert.Equal("[123456789]", entry.GetProperty("valueJson").GetString());
        Assert.Equal(1, entry.GetProperty("revision").GetInt32());
        await Send(path, batch.Replace("123456789", "2"));
        var oversized = batch[..^2] + ",{\"appId\":\"memos\",\"key\":\"big\",\"valueJson\":\"" + new string('大', 90000) + "\"}]}";
        await Send(path, oversized, 400);
        client.DefaultRequestHeaders.Authorization = null;
        await Send("auth/login", Member);
        Assert.Equal(0, (await Send("desktop/storage")).GetProperty("entries").GetArrayLength());
        await Send(path, batch);
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        entry = (await Send("desktop/storage")).GetProperty("entries")[0];
        Assert.Equal(2, entry.GetProperty("revision").GetInt32());
        Assert.Equal("[2]", entry.GetProperty("valueJson").GetString());
        await Send(path, batch.Replace("\"[123456789]\"", "null"));
        Assert.Equal(0, (await Send("desktop/storage")).GetProperty("entries").GetArrayLength());
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(1, (await Send("desktop/storage")).GetProperty("entries").GetArrayLength());
    }

    /// <summary>
    /// 验证偏好持久化和不同账号操作的会话撤销范围
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task PasswordAndAccountRevocation()
    {
        await Start();
        var admin = Token;
        var id = (await Send("system/users", Member, 201)).GetProperty("id").GetString();
        await Send("auth/login", Member);
        var previous = Token;
        await Send("auth/login", Member);
        await Send("auth/preferences", """{"displayName":"A","preferredLocale":"en-US","timeZoneId":"UTC"}""", put: true);
        await Send("auth/password", """{"currentPassword":"password2","newPassword":"password3"}""", 204);
        Assert.Equal("en-US", (await Send("auth/me")).GetProperty("preferredLocale").GetString());
        client.DefaultRequestHeaders.Authorization = new("Bearer", previous);
        await Send("auth/me", status: 401);
        client.DefaultRequestHeaders.Authorization = new("Bearer", admin);
        await Send($"system/users/{id}/reset-password", """{"newPassword":"password2"}""", 204);
        client.DefaultRequestHeaders.Authorization = null;
        await Send("auth/me", status: 401);
        await Send("auth/login", Member);
        client.DefaultRequestHeaders.Authorization = new("Bearer", admin);
        await Send($"system/users/{id}", """{"displayName":"A","isAdmin":false,"allowSudo":false,"status":"disabled","grantedAppIds":[]}""", put: true);
        client.DefaultRequestHeaders.Authorization = null;
        await Send("auth/me", status: 401);
        await Send("auth/login", Member, 403);
    }

    /// <summary>
    /// 验证主源静态资源和单页回退范围
    /// </summary>
    /// <returns>测试任务</returns>
    [Fact]
    public async Task ShellFallback()
    {
        await Start(false);
        var root = Directory.CreateDirectory(Path.Combine(directory, "shell")).FullName;
        await File.WriteAllTextAsync(Path.Combine(root, "index.html"), "shell");
        await File.WriteAllTextAsync(Path.Combine(root, "main.js"), "script");
        Assert.Equal("script", await client.GetStringAsync("/main.js"));
        Assert.Equal("shell", await client.GetStringAsync("/route.js"));
        using var head = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/"));
        Assert.True(head.Headers.CacheControl?.NoCache);
        Assert.Empty(await head.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/health/missing")).StatusCode);
        await Send("missing", status: 404);
        if (OperatingSystem.IsLinux())
        {
            Directory.CreateSymbolicLink(Path.Combine(root, "escape"), directory);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/escape/system/master.key")).StatusCode);
        }
    }
}
