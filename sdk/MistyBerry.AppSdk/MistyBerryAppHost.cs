using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using MistyBerry.AppSdk.Testing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MistyBerry.AppSdk;

/// <summary>
/// 表示由 MistyBerry.Kernel 网关通过受控 Unix 域套接字注入的不可伪造调用方身份快照
/// </summary>
/// <param name="AccountId">当前已认证 OS 账号雪花标识</param>
/// <param name="Username">当前已认证 OS 登录名</param>
/// <param name="LinuxUid">可选绑定的宿主机 Linux UID</param>
/// <param name="IsAdmin">当前账号是否为 OS 管理员</param>
/// <param name="SudoActive">当前会话是否处于有效短时 Sudo 提权期内</param>
/// <param name="TraceId">请求链路追踪标识</param>
public sealed record MistyBerryCallerIdentity(
    long AccountId,
    string Username,
    uint? LinuxUid,
    bool IsAdmin,
    bool SudoActive,
    string TraceId);

/// <summary>
/// 封装 .mbpkg 后端进程的数据目录, 内核托管状态及宿主机资源配额运行环境快照
/// </summary>
/// <param name="DataDir">软件私有持久化数据目录绝对路径</param>
/// <param name="IsKernelHosted">是否由 MistyBerry.Kernel 注入实例令牌受控托管运行</param>
/// <param name="MaxMemoryMb">可选宿主机分配的进程树物理内存上限 (MB)</param>
/// <param name="ResourceQuotaMode">当前生效的资源配额隔离模式标识</param>
public sealed record MistyBerryAppRuntime(
    string DataDir,
    bool IsKernelHosted,
    int? MaxMemoryMb,
    string ResourceQuotaMode);

/// <summary>
/// 描述软件向 MistyBerry File 注册的文件库返回的单个前台授权根目录条目
/// </summary>
/// <param name="Id">当前授权代次唯一标识, 续期或重选目录时必须轮换</param>
/// <param name="Root">归属当前在途账号的宿主机目录绝对路径</param>
/// <param name="Expires">可选授权到期 UTC 毫秒时间戳</param>
public sealed record MistyBerryFileLibraryRoot(
    string Id,
    string Root,
    long? Expires = null);

/// <summary>
/// 配置 UseMistyBerryGateway 中间件的调用身份校验, 匿名系统回调白名单与 WebSocket 行为
/// </summary>
public sealed class MistyBerryGatewayOptions
{
    /// <summary>
    /// 获取或初始化是否默认强制所有非匿名路由携带有效内核调用方身份头, 默认启用以满足零隐式身份原则
    /// </summary>
    public bool RequireCallerByDefault { get; init; } = true;

    /// <summary>
    /// 获取或初始化是否在网关管线中自动启用 WebSocket 支持
    /// </summary>
    public bool EnableWebSockets { get; init; } = true;

    /// <summary>
    /// 获取或初始化允许免前台用户身份头访问的生命周期或定时系统回调精确路径集合
    /// </summary>
    public IReadOnlyList<string>? AnonymousPaths { get; init; }
}

/// <summary>
/// 提供 .mbpkg 后端进程在专属 Unix 域套接字或本地回环开发端口构建零反射 Native AOT 宿主的辅助入口
/// </summary>
public static class MistyBerryAppHost
{
    /// <summary>
    /// 内核网关注入的已认证账号 ID 请求头名称
    /// </summary>
    public const string HeaderAccountId = "X-MistyBerry-Account-Id";

    /// <summary>
    /// 内核网关注入的已认证登录用户名请求头名称
    /// </summary>
    public const string HeaderUsername = "X-MistyBerry-Username";

    /// <summary>
    /// 内核网关注入的宿主机 Linux UID 请求头名称
    /// </summary>
    public const string HeaderLinuxUid = "X-MistyBerry-Linux-Uid";

    /// <summary>
    /// 内核网关注入的管理员身份标记请求头名称
    /// </summary>
    public const string HeaderIsAdmin = "X-MistyBerry-Is-Admin";

    /// <summary>
    /// 内核网关注入的短时 Sudo 提权状态请求头名称
    /// </summary>
    public const string HeaderSudoActive = "X-MistyBerry-Sudo-Active";

