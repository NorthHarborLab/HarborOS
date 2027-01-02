using System.IO.Compression;
using MistyBerry.Kernel.SystemTools;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using MistyBerry.Kernel.Core;
using MistyBerry.Crypto;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Gateway;
using MistyBerry.Kernel.Packages;
using MistyBerry.Sqlite;

namespace MistyBerry.Kernel;

/// <summary>
/// 组装并配置 MistyBerry.Kernel Native AOT 微内核实例, 数据库初始化与三源物理隔离网关管道
/// </summary>
public static class KernelApplication
{
    /// <summary>
    /// 微内核当前构建版本号常量
    /// </summary>
    public const string KernelVersion = "0.1.0";

    /// <summary>
    /// 开发预览引导票据固定用途标识
    /// </summary>
    public const string DevPreviewTicketPurpose = "mistyberry.dev-preview.bootstrap";

    /// <summary>
    /// 开发预览会话 HttpOnly Cookie 名称
    /// </summary>
    public const string DevPreviewCookieName = "__mistyberry_preview";

    /// <summary>
    /// 构建并完成核心 SQLite 数据库迁移的 MistyBerry.Kernel WebApplication 实例
    /// </summary>
    /// <param name="args">命令行参数</param>
    /// <param name="configureOptions">可选代码级配置覆写委托 (供集成测试或内嵌宿主使用)</param>
    /// <param name="bindKestrelPorts">是否由 Kestrel 直接绑定三源物理 TCP 监听端口</param>
    /// <param name="configureBuilder">可选宿主构建器扩展委托 (如集成测试挂载 TestServer)</param>
    /// <returns>已初始化就绪的 WebApplication 实例</returns>
    public static async Task<WebApplication> BuildInitializedAsync(
        string[] args,
        Action<KernelOptions>? configureOptions = null,
        bool bindKestrelPorts = true,
        Action<WebApplicationBuilder>? configureBuilder = null)
    {
        var builder = WebApplication.CreateSlimBuilder(args);
        var options = BindKernelOptions(builder.Configuration);
        configureOptions?.Invoke(options);
        configureBuilder?.Invoke(builder);

        Directory.CreateDirectory(options.SystemDatabaseDirectory);
        Directory.CreateDirectory(options.PublicPackagesDirectory);
        Directory.CreateDirectory(options.PrivateAppsDirectory);
        Directory.CreateDirectory(options.WorkspaceDirectory);
        Directory.CreateDirectory(options.BackupsDirectory);
        Directory.CreateDirectory(options.AppDataRootDirectory);
        Directory.CreateDirectory(options.PackagesCatalogDirectory);
        Directory.CreateDirectory(options.RuntimeSocketsDirectory);

        if (bindKestrelPorts)
        {
            var bindIp = IPAddress.Parse(options.BindAddress);
            builder.WebHost.ConfigureKestrel(kestrel =>
            {
                kestrel.Listen(bindIp, options.ShellPort);
                kestrel.Listen(bindIp, options.PackagePort);
                kestrel.Listen(bindIp, options.DevPreviewPort);
            });
        }

        builder.Services.ConfigureHttpJsonOptions(json =>
        {
            json.SerializerOptions.TypeInfoResolverChain.Insert(0, KernelJsonContext.Default);
        });

        var authTokenFile = ResolveHostAgentAuthTokenFile(builder.Configuration);
        IMistyBerryHostBridge hostBridge = UnixSocketHostClient.CreateFromTokenFile(options.HostAgentSocketPath, authTokenFile);
        MistyBerry.Kernel.SystemTools.AiCliRpcClient.DefaultHostAgentAuthToken = (hostBridge as UnixSocketHostClient)?.AuthToken;
        var keys = new MasterKeyProvider(options.SystemDatabaseDirectory, hostBridge);
        var ticketStore = new OneTimeTicketStore(keys.Tickets);

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(keys);
        builder.Services.TryAddSingleton<ITidalExecutionGate>(_ => KernelSdkSocketHost.CreateBatchGate());
        builder.Services.AddSingleton(_ => new SqliteDatabase(Path.Combine(options.SystemDatabaseDirectory, "os_core.db")));
        foreach (var name in new[] { "Secrets", "Ops", "Ai" })
        {
            builder.Services.AddKeyedSingleton<SqliteDatabase>(name, (_, _) =>
                new SqliteDatabase(Path.Combine(options.SystemDatabaseDirectory, $"os_{name.ToLowerInvariant()}.db")));
        }

        builder.Services.TryAddSingleton(_ => new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false
        }) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 4 * 1024 * 1024 });
        builder.Services.AddSingleton(_ => new RollingAuditStore(options.SystemDatabaseDirectory));
        builder.Services.AddSingleton(sp => new SecretVaultService(sp.GetRequiredKeyedService<SqliteDatabase>("Secrets"), keys.Vault));
        builder.Services.AddSingleton(sp => new CronSchedulerService(sp.GetRequiredService<SqliteDatabase>(),
            sp.GetRequiredKeyedService<SqliteDatabase>("Ops"), sp.GetRequiredService<HttpClient>(),
            sp.GetRequiredService<RollingAuditStore>(), sp.GetRequiredService<ILogger<CronSchedulerService>>(),
            sp.GetRequiredService<AppProcessSupervisor>(), sp.GetRequiredService<TelegramNotificationService>()));
        builder.Services.AddHostedService(sp => sp.GetRequiredService<CronSchedulerService>());
        builder.Services.AddSingleton<HostResourceMonitor>();
        builder.Services.AddSingleton(sp => new HostMonitorHistoryRing(
            sp.GetRequiredService<ILogger<HostMonitorHistoryRing>>()));
        builder.Services.AddHostedService(sp => sp.GetRequiredService<HostMonitorHistoryRing>());
        builder.Services.AddSingleton(sp => new DesktopRealtimeHub(
            sp.GetRequiredService<IMistyBerryHostBridge>(),
            sp.GetRequiredService<HostResourceMonitor>(),
            sp.GetRequiredService<ILogger<DesktopRealtimeHub>>()));
        builder.Services.AddSingleton<FileOperations>();
        builder.Services.AddSingleton(ticketStore);
        builder.Services.TryAddSingleton(hostBridge);
        builder.Services.AddSingleton<LocalPublisherKeyStore>();
        builder.Services.AddSingleton<AppProcessSupervisor>();

        builder.Services.AddSingleton<FileGrantStore>();
        builder.Services.AddSingleton<TelegramNotificationService>();
        builder.Services.AddSingleton<AiCliService>();
        var decisionDirectory = Path.Combine(Path.GetFullPath(options.DataDirectory), "decision-models");
        if (Directory.Exists(decisionDirectory))
        {
            builder.Services.AddSingleton<CpuDecisionWorkers>();
            foreach (var version in new[] { "1", "2" })
            {
                builder.Services.AddSingleton<IAiCandidateAdapter>(sp => new CpuDecisionAdapter(decisionDirectory, version,
                    sp.GetRequiredService<CpuDecisionWorkers>(), sp.GetRequiredService<ITidalExecutionGate>()));
            }
        }
        builder.Services.AddSingleton<KernelSdkSocketHost>();
        builder.Services.AddSingleton(sp => sp.GetRequiredService<KernelSdkSocketHost>().EventBus);
        builder.Services.AddHostedService(sp => sp.GetRequiredService<KernelSdkSocketHost>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<AppProcessSupervisor>());
        builder.Services.AddSingleton(sp => new SystemHealthEventMonitor(
            sp.GetRequiredService<ITidalExecutionGate>(),
            sp.GetRequiredService<SqliteDatabase>(),
            sp.GetRequiredKeyedService<SqliteDatabase>("Ops"),
            sp.GetRequiredKeyedService<SqliteDatabase>("Ai"),
            sp.GetRequiredService<KernelEventBus>(),
            sp.GetRequiredService<ILogger<SystemHealthEventMonitor>>()));
        builder.Services.AddHostedService(sp => sp.GetRequiredService<SystemHealthEventMonitor>());
        builder.Services.AddSingleton<MbpkgPackageInstaller>();
        if (bindKestrelPorts)
        {
            builder.Services.AddHostedService<CatalogWarmup>();
        }

        builder.Services.AddSingleton<SystemPackageSeeder>();

        var app = builder.Build();
        try
        {
            var coreDb = app.Services.GetRequiredService<SqliteDatabase>();
            foreach (var name in new[] { "Core", "Secrets", "Ops", "Ai" })
            {
                var database = name == "Core" ? coreDb : app.Services.GetRequiredKeyedService<SqliteDatabase>(name);
                var migrations = SqliteEmbeddedMigrations.LoadFromAssembly(
                    typeof(KernelApplication).Assembly, $"MistyBerry.Kernel.Migrations.{name}.");
                await database.ApplyMigrationsAsync(migrations);
                app.Lifetime.ApplicationStopped.Register(database.Dispose);
            }

            var ops = app.Services.GetRequiredKeyedService<SqliteDatabase>("Ops");
            await ops.ExecuteWriteAsync("""
                CREATE TABLE IF NOT EXISTS inbox_receipts(
                    message_id INTEGER REFERENCES inbox_messages(id) ON DELETE CASCADE,
                    account_id INTEGER NOT NULL, PRIMARY KEY(message_id,account_id))
                """);
            await ops.ExecuteWriteAsync("""
                INSERT OR IGNORE INTO storage_buckets(id,name,provider,endpoint,bucket_name,region,access_key_id,prefix,enabled,created_at_ms,updated_at_ms)
                SELECT $id,'本地对象存储','local','local://~/.mistyberry/oss','local-oss','local','local','',1,$now,$now
                WHERE NOT EXISTS(SELECT 1 FROM storage_buckets WHERE provider='local' AND bucket_name='local-oss')
                """, p =>
            {
                p.AddWithValue("$id", SnowflakeId.NewId());
                p.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            });
            await ops.ExecuteInWriteTransactionAsync(async (tx, ct) =>
            {
                if (await tx.QueryScalarInt64Async("SELECT count(*) FROM notification_channels", cancellationToken: ct) == 0)
                {
                    foreach (var (code, kind, name) in new[] { ("email", "smtp", "SMTP 邮件通知"), ("telegram", "telegram", "Telegram 机器人"), ("webhook", "webhook", "Webhook 回调") })
                    {
                        await tx.ExecuteAsync("""
                            INSERT INTO notification_channels(id,code,name,kind,endpoint_or_target,settings_json,enabled,created_at_ms,updated_at_ms)
                            VALUES($id,$code,$name,$kind,'','{}',0,$now,$now)
                            """, p =>
                        {
                            p.AddWithValue("$id", SnowflakeId.NewId());
                            p.AddWithValue("$code", code);
                            p.AddWithValue("$name", name);
                            p.AddWithValue("$kind", kind);
                            p.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                        }, ct);
                    }
                }
            });
            var audit = app.Services.GetRequiredService<RollingAuditStore>();
            app.Lifetime.ApplicationStopped.Register(audit.Dispose);
            var realtimeHub = app.Services.GetRequiredService<DesktopRealtimeHub>();
            app.Lifetime.ApplicationStopped.Register(realtimeHub.Dispose);
            var monitorHistory = app.Services.GetRequiredService<HostMonitorHistoryRing>();
            app.Lifetime.ApplicationStopped.Register(monitorHistory.Dispose);
            app.Services.GetRequiredService<AppProcessSupervisor>().RealtimeHub = realtimeHub;
            app.Services.GetRequiredService<CronSchedulerService>().RealtimeHub = realtimeHub;
            app.Services.GetRequiredService<AiCliService>().RealtimeHub = realtimeHub;
            app.Services.GetRequiredService<KernelSdkSocketHost>().RealtimeHub = realtimeHub;
            await app.Services.GetRequiredService<LocalPublisherKeyStore>().EnsureSeededAsync(coreDb);
            await SystemPackageSeeder.EnsureSchemaAsync(coreDb);
            await app.Services.GetRequiredService<SystemPackageSeeder>().SeedAsync();
            await app.Services.GetRequiredService<CronSchedulerService>().SeedAsync();
            options.AutoSyncLinuxUsersOnStartup ??= bindKestrelPorts;
            var resolvedBridge = app.Services.GetRequiredService<IMistyBerryHostBridge>();
            if (options.AutoSyncLinuxUsersOnStartup == true && resolvedBridge.IsSocketPresent)
            {
                await LinuxAccountSynchronizer.SyncAllAsync(
                    coreDb,
                    resolvedBridge,
                    app.Configuration["MistyBerry:BootstrapSuperAdminUser"],
                    CancellationToken.None);
            }

            ConfigurePipeline(app, options, coreDb, ticketStore, keys);
            CoreApi.Map(app, coreDb, keys, options, resolvedBridge);
            CoreApi.MapGovernance(app, coreDb, keys, options, resolvedBridge);
            CoreApi.MapForgeGovernance(app, coreDb, keys, options, resolvedBridge);
            CoreApi.MapCompanionAndDelegations(app, coreDb, keys, options, resolvedBridge);
            CoreApi.MapSystemEvents(app, coreDb, keys, options, resolvedBridge);
            app.MapFallback("/{**path}", context => ServeShell(context, options.WebRootDirectory));
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// 从 IConfiguration 显式零反射读取微内核配置项
    /// </summary>
    /// <param name="configuration">应用配置根</param>
    /// <returns>填充后的配置实例</returns>
    private static KernelOptions BindKernelOptions(IConfiguration configuration)
    {
        var options = new KernelOptions();
        var bindAddress = configuration["MistyBerry:BindAddress"];
        if (!string.IsNullOrWhiteSpace(bindAddress))
        {
            options.BindAddress = bindAddress;
        }

        if (int.TryParse(configuration["MistyBerry:ShellPort"], out var shellPort) && shellPort > 0)
        {
            options.ShellPort = shellPort;
        }

        if (int.TryParse(configuration["MistyBerry:PackagePort"], out var packagePort) && packagePort > 0)
        {
            options.PackagePort = packagePort;
        }

        if (int.TryParse(configuration["MistyBerry:DevPreviewPort"], out var previewPort) && previewPort > 0)
        {
            options.DevPreviewPort = previewPort;
        }

        var dataDir = configuration["MistyBerry:DataDirectory"];
        if (!string.IsNullOrWhiteSpace(dataDir))
        {
            options.DataDirectory = dataDir;
        }

        var socketPath = configuration["MistyBerry:HostAgentSocketPath"];
        if (!string.IsNullOrWhiteSpace(socketPath))
        {
            options.HostAgentSocketPath = socketPath;
        }

        options.WebRootDirectory = configuration["MistyBerry:WebRootDirectory"] ?? options.WebRootDirectory;
        options.SystemPackagesDirectory = configuration["MistyBerry:SystemPackagesDirectory"] ?? options.SystemPackagesDirectory;
        options.PublicPackageOrigin = configuration["MistyBerry:PublicPackageOrigin"];
        options.PublicDevPreviewOrigin = configuration["MistyBerry:PublicDevPreviewOrigin"];
        options.ExternalShareOrigin = configuration["MistyBerry:ExternalShareOrigin"];
        return options;
    }

    /// <summary>
    /// 配置三源物理隔离中间件与主管理源 Minimal APIs
    /// </summary>
    /// <param name="app">目标 WebApplication</param>
    /// <param name="options">微内核配置</param>
    /// <param name="coreDb">核心 SQLite 数据库</param>
    /// <param name="ticketStore">单次加密票据存储</param>
    /// <param name="keys">主密钥派生提供器</param>
    private static void ConfigurePipeline(
        WebApplication app,
        KernelOptions options,
        SqliteDatabase coreDb,
        OneTimeTicketStore ticketStore,
        MasterKeyProvider keys)
    {
        app.UseWebSockets(new WebSocketOptions
        {
            KeepAliveInterval = TimeSpan.FromSeconds(25),
        });

        app.Use(async (context, next) =>
        {
            if (string.IsNullOrWhiteSpace(context.Request.Host.Host))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            if (ExternalTransfers.MatchesHost(context, options))
            {
                await ExternalTransfers.HandleAsync(context, options);
                return;
            }
            var role = ThreeOriginResolver.ResolveRole(context, options);
            if (role == OriginRole.Rejected)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            if (role == OriginRole.Package)
            {
                await HandlePackageOriginAsync(context, options).ConfigureAwait(false);
                return;
            }

            if (role == OriginRole.DevPreview)
            {
                await HandleDevPreviewOriginAsync(context, options, ticketStore, keys).ConfigureAwait(false);
                return;
            }

            var path = context.Request.Path.Value ?? string.Empty;
            if (path.StartsWith("/packages/", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(path, "/packages", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/system-packages/", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(path, "/system-packages", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/_mistyberry/preview", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            if (!IsAllowedShellOriginRequest(context, options))
            {
                await KernelLocalizer.Error(context, StatusCodes.Status403Forbidden, "csrf_origin_forbidden")
                    .ExecuteAsync(context)
                    .ConfigureAwait(false);
                return;
            }

            await next(context).ConfigureAwait(false);
        });

        app.MapGet("/health/live", () =>
            Results.Json(
                new HealthResponse("ok", KernelVersion, CoreDatabaseReady: true, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),
                KernelJsonContext.Default.HealthResponse));

        app.MapGet("/health/ready", async (CancellationToken ct) =>
        {
            var migrationCount = await coreDb.QueryScalarInt64Async(
                "SELECT COUNT(*) FROM _schema_migrations;",
                cancellationToken: ct).ConfigureAwait(false);
            var ready = migrationCount > 0;
            var status = ready ? "ok" : "degraded";
            var response = new HealthResponse(
                status,
                KernelVersion,
                CoreDatabaseReady: ready,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            return Results.Json(
                response,
                KernelJsonContext.Default.HealthResponse,
                statusCode: ready ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
        });

        app.MapGet("/desktop-config.json", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var config = ThreeOriginResolver.BuildDesktopConfig(context, options, KernelVersion);
            return Results.Json(config, KernelJsonContext.Default.DesktopConfigResponse);
        });
    }

    /// <summary>
    /// 处理 :82 软件包跨源沙箱请求: 强制剥离凭据并仅从公开前端目录只读返回静态资产
    /// </summary>
    /// <param name="context">HTTP 上下文</param>
    /// <param name="options">微内核配置</param>
    /// <returns>请求处理任务</returns>
    private static async Task HandlePackageOriginAsync(HttpContext context, KernelOptions options)
    {
        context.Request.Headers.Remove("Cookie");
        context.Request.Headers.Remove("Authorization");
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.Remove("Set-Cookie");
            return Task.CompletedTask;
        });

        var isGet = HttpMethods.IsGet(context.Request.Method);
        var isHead = HttpMethods.IsHead(context.Request.Method);
        if (!isGet && !isHead)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var rawPath = context.Request.Path.Value ?? string.Empty;
        const string packagePrefix = "/packages/";
        const string systemPrefix = "/system-packages/";
        string prefix;
        string rootDir;
        if (rawPath.StartsWith(packagePrefix, StringComparison.Ordinal))
        {
            prefix = packagePrefix;
            rootDir = options.PublicPackagesDirectory;
        }
        else if (rawPath.StartsWith(systemPrefix, StringComparison.Ordinal))
        {
            prefix = systemPrefix;
            rootDir = options.SystemPackagesDirectory;
        }
        else
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var remaining = rawPath[prefix.Length..];
        var parts = remaining.Split('/', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 ||
            parts[0].Contains("..", StringComparison.Ordinal) ||
            parts[1].Contains("..", StringComparison.Ordinal) ||
            parts[2].Contains('\\', StringComparison.Ordinal) ||
            (prefix == systemPrefix && parts[2].EndsWith(".mbpkg", StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var publicRoot = Path.GetFullPath(rootDir);
        var rootWithSep = publicRoot.EndsWith(Path.DirectorySeparatorChar)
            ? publicRoot
            : publicRoot + Path.DirectorySeparatorChar;
        var targetFile = Path.GetFullPath(Path.Combine(publicRoot, parts[0], parts[1], parts[2]));
        if (!targetFile.StartsWith(rootWithSep, StringComparison.Ordinal) || !File.Exists(targetFile))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var fileInfo = new FileInfo(targetFile);
        if (fileInfo.LinkTarget is not null)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var isImmutableAsset = parts[2].StartsWith("assets/", StringComparison.Ordinal);
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = ResolveStaticContentType(targetFile);
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Cross-Origin-Resource-Policy"] = "cross-origin";
        context.Response.Headers.CacheControl = isImmutableAsset
            ? "public, max-age=31536000, immutable"
            : "no-cache";

        await WriteStaticFileResponseAsync(context, targetFile, fileInfo.Length, isGet, context.RequestAborted)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// 处理 :83 本地开发预览源的单次票据引导兑换与 127.0.0.1 目标端口安全反向代理
    /// </summary>
    /// <param name="context">HTTP 上下文</param>
    /// <param name="options">微内核三源端口配置</param>
    /// <param name="ticketStore">单次原子消费票据库</param>
    /// <param name="keys">主密钥派生提供器</param>
    /// <returns>请求处理任务</returns>
    private static async Task HandleDevPreviewOriginAsync(
        HttpContext context,
        KernelOptions options,
        OneTimeTicketStore ticketStore,
        MasterKeyProvider keys)
    {
        var aad = System.Text.Encoding.UTF8.GetBytes("mistyberry.dev-preview.cookie.v1");
        var path = context.Request.Path.Value ?? string.Empty;
        if (string.Equals(path, "/_mistyberry/preview/bootstrap", StringComparison.Ordinal))
        {
            var ticket = context.Request.Query["ticket"].ToString();
            if (string.IsNullOrWhiteSpace(ticket) ||
                !ticketStore.TryConsumeTicket(ticket, DevPreviewTicketPurpose, out var targetPayload))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await KernelLocalizer.Error(context, 401, "preview_ticket_invalid")
                    .ExecuteAsync(context)
                    .ConfigureAwait(false);
                return;
            }

            var expiresMs = DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeMilliseconds();
            var sessionPlain = System.Text.Encoding.UTF8.GetBytes($"{expiresMs}|{targetPayload}");
            var sealedCookie = Base64UrlCodec.Encode(AesGcmEnvelope.Encrypt(keys.Tickets, sessionPlain, aad));

            context.Response.Cookies.Append(
                DevPreviewCookieName,
                sealedCookie,
                new CookieOptions
                {
                    HttpOnly = true,
                    SameSite = SameSiteMode.Lax,
                    Secure = context.Request.IsHttps,
                    MaxAge = TimeSpan.FromMinutes(30),
                    Path = "/",
                });
            context.Response.Headers.CacheControl = "no-store";
            var redirect = context.Request.Query["redirect"].ToString();
            if (!string.IsNullOrWhiteSpace(redirect) &&
                redirect.StartsWith('/') &&
                !redirect.StartsWith("//", StringComparison.Ordinal))
            {
                context.Response.StatusCode = StatusCodes.Status302Found;
                context.Response.Headers.Location = redirect;
                return;
            }

            context.Response.StatusCode = StatusCodes.Status204NoContent;
            return;
        }

        var rawCookie = context.Request.Cookies[DevPreviewCookieName];
        if (string.IsNullOrWhiteSpace(rawCookie) || !TryResolvePreviewTargetPort(rawCookie, keys.Tickets, aad, options, out var targetPort))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await KernelLocalizer.Error(context, 401, "preview_ticket_invalid")
                .ExecuteAsync(context)
                .ConfigureAwait(false);
            return;
        }

        await ProxyLoopbackDevPreviewAsync(context, targetPort).ConfigureAwait(false);
    }

    /// <summary>
    /// 解密并校验 :83 开发预览会话 Cookie 中的过期时间与安全本地端口
    /// </summary>
    /// <param name="rawCookie">Cookie 中的 Base64Url 信封文本</param>
    /// <param name="ticketKey">32 字节票据子密钥</param>
    /// <param name="aad">关联认证上下文</param>
    /// <param name="options">内核端口配置</param>
    /// <param name="port">解析出的合法本地端口</param>
    /// <returns>会话有效且目标端口允许代理时返回真</returns>
    private static bool TryResolvePreviewTargetPort(
        string rawCookie,
        byte[] ticketKey,
        byte[] aad,
        KernelOptions options,
        out int port)
    {
        port = 0;
        string decoded;
        try
        {
            var plain = AesGcmEnvelope.Decrypt(ticketKey, Base64UrlCodec.Decode(rawCookie), aad);
            decoded = System.Text.Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is FormatException or System.Security.Cryptography.CryptographicException)
        {
            return false;
        }

        var sep = decoded.IndexOf('|');
        if (sep <= 0 || !long.TryParse(decoded.AsSpan(0, sep), out var expiresMs) ||
            expiresMs <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
        {
            return false;
        }

        var payload = decoded[(sep + 1)..];
        var portSpan = payload.StartsWith("port=", StringComparison.Ordinal)
            ? payload.AsSpan(5)
            : payload.AsSpan();
        if (!int.TryParse(portSpan, out var parsed) || parsed < 1024 || parsed > 65535)
        {
            return false;
        }

        if (parsed == options.ShellPort || parsed == options.PackagePort || parsed == options.DevPreviewPort)
        {
            return false;
        }

        port = parsed;
        return true;
    }

    /// <summary>
    /// 解析 HostAgent 共享认证令牌文件路径 (依次读取配置项, 环境变量与 systemd LoadCredential 目录)
    /// </summary>
    /// <param name="configuration">应用配置根</param>
    /// <returns>存在时返回令牌文件路径, 否则返回空</returns>
    private static string? ResolveHostAgentAuthTokenFile(IConfiguration configuration)
    {
        var configured = configuration["MistyBerry:HostAgentAuthTokenFile"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim();
        }

        var envPath = Environment.GetEnvironmentVariable("MISTYBERRY_HOST_AGENT_AUTH_TOKEN_FILE");
        if (!string.IsNullOrWhiteSpace(envPath))
        {
            return envPath.Trim();
        }

        var credsDir = Environment.GetEnvironmentVariable("CREDENTIALS_DIRECTORY");
        if (!string.IsNullOrWhiteSpace(credsDir))
        {
            var candidate = Path.Combine(credsDir, "host-agent-token");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// 对 :81 主管理源上的状态变更接口, WebSocket 升级请求与应用代理网关执行严格 Origin/Referer CSRF 边界校验 (防御 RFC 6265 跨端口 Cookie 越权, 并允许携带单次 __mistyberry_ticket 的受信任 :82/:83 应用流请求进入端点验票)
    /// </summary>
    /// <param name="context">当前 HTTP 请求上下文</param>
    /// <param name="options">微内核三源端口配置</param>
    /// <returns>允许放行时返回 true, 跨源或伪造来源返回 false</returns>
    internal static bool IsAllowedShellOriginRequest(HttpContext context, KernelOptions options)
    {
        var method = context.Request.Method;
        var isSafeMethod = HttpMethods.IsGet(method) ||
                           HttpMethods.IsHead(method) ||
                           HttpMethods.IsOptions(method) ||
                           HttpMethods.IsTrace(method);
        var isWebSocket = context.WebSockets.IsWebSocketRequest ||
                          string.Equals(context.Request.Headers.Upgrade.ToString(), "websocket", StringComparison.OrdinalIgnoreCase);
        var path = context.Request.Path.Value ?? string.Empty;
        var isAppsNamespace = IsAppsNamespacePath(path);
        var isTicketEligibleProxy = IsAppProxyTicketEligiblePath(path);
        var hasSingleStreamTicket = isTicketEligibleProxy &&
                                    IsAllowedStreamTicketHttpMethod(context) &&
                                    TryGetSingleStreamTicket(context.Request.Query, out _);

        if (!isAppsNamespace && isSafeMethod && !isWebSocket)
        {
            return true;
        }

        var expectedScheme = string.IsNullOrWhiteSpace(context.Request.Scheme)
            ? "http"
            : context.Request.Scheme.ToLowerInvariant();
        var expectedHost = context.Request.Host.Host;
        var expectedPort = context.Request.Host.Port ??
                           (context.Connection.LocalPort > 0
                               ? context.Connection.LocalPort
                               : (expectedScheme == "https" ? 443 : options.ShellPort));

        var originHeaders = context.Request.Headers.Origin;
        if (originHeaders.Count > 1)
        {
            return false;
        }

        if (originHeaders.Count == 1)
        {
            var rawOrigin = originHeaders[0]?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(rawOrigin) ||
                string.Equals(rawOrigin, "null", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (MatchesExpectedOrigin(rawOrigin, expectedScheme, expectedHost, expectedPort, requireBareOrigin: true))
            {
                return true;
            }

            if (hasSingleStreamTicket && MatchesTrustedDesktopAppOrigin(rawOrigin, context, options, requireBareOrigin: true))
            {
                return true;
            }

            return false;
        }

        var refererHeaders = context.Request.Headers.Referer;
        if (refererHeaders.Count > 1)
        {
            return false;
        }

        // 只读导航可能省略来源, 状态变更与升级请求不接受 Referer 作为替代
        if (!isSafeMethod || isWebSocket)
        {
            return false;
        }

        var fetchSite = context.Request.Headers["Sec-Fetch-Site"].ToString().Trim();
        var isCrossSiteFetch = string.Equals(fetchSite, "cross-site", StringComparison.OrdinalIgnoreCase);
        var isSameSiteCrossPortFetch = string.Equals(fetchSite, "same-site", StringComparison.OrdinalIgnoreCase);
        var rawReferer = refererHeaders.ToString().Trim();
        if (!string.IsNullOrEmpty(rawReferer))
        {
            if (!isCrossSiteFetch &&
                !isSameSiteCrossPortFetch &&
                MatchesExpectedOrigin(rawReferer, expectedScheme, expectedHost, expectedPort, requireBareOrigin: false))
            {
                return true;
            }

            if (hasSingleStreamTicket && MatchesTrustedDesktopAppOrigin(rawReferer, context, options, requireBareOrigin: false))
            {
                return true;
            }

            return false;
        }

        if (isCrossSiteFetch)
        {
            return false;
        }

        if (isSameSiteCrossPortFetch)
        {
            return hasSingleStreamTicket &&
                   !isWebSocket &&
                   (HttpMethods.IsGet(method) || HttpMethods.IsHead(method));
        }

        if (isAppsNamespace)
        {
            if (hasSingleStreamTicket &&
                !isWebSocket &&
                (HttpMethods.IsGet(method) || HttpMethods.IsHead(method)))
            {
                return true;
            }

            if (string.Equals(fetchSite, "same-origin", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(context.Request.Headers["X-MistyBerry-Shell"].ToString().Trim(), "1", StringComparison.Ordinal))
            {
                return true;
            }

            var authHeader = context.Request.Headers.Authorization.ToString().Trim();
            if (authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(authHeader[7..]))
            {
                return true;
            }

            return false;
        }

        return true;
    }

    /// <summary>
    /// 判断 HTTP 请求动词是否允许使用单次流票据 (仅限 GET, HEAD, OPTIONS 预检与合法 WebSocket 握手, 禁止 POST/PUT/DELETE/PATCH 变更请求使用票据)
    /// </summary>
    /// <param name="context">当前 HTTP 请求上下文</param>
    /// <returns>属于允许的只读流或 WebSocket 握手方法时返回 true</returns>
    internal static bool IsAllowedStreamTicketHttpMethod(HttpContext context)
    {
        var method = context.Request.Method;
        if (HttpMethods.IsGet(method) ||
            HttpMethods.IsHead(method) ||
            HttpMethods.IsOptions(method))
        {
            return true;
        }

        return context.WebSockets.IsWebSocketRequest;
    }

    /// <summary>
    /// 将应用内流式相对路径规范化为前导斜杠单斜杠分隔格式, 用于票据用途绑定与请求路径精确核验
    /// </summary>
    /// <param name="rawSubPath">应用内原始相对子路径</param>
    /// <returns>规范化后的子路径 (根路径返回 "/")</returns>
    internal static string NormalizeAppStreamSubPath(string? rawSubPath)
    {
        if (string.IsNullOrWhiteSpace(rawSubPath))
        {
            return "/";
        }

        var segments = rawSubPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return "/";
        }

        return "/" + string.Join('/', segments);
    }

    /// <summary>
    /// 从 /api/apps/{appId}/... 请求路径中提取不含应用标识的规范化子路径
    /// </summary>
    /// <param name="rawPath">HTTP 请求原始路径</param>
    /// <returns>提取并规范化后的应用子路径</returns>
    internal static string ExtractAppProxySubPath(string rawPath)
    {
        const string appsPrefix = "/api/apps/";
        if (!rawPath.StartsWith(appsPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return "/";
        }

        var remainder = rawPath[appsPrefix.Length..].TrimStart('/');
        var slashIdx = remainder.IndexOf('/');
        if (slashIdx < 0)
        {
            return "/";
        }

        return NormalizeAppStreamSubPath(remainder[slashIdx..]);
    }

    /// <summary>
    /// 构造同时绑定软件标识与规范化目标子路径的单次流票据用途标签
    /// </summary>
    /// <param name="appId">目标软件标识</param>
    /// <param name="rawSubPath">目标子路径</param>
    /// <returns>绑定的单次票据用途字符串</returns>
    internal static string BuildAppStreamTicketPurpose(string appId, string? rawSubPath)
    {
        return $"stream:{appId}:{NormalizeAppStreamSubPath(rawSubPath)}";
    }

    /// <summary>
    /// 判断请求路径是否命中 /api/apps/{appId} 整个应用网关命名空间 (包含应用反向代理与 _stream-ticket 签发端点)
    /// </summary>
    /// <param name="rawPath">原始请求路径</param>
    /// <returns>命中 /api/apps/{appId} 及其任意子路径时返回 true</returns>
    internal static bool IsAppsNamespacePath(string rawPath)
    {
        const string appsPrefix = "/api/apps/";
        if (!rawPath.StartsWith(appsPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var remainder = rawPath[appsPrefix.Length..];
        var segments = remainder.Split('/', 2, StringSplitOptions.RemoveEmptyEntries);
        return segments.Length >= 1 && !string.IsNullOrWhiteSpace(segments[0]);
    }

    /// <summary>
    /// 判断请求路径是否允许使用单次流票据 (__mistyberry_ticket) 跨源访问 (/api/apps/{appId}/... 或 /api/apps/{appId}, 且严格排除 _stream-ticket 及其任意子路径)
    /// </summary>
    /// <param name="rawPath">原始请求路径</param>
    /// <returns>命中允许验票的应用代理路由时返回 true</returns>
    internal static bool IsAppProxyTicketEligiblePath(string rawPath)
    {
        const string appsPrefix = "/api/apps/";
        if (!rawPath.StartsWith(appsPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var remainder = rawPath[appsPrefix.Length..];
        var segments = remainder.Split('/', 3, StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || string.IsNullOrWhiteSpace(segments[0]))
        {
            return false;
        }

        if (segments.Length >= 2 &&
            string.Equals(segments[1], "_stream-ticket", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// 从查询参数集合中提取唯一且非空的单次流票据 (__mistyberry_ticket), 拒绝缺失, 空白或重复参数
    /// </summary>
    /// <param name="query">HTTP 请求查询参数集合</param>
    /// <param name="ticket">解析出的唯一非空票据文本</param>
    /// <returns>存在唯一非空票据时返回 true</returns>
    internal static bool TryGetSingleStreamTicket(IQueryCollection query, out string ticket)
    {
        ticket = string.Empty;
        if (!query.TryGetValue("__mistyberry_ticket", out var values) || values.Count != 1)
        {
            return false;
        }

        var candidate = values[0]?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(candidate))
        {
            return false;
        }

        ticket = candidate;
        return true;
    }

    /// <summary>
    /// 校验 Origin 或 Referer 是否匹配由 ThreeOriginResolver 派生的受信任软件包沙箱源 (:82) 或开发预览源 (:83)
    /// </summary>
    /// <param name="rawUri">Origin 或 Referer 原始头文本</param>
    /// <param name="context">当前 HTTP 请求上下文</param>
    /// <param name="options">微内核三源端口配置</param>
    /// <param name="requireBareOrigin">为 true 时要求纯 Origin 格式且禁止携带路径, 查询或凭据段</param>
    /// <returns>精确匹配受信任桌面沙箱源或预览源时返回 true</returns>
    internal static bool MatchesTrustedDesktopAppOrigin(
        string rawUri,
        HttpContext context,
        KernelOptions options,
        bool requireBareOrigin)
    {
        var hasHost = !string.IsNullOrWhiteSpace(context.Request.Host.Host);
        var origins = ThreeOriginResolver.BuildDesktopConfig(context, options, KernelVersion);

        if ((hasHost || !string.IsNullOrWhiteSpace(options.PublicPackageOrigin)) &&
            MatchesConfiguredOrigin(rawUri, origins.PackageOrigin, requireBareOrigin))
        {
            return true;
        }

        if ((hasHost || !string.IsNullOrWhiteSpace(options.PublicDevPreviewOrigin)) &&
            MatchesConfiguredOrigin(rawUri, origins.DevPreviewOrigin, requireBareOrigin))
        {
            return true;
        }

        if (hasHost && MatchesConfiguredOrigin(rawUri, origins.ShellOrigin, requireBareOrigin))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// 比较请求携带的 Origin 或 Referer URI 是否与目标配置源字符串的协议, 规范化主机与精确端口完全一致
    /// </summary>
    /// <param name="rawUri">Origin 或 Referer 原始头文本</param>
    /// <param name="configuredOrigin">期望匹配的目标 Origin 文本</param>
    /// <param name="requireBareOrigin">为 true 时要求纯 Origin 格式且不含非根路径, 查询或锚点</param>
    /// <returns>完全匹配时返回 true</returns>
    internal static bool MatchesConfiguredOrigin(
        string rawUri,
        string configuredOrigin,
        bool requireBareOrigin)
    {
        if (string.IsNullOrWhiteSpace(configuredOrigin) ||
            !Uri.TryCreate(configuredOrigin.Trim(), UriKind.Absolute, out var expectedUri))
        {
            return false;
        }

        var expectedScheme = expectedUri.Scheme.ToLowerInvariant();
        if (expectedScheme is not ("http" or "https") ||
            !string.IsNullOrEmpty(expectedUri.UserInfo))
        {
            return false;
        }

        var expectedPort = expectedUri.IsDefaultPort
            ? (expectedScheme == "https" ? 443 : 80)
            : expectedUri.Port;
        return MatchesExpectedOrigin(rawUri, expectedScheme, expectedUri.Host, expectedPort, requireBareOrigin);
    }

    /// <summary>
    /// 比较请求携带的 Origin 或 Referer URI 是否与目标源协议, 主机与精确端口完全一致
    /// </summary>
    /// <param name="rawUri">Origin 或 Referer 原始头文本</param>
    /// <param name="expectedScheme">期望协议 (http 或 https)</param>
    /// <param name="expectedHost">期望主机名或 IP</param>
    /// <param name="expectedPort">期望精确端口号</param>
    /// <param name="requireBareOrigin">为 true 时要求纯 Origin 头格式且禁止用户信息, 路径, 查询或锚点</param>
    /// <returns>完全匹配时返回 true</returns>
    private static bool MatchesExpectedOrigin(
        string rawUri,
        string expectedScheme,
        string expectedHost,
        int expectedPort,
        bool requireBareOrigin = false)
    {
        if (string.IsNullOrWhiteSpace(expectedHost) ||
            !Uri.TryCreate(rawUri, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || rawUri.Contains('@', StringComparison.Ordinal))
        {
            return false;
        }

        if (requireBareOrigin &&
            (!string.Equals(uri.AbsolutePath, "/", StringComparison.Ordinal) ||
             !string.IsNullOrEmpty(uri.Query) ||
             !string.IsNullOrEmpty(uri.Fragment) ||
             rawUri.EndsWith('/')))
        {
            return false;
        }

        var scheme = uri.Scheme.ToLowerInvariant();
        if (scheme is not ("http" or "https"))
        {
            return false;
        }

        if (!string.Equals(scheme, expectedScheme, StringComparison.Ordinal))
        {
            return false;
        }

        var normalizedExpectedHost = expectedHost;
        if (Uri.TryCreate($"{expectedScheme}://{FormatHostForUri(expectedHost)}:{expectedPort}", UriKind.Absolute, out var parsedTarget))
        {
            normalizedExpectedHost = parsedTarget.Host;
        }

        var actualHost = uri.Host.Trim('[', ']');
        var targetHost = normalizedExpectedHost.Trim('[', ']');
        if (!string.Equals(actualHost, targetHost, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var actualPort = uri.IsDefaultPort
            ? (scheme == "https" ? 443 : 80)
            : uri.Port;
        return actualPort == expectedPort;
    }

    /// <summary>
    /// 为含冒号的裸 IPv6 主机文本补齐 URI 方括号以供标准解析规范化
    /// </summary>
    /// <param name="host">主机名或 IPv4/IPv6 文本</param>
    /// <returns>适合拼接到 URI 主机段的文本</returns>
    private static string FormatHostForUri(string host)
    {
        var trimmed = host.Trim();
        if (trimmed.Contains(':', StringComparison.Ordinal) && !trimmed.StartsWith('['))
        {
            return $"[{trimmed}]";
        }

        return trimmed;
    }

    /// <summary>
    /// 将已通过预览会话校验的 HTTP 或 WebSocket/HMR 请求安全转发至宿主机 127.0.0.1 指定开发端口
    /// </summary>
    /// <param name="context">当前 HTTP 请求上下文</param>
    /// <param name="targetPort">目标本地回环端口</param>
    /// <returns>异步转发任务</returns>
    private static async Task ProxyLoopbackDevPreviewAsync(HttpContext context, int targetPort)
    {
        var pathAndQuery = (context.Request.Path.Value ?? "/") + context.Request.QueryString.Value;
        if (context.WebSockets.IsWebSocketRequest)
        {
            await ProxyLoopbackDevPreviewWebSocketAsync(context, targetPort, pathAndQuery).ConfigureAwait(false);
            return;
        }

        var client = context.RequestServices.GetRequiredService<HttpClient>();
        var upstreamUri = new Uri($"http://127.0.0.1:{targetPort}{pathAndQuery}");
        using var forward = new HttpRequestMessage(new HttpMethod(context.Request.Method), upstreamUri);

        if (context.Request.ContentLength is > 0 || context.Request.Headers.ContainsKey("Transfer-Encoding"))
        {
            forward.Content = new StreamContent(context.Request.Body);
            if (!string.IsNullOrWhiteSpace(context.Request.ContentType))
            {
                forward.Content.Headers.TryAddWithoutValidation("Content-Type", context.Request.ContentType);
            }
        }

        foreach (var header in context.Request.Headers)
        {
            if (string.Equals(header.Key, "Host", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(header.Key, "Cookie", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(header.Key, "Authorization", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(header.Key, "Proxy-Authorization", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(header.Key, "Connection", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(header.Key, "Upgrade", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(header.Key, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(header.Key, "Content-Type", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            forward.Headers.TryAddWithoutValidation(header.Key, header.Value.ToArray());
        }

        HttpResponseMessage upstream;
        try
        {
            upstream = await client.SendAsync(
                forward,
                HttpCompletionOption.ResponseHeadersRead,
                context.RequestAborted).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            await KernelLocalizer.Error(context, 502, "preview_upstream_unreachable")
                .ExecuteAsync(context)
                .ConfigureAwait(false);
            return;
        }

        using (upstream)
        {
            context.Response.StatusCode = (int)upstream.StatusCode;
            foreach (var header in upstream.Headers)
            {
                if (!string.Equals(header.Key, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(header.Key, "Connection", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(header.Key, "Set-Cookie", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.Headers[header.Key] = header.Value.ToArray();
                }
            }

            foreach (var header in upstream.Content.Headers)
            {
                if (!string.Equals(header.Key, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(header.Key, "Set-Cookie", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.Headers[header.Key] = header.Value.ToArray();
                }
            }

            if (!HttpMethods.IsHead(context.Request.Method) && context.Response.StatusCode != StatusCodes.Status204NoContent)
            {
                await upstream.Content.CopyToAsync(context.Response.Body, context.RequestAborted).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 在 :83 开发预览源上建立去凭据的 WebSocket/HMR 双向帧中继连接至 127.0.0.1 目标开发服
    /// </summary>
    /// <param name="context">当前 WebSocket 升级 HTTP 上下文</param>
    /// <param name="targetPort">目标本地回环端口</param>
    /// <param name="pathAndQuery">请求路径与查询字符串</param>
    /// <returns>双向中继任务</returns>
    private static async Task ProxyLoopbackDevPreviewWebSocketAsync(
        HttpContext context,
        int targetPort,
        string pathAndQuery)
    {
        // 严格校验 Origin, 防止同站点 :82 包源或跨站页面劫持活跃开发预览 WebSocket
        var origin = context.Request.Headers.Origin.ToString();
        if (context.Request.Headers.Origin.Count != 1 || string.IsNullOrWhiteSpace(origin))
        {
            await KernelLocalizer.Error(context, 403, "preview_origin_forbidden").ExecuteAsync(context);
            return;
        }

        {
            var expectedScheme = context.Request.IsHttps ? "https" : "http";
            var expectedHost = context.Request.Host.Host;
            var expectedPort = context.Request.Host.Port ?? (context.Request.IsHttps ? 443 : 80);
            if (!MatchesExpectedOrigin(origin, expectedScheme, expectedHost, expectedPort, requireBareOrigin: true))
            {
                await KernelLocalizer.Error(context, 403, "preview_origin_forbidden")
                    .ExecuteAsync(context)
                    .ConfigureAwait(false);
                return;
            }
        }

        using var upstream = new ClientWebSocket();
        foreach (var protocol in context.WebSockets.WebSocketRequestedProtocols)
        {
            if (!string.IsNullOrWhiteSpace(protocol))
            {
                upstream.Options.AddSubProtocol(protocol);
            }
        }

        upstream.Options.SetRequestHeader("Origin", $"http://127.0.0.1:{targetPort}");
        var upstreamUri = new Uri($"ws://127.0.0.1:{targetPort}{pathAndQuery}");
        try
        {
            await upstream.ConnectAsync(upstreamUri, context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or HttpRequestException or SocketException)
        {
            await KernelLocalizer.Error(context, 502, "preview_upstream_unreachable")
                .ExecuteAsync(context)
                .ConfigureAwait(false);
            return;
        }

        using var downstream = await context.WebSockets
            .AcceptWebSocketAsync(upstream.SubProtocol)
            .ConfigureAwait(false);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);

        var clientToUpstream = RelayPreviewWebSocketAsync(downstream, upstream, stop.Token);
        var upstreamToClient = RelayPreviewWebSocketAsync(upstream, downstream, stop.Token);
        await Task.WhenAny(clientToUpstream, upstreamToClient).ConfigureAwait(false);
        stop.CancelAfter(1000);
        await Task.WhenAll(clientToUpstream, upstreamToClient).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>
    /// 按原始帧类型与分片边界单向转发开发预览 WebSocket 消息
    /// </summary>
    /// <param name="source">源 WebSocket 连接</param>
    /// <param name="destination">目标 WebSocket 连接</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>单向中继任务</returns>
    private static async Task RelayPreviewWebSocketAsync(
        WebSocket source,
        WebSocket destination,
        CancellationToken ct)
    {
        var buffer = new byte[65536];
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var result = await source.ReceiveAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    if (destination.State is WebSocketState.Open or WebSocketState.CloseReceived)
                    {
                        await destination.CloseOutputAsync(
                            source.CloseStatus ?? WebSocketCloseStatus.NormalClosure,
                            source.CloseStatusDescription,
                            ct).ConfigureAwait(false);
                    }

                    return;
                }

                await destination.SendAsync(
                    buffer.AsMemory(0, result.Count),
                    result.MessageType,
                    result.EndOfMessage,
                    ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// 按静态文件扩展名返回标准 MIME 类型
    /// </summary>
    /// <param name="filePath">静态文件路径</param>
    /// <returns>标准 Content-Type 字符串</returns>
    private static string ResolveStaticContentType(string filePath)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch
        {
            ".html" => "text/html; charset=utf-8",
            ".js" or ".mjs" => "text/javascript; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".ico" => "image/x-icon",
            ".woff" => "font/woff",
            ".woff2" => "font/woff2",
            ".ttf" => "font/ttf",
            ".wasm" => "application/wasm",
            _ => "application/octet-stream",
        };
    }

    /// <summary>
    /// 仅在主源提供无链接跳转的桌面资源与单页入口
    /// </summary>
    /// <param name="context">请求上下文</param>
    /// <param name="directory">桌面根目录</param>
    /// <returns>响应任务</returns>
    private static async Task ServeShell(HttpContext context, string directory)
    {
        var path = context.Request.Path;
        if (path.StartsWithSegments("/api"))
        {
            await KernelLocalizer.Error(context, 404, "not_found").ExecuteAsync(context);
            return;
        }

        var get = HttpMethods.IsGet(context.Request.Method);
        context.Response.StatusCode = 404;
        if ((!get && !HttpMethods.IsHead(context.Request.Method)) || path.StartsWithSegments("/health") ||
            path.StartsWithSegments("/desktop-config.json") || !Directory.Exists(directory))
        {
            return;
        }

        var root = Path.GetFullPath(directory);
        var file = root;
        foreach (var segment in (path.Value ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment is "." or ".." || segment.IndexOfAny(['\\', ':', '\0']) >= 0)
            {
                return;
            }

            file = Path.Combine(file, segment);
            if (new FileInfo(file).LinkTarget != null)
            {
                return;
            }
        }

        if (!File.Exists(file))
        {
            file = Path.Combine(root, "index.html");
            if (!File.Exists(file) || new FileInfo(file).LinkTarget != null)
            {
                return;
            }
        }

        context.Response.StatusCode = 200;
        context.Response.ContentType = ResolveStaticContentType(file);
        context.Response.Headers.CacheControl = "no-cache";
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers["Referrer-Policy"] = "same-origin";
        var fileInfo = new FileInfo(file);
        await WriteStaticFileResponseAsync(context, file, fileInfo.Length, get, context.RequestAborted)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// 按客户端协商编码写出静态文件响应, 对大于 1 KiB 的可压缩文本与 WASM 资产启用流式 Brotli 或 GZip 压缩
    /// </summary>
    /// <param name="context">当前 HTTP 上下文</param>
    /// <param name="targetFile">目标静态文件绝对路径</param>
    /// <param name="fileLength">原始文件字节长度</param>
    /// <param name="isGet">当前请求是否为 GET (非 HEAD)</param>
    /// <param name="ct">请求取消令牌</param>
    /// <returns>异步响应写出任务</returns>
    private static async Task WriteStaticFileResponseAsync(
        HttpContext context,
        string targetFile,
        long fileLength,
        bool isGet,
        CancellationToken ct)
    {
        var compressible = fileLength >= 1024 && IsCompressibleStaticFile(targetFile);
        if (compressible)
        {
            context.Response.Headers.Vary = "Accept-Encoding";
        }

        var encoding = isGet && compressible
            ? NegotiateStaticCompression(context.Request.Headers.AcceptEncoding.ToString())
            : null;
        if (encoding is null)
        {
            context.Response.ContentLength = fileLength;
            if (isGet)
            {
                await context.Response.SendFileAsync(targetFile, ct).ConfigureAwait(false);
            }

            return;
        }

        context.Response.Headers.ContentEncoding = encoding;
        await using var source = new FileStream(
            targetFile,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 65536,
            useAsync: true);
        if (string.Equals(encoding, "br", StringComparison.Ordinal))
        {
            await using var brotli = new BrotliStream(context.Response.Body, CompressionLevel.Fastest, leaveOpen: true);
            await source.CopyToAsync(brotli, 65536, ct).ConfigureAwait(false);
            await brotli.FlushAsync(ct).ConfigureAwait(false);
            return;
        }

        await using var gzip = new GZipStream(context.Response.Body, CompressionLevel.Fastest, leaveOpen: true);
        await source.CopyToAsync(gzip, 65536, ct).ConfigureAwait(false);
        await gzip.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 判断静态文件扩展名是否适合进行 HTTP 响应压缩
    /// </summary>
    /// <param name="filePath">静态文件路径</param>
    /// <returns>是否属于可压缩文本或 WebAssembly 资产</returns>
    private static bool IsCompressibleStaticFile(string filePath)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext is ".wasm" or ".js" or ".mjs" or ".css" or ".json" or ".svg" or ".html" or ".txt";
    }

    /// <summary>
    /// 解析请求头 Accept-Encoding 并优先选择 br 其次 gzip
    /// </summary>
    /// <param name="acceptEncoding">客户端提交的 Accept-Encoding 请求头原文</param>
    /// <returns>协商得到的编码名称 (br 或 gzip), 若不支持则返回 null</returns>
    private static string? NegotiateStaticCompression(string acceptEncoding)
    {
        if (string.IsNullOrWhiteSpace(acceptEncoding))
        {
            return null;
        }

        var acceptsBrotli = false;
        var acceptsGzip = false;
        foreach (var rawToken in acceptEncoding.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var segments = rawToken.Split(';', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                continue;
            }

            var encoding = segments[0].Trim();
            var disabled = false;
            for (var i = 1; i < segments.Length; i++)
            {
                var param = segments[i].Trim();
                if (param.StartsWith("q=", StringComparison.OrdinalIgnoreCase) &&
                    double.TryParse(param.AsSpan(2), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var q) &&
                    q <= 0)
                {
                    disabled = true;
                    break;
                }
            }

            if (disabled)
            {
                continue;
            }

            if (string.Equals(encoding, "br", StringComparison.OrdinalIgnoreCase))
            {
                acceptsBrotli = true;
            }
            else if (string.Equals(encoding, "gzip", StringComparison.OrdinalIgnoreCase))
            {
                acceptsGzip = true;
            }
        }

        if (acceptsBrotli)
        {
            return "br";
        }

        if (acceptsGzip)
        {
            return "gzip";
        }

        return null;
    }
}
