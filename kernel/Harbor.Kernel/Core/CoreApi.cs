using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Harbor.HostBridge;
using Harbor.Kernel.Configuration;
using Harbor.Kernel.Contracts;
using Harbor.Sqlite;

namespace Harbor.Kernel.Core;

/// <summary>
/// 为每个请求独立保存会话和内核服务
/// </summary>
/// <param name="context">请求上下文</param>
/// <param name="db">核心数据库</param>
/// <param name="keys">用途密钥</param>
/// <param name="options">内核配置</param>
/// <param name="hostBridge">宿主机特权守护桥接客户端</param>
internal sealed partial class CoreApi(HttpContext context, SqliteDatabase db, MasterKeyProvider keys, KernelOptions options, IHarborHostBridge hostBridge)
{
    /// <summary>
    /// 浏览器会话名称
    /// </summary>
    private const string CookieName = "harbor_session";

    /// <summary>
    /// 请求取消信号
    /// </summary>
    private CancellationToken Ct => context.RequestAborted;

    /// <summary>
    /// 当前毫秒时间戳
    /// </summary>
    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>
    /// 当前已验证账号
    /// </summary>
    private Account User { get; set; } = null!;

    /// <summary>
    /// 统一生成错误响应
    /// </summary>
    /// <param name="status">状态码</param>
    /// <param name="code">机器错误码</param>
    /// <returns>本地化响应</returns>
    private IResult Error(int status = 400, string code = "validation_failed") =>
        KernelLocalizer.Error(context, status, code);