    /// <summary>
    /// 内核网关注入的请求链路标识请求头名称
    /// </summary>
    public const string HeaderTraceId = "X-MistyBerry-Trace-Id";

    /// <summary>
    /// 后台受托任务传递的任务身份令牌请求头名称
    /// </summary>
    public const string HeaderDelegatedTaskToken = "X-MistyBerry-Task-Token";

    /// <summary>
    /// 调用静态 MCP 网关时传递能力票据的请求头名称
    /// </summary>
    public const string HeaderMcpTicket = "X-MistyBerry-Mcp-Ticket";

    /// <summary>
    /// 内核启动软件进程时注入的入站监听 Unix 域套接字路径环境变量名
    /// </summary>
    public const string EnvAppSocket = "MISTYBERRY_APP_SOCKET";

    /// <summary>
    /// 内核启动软件进程时注入的软件私有数据持久化目录环境变量名
    /// </summary>
    public const string EnvAppDataDir = "MISTYBERRY_APP_DATA_DIR";

    /// <summary>
    /// 内核启动软件进程时注入的出站系统能力网关套接字路径环境变量名
    /// </summary>
    public const string EnvKernelSdkSocket = "MISTYBERRY_KERNEL_SDK_SOCKET";

    /// <summary>
    /// 内核启动软件进程时注入的单次运行实例认证令牌环境变量名
    /// </summary>
    public const string EnvInstanceToken = "MISTYBERRY_APP_INSTANCE_TOKEN";

    /// <summary>
    /// 脱离内核独立本地开发调试时显式指定的仅回环 HTTP 监听地址环境变量名
    /// </summary>
    public const string EnvDevListenHttp = "MISTYBERRY_DEV_LISTEN_HTTP";

    /// <summary>
    /// 内核按清单配额注入的应用最大物理内存上限 (MB) 环境变量名
    /// </summary>
    public const string EnvMaxMemoryMb = "MISTYBERRY_MAX_MEMORY_MB";

    /// <summary>
    /// 内核启动软件进程时注入的资源配额执行模式环境变量名
    /// </summary>
    public const string EnvResourceQuotaMode = "MISTYBERRY_RESOURCE_QUOTA_MODE";

    /// <summary>
    /// 默认首次安装生命周期钩子回调路径
    /// </summary>
    private const string DefaultInstallHookPath = "/_mistyberry/hooks/install";

    /// <summary>
    /// 默认版本升级生命周期钩子回调路径
    /// </summary>
    private const string DefaultUpgradeHookPath = "/_mistyberry/hooks/upgrade";

    /// <summary>
    /// 默认卸载前生命周期钩子回调路径
    /// </summary>
    private const string DefaultUninstallHookPath = "/_mistyberry/hooks/uninstall";

    /// <summary>
    /// 默认进程关闭前生命周期钩子回调路径
    /// </summary>
    private const string DefaultShutdownHookPath = "/_mistyberry/hooks/shutdown";

    /// <summary>
    /// 创建绑定至环境变量 MISTYBERRY_APP_SOCKET 指定 Unix 域套接字的精简 Native AOT WebApplicationBuilder
    /// </summary>
    /// <param name="args">进程命令行参数</param>
    /// <returns>已完成 Kestrel Unix Socket 绑定的精简应用构建器</returns>
    public static WebApplicationBuilder CreateSlimSocketBuilder(string[] args)
    {
        var socketPath = Environment.GetEnvironmentVariable(EnvAppSocket);
        if (string.IsNullOrWhiteSpace(socketPath))
        {
            throw new InvalidOperationException($"缺少必需环境变量 {EnvAppSocket}, 软件后端须由 MistyBerry.Kernel 按需唤醒或显式指定监听套接字");
        }

        return CreateUnixSocketBuilderCore(args, socketPath);
    }

