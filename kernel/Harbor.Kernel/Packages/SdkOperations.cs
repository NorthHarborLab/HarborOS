using Harbor.AppSdk;
using Harbor.HostBridge;
using Harbor.Kernel.SystemTools;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using static Harbor.HostBridge.HostFileOperationKind;

namespace Harbor.Kernel.Packages;

/// <summary>
/// 承载应用授权, 调度和事件接口
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 当前内核实例的事件队列
    /// </summary>
    private readonly KernelEventBus bus = new();

    /// <summary>
    /// 由桌面与套接字服务共享的授权表
    /// </summary>
    private readonly FileGrantStore fileGrants = new();

    /// <summary>
    /// 宿主机操作代理
    /// </summary>
    private readonly IHarborHostBridge? agent;

    /// <summary>
    /// 共享的源生成契约
    /// </summary>
    private static HarborAppSdkJsonContext Sdk => HarborAppSdkJsonContext.Default;

    /// <summary>
    /// 绑定扩展接口及所需的应用能力
    /// </summary>
    /// <param name="routes">接口组</param>
    private void MapExtended(RouteGroupBuilder routes)
    {
        routes.MapGet("/file-grants/{token}/info", Handle(null, GrantAsync));
        routes.MapGet("/file-grants/{token}/list", Handle(null, GrantAsync));
        routes.MapGet("/file-grants/{token}/read", Handle(null, GrantAsync));
        routes.MapPut("/file-grants/{token}/write", Handle(null, GrantAsync));
        routes.MapPost("/file-grants/{token}/mkdir", Handle(null, GrantMutateAsync));
        routes.MapPost("/file-grants/{token}/rename", Handle(null, GrantMutateAsync));
        routes.MapDelete("/file-grants/{token}/delete", Handle(null, GrantMutateAsync));
        routes.MapPost("/file-grants/{token}/resolve-path", Handle("file-grants.realpath", GrantResolvePathAsync));
        routes.MapGet("/cron", Handle("cron.schedule", SdkCron));
        routes.MapPost("/cron", Handle("cron.schedule", SdkCron));
        routes.MapDelete("/cron/{jobKey}", Handle("cron.schedule", SdkCron));
        routes.MapPost("/events/publish", Handle("events.bus", Events));
        routes.MapGet("/events/poll", Handle("events.bus", Events));
        routes.MapGet("/events/stream", Handle("events.bus", EventsStreamAsync));
        routes.MapPost("/host/exec", Handle("host.exec", ExecuteHost));
        routes.MapPost("/host/docker", Handle("host.docker", Docker));
        routes.MapPost("/host/pty", Handle("host.pty", Pty));
        routes.MapPost("/host/pty/{sessionId}/input", Handle("host.pty", Pty));
        routes.MapPost("/host/pty/{sessionId}/resize", Handle("host.pty", Pty));
        routes.MapGet("/host/pty/{sessionId}/read", Handle("host.pty", Pty));
        routes.MapDelete("/host/pty/{sessionId}", Handle("host.pty", Pty));
        routes.MapPost("/databases/provision", Handle(null, Provision));
        routes.MapPost("/cache/provision", Handle("cache.redis", Provision));
        routes.MapPost("/ai/chat/stream", Handle("ai.invoke", ChatAsync));
        routes.MapPost("/ai/embeddings", Handle("ai.invoke", Embeddings));
    }

    /// <summary>
    /// 按源生成协议读取请求
    /// </summary>
    /// <typeparam name="T">泛型数据类型</typeparam>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="type">请求类型的源生成元数据</param>
    /// <returns>处理结果</returns>
    private static async Task<T> Input<T>(HttpContext ctx, JsonTypeInfo<T> type) where T : class =>
        await JsonSerializer.DeserializeAsync(ctx.Request.Body, type, ctx.RequestAborted) ?? throw new JsonException();

    /// <summary>
    /// 发布或按主题轮询事件
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> Events(HttpContext ctx, HarborSdkContextResponse identity)
    {
        if (HttpMethods.IsPost(ctx.Request.Method))
        {
            var input = await Input(ctx, Sdk.HarborSdkEventPublishRequest);
            using var json = JsonDocument.Parse(input.PayloadJson);
            return Results.Json(new HarborSdkEventPublishResponse(bus.Publish(identity.AppId, input)), Sdk.HarborSdkEventPublishResponse);
        }
        var query = ctx.Request.Query;
        long.TryParse(query["afterId"], out var after);
        return Results.Json(bus.Poll(query["topic"].ToString(), after, int.TryParse(query["limit"], out var limit) ? limit : 100),
            Sdk.HarborSdkEventPollResponse);
    }

    /// <summary>
    /// 仅允许操作当前应用拥有的调度任务
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> SdkCron(HttpContext ctx, HarborSdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        var app = identity.AppId;
        if (HttpMethods.IsDelete(ctx.Request.Method))
        {
            await opsDb.ExecuteWriteAsync("DELETE FROM cron_jobs WHERE app_id=$app AND job_key=$key", p =>
            {
                p.AddWithValue("$app", app);
                p.AddWithValue("$key", ctx.Request.RouteValues["jobKey"]);
            }, ct);
            return Results.NoContent();
        }
        var prefix = $"app://{app}/";
        string? key = null;
        if (HttpMethods.IsPost(ctx.Request.Method))
        {
            var input = await Input(ctx, Sdk.HarborSdkCronJobRequest);
            key = input.JobKey;
            if (string.IsNullOrWhiteSpace(key) || key.Contains('/') || string.IsNullOrWhiteSpace(input.TargetEndpoint) ||
                input.TargetEndpoint.Contains("..") || input.TargetEndpoint.Contains("://") ||
                !CronScheduleParser.TryComputeNextUtc(input.CronExpression, DateTimeOffset.UtcNow, out var next))
            {
                return Error(ctx, 400, "invalid_request");
            }
            if (input.PayloadJson != null)
            {
                using var payload = JsonDocument.Parse(input.PayloadJson);
            }
            await opsDb.ExecuteWriteAsync("""
                INSERT INTO cron_jobs VALUES($app,$key,$name,$expr,$url,$payload,$enabled,$next,NULL)
                ON CONFLICT(app_id,job_key) DO UPDATE SET name=$name,cron_expression=$expr,target_url=$url,
                    payload_json=$payload,enabled=$enabled,next_run_ms=$next
                """, p =>
            {
                p.AddWithValue("$app", app);
                p.AddWithValue("$key", key);
                p.AddWithValue("$name", (object?)input.Name ?? DBNull.Value);
                p.AddWithValue("$expr", input.CronExpression);
                p.AddWithValue("$url", prefix + input.TargetEndpoint.TrimStart('/'));
                p.AddWithValue("$payload", (object?)input.PayloadJson ?? DBNull.Value);
                p.AddWithValue("$enabled", input.Enabled);
                p.AddWithValue("$next", input.Enabled ? next.ToUnixTimeMilliseconds() : DBNull.Value);
            }, ct);
        }
        var jobs = await opsDb.QueryListAsync("""
            SELECT job_key,cron_expression,target_url,payload_json,enabled,name,next_run_ms,last_status
            FROM cron_jobs WHERE app_id=$app ORDER BY job_key
            """, r => new HarborSdkCronJob(r.GetString(0), r.GetString(1), r.GetString(2)[(prefix.Length - 1)..],
                r.GetNullableString(3), r.GetBoolean(4), r.GetNullableString(5), r.GetNullableInt64(6), r.GetNullableString(7)),
            p => p.AddWithValue("$app", app), ct);
        return key == null ? Results.Json(new HarborSdkCronListResponse(jobs), Sdk.HarborSdkCronListResponse)
            : Results.Json(jobs.Single(job => job.JobKey == key), Sdk.HarborSdkCronJob);
    }

    /// <summary>
    /// 使用授权时的根目录和相同的受控文件执行器
    /// </summary>
    /// <param name="input">请求内容</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>处理结果</returns>
    private Task<HostFileOperationResponse> GrantedOp(HostFileOperationRequest input, CancellationToken ct)
    {
        var json = HostBridgeJsonContext.Default;
        return agent?.IsSocketPresent == true ? agent.InvokeAsync("host.files.exec",
            JsonSerializer.Serialize(input, json.HostFileOperationRequest), json.HostFileOperationResponse, ct)
            : Task.FromResult(new HostLocalFileExecutor(input).Execute(ct));
    }

    /// <summary>
    /// 验证令牌, 授权方身份和相对路径后执行文件操作
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> GrantAsync(HttpContext ctx, HarborSdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        var grant = fileGrants.Resolve(ctx.Request.RouteValues["token"]!.ToString()!, identity.AppId);
        var caller = supervisor.Caller(identity.AppId, ctx.Request.Headers[HarborAppHost.HeaderTraceId]);
        if (grant == null || caller != null && (caller.AccountId.ToString() != grant.AccountId ||
            caller.LinuxUid != null && caller.LinuxUid != grant.LinuxUid) ||
            await coreDb.QueryScalarInt64Async("""
                SELECT count(*) FROM accounts WHERE id=$id AND status='active' AND coalesce(linux_uid,$effective)=$uid
                """, p =>
            {
                p.AddWithValue("$id", grant.AccountId);
                p.AddWithValue("$uid", grant.LinuxUid);
                p.AddWithValue("$effective", LinuxPeerCredentials.GetCurrentEffectiveUid());
            }, ct) != 1)
        {
            return Error(ctx, 403, "path_forbidden");
        }
        var relative = ctx.Request.Query["path"].ToString();
        if (relative != "" && (!grant.IsDirectory || Path.IsPathRooted(relative) || relative.Contains('\\') ||
            relative.Split('/').Any(part => part is "." or ".." or "")))
        {
            return Error(ctx, 403, "path_forbidden");
        }
        var path = relative == "" ? grant.TargetPath : Path.Combine(grant.TargetPath, relative);
        var input = new HostFileOperationRequest { HomeDirectory = grant.Home, Path = path, Operation = Properties };
        var op = ctx.Request.Path.Value!.Split('/')[^1];
        if (op == "info")
        {
            long? size = null;
            try
            {
                size = (await GrantedOp(input, ct)).Properties!.Entry.SizeBytes;
            }
            catch (HostBridgeException ex) when (ex.StatusCode == 404 && grant.Writable && !grant.IsDirectory)
            {
                size = 0;
            }
            return Results.Json(new HarborSdkFileGrantInfo(Path.GetFileName(grant.TargetPath), grant.IsDirectory, grant.Writable, size,
                grant.ExpiresAtMs), Sdk.HarborSdkFileGrantInfo);
        }
        if (op == "list" && grant.IsDirectory)
        {
            var entries = new List<HarborSdkWorkspaceEntry>();
            for (var page = 1; ; page++)
            {
                var list = (await GrantedOp(input with { Operation = List, Page = page, PageSize = 1000, ShowHidden = true }, ct)).List!;
                entries.AddRange(list.Items.Where(item => item.EntryKind != "symlink").Select(item =>
                    new HarborSdkWorkspaceEntry(item.Name, Path.Combine(relative, item.Name), item.EntryKind == "directory", item.SizeBytes)));
                if (page * 1000 >= list.Total)
                {
                    break;
                }
            }
            return Results.Json(new HarborSdkFileGrantListResponse(relative, entries), Sdk.HarborSdkFileGrantListResponse);
        }
        if (op == "read")
        {
            var block = (await GrantedOp(input with { Operation = ReadRange, RangeMaxBytes = 1048576 }, ct)).Range!;
            return Results.Stream(async stream =>
            {
                while (true)
                {
                    await stream.WriteAsync(block.Data, ct);
                    if (block.EndOfFile)
                    {
                        break;
                    }
                    block = (await GrantedOp(input with { Operation = ReadRange, RangeMaxBytes = 1048576,
                        RangeOffset = block.Offset + block.BytesRead }, ct)).Range!;
                }
            });
        }
        if (op != "write" || !grant.Writable || relative == "" && grant.IsDirectory || Core.CoreApi.ProtectedDatabase(path))
        {
            return Error(ctx, 403, "path_forbidden");
        }
        var parent = Path.GetDirectoryName(path)!;
        var slot = ".harbor-grant-" + Guid.NewGuid().ToString("N");
        var directory = Path.Combine(parent, slot);
        var temp = Path.Combine(directory, Path.GetFileName(path));
        await GrantedOp(input with { Operation = CreateDirectory, Path = parent, Name = slot }, ct);
        try
        {
            long offset = 0;
            var bytes = new byte[1048576];
            int read;
            do
            {
                read = await ctx.Request.Body.ReadAsync(bytes, ct);
                await GrantedOp(input with { Operation = WriteRange, Path = temp, RangeOffset = offset, Data = bytes[..read] }, ct);
                offset += read;
            } while (read > 0);
            await GrantedOp(input with { Operation = Move, Path = temp, TargetDirectory = parent, ConflictPolicy = "overwrite" }, ct);
            return Results.NoContent();
        }
        finally
        {
            await GrantedOp(input with { Operation = Delete, Path = directory }, CancellationToken.None);
        }
    }
}
