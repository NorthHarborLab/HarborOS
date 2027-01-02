using MistyBerry.AppSdk;
using MistyBerry.HostBridge;
using MistyBerry.Kernel.SystemTools;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using static MistyBerry.HostBridge.HostFileOperationKind;

namespace MistyBerry.Kernel.Packages;

/// <summary>
/// 承载应用授权, 调度和事件接口
/// </summary>
public sealed partial class KernelSdkSocketHost
{
    /// <summary>
    /// 由桌面与套接字服务共享的授权表
    /// </summary>
    private readonly FileGrantStore fileGrants = new();

    /// <summary>
    /// 宿主机操作代理
    /// </summary>
    private readonly IMistyBerryHostBridge? agent;

    /// <summary>
    /// 共享的源生成契约
    /// </summary>
    private static MistyBerryAppSdkJsonContext Sdk => MistyBerryAppSdkJsonContext.Default;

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
        routes.MapGet("/host/batch-permit", Handle(null, BatchPermitAsync));
        routes.MapGet("/host/pulse", Handle("host.pulse", GetHostPulseAsync));
        routes.MapPost("/tickets/issue", Handle("mcp.tickets", IssueMcpTicketAsync));
        routes.MapPost("/tickets/revoke-batch", Handle("mcp.tickets", RevokeMcpTicketBatchAsync));
        routes.MapGet("/tickets/{ticketId}", Handle("mcp.tickets", GetMcpTicketStatusAsync));
        routes.MapDelete("/tickets/{ticketId}", Handle("mcp.tickets", RevokeMcpTicketAsync));
        routes.MapPost("/mcp/rpc", Handle("mcp.invoke", HandleMcpRpcAsync));
        routes.MapPost("/secrets/proxy", Handle("secrets.proxy", ProxySecretRequestAsync));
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
        routes.MapGet("/ai/budget-summary", Handle("ai.invoke", GetAiBudgetSummaryAsync));
        MapAiSpeechEndpoints(routes);
        MapCompanionAndDelegation(routes);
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
    /// 发布或按主题与通配前缀拉取持久化事件
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> Events(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        if (HttpMethods.IsPost(ctx.Request.Method))
        {
            var input = await Input(ctx, Sdk.MistyBerrySdkEventPublishRequest).ConfigureAwait(false);
            using var json = JsonDocument.Parse(input.PayloadJson);
            var accountId = supervisor.ResolveAttributionAccountId(identity.AppId, ctx.Request.Headers);
            try
            {
                var id = await bus.PublishAsync(identity.AppId, input, accountId, isKernelInternal: false, ct).ConfigureAwait(false);
                return Results.Json(new MistyBerrySdkEventPublishResponse(id), Sdk.MistyBerrySdkEventPublishResponse);
            }
            catch (UnauthorizedAccessException)
            {
                return Error(ctx, 403, "topic_forbidden");
            }
        }
        var query = ctx.Request.Query;
        long.TryParse(query["afterId"], out var after);
        if (!await ValidEventCursorAsync(ctx, after))
        {
            return Error(ctx, 410, "event_cursor_expired");
        }
        var pollAccountId = supervisor.ResolveAttributionAccountId(identity.AppId, ctx.Request.Headers);
        var polled = await bus.PollAsync(
            query["topic"].ToString(),
            after,
            int.TryParse(query["limit"], out var limit) ? limit : 100,
            ct,
            callerAccountId: pollAccountId > 0 ? pollAccountId : 0L).ConfigureAwait(false);
        if (!await CanReadEventsAsync(ctx, identity.AppId, pollAccountId))
        {
            return Error(ctx, 403, "capability_denied");
        }
        return Results.Json(polled, Sdk.MistyBerrySdkEventPollResponse);
    }