    /// <summary>
    /// 绑定内核接口并统一处理无效请求体
    /// </summary>
    /// <param name="app">应用实例</param>
    /// <param name="db">核心数据库</param>
    /// <param name="keys">用途密钥</param>
    /// <param name="options">内核配置</param>
    /// <param name="hostBridge">宿主机特权守护桥接客户端</param>
    internal static void Map(WebApplication app, SqliteDatabase db, MasterKeyProvider keys, KernelOptions options, IHarborHostBridge hostBridge)
    {
        var routes = app.MapGroup("/api");
        MapAuth(routes, Invoke);
        MapSystemSettings(routes, Invoke);
        MapDesktop(routes, Invoke);
        MapUsers(routes, Invoke);
        MapAudit(routes, Invoke);
        MapSecrets(routes, Invoke);
        MapTasks(routes, Invoke);
        MapNotifications(routes, Invoke);
        MapAi(routes, Invoke);
        MapFilesAndStorage(routes, Invoke);
        MapHostResources(routes, Invoke);
        MapDesktopDevices(routes, Invoke);
        MapHostLocalFiles(routes, Invoke);
        MapHostOps(routes, Invoke);
        MapHostNetwork(routes, Invoke);
        MapTerminal(routes, Invoke);
        MapHostFirewall(routes, Invoke);
        MapGatewayAndBackups(routes, Invoke);
        MapHostDisks(routes, Invoke);
        MapAppStoreAndGateway(routes, Invoke);

        RequestDelegate Invoke(Func<CoreApi, Task<IResult>> handler) => async http =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var api = new CoreApi(http, db, keys, options, hostBridge);
            IResult result;
            try
            {
                result = await handler(api);
            }
            catch (JsonException)
            {
                result = api.Error();
            }
            catch (CryptographicException)
            {
                result = api.Error(500, "decryption_failed");
            }

            await result.ExecuteAsync(http);
        };
    }

    /// <summary>
    /// 读取源生成契约对应的请求体
    /// </summary>
    /// <typeparam name="T">请求类型</typeparam>
    /// <param name="type">请求元数据</param>
    /// <returns>已解码请求</returns>
    private async Task<T> Read<T>(JsonTypeInfo<T> type) where T : class =>
        await JsonSerializer.DeserializeAsync(context.Request.Body, type, Ct) ?? throw new JsonException();

    /// <summary>
    /// 从授权头或浏览器读取令牌摘要
    /// </summary>
    /// <returns>小写十六进制摘要</returns>
    private string TokenHash()
    {
        if (streamSessionHash != null)
        {
            return streamSessionHash;
        }
        var header = context.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? header[7..].Trim()
            : context.Request.Cookies[CookieName];
        return string.IsNullOrEmpty(token) ? "" : Hash(token);
    }

    /// <summary>
    /// 计算会话令牌摘要
    /// </summary>
    /// <param name="token">原始令牌</param>
    /// <returns>小写摘要</returns>
    private static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>
    /// 查询账号及其动态口令和显式授权
    /// </summary>
    private const string AccountSql = """
        SELECT a.id, a.username, a.display_name, a.linux_uid, a.is_admin, a.allow_sudo, a.status,
               a.preferred_locale, a.time_zone_id, a.password_hash, coalesce(f.enabled,0), f.secret_ciphertext,
               (SELECT json_group_array(app_id ORDER BY app_id) FROM user_app_grants WHERE account_id=a.id),
               s.id, s.sudo_until_ms,
               a.linux_gid, a.home_directory, a.login_shell, a.linux_groups_json
        FROM accounts a LEFT JOIN totp_factors f ON f.account_id=a.id
        """;

    /// <summary>
    /// 限定有效会话的查询
    /// </summary>
    private const string SessionSql = AccountSql + """

        JOIN sessions s ON s.account_id=a.id
        WHERE s.token_hash=$hash AND s.revoked_at_ms IS NULL AND s.expires_at_ms>$now
        """;

    /// <summary>
    /// 内部身份快照
    /// </summary>
    /// <param name="Profile">公开账号信息</param>
    /// <param name="PasswordHash">密码摘要</param>
    /// <param name="Secret">动态口令密文</param>
    /// <param name="Session">会话编号</param>
    /// <param name="Until">提权截止时间</param>
    private sealed record Account(AdminUserItemDto Profile, string PasswordHash, byte[]? Secret, long Session, long? Until);

    /// <summary>
    /// 解析身份与授权快照
    /// </summary>
    /// <param name="row">账号记录</param>
    /// <returns>内部身份</returns>
    private static Account MapAccount(SqliteRow row) =>
        new(new AdminUserItemDto(row.GetString(0), row.GetString(1), row.GetString(2),
            (uint?)row.GetNullableInt64(3), row.GetBoolean(4), row.GetBoolean(5), row.GetString(6),
            row.GetBoolean(10), JsonSerializer.Deserialize(row.GetString(12), KernelJsonContext.Default.StringArray)!,
            row.GetString(7), row.GetString(8),
            (uint?)row.GetNullableInt64(15), row.GetString(16), row.GetString(17),
            ParseGroupsJson(row.GetString(18))), row.GetString(9), row.GetNullableBytes(11),
            row.GetNullableInt64(13) ?? 0, row.GetNullableInt64(14));

    /// <summary>
    /// 安全解析账号保存的 Linux 用户组 JSON 数组
    /// </summary>
    /// <param name="json">用户组 JSON 文本</param>
    /// <returns>用户组名称数组</returns>
    private static string[] ParseGroupsJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize(json, KernelJsonContext.Default.StringArray) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// 在当前读连接或写事务中鉴权
    /// </summary>
    /// <param name="tx">可选写事务</param>
    /// <param name="admin">是否仅管理员可用</param>
    /// <returns>失败响应或空值</returns>
    private async Task<IResult?> Authenticate(SqliteWriteSession? tx, bool admin)
    {
        void Bind(Microsoft.Data.Sqlite.SqliteParameterCollection p)
        {
            p.AddWithValue("$hash", TokenHash());
            p.AddWithValue("$now", Now);
        }

        var account = tx == null
            ? await db.QuerySingleOrDefaultAsync(SessionSql, MapAccount, Bind, Ct)
            : await tx.QuerySingleOrDefaultAsync(SessionSql, MapAccount, Bind, Ct);
        if (account == null)
        {
            return Error(401, "auth_session_required");
        }

        User = account;
        context.Items["preferred_locale"] = User.Profile.PreferredLocale;
        if (User.Profile.Status != "active")
        {
            return Error(403, "auth_account_disabled");
        }

        return admin && !User.Profile.IsAdmin ? Error(403, "auth_admin_required") : null;
    }

    /// <summary>
    /// 在写门控内重新鉴权后执行变更
    /// </summary>
    /// <param name="action">写操作</param>
    /// <param name="admin">是否要求管理员</param>
    /// <returns>操作结果</returns>
    private Task<IResult> Write(Func<SqliteWriteSession, Task<IResult>> action, bool admin = false) =>
        db.ExecuteInWriteTransactionAsync(async (tx, _) =>
            await Authenticate(tx, admin) ?? await action(tx), Ct);
}
