using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MistyBerry.AppSdk;
using MistyBerry.Crypto;
using MistyBerry.Kernel.Configuration;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Core;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;
using Microsoft.Win32.SafeHandles;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 仅通过本地套接字向已授权的软件实例提供内核服务
/// </summary>
public sealed partial class KernelSdkSocketHost : IHostedService, IAsyncDisposable
{
    /// <summary>
    /// 提供 SDK 套接字及内核运行环境配置
    /// </summary>
    private readonly KernelOptions options;

    /// <summary>
    /// 后端实例注册表
    /// </summary>
    private readonly AppProcessSupervisor supervisor;

    /// <summary>
    /// 软件授权数据库
    /// </summary>
    private readonly SqliteDatabase coreDb;

    /// <summary>
    /// 供通知接口读写的运维数据库
    /// </summary>
    private readonly SqliteDatabase opsDb;

    /// <summary>
    /// 供模型调用和预算核算使用的数据库
    /// </summary>
    private readonly SqliteDatabase aiDb;

    /// <summary>
    /// 密钥保管服务
    /// </summary>
    private readonly SecretVaultService secretVault;

    /// <summary>
    /// 上游模型客户端
    /// </summary>
    private readonly HttpClient externalHttp;

    /// <summary>
    /// 单次加密票据存储
    /// </summary>
    private readonly OneTimeTicketStore ticketStore;

    /// <summary>
    /// 按月分片写入 SDK 调用审计的存储服务
    /// </summary>
    private readonly RollingAuditStore auditStore;

    /// <summary>
    /// 宿主机本机 CLI 引擎托管服务
    /// </summary>
    private readonly AiCliService? aiCli;

    /// <summary>
    /// 外部通知与 Telegram 投递服务
    /// </summary>
    private readonly TelegramNotificationService? telegram;

    /// <summary>
    /// 记录 SDK 套接字服务生命周期及请求故障
    /// </summary>
    private readonly ILogger<KernelSdkSocketHost> logger;

    /// <summary>
    /// 持久化内核事件总线
    /// </summary>
    private readonly KernelEventBus bus;

    /// <summary>
    /// 任务级签名 MCP 能力票据管理器
    /// </summary>
    private readonly McpTicketManager mcpTickets;

    /// <summary>
    /// 不透明出站密钥代理
    /// </summary>
    private readonly SentinelSecretProxy secretProxy;

    /// <summary>
    /// 零反射静态多工具 MCP 网关
    /// </summary>
    private readonly McpStaticGateway mcpGateway;

    /// <summary>
    /// 独立套接字宿主
    /// </summary>
    private WebApplication? host;

    /// <summary>
    /// 获取持久化内核事件总线供内核内部发射器与测试调用
    /// </summary>
    internal KernelEventBus EventBus => bus;

    /// <summary>
    /// 可选桌面内存实时广播中心, 用于站内信与 AI 用量即时推送
    /// </summary>
    internal DesktopRealtimeHub? RealtimeHub { get; set; }

    /// <summary>
    /// 获取任务级 MCP 能力票据管理器
    /// </summary>
    internal McpTicketManager TicketManager => mcpTickets;

    /// <summary>
    /// 获取不透明出站密钥代理服务
    /// </summary>
    internal SentinelSecretProxy SecretProxy => secretProxy;

    /// <summary>
    /// 获取静态零反射 MCP 网关服务
    /// </summary>
    internal McpStaticGateway McpGateway => mcpGateway;

    /// <summary>
    /// 从容器解析内核内部依赖
    /// </summary>
    /// <param name="services">内核服务容器</param>
    public KernelSdkSocketHost(IServiceProvider services)
        : this(services.GetRequiredService<KernelOptions>(), services.GetRequiredService<AppProcessSupervisor>(),
            services.GetRequiredService<SqliteDatabase>(), services.GetRequiredKeyedService<SqliteDatabase>("Ops"),
            services.GetRequiredKeyedService<SqliteDatabase>("Ai"), services.GetRequiredService<SecretVaultService>(),
            services.GetRequiredService<HttpClient>(), services.GetRequiredService<RollingAuditStore>(),
            services.GetRequiredService<ILogger<KernelSdkSocketHost>>(),
            services.GetService<MasterKeyProvider>()?.Tickets, services.GetRequiredService<MistyBerry.HostBridge.ITidalExecutionGate>())
    {
        candidateAdapters = CreateAdapters(services.GetServices<IAiCandidateAdapter>());
        fileGrants = services.GetRequiredService<FileGrantStore>();
        agent = services.GetRequiredService<MistyBerry.HostBridge.IMistyBerryHostBridge>();
        ticketStore = services.GetRequiredService<OneTimeTicketStore>();
        aiCli = services.GetRequiredService<AiCliService>();
        telegram = services.GetService<TelegramNotificationService>();
    }

