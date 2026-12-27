using Harbor.AppSdk;
using System.Diagnostics;
using System.Net;
using System.Text.Json;

namespace Harbor.Ladder.Server;

/// <summary>
/// Harbor Ladder 独立全栈软件后端启动入口
/// </summary>
internal static class Program
{
    /// <summary>
    /// 依据网关转发的语言偏好选择用户提示, 机器错误码保持不变
    /// </summary>
    /// <param name="ctx">当前独立应用的请求上下文</param>
    /// <param name="zh">默认中文提示</param>
    /// <param name="en">英文提示</param>
    /// <returns>与首选语言匹配的错误消息</returns>
    internal static string Localize(HttpContext ctx, string zh, string en)
    {
        var choices = ctx.Request.GetTypedHeaders().AcceptLanguage;
        if (choices is null)
        {
            return zh;
        }

        // 保留等权语言的原始顺序, 忽略显式拒绝或当前软件不支持的区域
        foreach (var choice in choices.Where(item => item.Quality is null or > 0)
                     .OrderByDescending(item => item.Quality ?? 1))
        {
            var language = choice.Value.ToString().Split('-')[0];
            if (language.Equals("en", StringComparison.OrdinalIgnoreCase))
            {
                return en;
            }

            if (language.Equals("zh", StringComparison.OrdinalIgnoreCase))
            {
                return zh;
            }
        }

        return zh;
    }

