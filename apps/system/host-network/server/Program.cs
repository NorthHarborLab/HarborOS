using System.Security.Cryptography;
using System.Text.Json;
using MistyBerry.AppSdk;

namespace MistyBerry.Network.Server;

/// <summary>
/// 在应用专属 Unix 域套接字或本地回环开发端口上托管宿主机网卡管理与 WireGuard 虚拟组网服务
/// </summary>
internal static class Program
{
    /// <summary>
    /// 当前系统软件包版本号
    /// </summary>
    private const string PackageVersion = "1.0.0";

    /// <summary>
    /// 初始化受保护私有数据目录, MistyBerry.Sqlite 私库迁移, 开机恢复服务与零反射 Minimal APIs
    /// </summary>
    /// <param name="args">进程命令行参数</param>
    /// <returns>进程宿主运行完成任务</returns>
    public static async Task Main(string[] args)
    {
        var builder = MistyBerryAppHost.CreateAppBuilder(args);
        builder.AddMistyBerryApp(NetworkJsonContext.Default);
        builder.Services.Configure<RouteHandlerOptions>(options =>
        {
            options.ThrowOnBadRequest = true;
        });

        builder.Services.AddSingleton(_ => new SemaphoreSlim(1, 1));
        builder.Services.AddSingleton(sp =>
        {
            var dataDir = EnsureSecureDataDirectory(sp.GetRequiredService<MistyBerryAppRuntime>());
            return new NetworkStore(dataDir);
        });
        builder.Services.AddSingleton(sp => new EnvelopeVault(sp.GetRequiredService<IMistyBerryKernelSdkClient>()));
        builder.Services.AddSingleton(sp => new KernelNetGatewayClient(sp.GetRequiredService<MistyBerryAppRuntime>()));
        builder.Services.AddSingleton(sp => new NetworkCoordinator(
            sp.GetRequiredService<SemaphoreSlim>(),
            sp.GetRequiredService<NetworkStore>(),
            sp.GetRequiredService<EnvelopeVault>(),
            sp.GetRequiredService<KernelNetGatewayClient>(),
            sp.GetRequiredService<IMistyBerryKernelSdkClient>()));
        builder.Services.AddHostedService<BootReconciler>();

        await using var app = builder.Build();
        var store = app.Services.GetRequiredService<NetworkStore>();
        await store.InitializeAsync().ConfigureAwait(false);

        var coordinator = app.Services.GetRequiredService<NetworkCoordinator>();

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
                await next(ctx).ConfigureAwait(false);
            }
            catch (Exception ex) when (!ctx.Response.HasStarted && !ctx.RequestAborted.IsCancellationRequested)
            {
                await WriteLocalizedErrorAsync(ctx, ex, app.Logger).ConfigureAwait(false);
            }
        });

        app.MapGet("/status", () => new ServiceStatusDto("ok", PackageVersion));

        app.MapGet("/overview", (HttpContext ctx, CancellationToken ct) =>
            coordinator.GetOverviewAsync(ctx.GetMistyBerryCaller(), IsEnglish(ctx), ct));

        app.MapPost("/nics/{name}/apply", (HttpContext ctx, string name, NicApplyInput input, CancellationToken ct) =>
            coordinator.ApplyNicAsync(name, input, ctx.GetMistyBerryCaller(), IsEnglish(ctx), ct));

        app.MapPost("/rollback/confirm", (HttpContext ctx, RollbackTokenInput? input, CancellationToken ct) =>
            coordinator.ConfirmRollbackAsync(input, ctx.GetMistyBerryCaller(), IsEnglish(ctx), ct));

        app.MapPost("/rollback/revert", (HttpContext ctx, RollbackTokenInput? input, CancellationToken ct) =>
            coordinator.RevertRollbackAsync(input, ctx.GetMistyBerryCaller(), IsEnglish(ctx), ct));

        app.MapPost("/wireguard/interfaces", (HttpContext ctx, WireGuardInterfaceInput input, CancellationToken ct) =>
            coordinator.CreateWireGuardInterfaceAsync(input, ctx.GetMistyBerryCaller(), IsEnglish(ctx), ct));

        app.MapPut("/wireguard/interfaces/{id}", (HttpContext ctx, string id, WireGuardInterfaceInput input, CancellationToken ct) =>
            coordinator.UpdateWireGuardInterfaceAsync(id, input, ctx.GetMistyBerryCaller(), IsEnglish(ctx), ct));

        app.MapPost("/wireguard/interfaces/{id}/toggle", (HttpContext ctx, string id, WireGuardToggleInput input, CancellationToken ct) =>
            coordinator.ToggleWireGuardInterfaceAsync(id, input, ctx.GetMistyBerryCaller(), IsEnglish(ctx), ct));

        app.MapDelete("/wireguard/interfaces/{id}", (HttpContext ctx, string id, int? version, CancellationToken ct) =>
            coordinator.DeleteWireGuardInterfaceAsync(id, version, ctx.GetMistyBerryCaller(), IsEnglish(ctx), ct));

        app.MapPost("/wireguard/import", (HttpContext ctx, WireGuardImportInput input, CancellationToken ct) =>
            coordinator.ImportWireGuardConfigAsync("new", input, ctx.GetMistyBerryCaller(), IsEnglish(ctx), ct));

        app.MapPost("/wireguard/interfaces/{id}/import", (HttpContext ctx, string id, WireGuardImportInput input, CancellationToken ct) =>
            coordinator.ImportWireGuardConfigAsync(id, input, ctx.GetMistyBerryCaller(), IsEnglish(ctx), ct));

        app.MapPost("/wireguard/interfaces/{id}/peers", (HttpContext ctx, string id, WireGuardPeerInput input, CancellationToken ct) =>
            coordinator.CreateWireGuardPeerAsync(id, input, ctx.GetMistyBerryCaller(), IsEnglish(ctx), ct));

        app.MapPut("/wireguard/interfaces/{id}/peers/{peerId}", (HttpContext ctx, string id, string peerId, WireGuardPeerInput input, CancellationToken ct) =>
            coordinator.UpdateWireGuardPeerAsync(id, peerId, input, ctx.GetMistyBerryCaller(), IsEnglish(ctx), ct));

        app.MapDelete("/wireguard/interfaces/{id}/peers/{peerId}", (HttpContext ctx, string id, string peerId, CancellationToken ct) =>
            coordinator.DeleteWireGuardPeerAsync(id, peerId, ctx.GetMistyBerryCaller(), IsEnglish(ctx), ct));

        app.MapGet("/wireguard/interfaces/{id}/peers/{peerId}/client-config", (HttpContext ctx, string id, string peerId, bool? fullTunnel, CancellationToken ct) =>
            coordinator.ExportClientConfigAsync(id, peerId, fullTunnel, ctx.GetMistyBerryCaller(), ct));

        app.MapPost("/diagnose", (HttpContext ctx, NetworkDiagnoseInput input, CancellationToken ct) =>
            coordinator.DiagnoseAsync(input, ctx.GetMistyBerryCaller(), IsEnglish(ctx), ct));

        await app.RunAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// 依据请求头 Accept-Language 判断调用方是否偏好英文响应
    /// </summary>
    /// <param name="ctx">当前 HTTP 请求上下文</param>
    /// <returns>以 en 开头时返回 true, 默认返回 false (zh-CN)</returns>
    private static bool IsEnglish(HttpContext ctx) =>
        ctx.Request.Headers.AcceptLanguage.ToString().StartsWith("en", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 核验并创建应用私有持久化数据目录, 拒绝根目录与符号链接并收敛为 0700 权限
    /// </summary>
    /// <param name="runtime">软件包运行时环境快照</param>
    /// <returns>通过安全校验的数据目录绝对路径</returns>
    private static string EnsureSecureDataDirectory(MistyBerryAppRuntime runtime)
    {
        if (runtime.IsKernelHosted &&
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvAppDataDir)))
        {
            throw new InvalidOperationException($"托管模式下缺少必需环境变量 {MistyBerryAppHost.EnvAppDataDir}");
        }

        var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(runtime.DataDir));
        if (directory == "/" || new DirectoryInfo(directory).LinkTarget is not null)
        {
            throw new InvalidOperationException("应用私有数据目录路径无效或指向符号链接");
        }

        if (OperatingSystem.IsLinux())
        {
            const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            Directory.CreateDirectory(directory, mode);
            File.SetUnixFileMode(directory, mode);
        }
        else
        {
            Directory.CreateDirectory(directory);
        }

        return directory;
    }

    /// <summary>
    /// 将业务异常与系统能力异常统一转换为双语本地化 { code, message } JSON 响应
    /// </summary>
    /// <param name="ctx">当前 HTTP 请求上下文</param>
    /// <param name="ex">捕获的异常实例</param>
    /// <param name="logger">应用日志记录器</param>
    /// <returns>异步响应写出任务</returns>
    private static Task WriteLocalizedErrorAsync(HttpContext ctx, Exception ex, ILogger logger)
    {
        var english = IsEnglish(ctx);
        var error = ex switch
        {
            NetworkError ne => ne,
            UnauthorizedAccessException => new NetworkError(
                StatusCodes.Status401Unauthorized,
                "caller_required",
                "缺少有效的 MistyBerry 调用方身份认证上下文",
                "Valid MistyBerry caller identity context is required"),
            MistyBerrySdkException sdkEx => new NetworkError(
                sdkEx.StatusCode is >= 400 and <= 599 ? sdkEx.StatusCode : StatusCodes.Status502BadGateway,
                string.IsNullOrWhiteSpace(sdkEx.ErrorCode) ? "sdk_error" : sdkEx.ErrorCode,
                string.IsNullOrWhiteSpace(sdkEx.Message) ? "调用 MistyBerry 内核系统能力失败" : sdkEx.Message,
                string.IsNullOrWhiteSpace(sdkEx.Message) ? "MistyBerry kernel SDK call failed" : sdkEx.Message),
            BadHttpRequestException or ArgumentException or JsonException or FormatException => new NetworkError(
                StatusCodes.Status400BadRequest,
                "invalid_request",
                "请求参数格式无效, 请检查输入内容",
                "Invalid request payload; check your input fields"),
            CryptographicException => new NetworkError(
                StatusCodes.Status500InternalServerError,
                "vault_crypto_failed",
                "密钥信封加解密失败",
                "Key envelope encryption or decryption failed"),
            HttpRequestException => new NetworkError(
                StatusCodes.Status502BadGateway,
                "sdk_unavailable",
                "无法连接 MistyBerry 内核网络能力网关",
                "MistyBerry kernel network gateway is unavailable"),
            OperationCanceledException => new NetworkError(
                StatusCodes.Status504GatewayTimeout,
                "request_timeout",
                "网络操作执行超时",
                "Network operation timed out"),
            _ => new NetworkError(
                StatusCodes.Status500InternalServerError,
                "network_operation_failed",
                "网卡管理服务执行异常",
                "Network management operation failed"),
        };

        if (error.Status >= 500)
        {
            logger.LogError(ex, "Host network request failed ({Code}, Trace={TraceId})", error.Code, ctx.TraceIdentifier);
        }

        ctx.Response.StatusCode = error.Status;
        return ctx.Response.WriteAsJsonAsync(
            new MistyBerrySdkErrorResponse(error.Code, error.Localize(english)),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse);
    }
}