    /// <summary>
    /// 配置内核套接字服务
    /// </summary>
    /// <param name="options">内核配置</param>
    /// <param name="supervisor">进程监管器</param>
    /// <param name="coreDb">核心数据库</param>
    /// <param name="opsDb">运维数据库</param>
    /// <param name="aiDb">模型数据库</param>
    /// <param name="secretVault">密钥保管服务</param>
    /// <param name="externalHttp">外部客户端</param>
    /// <param name="auditStore">审计库</param>
    /// <param name="logger">服务日志</param>
    /// <param name="ticketSigningKey">可选票据签名密钥</param>
    /// <param name="executionGate">内核共享门控, 直接构造时使用相同的默认配置</param>
    /// <param name="hostBridge">可选宿主机特权守护桥接客户端, 供非容器直接构造单测注入</param>
    internal KernelSdkSocketHost(KernelOptions options, AppProcessSupervisor supervisor, SqliteDatabase coreDb,
        [FromKeyedServices("Ops")] SqliteDatabase opsDb, [FromKeyedServices("Ai")] SqliteDatabase aiDb,
        SecretVaultService secretVault, HttpClient externalHttp, RollingAuditStore auditStore,
        ILogger<KernelSdkSocketHost> logger, byte[]? ticketSigningKey = null, MistyBerry.HostBridge.ITidalExecutionGate? executionGate = null,
        MistyBerry.HostBridge.IMistyBerryHostBridge? hostBridge = null)
    {
        this.options = options;
        this.supervisor = supervisor;
        this.coreDb = coreDb;
        this.opsDb = opsDb;
        this.aiDb = aiDb;
        this.secretVault = secretVault;
        this.externalHttp = externalHttp;
        this.auditStore = auditStore;
        this.logger = logger;
        agent = hostBridge;
        tidalGate = executionGate ?? CreateBatchGate();
        var keyBytes = ticketSigningKey is { Length: >= 16 } ? ticketSigningKey : RandomNumberGenerator.GetBytes(32);
        ticketStore = new OneTimeTicketStore(keyBytes);
        bus = new KernelEventBus(opsDb);
        mcpTickets = new McpTicketManager(opsDb, keyBytes);
        secretProxy = new SentinelSecretProxy(secretVault, externalHttp);
        mcpGateway = new McpStaticGateway(mcpTickets, bus, secretProxy, opsDb, auditStore);
        supervisor.RegisterAppStoppedHook(CleanupIsolatedUnitsForAppAsync);
    }

