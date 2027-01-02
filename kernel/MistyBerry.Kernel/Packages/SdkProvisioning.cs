using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using MistyBerry.Sqlite;
using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 处理应用的私有数据库与缓存分配
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 允许分配托管数据库的最低 PostgreSQL 主版本
    /// </summary>
    internal const int MinimumSupportedPostgresMajor = 14;

    /// <summary>
    /// 描述 PostgreSQL 分配结果并携带密钥库引用与扩展探测信息
    /// </summary>
    /// <param name="Engine">数据库引擎</param>
    /// <param name="Name">数据库名称</param>
    /// <param name="ConnectionString">不含明文口令的连接字符串</param>
    /// <param name="SecretKeyRef">存储数据库口令的密钥库引用</param>
    /// <param name="PostgresVersion">探测到的 PostgreSQL 主版本号</param>
    /// <param name="PgVectorAvailable">是否检测到可用的 pgvector 扩展</param>
    internal sealed record PostgresProvisionResult(
        string Engine,
        string Name,
        string ConnectionString,
        string SecretKeyRef,
        int PostgresVersion,
        bool PgVectorAvailable);

    /// <summary>
    /// 提供数据库分配扩展响应的编译期源生成元数据
    /// </summary>
    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
    [JsonSerializable(typeof(PostgresProvisionResult))]
    private sealed partial class ProvisionJsonContext : JsonSerializerContext;

    /// <summary>
    /// 解析 PG_VERSION 文件或 server_version 文本中的 PostgreSQL 主版本号
    /// </summary>
    /// <param name="rawVersion">原始版本文本</param>
    /// <param name="majorVersion">解析出的主版本号</param>
    /// <returns>成功解析为合法正整数主版本时返回真</returns>
    internal static bool TryParsePgVersion(string? rawVersion, out int majorVersion)
    {
        majorVersion = 0;
        if (string.IsNullOrWhiteSpace(rawVersion))
        {
            return false;
        }

        var trimmed = rawVersion.Trim();
        var end = 0;
        while (end < trimmed.Length && char.IsAsciiDigit(trimmed[end]))
        {
            end++;
        }

        if (end == 0)
        {
            return false;
        }

        if (!int.TryParse(trimmed.AsSpan(0, end), out var parsed) || parsed <= 0)
        {
            return false;
        }

        majorVersion = parsed;
        return true;
    }

    /// <summary>
    /// 校验 PostgreSQL 版本文本是否满足最低受支持主版本要求
    /// </summary>
    /// <param name="rawVersion">PG_VERSION 或 server_version 文本</param>
    /// <param name="majorVersion">解析出的主版本号</param>
    /// <param name="minMajor">最低受支持主版本号</param>
    /// <returns>版本合法且不低于最低要求时返回真</returns>
    internal static bool IsPgVersionSupported(
        string? rawVersion,
        out int majorVersion,
        int minMajor = MinimumSupportedPostgresMajor)
    {
        if (!TryParsePgVersion(rawVersion, out majorVersion))
        {
            return false;
        }

        return majorVersion >= minMajor;
    }

    /// <summary>
    /// 有限等待本地中间件监听端口
    /// </summary>
    /// <param name="port">本地服务端口</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>处理结果</returns>
    private static async Task<bool> Listening(int port, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(2));
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync("127.0.0.1", port, limit.Token);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// 通过标准输入安全执行单条 PostgreSQL 脚本并返回标准输出
    /// </summary>
    /// <param name="sql">通过 stdin 传递的 SQL 语句</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>执行是否成功及去除首尾空白的输出</returns>
    private static async Task<(bool Ok, string Output)> RunPsqlScriptAsync(string sql, CancellationToken ct)
    {
        var start = new ProcessStartInfo("/usr/bin/psql")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            ArgumentList = { "-X", "-w", "-At", "-v", "ON_ERROR_STOP=1", "-h", "127.0.0.1", "-d", "postgres" }
        };
        HostEnvironmentSanitizer.Sanitize(start);
        using var child = Process.Start(start);
        if (child is null)
        {
            return (false, "");
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            await child.StandardInput.WriteAsync(sql.AsMemory(), limit.Token);
            await child.StandardInput.FlushAsync(limit.Token);
            child.StandardInput.Close();
            var output = child.StandardOutput.ReadToEndAsync(limit.Token);
            var errors = child.StandardError.ReadToEndAsync(limit.Token);
            await child.WaitForExitAsync(limit.Token);
            await errors;
            if (child.ExitCode != 0)
            {
                return (false, "");
            }

            return (true, (await output).Trim());
        }
        catch (OperationCanceledException)
        {
            child.Kill();
            return (false, "");
        }
    }

    /// <summary>
    /// 校验文本是否仅包含十六进制字符
    /// </summary>
    /// <param name="value">待校验文本</param>
    /// <returns>非空且全部为十六进制字符时返回真</returns>
    private static bool IsHexOnly(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }
        for (var i = 0; i < value.Length; i++)
        {
            if (!Uri.IsHexDigit(value[i]))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// 读取并校验可选的 PostgreSQL PG_VERSION 文件主版本
    /// </summary>
    /// <param name="pgDataDirectory">可选的 PostgreSQL 数据目录路径</param>
    /// <param name="majorVersion">解析出的主版本号</param>
    /// <returns>文件存在且版本受支持时返回真; 未配置目录时返回真且主版本为零</returns>
    internal static bool ValidatePgVersionFile(string? pgDataDirectory, out int majorVersion)
    {
        majorVersion = 0;
        if (string.IsNullOrWhiteSpace(pgDataDirectory))
        {
            return true;
        }

        var versionFile = Path.Combine(pgDataDirectory, "PG_VERSION");
        if (!File.Exists(versionFile))
        {
            return false;
        }

        try
        {
            var content = File.ReadAllText(versionFile);
            return IsPgVersionSupported(content, out majorVersion);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// 生成或复用存储于 SecretVaultService 的每应用数据库口令 (强制独占归属与十六进制校验)
    /// </summary>
    /// <param name="app">应用标识</param>
    /// <param name="secretKey">密钥库键名</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>口令明文或空值 (归属冲突或格式非法)</returns>
    private async Task<string?> EnsurePostgresPasswordAsync(string app, string secretKey, CancellationToken ct)
    {
        var existing = await secretVault.Database.QuerySingleOrDefaultAsync(
            "SELECT id,owner_scope,allowed_apps_csv,ciphertext FROM secret_records WHERE owner_scope='service' AND secret_key=$key",
            r => (Id: r.GetString(0), Scope: r.GetString(1), Apps: r.GetString(2), Cipher: r.GetBytes(3)),
            p => p.AddWithValue("$key", secretKey), ct);

        if (existing.Id is not null)
        {
            var allowedApps = existing.Apps.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (allowedApps.Length != 1 || !string.Equals(allowedApps[0], app, StringComparison.Ordinal))
            {
                return null;
            }

            var decrypted = secretVault.Decrypt(existing.Scope, secretKey, existing.Cipher);
            if (IsHexOnly(decrypted))
            {
                return decrypted;
            }

            return null;
        }

        var password = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var newId = SnowflakeId.NewId();
        await secretVault.Database.ExecuteWriteAsync("""
            INSERT INTO secret_records(id,owner_scope,secret_key,name,category,description,ciphertext,allowed_apps_csv,version,created_by,created_at_ms,updated_at_ms)
            VALUES($id,'service',$key,$name,'database','Auto-provisioned PostgreSQL credential',$data,$apps,1,0,$now,$now)
            """, p =>
        {
            p.AddWithValue("$id", newId);
            p.AddWithValue("$key", secretKey);
            p.AddWithValue("$name", secretKey);
            p.AddWithValue("$data", secretVault.Encrypt(secretKey, password));
            p.AddWithValue("$apps", app);
            p.AddWithValue("$now", now);
        }, ct);

        return password;
    }

    /// <summary>
    /// 校验 PG_VERSION, 探测 pgvector 并为应用创建独立角色与数据库
    /// </summary>
    /// <param name="database">目标数据库名</param>
    /// <param name="role">目标隔离角色名</param>
    /// <param name="password">写入密钥库的随机口令</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>是否成功以及版本与 pgvector 探测结果</returns>
    private static async Task<(bool Ok, string ErrorCode, int MajorVersion, bool PgVectorAvailable)> Postgres(
        string database,
        string role,
        string password,
        CancellationToken ct)
    {
        if (!File.Exists("/usr/bin/psql") || !await Listening(5432, ct))
        {
            return (false, "middleware_postgres_unavailable", 0, false);
        }

        if (!IsHexOnly(password))
        {
            return (false, "postgres_credential_invalid", 0, false);
        }

        var pgDataDir = Environment.GetEnvironmentVariable("MISTYBERRY_PG_DATA_DIR")
            ?? Environment.GetEnvironmentVariable("PGDATA");
        if (!ValidatePgVersionFile(pgDataDir, out _))
        {
            return (false, "postgres_version_unsupported", 0, false);
        }

        var (versionOk, versionText) = await RunPsqlScriptAsync("SHOW server_version;", ct);
        if (!versionOk || !IsPgVersionSupported(versionText, out var majorVersion))
        {
            return (false, "postgres_version_unsupported", 0, false);
        }

        var (pgVecOk, pgVecText) = await RunPsqlScriptAsync(
            "SELECT 1 FROM pg_available_extensions WHERE name='vector';",
            ct);
        var pgVectorAvailable = pgVecOk && pgVecText == "1";

        var ensureRoleSql = $"""
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{role}') THEN
                    EXECUTE format('CREATE ROLE %I LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT PASSWORD %L', '{role}', '{password}');
                ELSE
                    EXECUTE format('ALTER ROLE %I WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT PASSWORD %L', '{role}', '{password}');
                END IF;
            END
            $$;
            """;
        var (roleOk, _) = await RunPsqlScriptAsync(ensureRoleSql, ct);
        if (!roleOk)
        {
            return (false, "middleware_postgres_unavailable", majorVersion, pgVectorAvailable);
        }

        var (dbCheckOk, dbExistsText) = await RunPsqlScriptAsync(
            $"SELECT 1 FROM pg_database WHERE datname='{database}';",
            ct);
        if (!dbCheckOk)
        {
            return (false, "middleware_postgres_unavailable", majorVersion, pgVectorAvailable);
        }

        if (dbExistsText != "1")
        {
            var (createOk, _) = await RunPsqlScriptAsync($"CREATE DATABASE {database} OWNER {role};", ct);
            if (!createOk)
            {
                return (false, "middleware_postgres_unavailable", majorVersion, pgVectorAvailable);
            }
        }

        var grantSql = $"REVOKE ALL ON DATABASE {database} FROM PUBLIC; GRANT ALL PRIVILEGES ON DATABASE {database} TO {role};";
        var (grantOk, _) = await RunPsqlScriptAsync(grantSql, ct);
        if (!grantOk)
        {
            return (false, "middleware_postgres_unavailable", majorVersion, pgVectorAvailable);
        }

        return (true, "", majorVersion, pgVectorAvailable);
    }

    /// <summary>
    /// 按引擎验证能力并幂等记录不含明文密码的连接信息
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> Provision(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        var app = identity.AppId;
        var cache = ctx.Request.Path.StartsWithSegments("/sdk/v1/cache");
        var db = cache ? null : await Input(ctx, Sdk.MistyBerrySdkDatabaseProvisionRequest);
        var redis = cache ? await Input(ctx, Sdk.MistyBerrySdkCacheProvisionRequest) : null;
        var engine = db?.Engine ?? redis?.Engine;
        var name = db?.Name ?? redis?.KeyPrefix ?? "default";
        if (cache ? engine != "redis" : engine is not ("sqlite" or "postgres") ||
            name.Length is 0 or > 64 || name.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch is not ('_' or '-')))
        {
            return Error(ctx, 400, "invalid_request");
        }
        if (!cache && !await HasCapabilityAsync(app, "db." + engine, ct))
        {
            return Error(ctx, 403, "capability_denied");
        }
        string data;
        IResult result;
        if (cache)
        {
            if (!await Listening(6379, ct))
            {
                return Error(ctx, 503, "middleware_redis_unavailable");
            }
            var value = new MistyBerrySdkCacheProvisionResponse("redis", $"app:{app}:" + redis!.KeyPrefix, "127.0.0.1:6379");
            data = JsonSerializer.Serialize(value, Sdk.MistyBerrySdkCacheProvisionResponse);
            result = Results.Json(value, Sdk.MistyBerrySdkCacheProvisionResponse);
        }
        else if (engine == "sqlite")
        {
            var path = Path.Combine(identity.DataDirectory, name + ".db");
            if (new FileInfo(path).LinkTarget != null || new DirectoryInfo(identity.DataDirectory).LinkTarget != null)
            {
                return Error(ctx, 403, "path_forbidden");
            }
            if (!File.Exists(path))
            {
                using var database = new SqliteDatabase(path);
                await database.ExecuteWriteAsync("PRAGMA user_version=1", cancellationToken: ct);
            }
            var connection = "Data Source=\"" + path.Replace("\"", "\"\"") + "\"";
            var value = new MistyBerrySdkDatabaseProvisionResponse(engine!, name, connection);
            data = JsonSerializer.Serialize(value, Sdk.MistyBerrySdkDatabaseProvisionResponse);
            result = Results.Json(value, Sdk.MistyBerrySdkDatabaseProvisionResponse);
        }
        else
        {
            var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(app + "/" + name)));
            var database = "mistyberry_" + digest[..32];
            var role = "hbr_" + digest[..24];
            var secretKey = $"db.postgres.{app}.{name}";
            var password = await EnsurePostgresPasswordAsync(app, secretKey, ct);
            if (password is null)
            {
                return Error(ctx, 403, "secret_ownership_conflict");
            }
            var provisioned = await Postgres(database, role, password, ct);
            if (!provisioned.Ok)
            {
                var status = provisioned.ErrorCode == "postgres_version_unsupported" ? 409 : 503;
                return Error(ctx, status, provisioned.ErrorCode);
            }
            var connection = $"Host=127.0.0.1;Port=5432;Database={database};Username={role}";
            var value = new PostgresProvisionResult(
                engine!,
                name,
                connection,
                secretKey,
                provisioned.MajorVersion,
                provisioned.PgVectorAvailable);
            data = JsonSerializer.Serialize(value, ProvisionJsonContext.Default.PostgresProvisionResult);
            result = Results.Json(value, ProvisionJsonContext.Default.PostgresProvisionResult);
        }
        var written = await coreDb.ExecuteWriteAsync("""
            INSERT INTO sdk_provisioned_resources VALUES($app,$kind,$engine,$name,$data,$now)
            ON CONFLICT(app_id,resource_kind,resource_name) DO UPDATE SET connection_info_json=$data WHERE engine=$engine
            """, p =>
        {
            p.AddWithValue("$app", app);
            p.AddWithValue("$kind", cache ? "cache" : "database");
            p.AddWithValue("$engine", engine);
            p.AddWithValue("$name", name);
            p.AddWithValue("$data", data);
            p.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }, ct);
        return written == 1 ? result : Error(ctx, 409, "resource_conflict");
    }
}