    /// <summary>
    /// 标明最早可回放位置, 零游标代表读取当前保留窗口
    /// </summary>
    /// <param name="ctx">请求上下文</param>
    /// <param name="after">上次确认位置</param>
    /// <returns>能否从当前位置连续恢复</returns>
    private async Task<bool> ValidEventCursorAsync(HttpContext ctx, long after)
    {
        var first = await opsDb.QueryScalarInt64Async("SELECT coalesce(min(sequence),0) FROM os_event_log",
            cancellationToken: ctx.RequestAborted);
        if (!ctx.Response.HasStarted)
        {
            ctx.Response.Headers["X-MistyBerry-First-Event"] = first.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return after == 0 || after >= first - 1;
    }

    /// <summary>
    /// 采集宿主机 CPU, 内存, 负载, 温度传感器与持久化 SMART 摘要构成轻量脉冲响应
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>宿主机脉冲快照</returns>
    internal async Task<MistyBerrySdkHostPulseResponse> BuildHostPulseAsync(CancellationToken ct = default)
    {
        var sampled = LinuxProcSampler.Sample();
        var thermals = sampled.Sensors
            .Select(sensor => new MistyBerrySdkHostPulseThermal(sensor.Zone, sensor.Label, sensor.Celsius))
            .ToArray();
        double? maxThermal = thermals.Length > 0 ? thermals.Max(t => t.TemperatureC) : null;

        var disks = await opsDb.QueryListAsync("""
            SELECT current_device_path, model, health_grade, assessment, latest_temperature_c, latest_life_used_percent
            FROM disk_assets
            ORDER BY current_device_path ASC
            LIMIT 64;
            """, r => new MistyBerrySdkHostPulseDisk(
                r.GetString(0),
                r.GetNullableString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetNullableInt32(4),
                r.GetNullableInt32(5)),
            cancellationToken: ct).ConfigureAwait(false);

        var activeAlerts = (int)await opsDb.QueryScalarInt64Async(
            "SELECT count(*) FROM disk_alert_states WHERE is_active = 1;",
            cancellationToken: ct).ConfigureAwait(false);

        var healthyCount = disks.Count(d =>
            string.Equals(d.HealthGrade, "healthy", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(d.Assessment, "passed", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(d.HealthGrade, "good", StringComparison.OrdinalIgnoreCase));
        var warningCount = Math.Max(0, disks.Count - healthyCount);
        int? maxDiskTemp = disks.Where(d => d.TemperatureC.HasValue).Select(d => d.TemperatureC!.Value).DefaultIfEmpty().Max();
        if (!disks.Any(d => d.TemperatureC.HasValue))
        {
            maxDiskTemp = null;
        }

        var memPercent = sampled.MemTotalBytes > 0
            ? Math.Round(100d * sampled.MemUsedBytes / sampled.MemTotalBytes, 2)
            : 0d;

        return new MistyBerrySdkHostPulseResponse(
            sampled.LogicalCores,
            Math.Round(sampled.CpuPercent, 2),
            sampled.Load1,
            sampled.Load5,
            sampled.Load15,
            sampled.UptimeSeconds,
            sampled.MemTotalBytes,
            sampled.MemUsedBytes,
            sampled.MemAvailableBytes,
            memPercent,
            maxThermal,
            thermals,
            disks.Count,
            healthyCount,
            warningCount,
            activeAlerts,
            maxDiskTemp,
            disks,
            sampled.CollectedAtMs);
    }

    /// <summary>
    /// 响应 /sdk/v1/host/pulse 请求并返回轻量宿主机状态脉冲
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>脉冲响应</returns>
    private async Task<IResult> GetHostPulseAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        _ = identity;
        var pulse = await BuildHostPulseAsync(ctx.RequestAborted).ConfigureAwait(false);
        return Results.Json(pulse, Sdk.MistyBerrySdkHostPulseResponse);
    }

    /// <summary>
    /// 为当前应用签发任务级签名 MCP 能力票据
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>签发结果</returns>
    private async Task<IResult> IssueMcpTicketAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var accountId = supervisor.ResolveAttributionAccountId(identity.AppId, ctx.Request.Headers);
        if (!await CanUseScopedSdkAsync(ctx, identity.AppId, accountId, "mcp.tickets"))
        {
            return Error(ctx, 403, "access_denied");
        }

        var input = await ReadMcpAsync(ctx, Sdk.MistyBerrySdkMcpTicketIssueRequest).ConfigureAwait(false);
        var scope = McpTicketManager.ParseScopeOrThrow(input.ScopeJson ?? "{}");
        var headers = ctx.Request.Headers;
        if (input.AllowedTools is not { Count: > 0 and <= 30 } ||
            headers.ContainsKey(MistyBerryAppHost.HeaderDelegatedTaskToken) &&
            (supervisor.BillingTask(identity.AppId, headers) is not { } batch || batch != input.BatchId))
        {
            return Error(ctx, 400, "invalid_request");
        }
        foreach (var name in input.AllowedTools)
        {
            if (McpToolCatalog.Find(name) is not { } tool ||
                !await AuthorizeMcpAsync(ctx, identity, accountId, tool, scope, ctx.RequestAborted))
            {
                await auditStore.RecordAsync("mcp", "ticket.issue", $"app:{identity.AppId}", accountId > 0 ? accountId : null,
                    "unknown", "denied", "tool_not_allowed", "unix");
                return Error(ctx, 403, "access_denied");
            }
        }
        var issued = await mcpTickets.IssueTicketAsync(identity.AppId, accountId, input, ctx.RequestAborted,
            McpBinding(ctx, identity)).ConfigureAwait(false);
        await auditStore.RecordAsync(
            "mcp",
            "ticket.issue",
            $"app:{identity.AppId}",
            accountId > 0 ? accountId : null,
            issued.TicketId,
            "success",
            $"batch={issued.BatchId};maxCalls={issued.MaxCalls}",
            "unix",
            ct: ctx.RequestAborted).ConfigureAwait(false);
        return Results.Json(issued, Sdk.MistyBerrySdkMcpTicketIssueResponse);
    }

    /// <summary>
    /// 按任务批次即时吊销当前应用签发的全部 MCP 能力票据
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>吊销结果</returns>
    private async Task<IResult> RevokeMcpTicketBatchAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var accountId = supervisor.ResolveAttributionAccountId(identity.AppId, ctx.Request.Headers);
        if (!await CanUseScopedSdkAsync(ctx, identity.AppId, accountId, "mcp.tickets"))
        {
            return Error(ctx, 403, "access_denied");
        }

        var input = await ReadMcpAsync(ctx, Sdk.MistyBerrySdkMcpTicketRevokeBatchRequest).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(input.BatchId))
        {
            return Error(ctx, 400, "invalid_request");
        }

