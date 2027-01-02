using System.Text.Json;
using MistyBerry.AppSdk;
using Microsoft.Data.Sqlite;

namespace MistyBerry.Storage.Server;

/// <summary>
/// 承载可安全返回的存储错误
/// </summary>
/// <param name="status">状态码</param>
/// <param name="code">机器码</param>
internal sealed class StorageError(int status, string code) : Exception(code)
{
    /// <summary>
    /// 对象存储请求失败时返回的 HTTP 状态
    /// </summary>
    internal int Status { get; } = status;

    /// <summary>
    /// 用于识别对象存储故障的语言无关标识
    /// </summary>
    internal string Code { get; } = code;
}

/// <summary>
/// 通过应用专属套接字托管对象存储
/// </summary>
internal static class Program
{
    /// <summary>
    /// 查找当前请求的存储连接
    /// </summary>
    /// <param name="ctx">请求</param>
    /// <returns>配置存储</returns>
    private static StorageStore Store(HttpContext ctx) => ctx.Features.Get<StorageStore>()!;

    /// <summary>
    /// 默认返回所有记录, 显式分页时限制单页大小
    /// </summary>
    /// <typeparam name="T">数据类型</typeparam>
    /// <param name="items">已筛选的集合</param>
    /// <param name="query">查询参数</param>
    /// <returns>分页结果</returns>
    internal static Page<T> Paginate<T>(IEnumerable<T> items, IQueryCollection query)
    {
        var rows = items.ToArray();
        var page = int.TryParse(query["page"], out var p) ? Math.Max(1, p) : 1;
        var size = int.TryParse(query["pageSize"], out var s) ? Math.Clamp(s, 1, 1000) : Math.Max(1, rows.Length);
        var start = (int)Math.Min(rows.Length, (long)(page - 1) * size);
        return new Page<T>(rows.Skip(start).Take(size).ToArray(), rows.Length, size, page);
    }

    /// <summary>
    /// 返回本地化错误, 不暴露路径或凭据
    /// </summary>
    /// <param name="ctx">当前请求</param>
    /// <param name="error">原始异常</param>
    /// <returns>响应任务</returns>
    private static async Task Error(HttpContext ctx, Exception error)
    {
        var (status, code) = error switch
        {
            StorageError e => (e.Status, e.Code),
            MistyBerrySdkException e => (e.StatusCode, e.ErrorCode),
            UnauthorizedAccessException => (403, "access_denied"),
            SqliteException { SqliteExtendedErrorCode: 787 } => (409, "provider_in_use"),
            SqliteException { SqliteErrorCode: 19 } => (409, "duplicate_key"),
            FileNotFoundException or DirectoryNotFoundException => (404, "not_found"),
            BadHttpRequestException e => (e.StatusCode, "invalid_request"),
            ArgumentException or FormatException or JsonException => (400, "invalid_request"),
            OperationCanceledException => (504, "timeout"),
            HttpRequestException or System.Xml.XmlException => (502, "remote_failed"),
            _ => (500, "storage_failed")
        };
        var (zh, en) = code switch
        {
            "access_denied" => ("没有访问权限", "Access denied"),
            "version_conflict" => ("数据已更新, 请刷新重试", "The version has changed. Refresh and retry"),
            "provider_in_use" => ("供应商仍绑定逻辑桶", "The provider is in use"),
            "duplicate_key" => ("名称或代码已存在", "Name or key already exists"),
            "file_too_large" => ("文件超出大小限制", "File size limit exceeded"),
            "invalid_path" or "path_forbidden" => ("对象路径无效", "Invalid object path"),
            "not_empty" => ("目录或存储桶非空", "Folder or bucket is not empty"),
            "invalid_request" => ("请求参数无效", "Invalid request"),
            "provider_disabled" => ("供应商已停用", "Provider is disabled"),
            "invalid_credentials" => ("供应商凭据无效", "Invalid provider credentials"),
            "remote_failed" => ("远端请求失败, 请检查端点和凭据", "Remote request failed. Check endpoint and credentials"),
            _ when status == 404 => ("资源不存在", "Resource not found"),
            _ => ("存储请求失败", "Storage request failed")
        };
        ctx.Response.Clear();
        ctx.Response.StatusCode = status;
        var english = ctx.Request.Headers.AcceptLanguage.ToString().StartsWith("en", StringComparison.OrdinalIgnoreCase);
        await ctx.Response.WriteAsJsonAsync(new MistyBerrySdkErrorResponse(code, english ? en : zh),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkErrorResponse);
    }