    /// <summary>
    /// 启动仅绑定私有套接字的接口
    /// </summary>
    /// <param name="cancellationToken">取消信号</param>
    /// <returns>启动任务</returns>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await RecoverReservationsAsync(cancellationToken);
        var socket = options.KernelSdkSocketPath;
        Directory.CreateDirectory(options.RuntimeSocketsDirectory);
        File.Delete(socket);
        var builder = WebApplication.CreateSlimBuilder();
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(server => server.ListenUnixSocket(socket));
        var app = builder.Build();
        host = app;
        try
        {
            app.UseWebSockets(new WebSocketOptions
            {
                KeepAliveInterval = TimeSpan.FromSeconds(25),
            });
            app.Use(async (HttpContext context, RequestDelegate next) =>
            {
                var raw = context.Request.Headers.Authorization.ToString();
                if (!raw.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
                    !supervisor.TryResolveInstanceToken(raw[7..], out var id, out var version, out var directory))
                {
                    await Error(context, 401, "sdk_unauthorized").ExecuteAsync(context);
                    return;
                }

                context.Items[typeof(MistyBerrySdkContextResponse)] = new MistyBerrySdkContextResponse(id, version, [], directory);
                await next(context);
            });

            var routes = app.MapGroup("/sdk/v1");
            MapExtended(routes);
            MapV2Endpoints(routes);
            MapIsolatedUnits(routes);
            MapHostNetworkSdk(routes);
            routes.MapGet("/context", Handle(null, ContextAsync));
            routes.MapGet("/secrets/{**secretKey}", Handle("secrets.read", SecretAsync));
            routes.MapPost("/notifications/send", Handle("notifications.send", NotifyAsync));
            routes.MapPost("/ai/candidates", Handle("ai.invoke", CandidatesAsync));
            routes.MapPost("/ai/chat", Handle("ai.invoke", ChatAsync));
            routes.MapGet("/workspace/list", Handle("workspace.read", (context, _) => WorkspaceAsync(context, list: true)));
            routes.MapGet("/workspace/text", Handle("workspace.read", (context, _) => WorkspaceAsync(context, list: false)));
            routes.MapPut("/workspace/text", Handle("workspace.rw", (context, _) => WorkspaceAsync(context, list: false)));
            await app.StartAsync(cancellationToken);
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(socket, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// 停止监听并删除套接字
    /// </summary>
    /// <param name="cancellationToken">停止信号</param>
    /// <returns>停止任务</returns>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        foreach (var pair in terminals)
        {
            if (terminals.TryRemove(pair.Key, out var terminal))
            {
                await terminal.Session.DisposeAsync();
            }
        }
        await CleanupAllIsolatedUnitsAsync(cancellationToken).ConfigureAwait(false);
        var app = Interlocked.Exchange(ref host, null);
        if (app != null)
        {
            try
            {
                await app.StopAsync(cancellationToken);
            }
            finally
            {
                await app.DisposeAsync();
                File.Delete(options.KernelSdkSocketPath);
            }
        }
    }

    /// <summary>
    /// 释放套接字宿主
    /// </summary>
    /// <returns>释放任务</returns>
    public async ValueTask DisposeAsync() => await StopAsync(CancellationToken.None);

    /// <summary>
    /// 生成双语接口错误
    /// </summary>
    /// <param name="context">请求上下文</param>
    /// <param name="status">响应状态</param>
    /// <param name="code">错误代码</param>
    /// <returns>错误响应</returns>
    private static IResult Error(HttpContext context, int status, string code)
    {
        var (zh, en) = code switch
        {
            "sdk_unauthorized" => ("实例令牌无效", "Invalid instance token"),
            "capability_denied" => ("软件未获此能力授权", "Capability denied"),
            "not_found" => ("资源不存在", "Resource not found"),
            "path_forbidden" => ("路径不允许访问", "Path forbidden"),
            "file_too_large" => ("文件过大", "File too large"),
            "ai_upstream_failed" => ("模型服务调用失败", "Model service failed"),
            "sdk_failed" => ("内核请求失败", "Kernel request failed"),
            "sudo_elevation_required" => ("需要 Sudo 提权确认", "Sudo elevation is required"),
            "workspace_file_locked" => ("文件已被其他应用锁定", "File is locked by another application"),
            "workspace_etag_conflict" => ("文件已被外部修改，请重新加载", "File modified externally, reload required"),
            "workspace_invalid_path" => ("工作区路径无效或受保护", "Workspace path is invalid or protected"),
            "task_not_found" => ("任务不存在", "Task not found"),
            "service_not_found" => ("目标软件服务不存在或未启用", "Target app service not found or unavailable"),
            "app_backend_unavailable" => ("目标软件后端未能按需唤醒或无响应", "Target app backend failed to wake up or did not respond"),
            "topic_forbidden" => ("os.* 系统事件主题仅限内核内部发射器发布", "Topic prefix os.* is reserved for kernel internal emitters"),
            "embedding_model_not_configured" => ("尚未配置可用的向量嵌入模型提供方", "No embedding model provider is configured"),
            "event_cursor_expired" => ("事件游标已过期, 请重新获取快照", "Event cursor expired. Refresh the snapshot."),
            "ai_budget_required" => ("请在有效用户会话中配置调用预算", "An active user and a budget policy are required"),
            "ai_budget_exceeded" => ("已超出当日 AI 消费预算上限", "Daily AI budget limit exceeded"),
            "ai_concurrency_exceeded" => ("已达到 AI 并发调用上限", "AI concurrency limit exceeded"),
            "ai_cli_disabled" => ("该本机 CLI 引擎已在 AI 设置中停用", "CLI engine is disabled in AI settings"),
            "ai_cli_unavailable" => ("宿主机未探测到目标 CLI 可执行文件", "CLI executable was not found on host"),
            "cleanroom_unavailable" => ("宿主机未安装 Bubblewrap 洁净室依赖", "Bubblewrap (bwrap) is required for cleanroom execution"),
            "workspace_required" => ("工作区模式必须提供有效的共享工作区标识", "Workspace mode requires a valid shared workspace ID"),
            "workspace_forbidden" => ("当前账号无权访问指定工作区", "Workspace access is forbidden for the current account"),
            "workspace_not_found" => ("指定共享工作区不存在", "Shared workspace was not found"),
            "secret_access_denied" => ("目标密钥不存在或未对当前软件授权", "Secret reference not found or access denied"),
            "secret_proxy_upstream_failed" => ("出站密钥代理请求上游失败", "Secret proxy upstream request failed"),
            "ticket_not_found" => ("能力票据不存在", "Capability ticket not found"),
            "ticket_invalid" => ("能力票据格式或签名无效", "Capability ticket is invalid"),
            "ticket_expired" => ("能力票据已过期", "Capability ticket has expired"),
            "ticket_revoked" => ("能力票据已被吊销", "Capability ticket has been revoked"),
            "ticket_budget_exceeded" => ("能力票据调用预算已耗尽", "Capability ticket call budget exceeded"),
            "ticket_scope_denied" => ("目标资源超出能力票据授权范围", "Target resource is outside capability ticket scope"),
            "preview_host_required" => ("缺少有效的访问主机头或公开预览源配置", "Valid forwarded host or public preview origin is required"),
            _ => ("请求参数无效", "Invalid request")
        };
        return Results.Json(new MistyBerrySdkErrorResponse(code, KernelLocalizer.Locale(context) == "en-US" ? en : zh),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse, statusCode: status);
    }

    /// <summary>
    /// 逐次核实软件授权
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <param name="capability">能力名称</param>
    /// <param name="ct">取消信号</param>
    /// <returns>是否已授权</returns>
    private Task<bool> HasCapabilityAsync(string appId, string capability, CancellationToken ct) =>
        coreDb.QuerySingleOrDefaultAsync("""
            SELECT EXISTS(SELECT 1 FROM app_capability_grants WHERE app_id=$app AND capability=$cap)
            """, r => r.GetBoolean(0), p =>
        {
            p.AddWithValue("$app", appId);
            p.AddWithValue("$cap", capability);
        }, ct);

    /// <summary>
    /// 执行授权检查与错误转换
    /// </summary>
    /// <param name="capability">所需能力</param>
    /// <param name="action">业务处理函数</param>
    /// <returns>请求处理委托</returns>
    private RequestDelegate Handle(string? capability, Func<HttpContext, MistyBerrySdkContextResponse, Task<IResult>> action) =>
        async context =>
        {
            var identity = (MistyBerrySdkContextResponse)context.Items[typeof(MistyBerrySdkContextResponse)]!;
            var appId = identity.AppId;
            var ct = context.RequestAborted;
            IResult result;
            try
            {
                if (capability != null && !await HasCapabilityAsync(appId, capability, ct) &&
                    !(capability == "workspace.read" && await HasCapabilityAsync(appId, "workspace.rw", ct)) &&
                    !(capability == "workspaces.read" && await HasCapabilityAsync(appId, "workspaces.rw", ct)))
                {
                    await auditStore.RecordAsync("sdk", "capability_denied", $"app:{appId}", null,
                        capability, "denied", context.Request.Path, "unix");
                    result = Error(context, 403, "capability_denied");
                }
                else
                {
                    result = await action(context, identity);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                result = ex switch
                {
                    MistyBerry.HostBridge.HostBridgeException bridge => Error(context, bridge.StatusCode, bridge.ErrorCode),
                    System.Net.Sockets.SocketException => Error(context, 503, "host_bridge_unavailable"),
                    JsonException or ArgumentException or BadHttpRequestException => Error(context, 400, "invalid_request"),
                    UnauthorizedAccessException => Error(context, 403, "path_forbidden"),
                    FileNotFoundException or DirectoryNotFoundException => Error(context, 404, "not_found"),
                    _ => Error(context, 500, "sdk_failed")
                };
                logger.LogDebug("SDK request failed for {AppId} on {Method}", appId, context.Request.Method);
            }

            await result.ExecuteAsync(context);
        };

    /// <summary>
    /// 返回实例信息及实时能力清单
    /// </summary>
    /// <param name="context">请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>实例响应</returns>
    private async Task<IResult> ContextAsync(HttpContext context, MistyBerrySdkContextResponse identity)
    {
        var caps = await coreDb.QueryListAsync("SELECT capability FROM app_capability_grants WHERE app_id=$app ORDER BY capability",
            r => r.GetString(0), p => p.AddWithValue("$app", identity.AppId), context.RequestAborted);
        return Results.Json(identity with { GrantedCapabilities = caps.ToArray() }, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkContextResponse);
    }

    /// <summary>
    /// 按密钥授权名单读取明文
    /// </summary>
    /// <param name="context">请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>密钥响应</returns>
    private async Task<IResult> SecretAsync(HttpContext context, MistyBerrySdkContextResponse identity)
    {
        var rawKey = context.Request.RouteValues["secretKey"] as string;
        var key = string.IsNullOrWhiteSpace(rawKey) ? null : Uri.UnescapeDataString(rawKey);
        if (string.IsNullOrWhiteSpace(key))
        {
            return Error(context, 400, "invalid_request");
        }

        context.Response.Headers.CacheControl = "no-store";
        if (string.Equals(identity.AppId, "host-terminal", StringComparison.Ordinal))
        {
            var caller = supervisor.ResolveCaller(identity.AppId, context.Request.Headers);
            var plaintext = caller is { AccountId: > 0 }
                ? await secretVault.ResolveTerminalSecretRawAsync(
                    key,
                    "account:" + caller.AccountId.ToString(CultureInfo.InvariantCulture),
                    context.RequestAborted)
                : await secretVault.TryResolveReferenceAsync(key, null, context.RequestAborted);
            return plaintext is null
                ? Error(context, 404, "not_found")
                : Results.Json(
                    new MistyBerrySdkSecretResponse(key, plaintext),
                    MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSecretResponse);
        }

        var activeCaller = supervisor.ResolveCaller(identity.AppId, context.Request.Headers);
        var personalScope = activeCaller is { AccountId: > 0 }
            ? "account:" + activeCaller.AccountId.ToString(CultureInfo.InvariantCulture)
            : null;
        var record = await secretVault.ResolveAppSecretAsync(key, identity.AppId, personalScope, context.RequestAborted);
        return record == null ? Error(context, 404, "not_found") :
            Results.Json(new MistyBerrySdkSecretResponse(record.SecretKey, record.Plaintext), MistyBerryAppSdkJsonContext.Default.MistyBerrySdkSecretResponse);
    }

    /// <summary>
    /// 写入软件发出的公共站内信
    /// </summary>
    /// <param name="context">请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>消息编号响应</returns>
    private async Task<IResult> NotifyAsync(HttpContext context, MistyBerrySdkContextResponse identity)
    {
        var ct = context.RequestAborted;
        var input = await JsonSerializer.DeserializeAsync(context.Request.Body, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkNotificationRequest, ct);
        if (string.IsNullOrWhiteSpace(input?.Title) || string.IsNullOrWhiteSpace(input.Body) ||
            input.Severity is not ("info" or "warning" or "critical"))
        {
            return Error(context, 400, "invalid_request");
        }

        var id = SnowflakeId.NewId();
        var createdAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await opsDb.ExecuteWriteAsync("""
            INSERT INTO inbox_messages(id,account_id,severity,source,title,body,is_read,created_at_ms)
            VALUES($id,NULL,$severity,$source,$title,$body,0,$now)
            """, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$severity", input.Severity);
            p.AddWithValue("$source", identity.AppId);
            p.AddWithValue("$title", input.Title);
            p.AddWithValue("$body", input.Body);
            p.AddWithValue("$now", createdAtMs);
        }, ct);
        if (telegram is not null)
        {
            await telegram.DispatchExternalAsync(null, input.Severity, identity.AppId, input.Title, input.Body, ct);
        }
        RealtimeHub?.NotifyInboxChanged(
            null,
            "notification.created",
            new Contracts.InboxMessageDto(
                id.ToString(CultureInfo.InvariantCulture),
                input.Severity,
                identity.AppId,
                input.Title,
                input.Body,
                false,
                createdAtMs));
        return Results.Json(new MistyBerrySdkNotificationResponse(id.ToString(CultureInfo.InvariantCulture)),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkNotificationResponse);
    }

    /// <summary>
    /// 选择模型并记录软件调用的用量和费用
    /// </summary>
    /// <param name="context">请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>模型回复</returns>
    private async Task<IResult> ChatAsync(HttpContext context, MistyBerrySdkContextResponse identity)
    {
        var ct = context.RequestAborted;
        var input = await JsonSerializer.DeserializeAsync(context.Request.Body, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiChatRequest, ct);
        if (input == null || string.IsNullOrWhiteSpace(input.Prompt) && input.Messages is not { Count: > 0 })
        {
            return Error(context, 400, "invalid_request");
        }
        var streaming = context.Request.Path.Value!.EndsWith("/stream", StringComparison.Ordinal);
        var prompt = input.Messages?.LastOrDefault()?.Content ?? input.Prompt;
        string? reason = null;
        IReadOnlyList<MistyBerrySdkAiToolCall>? calls = null;
        var sent = false;
        var route = await aiDb.QuerySingleOrDefaultAsync("""
            SELECT m.logical_name,m.upstream_model,m.input_price_per_1m,m.output_price_per_1m,
                p.protocol,p.base_url,p.secret_key_ref,m.metadata_json
            FROM ai_models m JOIN ai_providers p ON p.id=m.provider_id
            WHERE m.enabled=1 AND p.enabled=1 AND (($name IS NULL AND m.is_default=1) OR m.logical_name=$name)
            ORDER BY m.id DESC LIMIT 1
            """, r => new
            {
                Name = r.GetString(0), Model = r.GetString(1), Input = r.GetString(2), Output = r.GetString(3),
                Protocol = r.GetString(4), Url = r.GetString(5), Key = r.GetNullableString(6), Metadata = r.GetNullableString(7)
            }, p => p.AddWithValue("$name", string.IsNullOrWhiteSpace(input.ModelLogicalName) ? DBNull.Value : input.ModelLogicalName), ct);
        if (route == null)
        {
            return Error(context, 404, "not_found");
        }

        if (input.Messages is { } messages && messages.Any(message => message.Images is { Count: > 0 }) &&
            (!ModelInputs(route.Metadata).Contains("image") || messages.Any(m => m.Images is { Count: > 0 } && m.Role != "user") ||
             !MistyBerrySdkAiImage.Valid(messages.SelectMany(m => m.Images ?? []).ToArray())))
        {
            return Error(context, 400, "invalid_image_input");
        }
        var accountId = supervisor.ResolveAttributionAccountId(identity.AppId, context.Request.Headers);
        var mock = route.Protocol == "mock" || route.Url.StartsWith("mock://", StringComparison.OrdinalIgnoreCase);
        var task = supervisor.BillingTask(identity.AppId, context.Request.Headers);
        if (!mock && task is null && context.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken))
        {
            return Error(context, 403, "ai_budget_required");
        }
        var charge = mock ? null : new AiCharge(route.Name, route.Model, "chat",
            JsonSerializer.SerializeToUtf8Bytes(input, Sdk.MistyBerrySdkAiChatRequest).Length + 1024, route.Input, route.Output, task);
        var gate = await EvaluateAndEnterAiBudgetAsync(identity.AppId, accountId, ct, charge);
        if (!gate.Allowed)
        {
            return Error(context, 429, gate.ErrorCode ?? "ai_budget_exceeded");
        }

        MistyBerrySdkAiChatResponse? result = null;
        string? failureCode = null;
        var watch = Stopwatch.StartNew();
        try
        {
            try
            {
                string reply;
                UpstreamUsage usage;
                if (mock)
                {
                    reply = "Mock: " + string.Concat(prompt.EnumerateRunes().Take(256));
                    usage = new UpstreamUsage((prompt.Length + (input.SystemPrompt?.Length ?? 0) + 3) / 4, (reply.Length + 3) / 4);
                }
                else
                {
                    (reply, usage, calls, reason, sent) = await CompleteAsync(
                        context,
                        route.Url,
                        route.Key,
                        route.Model,
                        input,
                        streaming,
                        gate,
                        ct,
                        ResolveMaxOutputTokenParam(route.Metadata));
                }

                if (!mock && (usage.PromptTokens <= 0 || usage.CompletionTokens < 0))
                {
                    throw new InvalidDataException();
                }
                var cost = (usage.PromptTokens * decimal.Parse(route.Input, CultureInfo.InvariantCulture) +
                    usage.CompletionTokens * decimal.Parse(route.Output, CultureInfo.InvariantCulture)) / 1_000_000m;
                result = new(route.Name, reply, usage.PromptTokens, usage.CompletionTokens, cost.ToString(CultureInfo.InvariantCulture), calls);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or
                InvalidDataException or JsonException or CryptographicException or FormatException or OverflowException or InvalidOperationException)
            {
                failureCode = AiFailureCode(ex, ct.IsCancellationRequested);
                logger.LogWarning("AI chat failed for {AppId}: {FailureCode} after {DurationMs} ms",
                    identity.AppId, failureCode, watch.ElapsedMilliseconds);
            }

            await aiDb.ExecuteWriteAsync("""
                INSERT INTO ai_invocations(id,account_id,caller_source,model_logical_name,upstream_model,prompt_tokens,
                    completion_tokens,cost_decimal,duration_ms,status,error_message,created_at_ms)
                VALUES($id,$account,$actor,$name,$upstream,$prompt,$completion,$cost,$duration,$status,$error,$now)
                ON CONFLICT(id) DO UPDATE SET prompt_tokens=$prompt,completion_tokens=$completion,cost_decimal=$cost,
                    duration_ms=$duration,status=$status,error_message=$error
                WHERE ai_invocations.status='reserved' AND excluded.status='success'
                """, p =>
            {
                p.AddWithValue("$id", gate.InvocationId ?? SnowflakeId.NewId());
                p.AddWithValue("$account", accountId);
                p.AddWithValue("$actor", $"app:{identity.AppId}");
                p.AddWithValue("$name", route.Name);
                p.AddWithValue("$upstream", route.Model);
                p.AddWithValue("$prompt", result?.PromptTokens ?? 0);
                p.AddWithValue("$completion", result?.CompletionTokens ?? 0);
                p.AddWithValue("$cost", result?.CostDecimal ?? "0");
                p.AddWithValue("$duration", watch.ElapsedMilliseconds);
                p.AddWithValue("$status", result == null ? "failed" : "success");
                p.AddWithValue("$error", (object?)failureCode ?? DBNull.Value);
                p.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            });
            RealtimeHub?.PublishTransientInvalidation(
                "ai.usage",
                accountId > 0 ? accountId : null,
                TimeSpan.FromSeconds(2));
        }
        finally
        {
            await FinishAiBudgetAsync(gate, failureCode, watch.ElapsedMilliseconds);
        }

        if (streaming && (result != null || context.Response.HasStarted))
        {
            if (!sent && result != null)
            {
                await SendChunk(context, new(result.Reply), ct);
            }
            await SendChunk(context, new(Done: true, ToolCalls: calls,
                PromptTokens: result?.PromptTokens, CompletionTokens: result?.CompletionTokens, CostDecimal: result?.CostDecimal,
                FinishReason: result == null ? "error" : reason ?? (calls?.Count > 0 ? "tool_calls" : "stop")), ct);
            return Results.Empty;
        }
        return result == null ? Error(context, 502, "ai_upstream_failed") :
            Results.Json(result, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiChatResponse);
    }