    /// <summary>
    /// 创建支持内核 Unix 域套接字托管与独立本地回环 HTTP 开发模式自动切换的精简 Native AOT 构建器
    /// </summary>
    /// <param name="args">进程命令行参数</param>
    /// <returns>已完成 Kestrel 监听传输层安全绑定的精简应用构建器</returns>
    public static WebApplicationBuilder CreateAppBuilder(string[] args)
    {
        var socketPath = Environment.GetEnvironmentVariable(EnvAppSocket);
        if (!string.IsNullOrWhiteSpace(socketPath))
        {
            return CreateUnixSocketBuilderCore(args, socketPath);
        }

        var instanceToken = Environment.GetEnvironmentVariable(EnvInstanceToken);
        if (!string.IsNullOrWhiteSpace(instanceToken))
        {
            throw new InvalidOperationException($"检测到内核实例令牌 {EnvInstanceToken}, 托管模式下必须提供 {EnvAppSocket} 并严禁回退至 TCP 监听");
        }

        var devHttp = Environment.GetEnvironmentVariable(EnvDevListenHttp);
        if (string.IsNullOrWhiteSpace(devHttp))
        {
            throw new InvalidOperationException($"未设置 {EnvAppSocket}; 若需脱离内核进行本地开发调试, 请显式设置回环地址 {EnvDevListenHttp}=http://127.0.0.1:<port>");
        }

        var port = ParseStrictLoopbackHttpPort(devHttp);
        var builder = WebApplication.CreateSlimBuilder(args);
        builder.Services.AddHttpContextAccessor();
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Listen(IPAddress.Loopback, port);
        });
        return builder;
    }

    /// <summary>
    /// 注册零反射 JSON 源生成序列化链, MistyBerryAppRuntime 运行时元数据与内核 SDK 客户端依赖注入服务
    /// </summary>
    /// <param name="builder">Web 应用构建器</param>
    /// <param name="jsonContexts">业务自定义源生成 JSON 序列化上下文集合</param>
    /// <returns>已完成服务注册的同一构建器实例</returns>
    public static WebApplicationBuilder AddMistyBerryApp(
        this WebApplicationBuilder builder,
        params JsonSerializerContext[] jsonContexts)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddHttpContextAccessor();

        var contexts = jsonContexts ?? [];
        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            var chain = options.SerializerOptions.TypeInfoResolverChain;
            var insertIndex = 0;
            foreach (var context in contexts)
            {
                if (context is not null && !chain.Contains(context))
                {
                    chain.Insert(insertIndex++, context);
                }
            }

            if (!chain.Contains(MistyBerryAppSdkJsonContext.Default))
            {
                chain.Insert(insertIndex, MistyBerryAppSdkJsonContext.Default);
            }
        });

        var runtime = ResolveRuntimeFromEnvironment();
        builder.Services.TryAddSingleton(runtime);

        if (runtime.IsKernelHosted)
        {
            builder.Services.TryAddSingleton(_ => MistyBerryKernelSdkClient.CreateFromEnvironment());
            builder.Services.TryAddSingleton<IMistyBerryKernelSdkClient>(sp => sp.GetRequiredService<MistyBerryKernelSdkClient>());
        }
        else
        {
            builder.Services.TryAddSingleton(_ => new FakeMistyBerryKernelSdkClient
            {
                Context = new MistyBerrySdkContextResponse("standalone-dev", "0.3.0", [], runtime.DataDir),
            });
            builder.Services.TryAddSingleton<IMistyBerryKernelSdkClient>(sp => sp.GetRequiredService<FakeMistyBerryKernelSdkClient>());
        }

        return builder;
    }

    /// <summary>
    /// 挂载 MistyBerry 网关调用身份提取与双语结构化异常拦截中间件
    /// </summary>
    /// <param name="app">已构建的 WebApplication 实例</param>
    /// <param name="options">可选网关行为配置</param>
    /// <returns>已挂载网关管线的同一 WebApplication 实例</returns>
    public static WebApplication UseMistyBerryGateway(
        this WebApplication app,
        MistyBerryGatewayOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        var effective = options ?? new MistyBerryGatewayOptions();
        if (effective.EnableWebSockets)
        {
            app.UseWebSockets();
        }

        app.Use(async (context, next) =>
        {
            try
            {
                if (TryExtractCaller(context, out var caller))
                {
                    context.Features.Set(caller);
                }
                else if (effective.RequireCallerByDefault && !IsAnonymousRequestAllowed(context, effective))
                {
                    throw new UnauthorizedAccessException("缺少有效的 MistyBerry 内核网关身份头");
                }

                await next(context).ConfigureAwait(false);
            }
            catch (UnauthorizedAccessException)
            {
                if (context.Response.HasStarted)
                {
                    throw;
                }

                await WriteErrorAsync(
                    context,
                    StatusCodes.Status401Unauthorized,
                    "caller_required",
                    Localize(context, "缺少有效的 MistyBerry 调用方身份认证上下文", "Valid MistyBerry caller identity context is required"))
                    .ConfigureAwait(false);
            }
            catch (MistyBerrySdkException ex)
            {
                if (context.Response.HasStarted)
                {
                    throw;
                }

                var statusCode = ex.StatusCode is >= 400 and <= 599
                    ? ex.StatusCode
                    : StatusCodes.Status502BadGateway;
                var errorCode = !string.IsNullOrWhiteSpace(ex.ErrorCode)
                    ? ex.ErrorCode
                    : $"http_{statusCode}";
                var message = !string.IsNullOrWhiteSpace(ex.Message)
                    ? ex.Message
                    : Localize(context, "调用 MistyBerry 内核系统能力失败", "MistyBerry kernel SDK call failed");
                await WriteErrorAsync(context, statusCode, errorCode, message).ConfigureAwait(false);
            }
            catch (HttpRequestException)
            {
                if (context.Response.HasStarted)
                {
                    throw;
                }

                await WriteErrorAsync(
                    context,
                    StatusCodes.Status502BadGateway,
                    "sdk_unavailable",
                    Localize(context, "无法连接 MistyBerry 内核系统能力网关", "MistyBerry kernel SDK gateway is unavailable"))
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!context.RequestAborted.IsCancellationRequested)
            {
                if (context.Response.HasStarted)
                {
                    throw;
                }

                await WriteErrorAsync(
                    context,
                    StatusCodes.Status504GatewayTimeout,
                    "sdk_timeout",
                    Localize(context, "调用 MistyBerry 内核或下游服务超时", "MistyBerry kernel or upstream operation timed out"))
                    .ConfigureAwait(false);
            }
        });

        return app;
    }

    /// <summary>
    /// 从当前 HTTP 请求上下文获取已缓存或即时核验的 MistyBerry 调用方身份快照
    /// </summary>
    /// <param name="context">当前 HTTP 请求上下文</param>
    /// <returns>已认证的调用方身份快照</returns>
    public static MistyBerryCallerIdentity GetMistyBerryCaller(this HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Features.Get<MistyBerryCallerIdentity>() is { } existing)
        {
            return existing;
        }

        var caller = RequireCaller(context);
        context.Features.Set(caller);
        return caller;
    }

    /// <summary>
    /// 为路由端点附加 OS 管理员权限核验过滤器, 非管理员请求统一返回 403 auth_admin_required
    /// </summary>
    /// <typeparam name="TBuilder">端点约定构建器类型</typeparam>
    /// <param name="builder">目标路由端点构建器</param>
    /// <returns>已附加管理员核验过滤器的路由构建器</returns>
    public static TBuilder RequireMistyBerryAdmin<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddEndpointFilter(async (invocationContext, next) =>
        {
            var httpContext = invocationContext.HttpContext;
            var caller = httpContext.GetMistyBerryCaller();
            if (!caller.IsAdmin)
            {
                var error = new MistyBerrySdkErrorResponse(
                    "auth_admin_required",
                    Localize(httpContext, "需要管理员权限", "Administrator privileges are required"));
                return Results.Json(
                    error,
                    MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse,
                    statusCode: StatusCodes.Status403Forbidden);
            }

            return await next(invocationContext).ConfigureAwait(false);
        });
        return builder;
    }

    /// <summary>
    /// 为高危路由端点附加短时 Sudo 提权状态核验过滤器, 未提权请求统一返回 403 sudo_elevation_required
    /// </summary>
    /// <typeparam name="TBuilder">端点约定构建器类型</typeparam>
    /// <param name="builder">目标路由端点构建器</param>
    /// <returns>已附加 Sudo 提权核验过滤器的路由构建器</returns>
    public static TBuilder RequireMistyBerrySudo<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddEndpointFilter(async (invocationContext, next) =>
        {
            var httpContext = invocationContext.HttpContext;
            var caller = httpContext.GetMistyBerryCaller();
            if (!caller.SudoActive)
            {
                var error = new MistyBerrySdkErrorResponse(
                    "sudo_elevation_required",
                    Localize(httpContext, "需要 Sudo 提权确认", "Sudo elevation is required"));
                return Results.Json(
                    error,
                    MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse,
                    statusCode: StatusCodes.Status403Forbidden);
            }

            return await next(invocationContext).ConfigureAwait(false);
        });
        return builder;
    }

    /// <summary>
    /// 挂载强类型软件包安装, 升级, 卸载与进程关闭生命周期 POST 回调端点
    /// </summary>
    /// <param name="endpoints">端点路由构建器</param>
    /// <param name="onInstall">可选首次安装回调处理器</param>
    /// <param name="onUpgrade">可选版本升级回调处理器</param>
    /// <param name="onUninstall">可选卸载前清理回调处理器</param>
    /// <param name="onShutdown">可选进程优雅关闭回调处理器</param>
    /// <param name="paths">可选与 manifest.json backend.hooks 对应的自定义路径配置</param>
    /// <returns>已完成生命周期路由注册的端点构建器</returns>
    public static IEndpointRouteBuilder MapMistyBerryLifecycleHooks(
        this IEndpointRouteBuilder endpoints,
        Func<HttpContext, CancellationToken, Task>? onInstall = null,
        Func<HttpContext, CancellationToken, Task>? onUpgrade = null,
        Func<HttpContext, CancellationToken, Task>? onUninstall = null,
        Func<HttpContext, CancellationToken, Task>? onShutdown = null,
        MistyBerryAppLifecycleHooks? paths = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        MapSingleLifecycleHook(endpoints, paths?.OnInstallPath ?? DefaultInstallHookPath, onInstall);
        MapSingleLifecycleHook(endpoints, paths?.OnUpgradePath ?? DefaultUpgradeHookPath, onUpgrade);
        MapSingleLifecycleHook(endpoints, paths?.OnUninstallPath ?? DefaultUninstallHookPath, onUninstall);
        MapSingleLifecycleHook(endpoints, paths?.OnShutdownPath ?? DefaultShutdownHookPath, onShutdown);
        return endpoints;
    }

    /// <summary>
    /// 按 MistyBerry File 文件库契约挂载 GET &lt;pathPrefix&gt;/roots 端点并强制核验前台在途调用身份与零反射序列化
    /// </summary>
    /// <param name="endpoints">端点路由构建器</param>
    /// <param name="pathPrefix">与 manifest.json services.pathPrefix 一致的服务路径前缀</param>
    /// <param name="handler">按当前在途用户返回授权目录列表的异步回调</param>
    /// <returns>已注册的文件库 roots 路由端点约定构建器</returns>
    public static IEndpointConventionBuilder MapMistyBerryFileLibrary(
        this IEndpointRouteBuilder endpoints,
        string pathPrefix,
        Func<HttpContext, MistyBerryCallerIdentity, CancellationToken, Task<IReadOnlyList<MistyBerryFileLibraryRoot>>> handler)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(pathPrefix);
        ArgumentNullException.ThrowIfNull(handler);

        var normalized = "/" + pathPrefix.Trim().Trim('/');
        if (normalized == "/")
        {
            throw new ArgumentException("文件库路径前缀不能为空根路径", nameof(pathPrefix));
        }

        var route = normalized.EndsWith("/roots", StringComparison.Ordinal)
            ? normalized
            : $"{normalized}/roots";

        return endpoints.MapGet(route, (RequestDelegate)(async context =>
        {
            var caller = context.GetMistyBerryCaller();
            if (caller.AccountId <= 0 ||
                context.Request.Headers.ContainsKey(HeaderDelegatedTaskToken) ||
                !context.Request.Headers.ContainsKey(HeaderTraceId))
            {
                await WriteErrorAsync(
                    context,
                    StatusCodes.Status403Forbidden,
                    "foreground_caller_required",
                    Localize(context, "文件库目录仅允许前台在途用户会话查询", "File library roots require a foreground user session"))
                    .ConfigureAwait(false);
                return;
            }

            context.Response.Headers.CacheControl = "no-store";
            var roots = await handler(context, caller, context.RequestAborted).ConfigureAwait(false) ?? [];
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/json; charset=utf-8";
            var payload = JsonSerializer.SerializeToUtf8Bytes(
                roots,
                MistyBerryAppSdkJsonContext.Default.IReadOnlyListMistyBerryFileLibraryRoot);
            await context.Response.Body.WriteAsync(payload, context.RequestAborted).ConfigureAwait(false);
        }));
    }

    /// <summary>
    /// 从当前 HTTP 请求头解析由 MistyBerry.Kernel 网关注入的已认证用户身份
    /// </summary>
    /// <param name="context">当前 HTTP 请求上下文</param>
    /// <returns>解析成功的调用方身份快照</returns>
    public static MistyBerryCallerIdentity RequireCaller(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!TryExtractCaller(context, out var caller))
        {
            throw new UnauthorizedAccessException("缺少有效的 MistyBerry 内核网关身份头");
        }

        return caller;
    }

    /// <summary>
    /// 按指定 Unix 域套接字路径清理残留文件并创建绑定 Kestrel UDS 的构建器
    /// </summary>
    /// <param name="args">命令行参数</param>
    /// <param name="socketPath">监听套接字路径</param>
    /// <returns>已配置 Unix Socket 监听的构建器</returns>
    private static WebApplicationBuilder CreateUnixSocketBuilderCore(string[] args, string socketPath)
    {
        var fullSocketPath = Path.GetFullPath(socketPath);
        var socketDir = Path.GetDirectoryName(fullSocketPath);
        if (!string.IsNullOrEmpty(socketDir))
        {
            Directory.CreateDirectory(socketDir);
        }

        if (File.Exists(fullSocketPath))
        {
            File.Delete(fullSocketPath);
        }

        var builder = WebApplication.CreateSlimBuilder(args);
        builder.Services.AddHttpContextAccessor();
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.ListenUnixSocket(fullSocketPath);
        });
        return builder;
    }

    /// <summary>
    /// 严格校验独立本地开发 HTTP 监听地址仅允许 127.0.0.1 或 localhost 回环主机
    /// </summary>
    /// <param name="rawAddress">环境变量 MISTYBERRY_DEV_LISTEN_HTTP 原始值</param>
    /// <returns>通过回环安全校验的监听端口号</returns>
    private static int ParseStrictLoopbackHttpPort(string rawAddress)
    {
        var trimmed = rawAddress.Trim();
        var normalized = trimmed.Contains("://", StringComparison.Ordinal)
            ? trimmed
            : "http://" + trimmed;
        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            uri.PathAndQuery != "/" ||
            !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new InvalidOperationException($"{EnvDevListenHttp} 格式无效, 仅支持 http://127.0.0.1:<port> 或 http://localhost:<port>");
        }

        var isLoopbackHost = string.Equals(uri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase);
        if (!isLoopbackHost)
        {
            throw new InvalidOperationException($"{EnvDevListenHttp} 严禁绑定非回环地址 '{uri.Host}', 仅允许 127.0.0.1 或 localhost");
        }

        var portText = ExtractExplicitPort(normalized);
        if (portText is null || !int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 0 or > 65535)
        {
            throw new InvalidOperationException($"{EnvDevListenHttp} 必须显式指定 0 到 65535 之间的有效端口号");
        }

        return port;
    }

    /// <summary>
    /// 从规范化 http://host:port 字符串中提取显式端口文本以支持端口 0 与标准端口区分
    /// </summary>
    /// <param name="normalizedUrl">带 http:// 前缀的地址文本</param>
    /// <returns>冒号后的端口数字文本, 未显式指定时返回空值</returns>
    private static string? ExtractExplicitPort(string normalizedUrl)
    {
        var authority = normalizedUrl["http://".Length..].TrimEnd('/');
        var colon = authority.LastIndexOf(':');
        if (colon <= 0 || colon == authority.Length - 1)
        {
            return null;
        }

        return authority[(colon + 1)..];
    }

    /// <summary>
    /// 从当前环境变量解析软件运行时目录, 托管状态与资源配额快照
    /// </summary>
    /// <returns>构建好的运行时环境描述对象</returns>
    private static MistyBerryAppRuntime ResolveRuntimeFromEnvironment()
    {
        var instanceToken = Environment.GetEnvironmentVariable(EnvInstanceToken);
        var isKernelHosted = !string.IsNullOrWhiteSpace(instanceToken);

        var rawDataDir = Environment.GetEnvironmentVariable(EnvAppDataDir);
        var dataDir = !string.IsNullOrWhiteSpace(rawDataDir)
            ? Path.GetFullPath(rawDataDir)
            : Path.Combine(Path.GetTempPath(), "mistyberry-app-dev-data");
        Directory.CreateDirectory(dataDir);

        int? maxMemoryMb = null;
        var rawMemory = Environment.GetEnvironmentVariable(EnvMaxMemoryMb);
        if (!string.IsNullOrWhiteSpace(rawMemory) &&
            int.TryParse(rawMemory, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMemory) &&
            parsedMemory > 0)
        {
            maxMemoryMb = parsedMemory;
        }

        var rawQuotaMode = Environment.GetEnvironmentVariable(EnvResourceQuotaMode);
        var quotaMode = !string.IsNullOrWhiteSpace(rawQuotaMode)
            ? rawQuotaMode.Trim()
            : (isKernelHosted ? "hosted" : "standalone-dev");

        return new MistyBerryAppRuntime(dataDir, isKernelHosted, maxMemoryMb, quotaMode);
    }

    /// <summary>
    /// 尝试从请求头提取合法的正数账号调用方身份, 缺失或非法时返回 false
    /// </summary>
    /// <param name="context">当前 HTTP 请求上下文</param>
    /// <param name="caller">解析成功时输出的身份快照</param>
    /// <returns>头信息完整合法时返回 true</returns>
    private static bool TryExtractCaller(HttpContext context, out MistyBerryCallerIdentity caller)
    {
        var headers = context.Request.Headers;
        if (!headers.TryGetValue(HeaderAccountId, out var rawId) ||
            !long.TryParse(rawId.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var accountId) ||
            accountId <= 0)
        {
            caller = null!;
            return false;
        }

        var username = headers.TryGetValue(HeaderUsername, out var rawUser) && !string.IsNullOrWhiteSpace(rawUser)
            ? rawUser.ToString()
            : "unknown";

        uint? linuxUid = null;
        if (headers.TryGetValue(HeaderLinuxUid, out var rawUid) &&
            uint.TryParse(rawUid.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedUid))
        {
            linuxUid = parsedUid;
        }

        var isAdmin = headers.TryGetValue(HeaderIsAdmin, out var rawAdmin) &&
                      string.Equals(rawAdmin.ToString(), "1", StringComparison.Ordinal);
        var sudoActive = headers.TryGetValue(HeaderSudoActive, out var rawSudo) &&
                         string.Equals(rawSudo.ToString(), "1", StringComparison.Ordinal);
        var traceId = headers.TryGetValue(HeaderTraceId, out var rawTrace) && !string.IsNullOrWhiteSpace(rawTrace)
            ? rawTrace.ToString()
            : context.TraceIdentifier;

        caller = new MistyBerryCallerIdentity(accountId, username, linuxUid, isAdmin, sudoActive, traceId);
        return true;
    }

    /// <summary>
    /// 判断当前请求是否命中显式标记 AllowAnonymous 的端点或配置的匿名回调路径
    /// </summary>
    /// <param name="context">当前 HTTP 请求上下文</param>
    /// <param name="options">网关配置项</param>
    /// <returns>允许免用户身份头进入时返回 true</returns>
    private static bool IsAnonymousRequestAllowed(HttpContext context, MistyBerryGatewayOptions options)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            return true;
        }

        if (options.AnonymousPaths is { Count: > 0 })
        {
            var requestPath = context.Request.Path.Value ?? string.Empty;
            foreach (var allowed in options.AnonymousPaths)
            {
                if (!string.IsNullOrWhiteSpace(allowed) &&
                    string.Equals(requestPath, allowed, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 注册单个可选的生命周期 POST 钩子端点并标记 AllowAnonymous 供内核管理器直接回调
    /// </summary>
    /// <param name="endpoints">端点路由构建器</param>
    /// <param name="path">回调路径</param>
    /// <param name="callback">可选处理委托, 为空时不注册路由</param>
    private static void MapSingleLifecycleHook(
        IEndpointRouteBuilder endpoints,
        string path,
        Func<HttpContext, CancellationToken, Task>? callback)
    {
        if (callback is null)
        {
            return;
        }

        var normalized = "/" + path.Trim().TrimStart('/');
        endpoints.MapPost(normalized, (RequestDelegate)(async context =>
        {
            await callback(context, context.RequestAborted).ConfigureAwait(false);
            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status204NoContent;
            }
        })).AllowAnonymous();
    }

    /// <summary>
    /// 按请求 Accept-Language 首选语言在中文默认文案与英文文案之间执行本地化选择
    /// </summary>
    /// <param name="context">当前 HTTP 请求上下文</param>
    /// <param name="zhMessage">简体中文默认文案</param>
    /// <param name="enMessage">英文文案</param>
    /// <returns>匹配当前语言偏好的文案文本</returns>
    private static string Localize(HttpContext context, string zhMessage, string enMessage) =>
        PrefersEnglish(context) ? enMessage : zhMessage;

    /// <summary>
    /// 解析 Accept-Language 请求头权重判断调用方是否优先偏好英文而非默认中文
    /// </summary>
    /// <param name="context">当前 HTTP 请求上下文</param>
    /// <returns>首选英文时返回 true, 默认或首选中文时返回 false</returns>
    private static bool PrefersEnglish(HttpContext context)
    {
        var raw = context.Request.Headers.AcceptLanguage.ToString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        double bestZh = -1;
        double bestEn = -1;
        int firstZhOrder = int.MaxValue;
        int firstEnOrder = int.MaxValue;
        var parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            var segments = parts[i].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (segments.Length == 0)
            {
                continue;
            }

            var lang = segments[0];
            var quality = 1.0;
            for (var j = 1; j < segments.Length; j++)
            {
                if (segments[j].StartsWith("q=", StringComparison.OrdinalIgnoreCase) &&
                    double.TryParse(segments[j][2..], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedQ))
                {
                    quality = Math.Clamp(parsedQ, 0.0, 1.0);
                }
            }

            if (quality <= 0)
            {
                continue;
            }

            if (lang.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                if (quality > bestEn)
                {
                    bestEn = quality;
                    firstEnOrder = Math.Min(firstEnOrder, i);
                }
            }
            else if (lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            {
                if (quality > bestZh)
                {
                    bestZh = quality;
                    firstZhOrder = Math.Min(firstZhOrder, i);
                }
            }
        }

        if (bestEn < 0)
        {
            return false;
        }

        if (bestZh < 0)
        {
            return true;
        }

        if (Math.Abs(bestEn - bestZh) > 1e-6)
        {
            return bestEn > bestZh;
        }

        return firstEnOrder < firstZhOrder;
    }

    /// <summary>
    /// 使用零反射源生成上下文向 HTTP 响应写出统一 MistyBerrySdkErrorResponse JSON 载荷
    /// </summary>
    /// <param name="context">当前 HTTP 请求上下文</param>
    /// <param name="statusCode">HTTP 状态码</param>
    /// <param name="code">稳定机器错误码</param>
    /// <param name="message">已本地化的可读错误描述</param>
    /// <returns>异步写出完成任务</returns>
    private static async Task WriteErrorAsync(HttpContext context, int statusCode, string code, string message)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        var bytes = JsonSerializer.SerializeToUtf8Bytes(
            new MistyBerrySdkErrorResponse(code, message),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse);
        await context.Response.Body.WriteAsync(bytes, CancellationToken.None).ConfigureAwait(false);
    }
}