    /// <summary>
    /// 启动服务并配置身份认证与请求生命周期
    /// </summary>
    /// <param name="args">进程启动参数</param>
    public static void Main(string[] args)
    {
        var builder = MistyBerryAppHost.CreateAppBuilder(args);
        builder.AddMistyBerryApp(StorageJson.Default);
        builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
        var app = builder.Build();
        var runtime = app.Services.GetRequiredService<MistyBerryAppRuntime>();
        if (runtime.IsKernelHosted && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvAppDataDir)))
        {
            throw new InvalidOperationException("缺少必需环境变量 MISTYBERRY_APP_DATA_DIR");
        }

        var directory = runtime.DataDir;
        StorageStore.Initialize(directory);
        var cache = new BlobCache(directory);
        var sdk = app.Services.GetRequiredService<IMistyBerryKernelSdkClient>();
        app.UseMistyBerryGateway(new MistyBerryGatewayOptions
        {
            RequireCallerByDefault = false,
            EnableWebSockets = false
        });
        using (var writes = new SemaphoreSlim(1))
        {
            app.Use(async (ctx, next) =>
            {
                try
                {
                    var caller = ctx.GetMistyBerryCaller();
                    using (var store = new StorageStore(directory, caller))
                    {
                        ctx.Features.Set(store);
                        store.Register();
                        if (HttpMethods.IsGet(ctx.Request.Method))
                        {
                            await next(ctx);
                            return;
                        }
                        await writes.WaitAsync(ctx.RequestAborted);
                        try
                        {
                            await next(ctx);
                        }
                        finally
                        {
                            writes.Release();
                        }
                    }
                }
                catch (Exception ex) when (!ctx.Response.HasStarted && !ctx.RequestAborted.IsCancellationRequested)
                {
                    await Error(ctx, ex);
                }
            });
            MapAdmin(app, sdk, cache);
            MapObjects(app, sdk, cache);
            app.Run();
        }
    }

    /// <summary>
    /// 配置管理与服务发现路由
    /// </summary>
    /// <param name="app">服务宿主</param>
    /// <param name="sdk">内核客户端</param>
    /// <param name="cache">远端缓存</param>
    private static void MapAdmin(WebApplication app, IMistyBerryKernelSdkClient sdk, BlobCache cache)
    {
        app.MapGet("/status", () => new RuntimeStatus("ok", "1.2.0"));
        app.MapGet("/providers", (HttpContext ctx) =>
        {
            var q = ctx.Request.Query;
            return Paginate(Store(ctx).Providers().Where(p =>
                $"{p.Key} {p.Name} {p.Bucket} {p.Endpoint}".Contains(q["search"].ToString(), StringComparison.OrdinalIgnoreCase)), q);
        });
        app.MapPost("/providers", (HttpContext ctx, Provider input) => Store(ctx).SaveProvider(null, input));
        app.MapPut("/providers/{id}", (HttpContext ctx, string id, Provider input) => Store(ctx).SaveProvider(id, input));
        app.MapDelete("/providers/{id}", (HttpContext ctx, string id, long? version) => Store(ctx).DeleteProvider(id, version));
        app.MapPost("/providers/{id}/test", async (HttpContext ctx, string id, CancellationToken ct) =>
        {
            var store = Store(ctx);
            var provider = store.GetProvider(id);
            if (!provider.Enabled)
            {
                throw new StorageError(409, "provider_disabled");
            }
            if (provider.Kind == "local")
            {
                var probe = Paths.Resolve(store.Root, Path.GetRandomFileName());
                using (var file = new FileStream(probe, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 4096, FileOptions.DeleteOnClose))
                {
                    file.WriteByte(1);
                    file.Position = 0;
                    if (file.ReadByte() != 1)
                    {
                        throw new IOException();
                    }
                }
            }
            else
            {
                var client = await S3Client.Open(sdk, provider, provider.Key, ct);
                await client.Test(ct);
            }
            return new TestResult(true, DateTimeOffset.UtcNow);
        });
        app.MapGet("/secrets", async (CancellationToken ct) =>
            (await sdk.ListSecretsAsync(ct)).Items.Select(s => s.SecretKey).Distinct().Order().ToArray());
        app.MapGet("/profiles", (HttpContext ctx) => Store(ctx).Providers().Where(p => p.Enabled)
            .Select(p => new Profile(p.Name, p.Kind, p.Id)).ToArray());
        app.MapGet("/accounts", (HttpContext ctx) => Store(ctx).Accounts());
        app.MapGet("/buckets", (HttpContext ctx) =>
        {
            var q = ctx.Request.Query;
            return Paginate(Store(ctx).Visible(q.ContainsKey("page") || q.ContainsKey("pageSize")).Where(b =>
                $"{b.Key} {b.Name} {b.Description}".Contains(q["search"].ToString(), StringComparison.OrdinalIgnoreCase)), q);
        });
        app.MapPost("/buckets", (HttpContext ctx, Bucket input) => Store(ctx).SaveBucket(null, input));
        app.MapPut("/buckets/{id}", (HttpContext ctx, string id, Bucket input) => Store(ctx).SaveBucket(id, input));
        app.MapDelete("/buckets/{id}", (HttpContext ctx, string id, long? version) => Store(ctx).DeleteBucket(id, version));
        app.MapGet("/buckets/{id}/permissions", (HttpContext ctx, string id) => Store(ctx).GetPermissions(id));
        app.MapPut("/buckets/{id}/permissions", (HttpContext ctx, string id, Permissions input) => Store(ctx).SavePermissions(id, input));
        app.MapGet("/maintenance-policy", (HttpContext ctx) => Store(ctx).GetPolicy());
        app.MapPut("/maintenance-policy", (HttpContext ctx, Policy input) => Store(ctx).SavePolicy(input));
        app.MapGet("/cache-status", () => cache.Status());
        app.MapPost("/cache/clear", () => cache.Clear());
    }

    /// <summary>
    /// 将对象操作注册在清单声明的服务前缀下
    /// </summary>
    /// <param name="app">应用宿主</param>
    /// <param name="sdk">内核客户端</param>
    /// <param name="cache">远端缓存</param>
    private static void MapObjects(WebApplication app, IMistyBerryKernelSdkClient sdk, BlobCache cache)
    {
        var group = app.MapGroup("/buckets/{bucketKey}");
        group.AddEndpointFilter(async (context, next) =>
        {
            var ctx = context.HttpContext;
            var key = (string)ctx.Request.RouteValues["bucketKey"]!;
            ctx.Features.Set(await Objects.Open(Store(ctx), key, sdk, cache, ctx.RequestAborted));
            return await next(context);
        });
        group.MapGet("/entries", (HttpContext ctx, HttpRequest request) => Files(ctx).Entries(request.Query));
        group.MapGet("/tree", (HttpContext ctx, HttpRequest request) => Files(ctx).Tree(request.Query["parentId"]));
        group.MapPost("/folders", (HttpContext ctx, ObjectInput input) => Files(ctx).Folder(input));
        group.MapPost("/upload", (HttpContext ctx, HttpRequest request) =>
        {
            var limit = ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
            if (limit is { IsReadOnly: false } && !request.HasJsonContentType())
            {
                limit.MaxRequestBodySize = 5368709120L;
            }
            return Files(ctx).Upload(request);
        });
        group.MapGet("/text", (HttpContext ctx, HttpRequest request) => Files(ctx).Text(request.Query["path"]));
        group.MapPut("/text", (HttpContext ctx, ObjectInput input) =>
            Files(ctx).SaveText(input with { Path = input.Path ?? ctx.Request.Query["path"].FirstOrDefault() }));
        group.MapGet("/download", async (HttpContext ctx, CancellationToken ct) =>
        {
            ct.ThrowIfCancellationRequested();
            await Files(ctx).Download(ctx.Request.Query["path"], ctx.Response);
            return TypedResults.Empty;
        });
        group.MapPost("/rename", (HttpContext ctx, ObjectInput input) => Files(ctx).Transfer(input, true, sdk));
        group.MapPost("/copy", (HttpContext ctx, ObjectInput input) => Files(ctx).Transfer(input, false, sdk));
        group.MapPost("/delete", (HttpContext ctx, ObjectInput input) => Files(ctx).Delete(input));
    }

    /// <summary>
    /// 获取绑定到当前请求的桶实例
    /// </summary>
    /// <param name="ctx">当前请求</param>
    /// <returns>文件操作对象</returns>
    private static Objects Files(HttpContext ctx) => ctx.Features.Get<Objects>()!;
}
