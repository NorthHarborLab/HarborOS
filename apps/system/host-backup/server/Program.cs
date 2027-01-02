using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using MistyBerry.AppSdk;

[assembly: InternalsVisibleTo("MistyBerry.Backup.Server.Tests")]

namespace MistyBerry.Backup.Server;

/// <summary>
/// 恢复演练请求参数
/// </summary>
/// <param name="Id">可选备份标识</param>
/// <param name="Password">备份口令</param>
/// <param name="Passphrase">兼容口令</param>
internal sealed record RestoreDrillInput(
    string? Id = null,
    string? Password = null,
    string? Passphrase = null);

/// <summary>
/// 恢复演练接口的编译期序列化契约
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(RestoreDrillInput))]
[JsonSerializable(typeof(RestoreDrillResult))]
[JsonSerializable(typeof(RestoreDbCheck))]
[JsonSerializable(typeof(RestoreDbCheck[]))]
internal sealed partial class RestoreJson : JsonSerializerContext;

/// <summary>
/// 通过应用专属套接字提供加密备份服务
/// </summary>
internal static class Program
{
    /// <summary>
    /// 宿主机 TPM 资源管理设备
    /// </summary>
    private const string TpmDevice = "/dev/tpmrm0";

    /// <summary>
    /// 获取已通过网关认证的账号名
    /// </summary>
    /// <param name="ctx">当前请求</param>
    /// <returns>登录账号</returns>
    private static string Actor(HttpContext ctx) => ctx.GetMistyBerryCaller().Username;

    /// <summary>
    /// 依据请求语言选择响应文案
    /// </summary>
    /// <param name="ctx">当前请求</param>
    /// <returns>是否使用英文</returns>
    private static bool English(HttpContext ctx) =>
        ctx.Request.Headers.AcceptLanguage.ToString().StartsWith("en", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 探测本机 TPM 并尽力加载可用密钥引用
    /// </summary>
    /// <param name="sdk">内核能力客户端抽象</param>
    /// <param name="ct">取消信号</param>
    /// <returns>本地目标及加密能力</returns>
    internal static async Task<Targets> TargetsAsync(IMistyBerryKernelSdkClient sdk, CancellationToken ct)
    {
        SecretOption[] options = [];
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            var secrets = await sdk.ListSecretsAsync(timeout.Token);
            options = secrets.Items.Select(s => new SecretOption(s.SecretKey, s.Name, [],
                DateTimeOffset.FromUnixTimeMilliseconds(s.UpdatedAtMs))).ToArray();
        }
        catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or OperationCanceledException or IOException or JsonException)
        {
            // 密钥库不可用时仍可使用本机密钥
        }