        var count = await mcpTickets.RevokeBatchAsync(input.BatchId, identity.AppId, ctx.RequestAborted, accountId).ConfigureAwait(false);
        await auditStore.RecordAsync(
            "mcp",
            "ticket.revoke_batch",
            $"app:{identity.AppId}",
            accountId > 0 ? accountId : null,
            input.BatchId.Trim(),
            "success",
            $"revoked={count}",
            "unix",
            ct: ctx.RequestAborted).ConfigureAwait(false);
        return Results.Json(new MistyBerrySdkMcpTicketRevokeBatchResponse(input.BatchId.Trim(), count), Sdk.MistyBerrySdkMcpTicketRevokeBatchResponse);
    }

    /// <summary>
    /// 查询单张 MCP 能力票据的实时状态
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>票据状态或 404</returns>
    private async Task<IResult> GetMcpTicketStatusAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var accountId = supervisor.ResolveAttributionAccountId(identity.AppId, ctx.Request.Headers);
        if (!await CanUseScopedSdkAsync(ctx, identity.AppId, accountId, "mcp.tickets"))
        {
            return Error(ctx, 403, "access_denied");
        }

        var ticketId = ctx.Request.RouteValues["ticketId"]?.ToString() ?? string.Empty;
        var status = await mcpTickets.GetStatusAsync(ticketId, identity.AppId, ctx.RequestAborted, accountId).ConfigureAwait(false);
        return status is null ? Error(ctx, 404, "ticket_not_found") : Results.Json(status, Sdk.MistyBerrySdkMcpTicketStatusResponse);
    }

    /// <summary>
    /// 即时吊销单张 MCP 能力票据
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>无内容响应或 404</returns>
    private async Task<IResult> RevokeMcpTicketAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var accountId = supervisor.ResolveAttributionAccountId(identity.AppId, ctx.Request.Headers);
        if (!await CanUseScopedSdkAsync(ctx, identity.AppId, accountId, "mcp.tickets"))
        {
            return Error(ctx, 403, "access_denied");
        }

        var ticketId = ctx.Request.RouteValues["ticketId"]?.ToString() ?? string.Empty;
        var revoked = await mcpTickets.RevokeTicketAsync(ticketId, identity.AppId, ctx.RequestAborted, accountId).ConfigureAwait(false);
        await auditStore.RecordAsync("mcp", "ticket.revoke", $"app:{identity.AppId}", accountId > 0 ? accountId : null,
            revoked ? ticketId : "unknown", revoked ? "success" : "denied", "", "unix");
        return revoked ? Results.NoContent() : Error(ctx, 404, "ticket_not_found");
    }

    /// <summary>
    /// 处理零反射静态多工具 MCP JSON-RPC 2.0 请求
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>JSON-RPC 2.0 响应</returns>
    private async Task<IResult> HandleMcpRpcAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var accountId = supervisor.ResolveAttributionAccountId(identity.AppId, ctx.Request.Headers);
        if (!await CanUseScopedSdkAsync(ctx, identity.AppId, accountId, "mcp.invoke"))
        {
            return Error(ctx, 403, "access_denied");
        }

        ctx.Response.Headers.CacheControl = "no-store";
        var input = await ReadMcpAsync(ctx, Sdk.MistyBerrySdkMcpRpcRequest);
        var dispatch = new McpDispatch(McpBinding(ctx, identity),
            (tool, scope, ct) => AuthorizeMcpAsync(ctx, identity, accountId, tool, scope, ct),
            (call, ct) => DispatchMcpAsync(ctx, identity, call, ct),
            (call, execute, ct) => McpProxyWriteAsync(ctx, identity, call, execute, ct),
            McpTicketManager.ComputeSubdelegatedBinding(identity.AppId, identity.Version, accountId));
        var response = await mcpGateway.HandleRpcAsync(input,
            ctx.Request.Headers[MistyBerryAppHost.HeaderMcpTicket].ToString(), identity.AppId, BuildHostPulseAsync,
            options.WorkspaceDirectory, ctx.RequestAborted, dispatch, accountId);
        return Results.Json(response, Sdk.MistyBerrySdkMcpRpcResponse);
    }

    /// <summary>
    /// 处理不透明出站密钥代理请求并对返回内容与错误执行强制脱敏
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>脱敏后的代理响应</returns>
    private async Task<IResult> ProxySecretRequestAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        var input = await Input(ctx, Sdk.MistyBerrySdkSecretProxyRequest).ConfigureAwait(false);
        if (input.Method?.Trim().ToUpperInvariant() is not ("GET" or "HEAD"))
        {
            await auditStore.RecordAsync("sdk", "secrets.proxy", $"app:{identity.AppId}", null,
                "external", "denied", "approval_required", "unix");
            return Error(ctx, 403, "access_denied");
        }
        try
        {
            var result = await secretProxy.ExecuteAsync(identity.AppId, input, scope: null, ctx.RequestAborted).ConfigureAwait(false);
            return Results.Json(result, Sdk.MistyBerrySdkSecretProxyResponse);
        }
        catch (SentinelProxyException ex)
        {
            return Error(ctx, ex.StatusCode, ex.ErrorCode);
        }
    }

    /// <summary>
    /// 仅允许操作当前应用拥有的调度任务
    /// </summary>
    /// <param name="ctx">当前请求上下文</param>
    /// <param name="identity">实例身份</param>
    /// <returns>接口响应</returns>
    private async Task<IResult> SdkCron(HttpContext ctx, MistyBerrySdkContextResponse identity)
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
            var input = await Input(ctx, Sdk.MistyBerrySdkCronJobRequest);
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
            """, r => new MistyBerrySdkCronJob(r.GetString(0), r.GetString(1), r.GetString(2)[(prefix.Length - 1)..],
                r.GetNullableString(3), r.GetBoolean(4), r.GetNullableString(5), r.GetNullableInt64(6), r.GetNullableString(7)),
            p => p.AddWithValue("$app", app), ct);
        return key == null ? Results.Json(new MistyBerrySdkCronListResponse(jobs), Sdk.MistyBerrySdkCronListResponse)
            : Results.Json(jobs.Single(job => job.JobKey == key), Sdk.MistyBerrySdkCronJob);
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
    private async Task<IResult> GrantAsync(HttpContext ctx, MistyBerrySdkContextResponse identity)
    {
        var ct = ctx.RequestAborted;
        var grant = fileGrants.Resolve(ctx.Request.RouteValues["token"]!.ToString()!, identity.AppId);
        var caller = supervisor.Caller(identity.AppId, ctx.Request.Headers[MistyBerryAppHost.HeaderTraceId]);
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
            return Results.Json(new MistyBerrySdkFileGrantInfo(Path.GetFileName(grant.TargetPath), grant.IsDirectory, grant.Writable, size,
                grant.ExpiresAtMs), Sdk.MistyBerrySdkFileGrantInfo);
        }
        if (op == "list" && grant.IsDirectory)
        {
            var entries = new List<MistyBerrySdkWorkspaceEntry>();
            for (var page = 1; ; page++)
            {
                var list = (await GrantedOp(input with { Operation = List, Page = page, PageSize = 1000, ShowHidden = true }, ct)).List!;
                entries.AddRange(list.Items.Where(item => item.EntryKind != "symlink").Select(item =>
                    new MistyBerrySdkWorkspaceEntry(item.Name, Path.Combine(relative, item.Name), item.EntryKind == "directory", item.SizeBytes)));
                if (page * 1000 >= list.Total)
                {
                    break;
                }
            }
            return Results.Json(new MistyBerrySdkFileGrantListResponse(relative, entries), Sdk.MistyBerrySdkFileGrantListResponse);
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
        if (ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit &&
            limit.MaxRequestBodySize is < 134217728)
        {
            limit.MaxRequestBodySize = 134217728;
        }
        var parent = Path.GetDirectoryName(path)!;
        var slot = ".mistyberry-grant-" + Guid.NewGuid().ToString("N");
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
            await GrantedOp(input with { Operation = Move, Path = temp, TargetDirectory = parent,
                ConflictPolicy = grant.NewFile ? null : "overwrite" }, ct);
            fileGrants.Created(ctx.Request.RouteValues["token"]!.ToString()!, grant);
            return Results.NoContent();
        }
        finally
        {
            await GrantedOp(input with { Operation = Delete, Path = directory }, CancellationToken.None);
        }
    }
}
