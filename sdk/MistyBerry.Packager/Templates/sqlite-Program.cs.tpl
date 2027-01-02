using System.Text.Json.Serialization;
using MistyBerry.AppSdk;
using MistyBerry.Sqlite;

namespace MistyBerry.Sample;

/// <summary>
/// 描述携带私有 SQLite 迁移计数的示例后端状态响应
/// </summary>
/// <param name="AppId">应用标识</param>
/// <param name="Version">应用版本</param>
/// <param name="Caller">当前已认证调用方用户名</param>
/// <param name="RecordedVisits">私有 SQLite 库记录的累计访问次数</param>
internal sealed record SampleSqliteStatusDto(
    string AppId,
    string Version,
    string Caller,
    long RecordedVisits);

/// <summary>
/// 为集成 MistyBerry.Sqlite 的示例应用提供零反射 JSON 源生成上下文
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SampleSqliteStatusDto))]
internal sealed partial class SampleJsonContext : JsonSerializerContext
{
}

/// <summary>
/// 集成 MistyBerry.Sqlite 写门控与嵌入式迁移的零反射 Native AOT 后端入口
/// </summary>
internal static class Program
{
    /// <summary>
    /// 初始化私有 SQLite 嵌入式迁移并启动 MistyBerry 网关服务
    /// </summary>
    /// <param name="args">命令行参数</param>
    /// <returns>异步宿主运行任务</returns>
    public static async Task Main(string[] args)
    {
        var builder = MistyBerryAppHost.CreateAppBuilder(args);
        builder.AddMistyBerryApp(SampleJsonContext.Default);

        var app = builder.Build();
        var runtime = app.Services.GetRequiredService<MistyBerryAppRuntime>();
        await using (var database = new SqliteDatabase(Path.Combine(runtime.DataDir, "__APP_ID__.db")))
        {
            var migrations = SqliteEmbeddedMigrations.LoadFromAssembly(
                typeof(Program).Assembly,
                "MistyBerry.Sample.Migrations.");
            await database.ApplyMigrationsAsync(migrations);

            app.UseMistyBerryGateway();

            app.MapGet("/status", (RequestDelegate)(async context =>
            {
                var caller = context.GetMistyBerryCaller();
                var sdk = context.RequestServices.GetRequiredService<IMistyBerryKernelSdkClient>();
                var ct = context.RequestAborted;
                await database.ExecuteWriteAsync(
                    "INSERT INTO app_visit_log (username, visited_at_ms) VALUES ($user, $now);",
                    parameters =>
                    {
                        parameters.AddWithValue("$user", caller.Username);
                        parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                    },
                    ct);

                var totalVisits = await database.QueryScalarInt64Async(
                    "SELECT COUNT(*) FROM app_visit_log;",
                    cancellationToken: ct);
                var sdkContext = await sdk.GetContextAsync(ct);
                var payload = new SampleSqliteStatusDto(
                    sdkContext.AppId,
                    sdkContext.Version,
                    caller.Username,
                    totalVisits);
                await Results.Json(payload, SampleJsonContext.Default.SampleSqliteStatusDto).ExecuteAsync(context);
            }));

            await app.RunAsync();
        }
    }
}
