using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Harbor.AppSdk;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("linux")]

namespace Harbor.Docker.Server;

/// <summary>
/// 为应用请求和响应提供静态序列化元数据
/// </summary>
[JsonSerializable(typeof(JsonNode))]
[JsonSerializable(typeof(JsonObject))]
[JsonSerializable(typeof(JsonArray))]
internal partial class DockerJson : JsonSerializerContext;

/// <summary>
/// 在应用专属套接字上提供容器管理接口
/// </summary>
internal static class Program
{
    /// <summary>
    /// 初始化受控网关客户端并注册路由
    /// </summary>
    /// <param name="args">启动参数</param>
    public static void Main(string[] args)
    {
        var dataDir = Environment.GetEnvironmentVariable(HarborAppHost.EnvAppDataDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDir);
        var builder = HarborAppHost.CreateSlimSocketBuilder(args);
        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, DockerJson.Default));
        builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        using (var sdk = HarborKernelSdkClient.CreateFromEnvironment())
        {
            var app = builder.Build();
            var store = new StackStore(Path.GetFullPath(dataDir));
            var engine = new Engine(sdk);
            var jobs = new Jobs(sdk, app.Logger, app.Lifetime.ApplicationStopping);
            app.UseWebSockets();
            app.Use((ctx, next) => Authorize(ctx, next, sdk, app.Logger));

            app.MapGet("/overview", (HttpContext ctx, CancellationToken ct) => engine.Overview(Caller(ctx), ct));
            app.MapGet("/containers", (HttpContext ctx, CancellationToken ct) => engine.Containers(ctx.Request.Query, ct));
            app.MapGet("/images", (CancellationToken ct) => engine.Images(ct));
            app.MapGet("/networks", (CancellationToken ct) => engine.Networks(ct));
            app.MapGet("/volumes", (CancellationToken ct) => engine.Volumes(ct));

            app.MapPost("/containers/{id}/action", (HttpContext ctx, string id, JsonObject input, CancellationToken ct) =>
            {
                ctx.Items["operation"] = "container." + input.Text("action");
                return engine.Control(Engine.Id(id), input, ct);
            });
            app.MapGet("/containers/{id}/logs", (HttpContext ctx, string id) =>
                Logs.Snapshot(sdk, Engine.Id(id), ctx.Request.Query, ctx.RequestAborted));
            app.MapGet("/containers/{id}/logs/stream", (HttpContext ctx, string id) =>
                Logs.Follow(sdk, Engine.Id(id), ctx));
            app.MapGet("/containers/{id}/terminal", (HttpContext ctx, string id) =>
                KernelSocket.Terminal(ctx, engine, Engine.Id(id), Caller(ctx)));

            app.MapDelete("/images/{id}", (string id, bool? force, CancellationToken ct) =>
                engine.RemoveImage(Engine.Id(id), force == true, ct));
            app.MapPost("/prune/{target}", (string target, CancellationToken ct) => engine.Prune(target, ct));
            app.MapPost("/images/pull", (HttpContext ctx, JsonObject input) =>
                jobs.Pull(Caller(ctx), input.Text("reference")));
            app.MapGet("/jobs/{id}", (HttpContext ctx, string id, int? afterSeq) =>
                jobs.Snapshot(Caller(ctx), id, afterSeq ?? 0));

            app.MapGet("/stacks", async (CancellationToken ct) => store.List(await engine.Inventory(ct)));
            app.MapGet("/stacks/{name}", (string name) => store.Read(StackStore.Name(name)));
            app.MapPut("/stacks/{name}", (string name, JsonObject input) => store.Save(StackStore.Name(name), input));
            app.MapPost("/stacks/{name}/jobs", (HttpContext ctx, string name, JsonObject input) =>
                jobs.Compose(Caller(ctx), store, StackStore.Name(name), input));
            app.MapPost("/compose/import", async (JsonObject input, CancellationToken ct) =>
            {
                var token = input.Text("token");
                ArgumentException.ThrowIfNullOrWhiteSpace(token);
                var content = await sdk.ReadFileGrantTextAsync(token, cancellationToken: ct);
                StackStore.Validate(content, "");
                return new JsonObject { ["content"] = content };
            });

            app.Run();
        }
    }

    /// <summary>
    /// 获取已验证的调用身份
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <returns>当前调用方</returns>
    private static HarborCallerIdentity Caller(HttpContext ctx) => ctx.Features.Get<HarborCallerIdentity>()!;

    /// <summary>
    /// 统一验证身份和提权状态并审计每次变更
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <param name="next">下一段请求处理管道</param>
    /// <param name="sdk">内核能力客户端</param>
    /// <param name="log">应用日志</param>
    /// <returns>请求处理任务</returns>
    private static async Task Authorize(HttpContext ctx, RequestDelegate next, HarborKernelSdkClient sdk, ILogger log)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        try
        {
            ctx.Features.Set(HarborAppHost.RequireCaller(ctx));
        }
        catch (UnauthorizedAccessException)
        {
            await Error(ctx, 401, "caller_required", "请从桌面打开应用", "Open the app from the desktop");
            return;
        }

        var caller = Caller(ctx);
        var privileged = (!HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Path != "/compose/import") ||
            ctx.Request.Path.Value!.TrimEnd('/').EndsWith("/terminal", StringComparison.OrdinalIgnoreCase) ||
            ctx.WebSockets.IsWebSocketRequest;
        var outcome = "failed";
        try
        {
            if (privileged && !caller.SudoActive)
            {
                outcome = "denied";
                await Error(ctx, 403, "sudo_elevation_required", "需要 Sudo 提权", "Sudo elevation required");
                return;
            }
            await next(ctx);
            if (ctx.Response.StatusCode < 400)
            {
                outcome = "success";
            }
        }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
        {
            ctx.Abort();
        }
        catch (Exception error) when (!ctx.Response.HasStarted)
        {
            var (status, code, zh, en) = error switch
            {
                BadHttpRequestException or ArgumentException or FormatException or JsonException =>
                    (400, "invalid_request", "请检查请求参数", "Check request parameters"),
                KeyNotFoundException => (404, "not_found", "资源不存在", "Resource not found"),
                HarborSdkException ex when Engine.Offline(ex) =>
                    (503, "docker_unavailable", "Docker 引擎不可用", "Docker engine unavailable"),
                HarborSdkException { ErrorCode: "job_busy" } ex =>
                    (409, ex.ErrorCode, "相关作业正在运行, 请稍后再试", "A job is running. Try again later"),
                HarborSdkException ex => (ex.StatusCode, ex.ErrorCode, "系统能力调用失败", "System request failed"),
                HttpRequestException or WebSocketException or IOException =>
                    (502, "service_unavailable", "服务连接或读写失败", "Service connection or I/O failed"),
                OperationCanceledException => (504, "timeout", "请求超时", "Request timed out"),
                _ => (500, "internal_error", "应用处理失败", "Application error")
            };
            log.LogWarning("Docker {Code} ({Type})", code, error.GetType().Name);
            await Error(ctx, status, code, zh, en);
        }
        finally
        {
            if (privileged)
            {
                var target = ctx.Request.Path.ToString();
                var action = ctx.Items["operation"] as string;
                await Audit(sdk, log, caller, action is { Length: <= 28 } && !action.Any(char.IsControl)
                    ? action : ctx.Request.Method, target, outcome);
            }
        }
    }

    /// <summary>
    /// 记录不含请求正文和凭据的变更审计
    /// </summary>
    /// <param name="sdk">内核能力客户端</param>
    /// <param name="log">应用日志</param>
    /// <param name="caller">网关注入的调用身份</param>
    /// <param name="action">操作名称</param>
    /// <param name="target">操作对象</param>
    /// <param name="outcome">执行结果</param>
    /// <returns>审计提交任务</returns>
    internal static async Task Audit(HarborKernelSdkClient sdk, ILogger log, HarborCallerIdentity caller,
        string action, string target, string outcome)
    {
        try
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)))
            {
                await sdk.WriteAuditAsync(new("host.docker", action, target, outcome,
                    $"account={caller.AccountId} trace={caller.TraceId}"), timeout.Token);
            }
        }
        catch (Exception error) when (error is HarborSdkException or HttpRequestException or OperationCanceledException or IOException)
        {
            log.LogError("Audit unavailable for {Action} by {Account} ({Outcome})", action, caller.AccountId, outcome);
        }
    }

    /// <summary>
    /// 按请求语言写入统一错误契约
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <param name="status">状态码</param>
    /// <param name="code">错误码</param>
    /// <param name="zh">中文提示</param>
    /// <param name="en">英文提示</param>
    /// <returns>响应写入任务</returns>
    private static Task Error(HttpContext ctx, int status, string code, string zh, string en)
    {
        ctx.Response.StatusCode = status;
        var english = ctx.Request.Headers.AcceptLanguage.ToString().StartsWith("en", StringComparison.OrdinalIgnoreCase);
        var result = new JsonObject { ["code"] = code, ["message"] = english ? en : zh };
        if (code == "docker_unavailable")
        {
            result["engineAvailable"] = false;
        }
        return ctx.Response.WriteAsJsonAsync(result, DockerJson.Default.JsonObject);
    }
}
