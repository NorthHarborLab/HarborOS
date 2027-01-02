using System.Collections.Concurrent;

namespace MistyBerry.Agent.Server;

/// <summary>
/// 启动独立应用并对接内核转发的请求
/// </summary>
internal static class Program
{
    /// <summary>
    /// 从编译时嵌入的应用清单读取状态接口所用的版本号
    /// </summary>
    /// <returns>当前软件包的发布版本</returns>
    private static string ReadPackageVersion()
    {
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("manifest.json")
            ?? throw new InvalidDataException("Missing embedded manifest");
        using var manifest = JsonDocument.Parse(stream);
        return manifest.RootElement.GetProperty("version").GetString()
            ?? throw new InvalidDataException("Missing package version");
    }

    /// <summary>
    /// 注册受调用者身份保护的工作台与流式接口
    /// </summary>
    /// <param name="args">启动参数</param>
    public static void Main(string[] args)
    {
        var version = ReadPackageVersion();
        var builder = MistyBerryAppHost.CreateAppBuilder(args);
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvAppSocket)))
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvAppDataDir));
            ArgumentException.ThrowIfNullOrWhiteSpace(Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvInstanceToken));
        }

        builder.AddMistyBerryApp(AgentJson.Default);
        using (var app = builder.Build())
        {
            var runtime = app.Services.GetRequiredService<MistyBerryAppRuntime>();
            var sdk = app.Services.GetRequiredService<IMistyBerryKernelSdkClient>();
            using (var db = new Store(runtime.DataDir))
            {
                // 由下层 GetMistyBerryCaller 强制验证所有路由, 保留原有的双语 401 和业务错误映射
                app.UseMistyBerryGateway(new MistyBerryGatewayOptions { RequireCallerByDefault = false });
                app.Use(async (ctx, next) =>
                {
                    try
                    {
                        var caller = ctx.GetMistyBerryCaller();
                        ctx.Features.Set(new Agent(db, sdk, caller.AccountId.ToString(), ctx.RequestAborted));
                        await next(ctx);
                    }
                    catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
                    {
                        ctx.Abort();
                    }
                    catch (Exception ex) when (!ctx.Response.HasStarted)
                    {
                        var en = ctx.Request.Headers.AcceptLanguage.ToString().StartsWith("en", StringComparison.OrdinalIgnoreCase);
                        var (status, code, message) = ex switch
                        {
                            UnauthorizedAccessException => (401, "caller_required", en ? "Open from MistyBerry" : "请从桌面打开"),
                            KeyNotFoundException => (404, "not_found", en ? "Item not found" : "目标不存在"),
                            ArgumentException or JsonException or FormatException or InvalidDataException or System.Xml.XmlException => (400, "invalid_request", en ? "Check request parameters" : "请核对请求参数"),
                            MistyBerrySdkException { ErrorCode: "state_changed" } => (409, "state_changed", en ? "State changed, refresh and retry" : "状态已变化, 请刷新后重试"),
                            MistyBerrySdkException e => (e.StatusCode, e.ErrorCode, e.Message),
                            NotSupportedException => (501, "unsupported", en ? "Unavailable in this package" : "当前软件包不支持此操作"),
                            _ => (500, "agent_error", en ? "Operation failed" : "操作失败")
                        };
                        if (status == 500)
                        {
                            app.Logger.LogError(ex, "Agent request failed");
                        }
                        ctx.Response.StatusCode = status;
                        await Reply(ctx, new JsonObject { ["code"] = code, ["message"] = message });
                    }
                });

                app.MapGet("/libraries/{key}/roots", (RequestDelegate)(async ctx =>
                {
                    var key = Id(ctx, "key");
                    if (key is not ("development" or "work") || !ctx.Request.Headers.ContainsKey(MistyBerryAppHost.HeaderTraceId))
                    {
                        throw new KeyNotFoundException();
                    }
                    ctx.Response.Headers.CacheControl = "no-store";
                    await Reply(ctx, await Service(ctx).LibraryRootsAsync(key == "work"));
                }));
                app.MapGet("/status", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, new JsonObject { ["id"] = "mistyberry-agent", ["version"] = version, ["accountId"] = Service(ctx).Owner });
                }));
                app.MapPost("/dispatch/tasks", (RequestDelegate)(async ctx =>
                {
                    ctx.Response.Headers.CacheControl = "no-store";
                    var created = await Service(ctx).CreateDispatchTaskAsync(await Body(ctx));
                    ctx.Response.StatusCode = created["replayed"]?.GetValue<bool>() == true ? 200 : 201;
                    await Reply(ctx, created);
                }));
                app.MapGet("/dispatch/tasks/{id}", (RequestDelegate)(async ctx =>
                {
                    ctx.Response.Headers.CacheControl = "no-store";
                    await Reply(ctx, await Service(ctx).GetDispatchTaskAsync(Id(ctx)));
                }));
                app.MapGet("/dispatch/tasks/{id}/rework", (RequestDelegate)(async ctx =>
                {
                    ctx.Response.Headers.CacheControl = "no-store";
                    await Reply(ctx, await Service(ctx).GetDispatchTaskReworkAsync(Id(ctx)));
                }));
                app.MapPost("/dispatch/tasks/{id}/cancel", (RequestDelegate)(async ctx =>
                {
                    ctx.Response.Headers.CacheControl = "no-store";
                    await Reply(ctx, await Service(ctx).CancelDispatchTaskAsync(Id(ctx), await Body(ctx)));
                }));
                foreach (var name in new[] { "files.search", "files.stat", "files.locate", "tasks.get" })
                {
                    app.MapPost("/checks/" + name, (RequestDelegate)(async ctx =>
                    {
                        RequireForeground(ctx, true);
                        await Reply(ctx, await Service(ctx).CheckToolAsync(name, await Body(ctx)));
                    }));
                }
                app.MapPost("/tasks/workspace-check", (RequestDelegate)(async ctx =>
                {
                    RequireForeground(ctx, false);
                    if (ctx.Request.ContentLength is > 0 && (await Body(ctx)).Count != 0)
                    {
                        throw new ArgumentException();
                    }
                    await Reply(ctx, await Service(ctx).CheckWorkspacesAsync(ctx.Request.Headers["X-MistyBerry-Workspace-Check"].ToString()));
                }));
                app.MapPost("/photos/search", (RequestDelegate)(async ctx =>
                {
                    RequireForeground(ctx, true);
                    var result = await Service(ctx).ExecuteRequest("media.search", await Body(ctx));
                    if (result["reference"] is not JsonValue reference)
                    {
                        throw new MistyBerrySdkException(409, "state_changed", "Check the request receipt");
                    }

                    await Reply(ctx, new JsonObject { ["reference"] = reference.DeepClone() });
                }));
                app.MapPost("/receipts/locate", (RequestDelegate)(async ctx =>
                {
                    RequireForeground(ctx, true);
                    await Reply(ctx, await Service(ctx).ExecuteRequest("file.locate", await Body(ctx)));
                }));
                app.MapPost("/receipts/status", (RequestDelegate)(async ctx =>
                {
                    RequireForeground(ctx, true);
                    await Reply(ctx, await Service(ctx).ExecuteRequest("session.status", await Body(ctx)));
                }));
                app.MapGet("/receipts/{id}", (RequestDelegate)(async ctx =>
                {
                    RequireForeground(ctx, false);
                    await Reply(ctx, await Service(ctx).ReceiptAsync(Id(ctx), false));
                }));
                app.MapPost("/receipts/{id}/cancel", (RequestDelegate)(async ctx =>
                {
                    RequireForeground(ctx, false);
                    await Reply(ctx, await Service(ctx).ReceiptAsync(Id(ctx), true));
                }));
                app.MapGet("/engines", (RequestDelegate)(async ctx =>
                {
                    var refresh = string.Equals(ctx.Request.Query["refresh"], "true", StringComparison.OrdinalIgnoreCase);
                    await Reply(ctx, await Service(ctx).Engines(
                        ctx.Request.Query["workspaceId"].ToString(),
                        ctx.Request.Query["engine"].ToString(),
                        refresh));
                }));
                app.MapGet("/projects", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, await Service(ctx).Projects());
                }));
                app.MapPost("/projects", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, await Service(ctx).Register(await Body(ctx)));
                }));
                app.MapPut("/projects/{id}", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, await Service(ctx).Register(await Body(ctx), Id(ctx)));
                }));
                app.MapDelete("/projects/{id}", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, await Service(ctx).RemoveWorkspace(Id(ctx), true));
                }));
                app.MapGet("/workspaces", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, await Service(ctx).Workspaces(ctx.Request.Query["projectId"].ToString()));
                }));
                app.MapPost("/workspaces", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, await Service(ctx).CreateWorkspace(await Body(ctx)));
                }));
                app.MapDelete("/workspaces/{id}", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, await Service(ctx).RemoveWorkspace(Id(ctx), false));
                }));
                app.MapGet("/sessions", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, Service(ctx).Sessions(ctx.Request.Query["workspaceId"].ToString()));
                }));
                app.MapPost("/sessions", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, await Service(ctx).Submit("", await Body(ctx)));
                }));
                app.MapGet("/sessions/{id}", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, Service(ctx).Snapshot(Id(ctx), 0));
                }));
                app.MapGet("/sessions/{id}/events", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, Service(ctx).Snapshot(Id(ctx), Cursor(ctx)));
                }));
                app.MapGet("/sessions/{id}/stream", (RequestDelegate)(async ctx =>
                {
                    await Service(ctx).Stream(ctx, Id(ctx), Cursor(ctx));
                }));
                app.MapPost("/sessions/{id}/turns", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, await Service(ctx).Submit(Id(ctx), await Body(ctx)));
                }));
                app.MapPost("/sessions/{id}/run", (RequestDelegate)(async ctx =>
                {
                    RequireForeground(ctx, true);
                    var request = await Body(ctx);
                    await Reply(ctx, await Service(ctx).RunModel(Id(ctx), request.Need("turnKey")));
                }));
                app.MapPost("/sessions/{id}/interrupt", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, await Service(ctx).Interrupt(Id(ctx)));
                }));
                app.MapPost("/sessions/{id}/queue", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, Service(ctx).Queue(Id(ctx), await Body(ctx)));
                }));
                app.MapPost("/sessions/{id}/dispatch", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, await Service(ctx).Submit(Id(ctx), await Body(ctx), true));
                }));
                app.MapPost("/sessions/{id}/organize", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, Service(ctx).Organize(Id(ctx), await Body(ctx)));
                }));
                app.MapPost("/git/{operation}", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, await Service(ctx).GitAction(Id(ctx, "operation"), await Body(ctx)));
                }));
                app.MapPost("/editor/{operation}", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, await Service(ctx).Editor(Id(ctx, "operation"), await Body(ctx)));
                }));
                app.MapPost("/checkpoints/{operation}", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, await Service(ctx).Checkpoint(Id(ctx, "operation"), await Body(ctx)));
                }));
                app.MapPost("/reviews/{operation}", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, Service(ctx).Reviews(Id(ctx, "operation"), await Body(ctx)));
                }));
                app.MapPost("/pty/{operation}", (RequestDelegate)(async ctx =>
                {
                    await Reply(ctx, await Service(ctx).Terminal(Id(ctx, "operation"), await Body(ctx)));
                }));
                app.MapGet("/pty/{id}/ws", (RequestDelegate)(async ctx =>
                {
                    await Service(ctx).Connect(ctx, Id(ctx));
                }));
                app.MapPost("/verification/{action}", (RequestDelegate)(async ctx =>
                {
                    RequireForeground(ctx, false);
                    if (ctx.Request.ContentLength is not (> 0 and <= 32768))
                    {
                        throw new ArgumentException();
                    }
                    await Reply(ctx, await Service(ctx).VerificationAsync(Id(ctx, "action"), await Body(ctx)));
                }));
                app.MapPost("/preview", (RequestDelegate)(async ctx =>
                {
                    var input = await Body(ctx);
                    var ticket = await sdk.IssuePreviewTicketAsync(new(input.Num("port"), input.Str("path", "/"), input.Str("host")), ctx.RequestAborted);
                    await ctx.Response.WriteAsJsonAsync(ticket, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkPreviewTicketResponse, cancellationToken: ctx.RequestAborted);
                }));
                app.MapPost("/workbench/{operation}", (RequestDelegate)(async ctx =>
                {
                    var operation = Id(ctx, "operation");
                    if (operation is "previewTask" or "previewEdit" or "approveAction" or "sessionGoal" or "advanceGoal" or "projectTeam" or "mergeTeam")
                    {
                        RequireForeground(ctx, false);
                    }
                    await Reply(ctx, await Service(ctx).WorkbenchAsync(operation, await Body(ctx)));
                }));
                app.Run();
            }
        }
    }

    /// <summary>
    /// 读取已认证的请求服务
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <returns>调用者专属服务</returns>
    private static Agent Service(HttpContext ctx) => ctx.Features.Get<Agent>()!;

    /// <summary>
    /// 读取路由中的资源标识
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <param name="key">路由参数名</param>
    /// <returns>资源标识</returns>
    private static string Id(HttpContext ctx, string key = "id") => (string)ctx.Request.RouteValues[key]!;

    /// <summary>
    /// 限制前台账号直接发起操作, 禁止委托和 URL 携带用户参数
    /// </summary>
    /// <param name="ctx">当前请求</param>
    /// <param name="input">是否读取用户输入</param>
    private static void RequireForeground(HttpContext ctx, bool input)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        var headers = ctx.Request.Headers;
        if (headers[MistyBerryAppHost.HeaderTraceId] is not { Count: 1 } traces || string.IsNullOrWhiteSpace(traces[0]) ||
            headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken))
        {
            throw new UnauthorizedAccessException();
        }
        if (ctx.Request.QueryString.HasValue || input && ctx.Request.ContentLength is not (> 0 and <= 4096))
        {
            throw new ArgumentException();
        }
    }

    /// <summary>
    /// 兼容历史查询和断线重连的游标
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <returns>最后收到的事件序号</returns>
    private static int Cursor(HttpContext ctx) =>
        int.TryParse(ctx.Request.Headers["Last-Event-ID"].FirstOrDefault() ?? ctx.Request.Query["afterSeq"].FirstOrDefault(), out var seq)
            ? Math.Max(seq, 0) : 0;

    /// <summary>
    /// 使用生成的类型信息读取请求
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <returns>参数对象</returns>
    private static async Task<JsonObject> Body(HttpContext ctx) =>
        await JsonSerializer.DeserializeAsync(ctx.Request.Body, AgentJson.Default.JsonObject, ctx.RequestAborted) ?? throw new ArgumentException();

    /// <summary>
    /// 发送工作台协议响应
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <param name="body">响应主体</param>
    /// <returns>异步发送任务</returns>
    private static Task Reply(HttpContext ctx, JsonNode body) =>
        ctx.Response.WriteAsJsonAsync(body, AgentJson.Default.JsonNode, cancellationToken: ctx.RequestAborted);
}

/// <summary>
/// 在账号范围内处理项目和会话操作
/// </summary>
/// <param name="db">私有存储</param>
/// <param name="sdk">内核能力客户端</param>
/// <param name="owner">账号标识</param>
/// <param name="ct">请求取消信号</param>
internal sealed partial class Agent(Store db, IMistyBerryKernelSdkClient sdk, string owner, CancellationToken ct)
{
    /// <summary>
    /// 当前操作的账号标识
    /// </summary>
    public string Owner => owner;

    /// <summary>
    /// 跨请求共享的运行轮次取消源
    /// </summary>
    private static readonly ConcurrentDictionary<string, CancellationTokenSource> Running = new();

    /// <summary>
    /// 获取当前账号拥有的文档
    /// </summary>
    /// <param name="kind">文档类型</param>
    /// <param name="id">文档标识</param>
    /// <returns>文档快照</returns>
    private JsonObject Get(string kind, string id) => db.Find(owner, kind, id) ?? throw new KeyNotFoundException();
}
