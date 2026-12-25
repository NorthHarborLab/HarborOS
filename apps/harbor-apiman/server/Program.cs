using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Harbor.AppSdk;

namespace Harbor.ApiMan.Server;

/// <summary>
/// 提供可安全展示的双语业务异常
/// </summary>
/// <param name="status">状态码</param>
/// <param name="code">稳定错误码</param>
/// <param name="zh">中文说明</param>
/// <param name="en">英文说明</param>
internal sealed class ApiError(int status, string code, string zh, string en) : Exception(code)
{
    /// <summary>
    /// 构造输入错误
    /// </summary>
    /// <returns>输入异常</returns>
    public static ApiError Invalid() => new(400, "invalid_input", "请求参数无效", "Invalid request parameters");

    /// <summary>
    /// 构造记录缺失错误
    /// </summary>
    /// <returns>记录异常</returns>
    public static ApiError Missing() => new(404, "not_found", "记录不存在或已过期", "Record not found or expired");

    /// <summary>
    /// 构造并发冲突
    /// </summary>
    /// <returns>版本异常</returns>
    public static ApiError Conflict() => new(409, "version_conflict", "版本冲突, 请刷新后重试", "Version conflict, refresh and retry");

    /// <summary>
    /// 按请求语言返回安全错误说明
    /// </summary>
    /// <param name="ctx">当前请求</param>
    /// <returns>响应任务</returns>
    public Task Write(HttpContext ctx)
    {
        ctx.Response.StatusCode = status;
        var english = ctx.Request.Headers.AcceptLanguage.ToString().StartsWith("en", StringComparison.OrdinalIgnoreCase);
        return ctx.Response.WriteAsJsonAsync(new Failure(Message, english ? en : zh), ApiJson.Default.Failure, cancellationToken: ctx.RequestAborted);
    }
}

