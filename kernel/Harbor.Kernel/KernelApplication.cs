using System.Net;
using System.Security.Cryptography;
using Harbor.Crypto;
using Harbor.HostBridge;
using Harbor.Kernel.Configuration;
using Harbor.Kernel.Contracts;
using Harbor.Kernel.Gateway;
using Harbor.Sqlite;

namespace Harbor.Kernel;

/// <summary>
/// 组装并配置 Harbor.Kernel Native AOT 微内核实例, 数据库初始化与三源物理隔离网关管道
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
    public const string DevPreviewTicketPurpose = "harbor.dev-preview.bootstrap";

    /// <summary>
    /// 开发预览会话 HttpOnly Cookie 名称
    /// </summary>
    public const string DevPreviewCookieName = "__harbor_preview";

    /// <summary>
    /// 构建并完成核心 SQLite 数据库迁移的 Harbor.Kernel WebApplication 实例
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

        var coreDbPath = Path.Combine(options.SystemDatabaseDirectory, "os_core.db");
        var coreDb = new SqliteDatabase(coreDbPath);
        var coreMigrations = SqliteEmbeddedMigrations.LoadFromAssembly(
            typeof(KernelApplication).Assembly,
            "Harbor.Kernel.Migrations.Core.");
        await coreDb.ApplyMigrationsAsync(coreMigrations).ConfigureAwait(false);

        var ticketKey = RandomNumberGenerator.GetBytes(32);
        var ticketStore = new OneTimeTicketStore(ticketKey);
        IHarborHostBridge hostBridge = new UnixSocketHostClient(options.HostAgentSocketPath);

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(coreDb);
        builder.Services.AddSingleton(ticketStore);
        builder.Services.AddSingleton(hostBridge);

        var app = builder.Build();
        ConfigurePipeline(app, options, coreDb, ticketStore);
        return app;
    }

    /// <summary>
    /// 从 IConfiguration 显式零反射读取微内核配置项
    /// </summary>
    /// <param name="configuration">应用配置根</param>
    /// <returns>填充后的配置实例</returns>
    private static KernelOptions BindKernelOptions(IConfiguration configuration)
    {
        var options = new KernelOptions();
        var bindAddress = configuration["Harbor:BindAddress"];
        if (!string.IsNullOrWhiteSpace(bindAddress))
        {
            options.BindAddress = bindAddress;
        }

        if (int.TryParse(configuration["Harbor:ShellPort"], out var shellPort) && shellPort > 0)
        {
            options.ShellPort = shellPort;
        }

        if (int.TryParse(configuration["Harbor:PackagePort"], out var packagePort) && packagePort > 0)
        {
            options.PackagePort = packagePort;
        }

        if (int.TryParse(configuration["Harbor:DevPreviewPort"], out var previewPort) && previewPort > 0)
        {
            options.DevPreviewPort = previewPort;
        }

        var dataDir = configuration["Harbor:DataDirectory"];
        if (!string.IsNullOrWhiteSpace(dataDir))
        {
            options.DataDirectory = dataDir;
        }

        var socketPath = configuration["Harbor:HostAgentSocketPath"];
        if (!string.IsNullOrWhiteSpace(socketPath))
        {
            options.HostAgentSocketPath = socketPath;
        }

        options.PublicPackageOrigin = configuration["Harbor:PublicPackageOrigin"];
        options.PublicDevPreviewOrigin = configuration["Harbor:PublicDevPreviewOrigin"];
        return options;
    }

    /// <summary>
    /// 配置三源物理隔离中间件与主管理源 Minimal APIs
    /// </summary>
    /// <param name="app">目标 WebApplication</param>
    /// <param name="options">微内核配置</param>
    /// <param name="coreDb">核心 SQLite 数据库</param>
    /// <param name="ticketStore">单次加密票据存储</param>
    private static void ConfigurePipeline(
        WebApplication app,
        KernelOptions options,
        SqliteDatabase coreDb,
        OneTimeTicketStore ticketStore)
    {
        app.Use(async (context, next) =>
        {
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
                await HandleDevPreviewOriginAsync(context, ticketStore).ConfigureAwait(false);
                return;
            }

            var path = context.Request.Path.Value ?? string.Empty;
            if (path.StartsWith("/packages/", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(path, "/packages", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("/_harbor/preview", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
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
    /// 处理 :8081 软件包跨源沙箱请求: 强制剥离凭据并仅从公开前端目录只读返回静态资产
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
        const string prefix = "/packages/";
        if (!rawPath.StartsWith(prefix, StringComparison.Ordinal))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var remaining = rawPath[prefix.Length..];
        var parts = remaining.Split('/', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 ||
            parts[0].Contains("..", StringComparison.Ordinal) ||
            parts[1].Contains("..", StringComparison.Ordinal) ||
            parts[2].Contains('\\', StringComparison.Ordinal))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var publicRoot = Path.GetFullPath(options.PublicPackagesDirectory);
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

        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = ResolveStaticContentType(targetFile);
        context.Response.ContentLength = fileInfo.Length;
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Cross-Origin-Resource-Policy"] = "cross-origin";
        context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";

        if (isGet)
        {
            await context.Response.SendFileAsync(targetFile, context.RequestAborted).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 处理 :8082 本地开发预览源的单次票据引导兑换, 自动适配纯 HTTP IP 调试下的 Cookie Secure 属性
    /// </summary>
    /// <param name="context">HTTP 上下文</param>
    /// <param name="ticketStore">单次原子消费票据库</param>
    /// <returns>请求处理任务</returns>
    private static async Task HandleDevPreviewOriginAsync(HttpContext context, OneTimeTicketStore ticketStore)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        if (string.Equals(path, "/_harbor/preview/bootstrap", StringComparison.Ordinal))
        {
            var ticket = context.Request.Query["ticket"].ToString();
            if (string.IsNullOrWhiteSpace(ticket) ||
                !ticketStore.TryConsumeTicket(ticket, DevPreviewTicketPurpose, out var targetPayload))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await Results.Json(
                        new KernelErrorResponse("preview_ticket_invalid", "开发预览引导票据无效, 已过期或已被单次核销"),
                        KernelJsonContext.Default.KernelErrorResponse,
                        statusCode: StatusCodes.Status401Unauthorized)
                    .ExecuteAsync(context)
                    .ConfigureAwait(false);
                return;
            }

            context.Response.Cookies.Append(
                DevPreviewCookieName,
                targetPayload,
                new CookieOptions
                {
                    HttpOnly = true,
                    SameSite = SameSiteMode.Lax,
                    Secure = context.Request.IsHttps,
                    MaxAge = TimeSpan.FromMinutes(30),
                    Path = "/",
                });
            context.Response.Headers.CacheControl = "no-store";
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            return;
        }

        context.Response.StatusCode = StatusCodes.Status404NotFound;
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
            ".webp" => "image/webp",
            ".ico" => "image/x-icon",
            ".woff2" => "font/woff2",
            ".wasm" => "application/wasm",
            _ => "application/octet-stream",
        };
    }
}