        var available = File.Exists(TpmDevice);
        return new Targets([], [], [], options, available, available ? TpmDevice : "");
    }

    /// <summary>
    /// 核验并初始化应用私有数据目录, 拒绝根目录与符号链接并收敛为宿主用户专属权限
    /// </summary>
    /// <param name="runtime">应用运行时环境快照</param>
    /// <returns>通过安全检查并设置 0700 权限的数据目录绝对路径</returns>
    private static string EnsureDataDirectory(MistyBerryAppRuntime runtime)
    {
        if (runtime.IsKernelHosted &&
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvAppDataDir)))
        {
            throw new InvalidOperationException();
        }

        var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(runtime.DataDir));
        if (!OperatingSystem.IsLinux() || directory == "/" || new DirectoryInfo(directory).LinkTarget != null)
        {
            throw new InvalidOperationException();
        }

        var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        Directory.CreateDirectory(directory, mode);
        File.SetUnixFileMode(directory, mode);
        return directory;
    }

    /// <summary>
    /// 转换已知异常并隐藏底层路径和密钥信息
    /// </summary>
    /// <param name="ctx">当前请求</param>
    /// <param name="ex">操作异常</param>
    /// <returns>错误响应写入任务</returns>
    internal static Task ErrorAsync(HttpContext ctx, Exception ex)
    {
        var (status, code, zh, en) = ex switch
        {
            UnauthorizedAccessException => (403, "access_denied", "无权访问", "Access denied"),
            KeyNotFoundException or FileNotFoundException or DirectoryNotFoundException =>
                (404, "not_found", "未找到指定对象", "Requested item was not found"),
            BadHttpRequestException { StatusCode: 409 } =>
                (409, "plan_conflict", "方案已更新, 请刷新后重试", "Plan changed. Refresh and retry"),
            BadHttpRequestException { StatusCode: 422 } =>
                (422, "unsupported_database", "仅支持已登记的本地 SQLite 数据库", "Only registered local SQLite databases are supported"),
            BadHttpRequestException { StatusCode: 507 } =>
                (507, "insufficient_space", "可用空间不足", "Insufficient free space"),
            InvalidDataException => (400, "no_sources", "没有可读取的备份源", "No readable backup sources"),
            BadHttpRequestException { StatusCode: 413 } =>
                (413, "backup_too_large", "备份源超过大小上限", "Backup sources exceed the size limit"),
            BadHttpRequestException or ArgumentException or JsonException or TimeZoneNotFoundException or InvalidTimeZoneException =>
                (400, "invalid_request", "请检查备份参数", "Invalid backup settings"),
            MistyBerrySdkException or HttpRequestException or OperationCanceledException =>
                (502, "sdk_unavailable", "系统能力调用失败", "OS capability unavailable"),
            _ => (500, "backup_failed", "备份操作失败", "Backup operation failed")
        };
        ctx.Response.StatusCode = status;
        return ctx.Response.WriteAsJsonAsync(new MistyBerrySdkErrorResponse(code, English(ctx) ? en : zh),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse);
    }

    /// <summary>
    /// 初始化私有数据和源生成契约并注册最小接口
    /// </summary>
    /// <param name="args">启动参数</param>
    public static void Main(string[] args)
    {
        var builder = MistyBerryAppHost.CreateAppBuilder(args);
        builder.AddMistyBerryApp(BackupJson.Default, RestoreJson.Default);
        builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        builder.Services.AddSingleton(_ => new SemaphoreSlim(1, 1));
        builder.Services.AddSingleton(sp =>
        {
            var directory = EnsureDataDirectory(sp.GetRequiredService<MistyBerryAppRuntime>());
            return new BackupStore(directory);
        });
        builder.Services.AddSingleton(sp =>
        {
            var directory = EnsureDataDirectory(sp.GetRequiredService<MistyBerryAppRuntime>());
            return new Sources(directory);
        });
        builder.Services.AddSingleton(sp =>
        {
            if (!OperatingSystem.IsLinux())
            {
                throw new InvalidOperationException();
            }

            var directory = EnsureDataDirectory(sp.GetRequiredService<MistyBerryAppRuntime>());
            var archivesInstance = new Archives(
                directory,
                sp.GetRequiredService<Sources>(),
                sp.GetRequiredService<BackupStore>(),
                sp.GetRequiredService<IMistyBerryKernelSdkClient>());
            var mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            if (Directory.CreateDirectory(archivesInstance.Root, mode).LinkTarget != null)
            {
                throw new UnauthorizedAccessException();
            }

            File.SetUnixFileMode(archivesInstance.Root, mode);
            return archivesInstance;
        });
        builder.Services.AddSingleton(sp => new Plans(
            sp.GetRequiredService<BackupStore>(),
            sp.GetRequiredService<Archives>(),
            sp.GetRequiredService<IMistyBerryKernelSdkClient>(),
            sp.GetRequiredService<SemaphoreSlim>(),
            sp.GetRequiredService<ILogger<Plans>>()));
        builder.Services.AddHostedService(sp => sp.GetRequiredService<Plans>());

        var app = builder.Build();
        var gate = app.Services.GetRequiredService<SemaphoreSlim>();
        var store = app.Services.GetRequiredService<BackupStore>();
        var sources = app.Services.GetRequiredService<Sources>();
        var archives = app.Services.GetRequiredService<Archives>();
        var plans = app.Services.GetRequiredService<Plans>();

        app.UseMistyBerryGateway(new MistyBerryGatewayOptions
        {
            RequireCallerByDefault = false,
            EnableWebSockets = false,
        });
        app.Use(async (ctx, next) =>
        {
            try
            {
                _ = ctx.GetMistyBerryCaller();
                if (HttpMethods.IsGet(ctx.Request.Method))
                {
                    await next(ctx);
                    return;
                }

                await gate.WaitAsync(ctx.RequestAborted);
                try
                {
                    await next(ctx);
                }
                finally
                {
                    gate.Release();
                }
            }
            catch (Exception ex) when (!ctx.Response.HasStarted && !ctx.RequestAborted.IsCancellationRequested)
            {
                await ErrorAsync(ctx, ex);
            }
        });
        app.MapGet("/status", () => new RuntimeStatus("ok", "2.4.0"));
        app.MapGet("/backups", () =>
        {
            var items = store.Items();
            var all = store.Plans();
            return new BackupList(true, archives.Root, sources.Databases().Keys.ToArray(), items.Sum(i => i.SizeBytes),
                items, items.Length, File.Exists(TpmDevice), (int)Math.Min(Archives.MaxSourceBytes, int.MaxValue), all.Length, all.Count(p => p.Enabled));
        });
        app.MapPost("/backups", (HttpContext ctx, BackupInput? input, CancellationToken ct) =>
            archives.CreateAsync(input ?? new BackupInput(), Actor(ctx), ct));
        app.MapPost("/backups/{id}/verify", (HttpContext ctx, string id, VerifyInput? input) =>
            archives.Verify(id, input?.Password ?? input?.Passphrase, English(ctx)));
        app.MapPost("/backups/{id}/verify-restore", (HttpContext ctx, string id, VerifyInput? input) =>
            Results.Json(archives.VerifyRestore(id, input?.Password ?? input?.Passphrase, English(ctx)),
                RestoreJson.Default.RestoreDrillResult));
        app.MapPost("/verify-restore", (HttpContext ctx, RestoreDrillInput input) =>
        {
            if (string.IsNullOrWhiteSpace(input.Id))
            {
                throw new ArgumentException();
            }

            return Results.Json(archives.VerifyRestore(input.Id, input.Password ?? input.Passphrase, English(ctx)),
                RestoreJson.Default.RestoreDrillResult);
        });
        app.MapGet("/backups/{id}/download", (string id) =>
        {
            var item = store.Item(id);
            return TypedResults.Stream(File.OpenRead(archives.ArchivePath(item)), "application/octet-stream", item.FileName);
        });
        app.MapDelete("/backups/{id}", (string id) => archives.Delete(id));
        app.MapGet("/browse", (string? path) => sources.Browse(path));
        app.MapGet("/targets", (IMistyBerryKernelSdkClient sdkClient, CancellationToken ct) => TargetsAsync(sdkClient, ct));
        app.MapGet("/plans", () => store.Plans());
        app.MapPost("/plans", (HttpContext ctx, Plan input) => plans.Save(null, input, Actor(ctx)));
        app.MapPut("/plans/{id}", (HttpContext ctx, string id, Plan input) => plans.Save(id, input, Actor(ctx)));
        app.MapDelete("/plans/{id}", (string id) => store.Delete(id, true));
        app.MapPost("/plans/{id}/run", (HttpContext ctx, string id, CancellationToken ct) =>
            plans.RunAsync(store.GetPlan(id), Actor(ctx), false, ct));
        app.Run();
    }
}