/// <summary>
/// 在应用私有套接字上运行调试工作区
/// </summary>
internal static class Program
{
    /// <summary>
    /// 创建宿主并启动服务
    /// </summary>
    /// <param name="args">启动参数</param>
    public static void Main(string[] args)
    {
        var builder = HarborAppHost.CreateSlimSocketBuilder(args);
        var directory = Environment.GetEnvironmentVariable(HarborAppHost.EnvAppDataDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var db = new Database(directory);
        builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, ApiJson.Default));
        builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        using (var sdk = HarborKernelSdkClient.CreateFromEnvironment())
        {
            var app = builder.Build();
            app.UseWebSockets();
            app.Use((HttpContext ctx, RequestDelegate next) => Handle(ctx, next, sdk));
            Register(app, db, sdk);
            app.Run();
        }
    }

    /// <summary>
    /// 验证网关注入的身份, 将关键操作结果写入审计
    /// </summary>
    /// <param name="ctx">当前请求</param>
    /// <param name="next">后续处理器</param>
    /// <param name="sdk">内核客户端</param>
    /// <returns>中间件任务</returns>
    private static async Task Handle(HttpContext ctx, RequestDelegate next, HarborKernelSdkClient sdk)
    {
        var route = (ctx.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        var audit = route != null && (ctx.Request.Method != "GET" || route.StartsWith("/streams/"));
        var success = false;
        try
        {
            ctx.Features.Set(HarborAppHost.RequireCaller(ctx));
            await next(ctx);
            success = ctx.Response.StatusCode < 400;
        }
        catch (Exception ex)
        {
            if (ctx.Response.HasStarted || ctx.RequestAborted.IsCancellationRequested)
            {
                ctx.Abort();
                return;
            }
            var error = ex switch
            {
                ApiError known => known,
                HttpRequestException { InnerException: ApiError blocked } => blocked,
                UnauthorizedAccessException => new ApiError(401, "caller_required", "请从桌面打开应用", "Open the app from the desktop"),
                HarborSdkException sdkError => new ApiError(sdkError.StatusCode, sdkError.ErrorCode, "系统能力调用失败", "OS capability request failed"),
                BadHttpRequestException or JsonException or ArgumentException or FormatException => ApiError.Invalid(),
                OperationCanceledException => new ApiError(504, "timeout", "请求超时", "Request timed out"),
                HttpRequestException or WebSocketException or IOException => new ApiError(502, "upstream_error", "上游连接失败", "Upstream connection failed"),
                _ => new ApiError(500, "internal_error", "操作失败", "Operation failed")
            };
            await error.Write(ctx);
        }
        finally
        {
            if (audit && ctx.Features.Get<HarborCallerIdentity>() is { } caller)
            {
                try
                {
                    using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
                    {
                        await sdk.WriteAuditAsync(new("apiman", $"{ctx.Request.Method} {route}", caller.AccountId.ToString(),
                            success ? "success" : "failed"), timeout.Token);
                    }
                }
                catch (Exception)
                {
                    Console.Error.WriteLine("ApiMan: audit.write failed");
                }
            }
        }
    }

    /// <summary>
    /// 读取已验证的账户标识
    /// </summary>
    /// <param name="ctx">当前请求</param>
    /// <returns>账户标识</returns>
    private static long Owner(HttpContext ctx) => ctx.Features.Get<HarborCallerIdentity>()!.AccountId;

    /// <summary>
    /// 创建仅供本次请求使用的模板上下文
    /// </summary>
    /// <param name="db">私有数据库</param>
    /// <param name="owner">账户标识</param>
    /// <param name="sdk">系统能力客户端</param>
    /// <param name="input">请求模板</param>
    /// <returns>模板解析器</returns>
    private static Templates Resolver(Database db, long owner, HarborKernelSdkClient sdk, RequestSpec input) =>
        new(sdk, input.EnvironmentId == null ? [] :
            db.Access(owner, store => store.Read("environments", ApiJson.Default.ApiEnvironment, input.EnvironmentId)[0].Variables));

    /// <summary>
    /// 注册工作区, 请求执行及流式路由
    /// </summary>
    /// <param name="app">应用宿主</param>
    /// <param name="db">私有数据库</param>
    /// <param name="sdk">内核客户端</param>
    private static void Register(WebApplication app, Database db, HarborKernelSdkClient sdk)
    {
        var streams = new Streams();
        var json = ApiJson.Default;
        app.MapGet("/status", () => new Status("harbor-apiman", "1.0.0", Environment.ProcessId));
        app.MapGet("/workspace", (HttpContext ctx) => db.Access(Owner(ctx), s => s.Workspace()));
        app.MapGet("/collections", (HttpContext ctx) => db.Access(Owner(ctx), s => s.Workspace().Collections));
        app.MapGet("/collections/{id}", (HttpContext ctx, string id) => db.Access(Owner(ctx), s => s.GetCollection(id)));
        app.MapPost("/collections", (HttpContext ctx, Collection input) => db.Access(Owner(ctx), s => s.Save(input)));
        app.MapPut("/collections/{id}", (HttpContext ctx, string id, Collection input) => db.Access(Owner(ctx), s => s.Save(input, id)));
        app.MapDelete("/collections/{id}", (HttpContext ctx, string id, int? version) => db.Access(Owner(ctx), s => s.Delete("collections", id, version)));

        app.MapGet("/requests", RequestSpec[] (HttpContext ctx) => db.Access(Owner(ctx), s => s.Read("requests", json.RequestSpec)));
        app.MapGet("/requests/{id}", RequestSpec (HttpContext ctx, string id) => db.Access(Owner(ctx), s => s.Read("requests", json.RequestSpec, id)[0]));
        app.MapPost("/requests", (HttpContext ctx, RequestSpec input) => db.Access(Owner(ctx), s => s.Save(Templates.Validate(input))));
        app.MapPut("/requests/{id}", (HttpContext ctx, string id, RequestSpec input) => db.Access(Owner(ctx), s => s.Save(Templates.Validate(input), id)));
        app.MapDelete("/requests/{id}", (HttpContext ctx, string id, int? version) => db.Access(Owner(ctx), s => s.Delete("requests", id, version)));

        app.MapGet("/environments", ApiEnvironment[] (HttpContext ctx) => db.Access(Owner(ctx), s => s.Read("environments", json.ApiEnvironment)));
        app.MapGet("/environments/{id}", ApiEnvironment (HttpContext ctx, string id) => db.Access(Owner(ctx), s => s.Read("environments", json.ApiEnvironment, id)[0]));
        app.MapPost("/environments", (HttpContext ctx, ApiEnvironment input) => db.Access(Owner(ctx), s => s.Save(input)));
        app.MapPut("/environments/{id}", (HttpContext ctx, string id, ApiEnvironment input) => db.Access(Owner(ctx), s => s.Save(input, id)));
        app.MapDelete("/environments/{id}", (HttpContext ctx, string id, int? version) => db.Access(Owner(ctx), s => s.Delete("environments", id, version)));

        app.MapGet("/history", Summary[] (HttpContext ctx) => db.Access(Owner(ctx), s => s.Read("history", json.Summary, column: "summary")));
        app.MapGet("/history/{id}", History (HttpContext ctx, string id) => db.Access(Owner(ctx), s => s.Read("history", json.History, id)[0]));
        app.MapDelete("/history/{id}", (HttpContext ctx, string id) => db.Access(Owner(ctx), s => s.Delete("history", id)));
        app.MapDelete("/history", (HttpContext ctx) => db.Access(Owner(ctx), s => s.Delete("history")));
        app.MapPost("/send", async (HttpContext ctx, RequestSpec input) =>
        {
            var owner = Owner(ctx);
            var history = await Transport.Send(Templates.Validate(input), Resolver(db, owner, sdk, input), ctx.RequestAborted);
            return db.Access(owner, s => s.Record(history));
        });
        app.MapPost("/streams", (HttpContext ctx, RequestSpec input) => streams.Prepare(Owner(ctx), input));
        app.MapGet("/streams/{mode}/{token}", async (HttpContext ctx, string mode, string token) =>
        {
            var owner = Owner(ctx);
            var input = streams.Take(owner, token, mode);
            var resolver = Resolver(db, owner, sdk, input);
            if (mode == "sse")
            {
                await Streams.Events(ctx, input, resolver);
            }
            else
            {
                await Streams.Relay(ctx, input, resolver);
            }
        });
        app.MapPost("/import", (HttpContext ctx, Transfer input) => Import(db, Owner(ctx), sdk, input, ctx.RequestAborted));
        app.MapPost("/export", async (HttpContext ctx, Transfer input) =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(input.CollectionId);
            var collection = db.Access(Owner(ctx), s => s.GetCollection(input.CollectionId));
            var text = HttpFileConverter.Format(collection);
            string? file = null;
            if (input.GrantToken != null)
            {
                file = await CheckFile(sdk, input.GrantToken, true, ctx.RequestAborted);
                await sdk.WriteFileGrantBytesAsync(input.GrantToken, Encoding.UTF8.GetBytes(text), cancellationToken: ctx.RequestAborted);
            }
            return new Exported(collection.Id, text, file);
        });
    }

    /// <summary>
    /// 仅允许通过系统授权访问受支持的脚本文件
    /// </summary>
    /// <param name="sdk">内核客户端</param>
    /// <param name="token">文件授权</param>
    /// <param name="write">是否写入</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>授权文件名</returns>
    private static async Task<string> CheckFile(HarborKernelSdkClient sdk, string token, bool write, CancellationToken ct)
    {
        var info = await sdk.GetFileGrantInfoAsync(token, ct);
        if (info.IsDirectory || (write ? !info.CanWrite : info.SizeBytes > 2097152) ||
            Path.GetExtension(info.Name).ToLowerInvariant() is not (".http" or ".rest"))
        {
            throw ApiError.Invalid();
        }
        return info.Name;
    }

    /// <summary>
    /// 解析脚本中的表单键值并保留重复字段
    /// </summary>
    /// <param name="body">编码后的表单文本</param>
    /// <returns>有序表单字段</returns>
    private static Pair[] DecodeForm(string body) =>
        body.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(field =>
        {
            var parts = field.Split('=', 2);
            return new Pair(System.Net.WebUtility.UrlDecode(parts[0]), System.Net.WebUtility.UrlDecode(parts.ElementAtOrDefault(1) ?? ""));
        }).ToArray();

    /// <summary>
    /// 解析粘贴内容或授权脚本, 以单个事务保存集合与请求
    /// </summary>
    /// <param name="db">私有数据库</param>
    /// <param name="owner">账户标识</param>
    /// <param name="sdk">内核客户端</param>
    /// <param name="input">导入参数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>新建集合</returns>
    private static async Task<Collection> Import(Database db, long owner, HarborKernelSdkClient sdk, Transfer input, CancellationToken ct)
    {
        var text = input.Content ?? "";
        var name = input.CollectionName;
        if (input.GrantToken != null)
        {
            var file = await CheckFile(sdk, input.GrantToken, false, ct);
            name ??= Path.GetFileNameWithoutExtension(file);
            text = await sdk.ReadFileGrantTextAsync(input.GrantToken, cancellationToken: ct);
        }
        if (Encoding.UTF8.GetByteCount(text) > 2097152)
        {
            throw ApiError.Invalid();
        }
        var parsed = HttpFileConverter.Parse(text.TrimStart('\uFEFF'));
        return db.Access(owner, store =>
        {
            var collection = store.Save(new Collection { Name = name ?? $"HTTP {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm}" });
            var requests = parsed.Select((r, index) => store.Save(Templates.Validate(new RequestSpec
            {
                CollectionId = collection.Id, Name = r.Name, SortOrder = index, Method = r.Method, Url = r.Url,
                Headers = r.Headers, BodyMode = r.BodyMode, AuthType = r.AuthType, AuthToken = r.AuthToken,
                BodyText = r.BodyMode == "form-urlencoded" ? null : r.BodyText,
                FormFields = r.BodyMode == "form-urlencoded" ? DecodeForm(r.BodyText ?? "") : []
            }))).ToArray();
            return collection with { Requests = requests };
        });
    }
}