    /// <summary>
    /// 工作区文本字节上限
    /// </summary>
    private const int TextLimit = 4 * 1024 * 1024;

    /// <summary>
    /// 严格校验文本编码
    /// </summary>
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>
    /// 调用系统打开文件且禁止跟随末级链接
    /// </summary>
    /// <param name="path">文件路径</param>
    /// <param name="flags">打开标志</param>
    /// <returns>文件描述符</returns>
    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int OpenFile([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    /// <summary>
    /// 固定目录或文件句柄以防路径被并发替换
    /// </summary>
    /// <param name="path">路径</param>
    /// <param name="directory">是否要求目录</param>
    /// <returns>受控文件句柄</returns>
    private static SafeFileHandle OpenPinned(string path, bool directory)
    {
        // Linux x64 的 O_CLOEXEC, O_NOFOLLOW, O_DIRECTORY 和 O_NONBLOCK
        var fd = OpenFile(path, 0x80000 | 0x20000 | (directory ? 0x10000 : 0x800));
        if (fd < 0)
        {
            if (Marshal.GetLastPInvokeError() == 2)
            {
                throw new FileNotFoundException();
            }

            throw new UnauthorizedAccessException();
        }

        return new SafeFileHandle(fd, ownsHandle: true);
    }

    /// <summary>
    /// 在已固定的目录下逐段访问工作区
    /// </summary>
    /// <param name="context">请求上下文</param>
    /// <param name="list">是否列出目录</param>
    /// <returns>目录清单或文本</returns>
    private async Task<IResult> WorkspaceAsync(HttpContext context, bool list)
    {
        var ct = context.RequestAborted;
        var write = HttpMethods.IsPut(context.Request.Method);
        var payload = write ? await JsonSerializer.DeserializeAsync(context.Request.Body,
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkWorkspaceTextPayload, ct) : null;
        var path = write ? payload?.RelativePath : context.Request.Query["path"].ToString();
        if (path == null || Path.IsPathRooted(path) || path.IndexOfAny(['\\', '\0']) >= 0 ||
            (write && payload?.Content == null))
        {
            return Error(context, 403, "path_forbidden");
        }

        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Any(part => part is "." or "..") || (!list && parts.Length == 0))
        {
            return Error(context, 403, "path_forbidden");
        }

        if (write && Utf8.GetByteCount(payload!.Content) > TextLimit)
        {
            return Error(context, 413, "file_too_large");
        }

        var relative = string.Join('/', parts);
        using var parent = OpenWorkspaceDirectory(options.WorkspaceDirectory, parts, list, write);
        var current = $"/proc/self/fd/{parent.DangerousGetHandle()}";
        if (list)
        {
            return Results.Json(ListWorkspaceDirectory(current, relative), MistyBerryAppSdkJsonContext.Default.MistyBerrySdkWorkspaceListResponse);
        }

        var target = Path.Combine(current, parts[^1]);
        if (new FileInfo(target).LinkTarget != null || Directory.Exists(target))
        {
            return Error(context, 403, "path_forbidden");
        }

        string content;
        if (write)
        {
            content = payload!.Content;
            var temp = Path.Combine(current, Path.GetRandomFileName());
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                try
                {
                    await stream.WriteAsync(Utf8.GetBytes(content), ct);
                    await stream.FlushAsync(ct);
                    File.Move(temp, target, overwrite: true);
                }
                catch
                {
                    File.Delete(temp);
                    throw;
                }
            }
        }
        else
        {
            var text = await ReadWorkspaceTextAsync(target, ct);
            if (text is null)
            {
                return Error(context, 413, "file_too_large");
            }

            content = text;
        }

        return Results.Json(new MistyBerrySdkWorkspaceTextPayload(relative, content),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkWorkspaceTextPayload);
    }

