using Harbor.AppSdk;
using Harbor.HostBridge;
using Harbor.Sqlite;
using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Harbor.Kernel.Packages;

/// <summary>
/// 处理应用的私有数据库与缓存分配
/// </summary>
public sealed partial class KernelSdkSocketHost
{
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
    /// 使用确定性数据库名称检查并创建本地应用库
    /// </summary>
    /// <param name="name">资源名称</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>处理结果</returns>
    private static async Task<bool> Postgres(string name, CancellationToken ct)
    {
        if (!File.Exists("/usr/bin/psql") || !await Listening(5432, ct))
        {
            return false;
        }
        foreach (var sql in new[] { $"SELECT 1 FROM pg_database WHERE datname='{name}'", $"CREATE DATABASE {name}" })
        {
            var start = new ProcessStartInfo("/usr/bin/psql")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
                ArgumentList = { "-X", "-w", "-At", "-h", "127.0.0.1", "-d", "postgres", "-c", sql }
            };
            HostEnvironmentSanitizer.Sanitize(start);
            using var child = Process.Start(start)!;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                var output = child.StandardOutput.ReadToEndAsync(limit.Token);
                var errors = child.StandardError.ReadToEndAsync(limit.Token);
                await child.WaitForExitAsync(limit.Token);
                await errors;
                if (child.ExitCode != 0)
                {
                    return false;
                }
                if ((await output).Trim() == "1")
                {
                    return true;
                }
            }
            catch (OperationCanceledException)
            {
                child.Kill();
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// 按引擎验证能力并幂等记录不含密码的连接信息
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> Provision(HttpContext ctx, HarborSdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        var app = identity.AppId;
        var cache = ctx.Request.Path.StartsWithSegments("/sdk/v1/cache");
        var db = cache ? null : await Input(ctx, Sdk.HarborSdkDatabaseProvisionRequest);
        var redis = cache ? await Input(ctx, Sdk.HarborSdkCacheProvisionRequest) : null;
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
            var value = new HarborSdkCacheProvisionResponse("redis", $"app:{app}:" + redis!.KeyPrefix, "127.0.0.1:6379");
            data = JsonSerializer.Serialize(value, Sdk.HarborSdkCacheProvisionResponse);
            result = Results.Json(value, Sdk.HarborSdkCacheProvisionResponse);
        }
        else
        {
            string connection;
            if (engine == "sqlite")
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
                connection = "Data Source=\"" + path.Replace("\"", "\"\"") + "\"";
            }
            else
            {
                var database = "harbor_" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(app + "/" + name)))[..32];
                if (!await Postgres(database, ct))
                {
                    return Error(ctx, 503, "middleware_postgres_unavailable");
                }
                connection = $"Host=127.0.0.1;Port=5432;Database={database}";
            }
            var value = new HarborSdkDatabaseProvisionResponse(engine!, name, connection);
            data = JsonSerializer.Serialize(value, Sdk.HarborSdkDatabaseProvisionResponse);
            result = Results.Json(value, Sdk.HarborSdkDatabaseProvisionResponse);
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
