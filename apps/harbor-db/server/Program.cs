using Harbor.AppSdk;
using Harbor.DataStudio.Drivers;

namespace Harbor.DataStudio;

/// <summary>
/// 在应用专属套接字上托管数据库工作台
/// </summary>
internal static class Program
{
    /// <summary>
    /// 提取由内核网关注入的已验证账号
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <returns>当前账号标识</returns>
    private static long Owner(HttpContext ctx) => ctx.Features.Get<HarborCallerIdentity>()!.AccountId;

    /// <summary>
    /// 注册源生成契约与工作台接口
    /// </summary>
    /// <param name="args">启动参数</param>
    public static void Main(string[] args)
    {
        var builder = HarborAppHost.CreateSlimSocketBuilder(args);
        var directory = Environment.GetEnvironmentVariable(HarborAppHost.EnvAppDataDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        var store = new ProfileStore(directory);
        using (var sdk = HarborKernelSdkClient.CreateFromEnvironment())
        {
            var studio = new Studio(store, sdk);
            builder.Services.ConfigureHttpJsonOptions(options =>
                options.SerializerOptions.TypeInfoResolverChain.Insert(0, DbJson.Default));
            var app = builder.Build();

            app.Use(async (ctx, next) =>
            {
                try
                {
                    ctx.Features.Set(HarborAppHost.RequireCaller(ctx));
                    await next(ctx);
                }
                catch (Exception ex) when (!ctx.Response.HasStarted && !ctx.RequestAborted.IsCancellationRequested)
                {
                    var (status, code, zh, en) = ex switch
                    {
                        DataStudioException e => (e.StatusCode, e.Code, e.Message, e.Code switch
                        {
                            "db_write_confirmation_required" => "Confirm the change to data or schema before continuing",
                            "db_connection_readonly" => "This connection is read-only",
                            "db_conflict" => "The connection has changed. Refresh and retry",
                            "redis_command_forbidden" => "This Redis command is blocked",
                            "db_query_failed" => e.Message,
                            _ => "Database request failed (" + e.Code + ")"
                        }),
                        HarborSdkException e => (e.StatusCode, e.ErrorCode, "系统能力调用失败", "OS capability request failed"),
                        UnauthorizedAccessException => (403, "access_denied", "无访问权限", "Access denied"),
                        OperationCanceledException => (504, "timeout", "数据库请求超时", "Database operation timed out"),
                        BadHttpRequestException or ArgumentException => (400, "invalid_request", "请求格式错误", "Invalid request"),
                        _ => (502, "db_operation_failed", "数据库操作失败, 请检查连接和参数", "Check connection and parameters")
                    };
                    ctx.Response.StatusCode = status;
                    var english = ctx.Request.Headers.AcceptLanguage.ToString().StartsWith("en", StringComparison.OrdinalIgnoreCase);
                    await ctx.Response.WriteAsJsonAsync(new HarborSdkErrorResponse(code, english ? en : zh),
                        HarborAppSdkJsonContext.Default.HarborSdkErrorResponse);
                }
            });

            app.MapGet("/status", () => new RuntimeStatus("ok", "1.0.0"));
            app.MapGet("/connections", (HttpContext ctx) =>
            {
                var items = store.List(Owner(ctx));
                return new ProfileList(items, items.Length);
            });
            app.MapGet("/connections/{id}", (HttpContext ctx, string id) => store.Get(Owner(ctx), id));
            app.MapPost("/connections", (HttpContext ctx, ProfileInput input, CancellationToken ct) =>
                studio.SaveAsync(Owner(ctx), null, input, ct));
            app.MapPut("/connections/{id}", (HttpContext ctx, string id, ProfileInput input, CancellationToken ct) =>
                studio.SaveAsync(Owner(ctx), id, input, ct));
            app.MapDelete("/connections/{id}", (HttpContext ctx, string id, int? version) =>
            {
                var owner = Owner(ctx);
                store.Change(owner, id, version ?? store.Get(owner, id).Version, null);
                return new DeleteResult(true);
            });
            app.MapPost("/connections/{id}/test", (HttpContext ctx, string id, CancellationToken ct) =>
                studio.TestAsync(Owner(ctx), id, ct));
            app.MapPost("/sqlite/inspect", (HttpContext ctx, GrantInput input, CancellationToken ct) =>
                studio.InspectAsync(Owner(ctx), input.GrantToken, ct));
            app.MapPost("/sql/script", (GrantInput input, CancellationToken ct) => studio.ScriptAsync(input.GrantToken, ct));
            app.MapPost("/objects", async (HttpContext ctx, ObjectInput input, CancellationToken ct) =>
            {
                var settings = await studio.ResolveAsync(Owner(ctx), input.ConnectionId, input.SqliteFilePath, ct);
                return await Studio.Driver(settings).ListObjectsAsync(settings, input.Schema, ct);
            });
            app.MapPost("/tables/describe", async (HttpContext ctx, ObjectInput input, CancellationToken ct) =>
            {
                var settings = await studio.ResolveAsync(Owner(ctx), input.ConnectionId, input.SqliteFilePath, ct);
                return await Studio.Driver(settings).DescribeTableAsync(settings, input.Schema, input.Table ?? "", ct);
            });
            app.MapPost("/tables/rows", async (HttpContext ctx, PageInput input, CancellationToken ct) =>
            {
                var settings = await studio.ResolveAsync(Owner(ctx), input.ConnectionId, input.SqliteFilePath, ct);
                return await Studio.Driver(settings).BrowseTableAsync(settings, new(input.Schema, input.Table,
                    input.Page, input.PageSize, input.SortColumn, input.SortOrder, input.FilterColumn, input.FilterOperator,
                    input.FilterValue, input.TimeoutSeconds), ct);
            });
            app.MapPost("/sql/execute", (HttpContext ctx, SqlInput input, CancellationToken ct) =>
                studio.ExecuteAsync(Owner(ctx), input, ct));

            var redis = app.MapGroup("/connections/{id}/redis");
            redis.MapPost("/keys", async (HttpContext ctx, string id, ScanInput input, CancellationToken ct) =>
            {
                using (var client = await studio.RedisAsync(Owner(ctx), id, null, false, ct))
                {
                    return await new RedisOperations(client).ScanAsync(input);
                }
            });
            redis.MapPost("/get", async (HttpContext ctx, string id, KeyInput input, CancellationToken ct) =>
            {
                using (var client = await studio.RedisAsync(Owner(ctx), id, null, false, ct))
                {
                    return await new RedisOperations(client).GetAsync(input.Key);
                }
            });
            redis.MapPost("/save", async (HttpContext ctx, string id, SaveInput input, CancellationToken ct) =>
            {
                using (var client = await studio.RedisAsync(Owner(ctx), id, "redis.save.authorize", input.ConfirmWrite, ct))
                {
                    return await new RedisOperations(client).SaveAsync(input);
                }
            });
            redis.MapPost("/delete", async (HttpContext ctx, string id, KeyInput input, CancellationToken ct) =>
            {
                using (var client = await studio.RedisAsync(Owner(ctx), id, "redis.delete.authorize", input.ConfirmWrite, ct))
                {
                    return new DeleteResult(await client.ExecuteAsync("DEL", input.Key) is "1");
                }
            });
            redis.MapPost("/command", async (HttpContext ctx, string id, CommandInput input, CancellationToken ct) =>
            {
                var command = RedisCommandPolicy.Parse(input.CommandLine);
                RedisCommandPolicy.EnsureAllowed(command);
                using (var client = await studio.RedisAsync(Owner(ctx), id, command.IsWrite ? "redis.command.authorize" : null,
                    input.ConfirmWrite, ct))
                {
                    return await new RedisOperations(client).CommandAsync(command);
                }
            });
            app.Run();
        }
    }
}