    /// <summary>
    /// 从工作区根目录开始逐段固定目录句柄, 拒绝每一级符号链接
    /// </summary>
    /// <param name="workspaceDirectory">工作区根目录</param>
    /// <param name="parts">已验证的相对路径分段</param>
    /// <param name="list">是否包含最后一级目录</param>
    /// <param name="write">是否允许创建缺失的父目录</param>
    /// <returns>由调用方释放的目标目录句柄</returns>
    internal static SafeFileHandle OpenWorkspaceDirectory(string workspaceDirectory, string[] parts, bool list, bool write)
    {
        Directory.CreateDirectory(workspaceDirectory);
        var parent = OpenPinned(workspaceDirectory, true);
        try
        {
            var current = $"/proc/self/fd/{parent.DangerousGetHandle()}";
            for (var i = 0; i < parts.Length - (list ? 0 : 1); i++)
            {
                var next = Path.Combine(current, parts[i]);
                if (write && !Directory.Exists(next) && new DirectoryInfo(next).LinkTarget == null)
                {
                    Directory.CreateDirectory(next);
                }

                var child = OpenPinned(next, true);
                parent.Dispose();
                parent = child;
                current = $"/proc/self/fd/{parent.DangerousGetHandle()}";
            }

            return parent;
        }
        catch
        {
            parent.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 枚举已固定目录中的非链接条目
    /// </summary>
    /// <param name="current">已固定的目录路径</param>
    /// <param name="relative">工作区相对路径</param>
    /// <returns>目录条目列表</returns>
    internal static MistyBerrySdkWorkspaceListResponse ListWorkspaceDirectory(string current, string relative)
    {
        var entries = new DirectoryInfo(current).EnumerateFileSystemInfos()
            .Where(item => item.LinkTarget == null)
            .Select(item => new MistyBerrySdkWorkspaceEntry(item.Name, Path.Combine(relative, item.Name),
                item is DirectoryInfo, item is FileInfo file ? file.Length : 0))
            .OrderByDescending(item => item.IsDirectory).ThenBy(item => item.Name, StringComparer.Ordinal).ToArray();
        return new MistyBerrySdkWorkspaceListResponse(relative, entries);
    }

    /// <summary>
    /// 从已固定目录下安全打开并限量读取工作区文件
    /// </summary>
    /// <param name="target">固定父目录下的文件路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>文件文本, 超出大小限制时返回空值</returns>
    internal static async Task<string?> ReadWorkspaceTextAsync(string target, CancellationToken ct)
    {
        using var handle = OpenPinned(target, false);
        using var stream = new FileStream(handle, FileAccess.Read);
        var length = stream.CanSeek ? stream.Length : long.MaxValue;
        if (length > TextLimit)
        {
            return null;
        }

        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, ct);
        return Utf8.GetString(bytes);
    }
}