    /// <summary>
    /// 在应用专属 Unix 域套接字上注册分流策略管理与进程内引擎路由
    /// </summary>
    /// <param name="args">命令行参数</param>
    /// <returns>完成私库初始化并持续运行至应用关闭的异步任务</returns>
    public static async Task Main(string[] args)
    {
        var builder = HarborAppHost.CreateSlimSocketBuilder(args);
        var dataDir = Environment.GetEnvironmentVariable(HarborAppHost.EnvAppDataDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDir);
        using var store = new LadderStore(dataDir);
        await store.InitializeAsync(CancellationToken.None);
        using var sdk = HarborKernelSdkClient.CreateFromEnvironment();
        var json = LadderJsonContext.Default;
        var sdkJson = HarborAppSdkJsonContext.Default;

        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.TypeInfoResolverChain.Insert(0, json);
            options.SerializerOptions.TypeInfoResolverChain.Insert(1, sdkJson);
        });

        var app = builder.Build();
        app.Use(async (ctx, next) =>
        {
            try
            {
                // 内核通过专属套接字注入任务标识, 只有此回调允许无用户运行
                if (ctx.Request.Path == "/internal/cron/refresh" &&
                    ctx.Request.Headers[HarborAppHost.HeaderAccountId] == "0" &&
                    Guid.TryParseExact(ctx.Request.Headers[HarborAppHost.HeaderDelegatedTaskToken], "N", out _))
                {
                    await next(ctx);
                    return;
                }
                ctx.Features.Set(HarborAppHost.RequireCaller(ctx));
            }
            catch (UnauthorizedAccessException)
            {
                await Results.Json(new LadderErrorDto("caller_required", Localize(ctx, "请从桌面打开 Harbor Ladder", "Open Harbor Ladder from the desktop")), json.LadderErrorDto, statusCode: 401).ExecuteAsync(ctx);
                return;
            }

            try
            {
                await next(ctx);
            }
            catch (LadderException ex)
            {
                await Results.Json(new LadderErrorDto(ex.ErrorCode, Localize(ctx, "应用操作失败, 请检查授权和连接", "Application operation failed")), json.LadderErrorDto, statusCode: ex.StatusCode).ExecuteAsync(ctx);
            }
            catch (HarborSdkException ex)
            {
                await Results.Json(new LadderErrorDto(ex.ErrorCode, Localize(ctx, "应用操作失败, 请检查授权和连接", "Application operation failed")), json.LadderErrorDto, statusCode: ex.StatusCode).ExecuteAsync(ctx);
            }
            catch (InvalidOperationException ex) when (ex.Message is "ladder_conflict" or "ladder_schedule_conflict")
            {
                await Results.Json(new LadderErrorDto(ex.Message, Localize(ctx, "配置版本冲突, 请刷新后重试", "Configuration changed. Refresh and retry")), json.LadderErrorDto, statusCode: 409).ExecuteAsync(ctx);
            }
            catch (ArgumentException)
            {
                await Results.Json(new LadderErrorDto("ladder_invalid", Localize(ctx, "配置无效, 请核对输入", "Invalid configuration")), json.LadderErrorDto, statusCode: 400).ExecuteAsync(ctx);
            }
        });

        async Task<LadderRuntimeDto> QueryRuntimeAsync(string action, CancellationToken ct)
        {
            try
            {
                var reply = await LadderAgent.ExecuteAsync(new LadderRequest(action, 0, "", "", null, []), sdk, ct).ConfigureAwait(false);
                return LadderMappers.ToRuntimeDto(reply.Runtime);
            }
            catch (LadderException ex)
            {
                return LadderLogic.UnavailableRuntime(0, ex.ErrorCode == "capability_denied" ? "未获 host.network 或 host.exec 能力授权" : ex.Message);
            }
        }

        app.MapGet("/status", (RequestDelegate)(async ctx =>
        {
            var caller = ctx.Features.Get<HarborCallerIdentity>()!;
            var profile = await store.ReadProfileAsync(ctx.RequestAborted);
            await Results.Json(new LadderStatusResponse(caller.Username, caller.SudoActive, Environment.ProcessId, dataDir, profile.Version), json.LadderStatusResponse).ExecuteAsync(ctx);
        }));

        app.MapGet("/state", (RequestDelegate)(async ctx =>
        {
            var profile = await store.ReadProfileAsync(ctx.RequestAborted);
            var runtime = await QueryRuntimeAsync("state", ctx.RequestAborted);
            await Results.Json(LadderLogic.ToView(profile, runtime), json.LadderStateDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/snapshot", (RequestDelegate)(async ctx =>
            await Results.Json(await QueryRuntimeAsync("sample", ctx.RequestAborted), json.LadderRuntimeDto).ExecuteAsync(ctx)));

        app.MapGet("/connections", (RequestDelegate)(async ctx =>
        {
            var runtime = await QueryRuntimeAsync("connections", ctx.RequestAborted);
            await Results.Json(runtime.Connections, json.LadderConnectionDtoArray).ExecuteAsync(ctx);
        }));

        app.MapGet("/logs", (RequestDelegate)(async ctx =>
        {
            try
            {
                var reply = await LadderAgent.ExecuteAsync(new LadderRequest("logs", 0, "", "", null, []), sdk, ctx.RequestAborted);
                await Results.Json(reply.Lines, json.StringArray).ExecuteAsync(ctx);
            }
            catch (LadderException)
            {
                await Results.Json(Array.Empty<string>(), json.StringArray).ExecuteAsync(ctx);
            }
        }));

        app.MapGet("/refresh-schedule", (RequestDelegate)(async ctx =>
            await Results.Json(await store.ReadScheduleAsync(ctx.RequestAborted), json.LadderRefreshScheduleDto).ExecuteAsync(ctx)));

        app.MapPut("/refresh-schedule", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderRefreshScheduleUpdateRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("无效调度请求");
            var saved = await store.SaveScheduleAsync(input, ctx.RequestAborted);
            var cronExpr = input.ScheduleKind == "cron" && !string.IsNullOrWhiteSpace(input.CronExpression)
                ? input.CronExpression.Trim()
                : $"*/{Math.Clamp(input.IntervalSeconds / 60, 1, 59)} * * * *";
            try
            {
                await sdk.UpsertCronJobAsync(new HarborSdkCronJobRequest("ladder-refresh", cronExpr, "/internal/cron/refresh", "{}", input.AutoRefreshEnabled, "Harbor Ladder 订阅刷新"), ctx.RequestAborted);
            }
            catch (HarborSdkException)
            {
            }

            await Results.Json(saved, json.LadderRefreshScheduleDto).ExecuteAsync(ctx);
        }));

        app.MapPut("/policy", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderSavePolicyRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("策略载荷为空");
            var current = await store.ReadProfileAsync(ctx.RequestAborted);
            var normalizedRules = input.Policy.Rules.Select(r => string.IsNullOrEmpty(r.Id) ? r with { Id = Guid.NewGuid().ToString("N") } : r).ToArray();
            var next = current with { Policy = input.Policy with { Rules = normalizedRules } };
            var saved = await store.SaveProfileAsync(input.Version, next, ctx.RequestAborted);
            await TryAuditAsync(sdk, "policy.save", $"v{saved.Version}", ctx.RequestAborted);
            var runtime = await QueryRuntimeAsync("state", ctx.RequestAborted);
            await Results.Json(LadderLogic.ToView(saved, runtime), json.LadderStateDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/import-nodes", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderImportNodesRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("导入请求为空");
            var current = await store.ReadProfileAsync(ctx.RequestAborted);
            var raw = input.Data.Trim();
            var subId = input.Subscription;
            var subs = current.Subscriptions.ToList();
            if (!string.IsNullOrWhiteSpace(input.Name) && Uri.TryCreate(raw, UriKind.Absolute, out var subUri) && subUri.Scheme == "https")
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
                raw = await http.GetStringAsync(subUri, ctx.RequestAborted);
                subId = string.IsNullOrWhiteSpace(subId) ? Guid.NewGuid().ToString("N") : subId;
            }

            var (imported, skipped) = LadderLogic.ParseNodes(raw, subId);
            if (imported.Length == 0)
            {
                throw new ArgumentException("未识别到任何可导入的节点链接");
            }

            if (!string.IsNullOrWhiteSpace(subId) && !string.IsNullOrWhiteSpace(input.Name))
            {
                subs.RemoveAll(s => s.Id == subId);
                subs.Add(new LadderSubscriptionDto(subId, input.Name.Trim(), input.Interval, DateTimeOffset.UtcNow.ToString("O"), "", new LadderImportReportDto(imported.Length, skipped), input.Data.Trim()));
            }

            var mergedNodes = current.Nodes.Where(n => string.IsNullOrEmpty(subId) || n.Subscription != subId).Concat(imported).ToArray();
            var saved = await store.SaveProfileAsync(input.Version, current with { Nodes = mergedNodes, Subscriptions = subs.ToArray() }, ctx.RequestAborted);
            await TryAuditAsync(sdk, "nodes.import", $"{imported.Length} nodes", ctx.RequestAborted);
            var runtime = await QueryRuntimeAsync("state", ctx.RequestAborted);
            await Results.Json(LadderLogic.ToView(saved, runtime), json.LadderStateDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/remove", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderRemoveRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("删除请求为空");
            var current = await store.ReadProfileAsync(ctx.RequestAborted);
            var nextSubs = current.Subscriptions.Where(s => s.Id != input.Id).ToArray();
            var nextNodes = current.Nodes.Where(n => n.Id != input.Id && n.Subscription != input.Id).ToArray();
            var saved = await store.SaveProfileAsync(input.Version, current with { Subscriptions = nextSubs, Nodes = nextNodes }, ctx.RequestAborted);
            var runtime = await QueryRuntimeAsync("state", ctx.RequestAborted);
            await Results.Json(LadderLogic.ToView(saved, runtime), json.LadderStateDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/preview", (RequestDelegate)(async ctx =>
        {
            var profile = await store.ReadProfileAsync(ctx.RequestAborted);
            var engineReq = new LadderRequest(
                "preview",
                profile.Version,
                "",
                "",
                LadderMappers.ToEnginePolicy(profile.Policy),
                profile.Nodes.Select(LadderMappers.ToEngineNode).ToArray());
            var compiled = LadderPolicyCompiler.Compile(engineReq);
            var lines = compiled["rules"]!.AsArray().Select(x => x!.ToString()).ToArray();
            await Results.Json(lines, json.StringArray).ExecuteAsync(ctx);
        }));

        app.MapPost("/evaluate", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderSimulationRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("评估请求为空");
            var profile = await store.ReadProfileAsync(ctx.RequestAborted);
            var eval = LadderPolicyEvaluator.Evaluate(
                LadderMappers.ToEnginePolicy(profile.Policy),
                profile.Nodes.Select(LadderMappers.ToEngineNode).ToArray(),
                LadderMappers.ToEngineProbe(input.Probe));
            await Results.Json(LadderMappers.ToEvaluationDto(eval), json.LadderEvaluationDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/validate", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderSavePolicyRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("校验请求为空");
            var profile = await store.ReadProfileAsync(ctx.RequestAborted);
            var enginePolicy = LadderMappers.ToEnginePolicy(input.Policy);
            var engineNodes = profile.Nodes.Select(LadderMappers.ToEngineNode).ToArray();
            _ = LadderPolicyCompiler.Compile(new LadderRequest("preview", input.Version, "", "", enginePolicy, engineNodes));
            var eval = LadderPolicyEvaluator.Evaluate(enginePolicy, engineNodes, new LadderProbe("", "", "", "", 0, "tcp", ""));
            await Results.Json(LadderMappers.ToEvaluationDto(eval), json.LadderEvaluationDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/rule-sets", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderSetInputRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("规则集请求为空");
            var current = await store.ReadProfileAsync(ctx.RequestAborted);
            var text = input.Data;
            var sources = new Dictionary<string, string>(current.Sources, StringComparer.Ordinal);
            var id = string.IsNullOrWhiteSpace(input.Id) ? Guid.NewGuid().ToString("N") : input.Id;
            if (input.Remote)
            {
                var urlText = string.IsNullOrWhiteSpace(text) ? sources.GetValueOrDefault(id) : text;
                if (!Uri.TryCreate(urlText, UriKind.Absolute, out var uri) || uri.Scheme != "https")
                {
                    throw new ArgumentException("请输入有效的 HTTPS 规则集地址");
                }

                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
                text = await http.GetStringAsync(uri, ctx.RequestAborted);
                sources[id] = uri.AbsoluteUri;
            }

            var entries = LadderLogic.ParseRuleSet(text, input.Kind);
            var sets = (current.Policy.Sets ?? []).ToList();
            var prev = sets.FirstOrDefault(s => s.Id == id);
            var updatedSet = new LadderRuleSetDto(
                id,
                input.Name.Trim(),
                input.Kind,
                entries,
                input.Remote,
                input.Remote ? input.Interval : 0,
                DateTimeOffset.UtcNow.ToString("O"),
                prev is null ? entries.Length : entries.Except(prev.Entries, StringComparer.Ordinal).Count(),
                prev is null ? 0 : prev.Entries.Except(entries, StringComparer.Ordinal).Count());
            sets.RemoveAll(s => s.Id == id);
            sets.Add(updatedSet);
            var saved = await store.SaveProfileAsync(input.Version, current with { Policy = current.Policy with { Sets = sets.ToArray() }, Sources = sources }, ctx.RequestAborted);
            var runtime = await QueryRuntimeAsync("state", ctx.RequestAborted);
            await Results.Json(LadderLogic.ToView(saved, runtime), json.LadderStateDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/rule-sets/refresh", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderRefreshSetRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("刷新请求为空");
            var current = await store.ReadProfileAsync(ctx.RequestAborted);
            var set = current.Policy.Sets?.FirstOrDefault(s => s.Id == input.Id && s.Remote)
                ?? throw new ArgumentException("未找到指定远程规则集");
            if (!current.Sources.TryGetValue(set.Id, out var urlText) || !Uri.TryCreate(urlText, UriKind.Absolute, out var uri))
            {
                throw new ArgumentException("规则集来源地址丢失");
            }

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            var entries = LadderLogic.ParseRuleSet(await http.GetStringAsync(uri, ctx.RequestAborted), set.Kind);
            var nextSets = current.Policy.Sets!.Select(s => s.Id == set.Id
                ? s with
                {
                    Entries = entries,
                    Updated = DateTimeOffset.UtcNow.ToString("O"),
                    Added = entries.Except(s.Entries, StringComparer.Ordinal).Count(),
                    Removed = s.Entries.Except(entries, StringComparer.Ordinal).Count(),
                }
                : s).ToArray();
            var saved = await store.SaveProfileAsync(input.Version, current with { Policy = current.Policy with { Sets = nextSets } }, ctx.RequestAborted);
            var runtime = await QueryRuntimeAsync("state", ctx.RequestAborted);
            await Results.Json(LadderLogic.ToView(saved, runtime), json.LadderStateDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/dns/preview", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderSimulationRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("DNS 预览请求为空");
            var profile = await store.ReadProfileAsync(ctx.RequestAborted);
            var preview = LadderPolicyEvaluator.DnsPreview(
                LadderMappers.ToEnginePolicy(profile.Policy),
                LadderMappers.ToEngineProbe(input.Probe));
            await Results.Json(new LadderDnsPreviewDto(preview), json.LadderDnsPreviewDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/dns/test", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderSimulationRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("DNS 探测请求为空");
            var profile = await store.ReadProfileAsync(ctx.RequestAborted);
            var enginePolicy = LadderMappers.ToEnginePolicy(profile.Policy);
            var engineNodes = profile.Nodes.Select(LadderMappers.ToEngineNode).ToArray();
            var desc = LadderPolicyEvaluator.DnsPreview(enginePolicy, LadderMappers.ToEngineProbe(input.Probe));

            if (LadderDnsTest.IsInstalled && !string.IsNullOrWhiteSpace(input.Probe.Host))
            {
                var dnsResult = await LadderDnsTest.RunAsync(
                    new LadderRequest("dns-test", input.Version, input.Probe.Host.Trim(), "", enginePolicy, engineNodes),
                    sdk,
                    ctx.RequestAborted);
                await Results.Json(new LadderDnsTestDto(desc, dnsResult.Delay, dnsResult.Lines), json.LadderDnsTestDto).ExecuteAsync(ctx);
                return;
            }

            var watch = Stopwatch.StartNew();
            string[] addrs = [];
            if (!string.IsNullOrWhiteSpace(input.Probe.Host))
            {
                try
                {
                    var ips = await Dns.GetHostAddressesAsync(input.Probe.Host.Trim(), ctx.RequestAborted);
                    addrs = ips.Select(ip => ip.ToString()).Take(16).ToArray();
                }
                catch (Exception ex) when (ex is System.Net.Sockets.SocketException or ArgumentException)
                {
                    desc = $"DNS 解析失败: {ex.Message}";
                }
            }

            await Results.Json(new LadderDnsTestDto(desc, (int)watch.ElapsedMilliseconds, addrs), json.LadderDnsTestDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/control", (RequestDelegate)(async ctx =>
        {
            var caller = ctx.Features.Get<HarborCallerIdentity>()!;
            if (!caller.SudoActive)
            {
                await Results.Json(new LadderErrorDto("sudo_elevation_required", Localize(ctx, "需要 Sudo 提权确认", "Sudo confirmation is required")), json.LadderErrorDto, statusCode: 403).ExecuteAsync(ctx);
                return;
            }

            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderControlRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("控制参数为空");
            if (input.Action is not ("apply" or "stop" or "confirm" or "rollback"))
            {
                throw new ArgumentException("未知控制指令");
            }

            var profile = await store.ReadProfileAsync(ctx.RequestAborted);
            var engineReq = new LadderRequest(
                input.Action,
                input.Version,
                input.Action == "confirm" ? input.Pending : "",
                "",
                input.Action == "apply" ? LadderMappers.ToEnginePolicy(profile.Policy) : null,
                input.Action == "apply" ? profile.Nodes.Select(LadderMappers.ToEngineNode).ToArray() : []);
            var reply = await LadderAgent.ExecuteAsync(engineReq, sdk, ctx.RequestAborted);
            await TryAuditAsync(sdk, $"control.{input.Action}", $"v{input.Version}", ctx.RequestAborted);
            await Results.Json(LadderMappers.ToRuntimeDto(reply.Runtime), json.LadderRuntimeDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/connections/disconnect", (RequestDelegate)(async ctx =>
        {
            var caller = ctx.Features.Get<HarborCallerIdentity>()!;
            if (!caller.SudoActive)
            {
                await Results.Json(new LadderErrorDto("sudo_elevation_required", Localize(ctx, "需要 Sudo 提权确认", "Sudo confirmation is required")), json.LadderErrorDto, statusCode: 403).ExecuteAsync(ctx);
                return;
            }

            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderIdRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("目标连接标识为空");
            await LadderAgent.ExecuteAsync(new LadderRequest("disconnect", 0, input.Id, "", null, []), sdk, ctx.RequestAborted);
            ctx.Response.StatusCode = 204;
        }));

        app.MapPost("/nodes/test", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderIdRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("节点标识为空");
            var reply = await LadderAgent.ExecuteAsync(new LadderRequest("test", 0, input.Id, "", null, []), sdk, ctx.RequestAborted);
            await Results.Json(reply.Delay, json.Int32).ExecuteAsync(ctx);
        }));

        app.MapPost("/internal/cron/refresh", (RequestDelegate)(ctx =>
        {
            ctx.Response.StatusCode = 200;
            return Task.CompletedTask;
        }));
        await app.RunAsync();
    }

    /// <summary>
    /// 尽力向系统审计库上报分流操作事件
    /// </summary>
    /// <param name="sdk">内核 SDK 客户端</param>
    /// <param name="action">操作名称</param>
    /// <param name="target">目标描述</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    private static async Task TryAuditAsync(HarborKernelSdkClient sdk, string action, string target, CancellationToken ct)
    {
        try
        {
            await sdk.WriteAuditAsync(new HarborSdkAuditWriteRequest("host.network", action, target, "success", "harbor-ladder"), ct).ConfigureAwait(false);
        }
        catch (HarborSdkException)
        {
        }
    }
}
