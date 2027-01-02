using MistyBerry.AppSdk;
using System.Text.Json;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// MistyBerry Ladder 独立全栈软件后端启动入口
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
    /// 在应用专属 Unix 域套接字或本地回环开发端口上注册分流策略管理与进程内引擎路由
    /// </summary>
    /// <param name="args">命令行参数</param>
    /// <returns>完成私库初始化并持续运行至应用关闭的异步任务</returns>
    public static async Task Main(string[] args)
    {
        var rawDataDir = Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvAppDataDir);
        if (args is ["--geo-prepare" or "--geo-commit", ..])
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(rawDataDir);
            using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            try
            {
                Console.WriteLine(await LadderGeoUpdate.RunAsync(rawDataDir, args, deadline.Token));
            }
            catch (Exception)
            {
                Console.WriteLine("failed");
                Environment.ExitCode = 1;
            }

            return;
        }

        if (string.IsNullOrWhiteSpace(rawDataDir) &&
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(MistyBerryAppHost.EnvDevListenHttp)))
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(rawDataDir);
        }

        var builder = MistyBerryAppHost.CreateAppBuilder(args);
        var json = LadderJsonContext.Default;
        builder.AddMistyBerryApp(
            json,
            LadderLocationJson.Default,
            LadderLogJson.Default,
            LadderTrafficJson.Default,
            LadderBatchJson.Default,
            LadderDnsCacheJson.Default);

        var app = builder.Build();
        var runtime = app.Services.GetRequiredService<MistyBerryAppRuntime>();
        var dataDir = runtime.DataDir;
        var sdk = app.Services.GetRequiredService<IMistyBerryKernelSdkClient>();
        using var interfaces = LadderInterfaces.CreateClient(runtime);
        using var store = new LadderStore(dataDir);
        await store.InitializeAsync(CancellationToken.None);
        using var geo = new LadderGeoCatalog(dataDir, app.Lifetime.ApplicationStopping);
        using var dnsCache = new LadderDnsCache(LadderAgent.ControlClient, LadderDnsCache.ActiveSession);
        using var locations = new LadderNodeLocations(geo, LadderAgent.ControlClient, dnsCache);
        using var refreshPlan = new LadderRefresh(store, sdk);
        app.UseMistyBerryGateway(new MistyBerryGatewayOptions
        {
            RequireCallerByDefault = false,
            EnableWebSockets = false,
        });
        app.Use(async (ctx, next) =>
        {
            try
            {
                // 内核通过专属套接字注入任务标识, 只有此回调允许无用户运行
                if (ctx.Request.Path != LadderRefresh.Endpoint || !LadderRefresh.IsCron(ctx.Request))
                {
                    _ = ctx.GetMistyBerryCaller();
                }
            }
            catch (UnauthorizedAccessException)
            {
                await Results.Json(new LadderErrorDto("caller_required", Localize(ctx, "请从桌面打开 MistyBerry Ladder", "Open MistyBerry Ladder from the desktop")), json.LadderErrorDto, statusCode: 401).ExecuteAsync(ctx);
                return;
            }

            try
            {
                await next(ctx);
            }
            catch (LadderException ex)
            {
                var message = ex.ErrorCode switch
                {
                    "ladder_schedule_sync" => Localize(ctx, "内核调度任务未登记成功, 请检查定时任务授权后重试", "Scheduler registration failed. Check the cron permission and retry."),
                    "dns_cache_query" => Localize(ctx, "运行中内核的 DNS 查询失败", "The running DNS resolver did not answer."),
                    "dns_cache_flush" => Localize(ctx, "内核未确认清空 DNS 缓存", "The engine did not confirm the DNS cache flush."),
                    "engine_missing" => Localize(ctx, "该内核或适配器尚未安装", "Engine or adapter missing"),
                    "engine_unsupported" => Localize(ctx, "此适配器仅支持本机混合端口, 请检查 TUN、共享、规则集与 DNS 策略", "Local mixed proxy only. Check TUN, LAN, rule sets and DNS settings"),
                    "ladder_control_failed" => Localize(ctx, "内核检查或切换失败, 请核对配置和服务状态", "Core validation or switch failed. Check settings and service status"),
                    "interface_overlap" => Localize(ctx, "对端在保护网段内或与代理节点共用 IP，请检查排除范围和节点地址。", "Peer overlaps a protected range or a proxy server. Check exclusions and node addresses."),
                    "interface_endpoint" => Localize(ctx, "请填写完整的对端 IP 及 1 到 65535 之间的端口。", "Enter a peer IP and port from 1 to 65535."),
                    "interface_rules" => Localize(ctx, "该对端有重复或拒绝规则，请在分流策略中核对。", "Check duplicate or reject rules for this peer in Policies."),
                    "interface_binding" => Localize(ctx, "已有多条或受限的 tailscaled 绑定，请在应用分流中调整。", "Review multiple or restricted tailscaled bindings in App Routing."),
                    "interface_ipv6" => Localize(ctx, "IPv6 对端需要先开启双栈接管。", "Enable IPv6 routing for an IPv6 peer."),
                    "interface_scan" => Localize(ctx, "无法读取网络快照，请检查主机网络权限。", "Cannot read the network snapshot. Check host network permissions."),
                    "geo_missing" => Localize(ctx, "请在设置选择包含所需分类的本地版本并保存", "Select and save a local release containing the required categories"),
                    "geo_invalid" => Localize(ctx, "数据校验失败, 请选择其他版本", "Data verification failed. Select another release"),
                    _ => Localize(ctx, "应用操作失败, 请检查授权和连接", "Application operation failed")
                };
                await Results.Json(new LadderErrorDto(ex.ErrorCode, message), json.LadderErrorDto, statusCode: ex.StatusCode).ExecuteAsync(ctx);
            }
            catch (MistyBerrySdkException ex)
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
            LadderRuntimeDto runtime;
            try
            {
                var reply = await LadderAgent.ExecuteAsync(new LadderRequest(action, 0, "", "", null, []), sdk, ct).ConfigureAwait(false);
                runtime = LadderMappers.ToRuntimeDto(reply.Runtime);
            }
            catch (LadderException ex)
            {
                runtime = LadderLogic.UnavailableRuntime(0, ex.ErrorCode == "capability_denied" ? "未获 host.network 或 host.exec 能力授权" : ex.Message);
            }

            // 内核暂时离线时仍可读取独立采集器已保存的统计
            return action is "sample" or "state"
                ? runtime with { Traffic = LadderTraffic.Read(), Usage = LadderTrafficUsage.Read() }
                : runtime;
        }

        app.MapGet("/interfaces", (RequestDelegate)(async ctx =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            var profile = await store.ReadProfileAsync(ctx.RequestAborted);
            var items = await LadderInterfaces.ScanAsync(interfaces, ctx.GetMistyBerryCaller(), profile.Policy, ctx.RequestAborted);
            await Results.Json(items, json.LadderInterfaceArray).ExecuteAsync(ctx);
        }));

        app.MapPost("/interfaces/preview", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderInterfaceRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("网卡策略为空");
            var profile = await store.ReadProfileAsync(ctx.RequestAborted);
            var policy = LadderInterfacePlan.Preview(profile, input);
            await Results.Json(policy, json.LadderPolicyDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/engines", (RequestDelegate)(async ctx =>
            await Results.Json(LadderEngine.List(), json.LadderEngineArray).ExecuteAsync(ctx)));

        app.MapGet("/geodata/auto", (RequestDelegate)(async ctx =>
            await Results.Json(LadderGeoUpdate.Read(dataDir), json.LadderGeoSchedule).ExecuteAsync(ctx)));

        app.MapPut("/geodata/auto", (RequestDelegate)(async ctx =>
        {
            if (!ctx.GetMistyBerryCaller().SudoActive)
            {
                await Results.Json(new LadderErrorDto("sudo_elevation_required", Localize(ctx, "需要 Sudo 提权确认", "Sudo confirmation is required")), json.LadderErrorDto, statusCode: 403).ExecuteAsync(ctx);
                return;
            }

            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderGeoSwitch, ctx.RequestAborted)
                ?? throw new ArgumentException("缺少更新开关");
            LadderGeoUpdate.Set(dataDir, input.Enabled);
            await TryAuditAsync(sdk, "geodata.auto", input.Enabled ? "enabled" : "disabled", ctx.RequestAborted);
            await Results.Json(LadderGeoUpdate.Read(dataDir), json.LadderGeoSchedule).ExecuteAsync(ctx);
        }));

        app.MapGet("/geodata", (RequestDelegate)(async ctx =>
        {
            var profile = await store.ReadProfileAsync(ctx.RequestAborted);
            await Results.Json(geo.Status(profile.Geo), json.LadderGeoStatus).ExecuteAsync(ctx);
        }));

        app.MapPost("/geodata/catalog", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderGeoDownload, ctx.RequestAborted)
                ?? throw new ArgumentException("缺少版本");
            var index = geo.Index(geo.Resolve(input.Tag));
            await Results.Json(index.Counts, json.GeoCounts).ExecuteAsync(ctx);
        }));

        app.MapPost("/geodata/check", (RequestDelegate)(async ctx =>
        {
            var profile = await store.ReadProfileAsync(ctx.RequestAborted);
            geo.Start(null);
            await Results.Json(geo.Status(profile.Geo), json.LadderGeoStatus).ExecuteAsync(ctx);
        }));

        app.MapPost("/geodata/download", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderGeoDownload, ctx.RequestAborted)
                ?? throw new ArgumentException("缺少版本");
            var profile = await store.ReadProfileAsync(ctx.RequestAborted);
            geo.Start(input.Tag ?? "");
            await Results.Json(geo.Status(profile.Geo), json.LadderGeoStatus).ExecuteAsync(ctx);
        }));

        app.MapGet("/status", (RequestDelegate)(async ctx =>
        {
            var caller = ctx.GetMistyBerryCaller();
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

        app.MapGet("/traffic/history", (RequestDelegate)(async ctx =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            await Results.Json(LadderTrafficHistory.Read(), LadderTrafficJson.Default.LadderTrafficHistory).ExecuteAsync(ctx);
        }));

        app.MapGet("/connections", (RequestDelegate)(async ctx =>
        {
            var runtime = await QueryRuntimeAsync("connections", ctx.RequestAborted);
            await Results.Json(runtime.Connections, json.LadderConnectionDtoArray).ExecuteAsync(ctx);
        }));

        using var logFeed = new LadderLogFeed(LadderAgent.ControlClient);
        LadderDnsCacheApi.Map(app, dnsCache, logFeed, ct => TryAuditAsync(sdk, "dns.flush", "mihomo", ct));
        app.MapGet("/logs/live", (RequestDelegate)(async ctx =>
        {
            var query = ctx.Request.Query;
            var after = query["after"].ToString();
            if (!long.TryParse(after.Length == 0 ? "0" : after, out var cursor))
            {
                throw new ArgumentException("无效日志游标");
            }

            var batch = logFeed.Read(query["stream"].ToString(), cursor, query["level"].FirstOrDefault() ?? "info");
            ctx.Response.Headers.CacheControl = "no-store";
            await Results.Json(batch, LadderLogJson.Default.LadderLogBatch).ExecuteAsync(ctx);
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
            await Results.Json(await refreshPlan.ReadAsync(ctx.RequestAborted), json.LadderRefreshScheduleDto).ExecuteAsync(ctx)));

        app.MapPut("/refresh-schedule", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderRefreshScheduleUpdateRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("无效调度请求");
            var saved = await refreshPlan.SaveAsync(input, ctx.RequestAborted);
            await Results.Json(saved, json.LadderRefreshScheduleDto).ExecuteAsync(ctx);
        }));

        app.MapPut("/policy", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderSavePolicyRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("策略载荷为空");
            var current = await store.ReadProfileAsync(ctx.RequestAborted);
            var normalizedRules = input.Policy.Rules.Select(r => string.IsNullOrEmpty(r.Id) ? r with { Id = Guid.NewGuid().ToString("N") } : r).ToArray();
            var release = input.GeoTag == null ? current.Geo : geo.Resolve(input.GeoTag);
            var policy = input.Policy with
            {
                Rules = normalizedRules, Engine = LadderEngine.Identifier(input.Policy.Engine),
                Settings = input.Policy.Settings with { DesktopProxy = false }
            };
            geo.Validate(policy, release);
            var engine = LadderMappers.ToEnginePolicy(policy);
            _ = LadderPolicyPlan.Build(engine);
            if (engine.DnsPolicy != null)
            {
                var targets = engine.Groups.Select(x => x.Name).Concat(current.Nodes.Select(x => x.Id))
                    .Append("DIRECT").Distinct().ToDictionary(x => x, StringComparer.Ordinal);
                _ = LadderDns.Compile(engine, targets);
            }

            var next = current with { Policy = policy, Geo = release };
            var saved = await store.SaveProfileAsync(input.Version, next, ctx.RequestAborted);
            await TryAuditAsync(sdk, "policy.save", $"v{saved.Version}", ctx.RequestAborted);
            var runtime = await QueryRuntimeAsync("state", ctx.RequestAborted);
            await Results.Json(LadderLogic.ToView(saved, runtime), json.LadderStateDto).ExecuteAsync(ctx);
        }));

        app.MapGet("/nodes/locations", (RequestDelegate)(async ctx =>
        {
            var profile = await store.ReadProfileAsync(ctx.RequestAborted);
            var reply = await locations.ReadAsync(profile, ctx.RequestAborted);
            ctx.Response.Headers.CacheControl = "no-store";
            await Results.Json(reply, LadderLocationJson.Default.LadderLocationReply).ExecuteAsync(ctx);
        }));

        app.MapPut("/nodes/alias", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderNodeAliasRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("节点别名为空");
            var saved = await store.SetAliasAsync(input, ctx.RequestAborted);
            await TryAuditAsync(sdk, "nodes.alias", $"v{saved.Version}", ctx.RequestAborted);
            var runtime = await QueryRuntimeAsync("state", ctx.RequestAborted);
            await Results.Json(LadderLogic.ToView(saved, runtime), json.LadderStateDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/nodes/test-many", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, LadderBatchJson.Default.LadderBatchRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("测速请求为空");
            var profile = await store.ReadProfileAsync(ctx.RequestAborted);
            var batch = await LadderBatch.TestAsync(input, profile, LadderAgent.ControlClient, ctx.RequestAborted);
            await Results.Json(batch, LadderBatchJson.Default.LadderBatchReply).ExecuteAsync(ctx);
        }));

        app.MapPost("/subscriptions/refresh", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, LadderBatchJson.Default.LadderBatchRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("更新请求为空");
            var batch = await LadderBatch.RefreshAsync(input, store, LadderSubscriptionSource.DownloadAsync,
                ctx.RequestAborted, LadderTrafficUsage.MeteredNodeIds());
            if (batch.Items.Any(x => x.Error.Length == 0))
            {
                await TryAuditAsync(sdk, "subscriptions.refresh", $"v{batch.Version}", ctx.RequestAborted);
            }

            await Results.Json(batch, LadderBatchJson.Default.LadderBatchReply).ExecuteAsync(ctx);
        }));

        app.MapPost("/import-nodes", (RequestDelegate)(async ctx =>
        {
            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderImportNodesRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("导入请求为空");
            if (!string.IsNullOrWhiteSpace(input.Subscription))
            {
                var refresh = await LadderBatch.RefreshAsync(new LadderBatchRequest(input.Version, [input.Subscription]),
                    store, LadderSubscriptionSource.DownloadAsync, ctx.RequestAborted, LadderTrafficUsage.MeteredNodeIds());
                if (refresh.Items[0].Error.Length != 0)
                {
                    throw new LadderException(502, "ladder_subscription_download", "订阅刷新失败");
                }

                await TryAuditAsync(sdk, "subscriptions.refresh", $"v{refresh.Version}", ctx.RequestAborted);
                var view = LadderLogic.ToView(await store.ReadProfileAsync(ctx.RequestAborted), await QueryRuntimeAsync("state", ctx.RequestAborted));
                await Results.Json(view, json.LadderStateDto).ExecuteAsync(ctx);
                return;
            }

            var current = await store.ReadProfileAsync(ctx.RequestAborted);
            var raw = input.Data.Trim();
            var subId = "";
            var subs = current.Subscriptions.ToList();
            if (!string.IsNullOrWhiteSpace(input.Name))
            {
                raw = await LadderSubscriptionSource.DownloadAsync(raw, ctx.RequestAborted);
                subId = Guid.NewGuid().ToString("N");
            }

            var (imported, skipped) = LadderLogic.ParseNodes(raw, subId);
            if (imported.Length == 0)
            {
                throw new ArgumentException("未识别到任何可导入的节点链接");
            }

            if (!string.IsNullOrWhiteSpace(subId) && !string.IsNullOrWhiteSpace(input.Name))
            {
                subs.Add(new LadderSubscriptionDto(subId, input.Name.Trim(), input.Interval, DateTimeOffset.UtcNow.ToString("O"), "", new LadderImportReportDto(imported.Length, skipped), input.Data.Trim()));
            }

            var mergedNodes = current.Nodes.Concat(imported).ToArray();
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
            geo.Validate(profile.Policy, profile.Geo);
            LadderEngine.Require(engineReq.Policy!);
            var compiled = LadderPolicyCompiler.Compile(engineReq);
            LadderGeoCatalog.Attach(compiled, profile.Geo);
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
                LadderMappers.ToEngineProbe(input.Probe),
                profile.Geo == null ? null : geo.Index(profile.Geo).Match);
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

                text = await LadderSubscriptionSource.DownloadAsync(uri.AbsoluteUri, ctx.RequestAborted);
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
            await refreshPlan.RefreshSetAsync(input.Version, input.Id, ctx.RequestAborted);
            var saved = await store.ReadProfileAsync(ctx.RequestAborted);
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
                LadderMappers.ToEngineProbe(input.Probe), profile.Geo == null ? null : geo.Index(profile.Geo).Match);
            await Results.Json(new LadderDnsPreviewDto(preview), json.LadderDnsPreviewDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/dns/test", (RequestDelegate)(async ctx =>
        {
            if (!ctx.GetMistyBerryCaller().SudoActive)
            {
                await Results.Json(new LadderErrorDto("sudo_elevation_required", Localize(ctx, "需要 Sudo 提权确认", "Sudo confirmation is required")), json.LadderErrorDto, statusCode: 403).ExecuteAsync(ctx);
                return;
            }

            var input = await JsonSerializer.DeserializeAsync(ctx.Request.Body, json.LadderSimulationRequest, ctx.RequestAborted)
                ?? throw new ArgumentException("DNS 探测请求为空");
            var profile = await store.ReadProfileAsync(ctx.RequestAborted);
            var enginePolicy = LadderMappers.ToEnginePolicy(profile.Policy);
            var engineNodes = profile.Nodes.Select(LadderMappers.ToEngineNode).ToArray();
            var probe = LadderMappers.ToEngineProbe(input.Probe);
            Func<LadderCondition, LadderProbe, bool?>? match = profile.Geo == null ? null : geo.Index(profile.Geo).Match;
            var desc = LadderPolicyEvaluator.DnsPreview(enginePolicy, probe, match);
            if (enginePolicy.DnsPolicy is { } dns)
            {
                var rule = LadderPolicyEvaluator.ResolveDns(enginePolicy, probe, match);
                enginePolicy = enginePolicy with
                {
                    DnsPolicy = dns with
                    {
                        Rules = rule == null ? [] : [rule with { Kind = "DOMAIN", Value = probe.Host.Trim() }]
                    }
                };
            }

            if (!enginePolicy.Settings.Dns || string.IsNullOrWhiteSpace(input.Probe.Host))
            {
                throw new ArgumentException("请启用内置解析并提供测试域名");
            }

            var dnsResult = await LadderDnsTest.RunAsync(
                new LadderRequest("dns-test", input.Version, input.Probe.Host.Trim(), "", enginePolicy, engineNodes),
                sdk,
                ctx.RequestAborted);
            await Results.Json(new LadderDnsTestDto(desc, dnsResult.Delay, dnsResult.Lines), json.LadderDnsTestDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/control", (RequestDelegate)(async ctx =>
        {
            var caller = ctx.GetMistyBerryCaller();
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
            if (input.Action == "apply" && input.Version != profile.Version)
            {
                throw new InvalidOperationException("ladder_conflict");
            }

            if (input.Action == "apply")
            {
                geo.Validate(profile.Policy, profile.Geo);
            }

            var engineReq = new LadderRequest(
                input.Action,
                input.Version,
                input.Action == "confirm" ? input.Pending : "",
                "",
                input.Action == "apply" ? LadderMappers.ToEnginePolicy(profile.Policy) : null,
                input.Action == "apply" ? profile.Nodes.Select(LadderMappers.ToEngineNode).ToArray() : [],
                profile.Geo);
            var reply = await LadderAgent.ExecuteAsync(engineReq, sdk, ctx.RequestAborted);
            await TryAuditAsync(sdk, $"control.{input.Action}", $"v{input.Version}", ctx.RequestAborted);
            await Results.Json(LadderMappers.ToRuntimeDto(reply.Runtime), json.LadderRuntimeDto).ExecuteAsync(ctx);
        }));

        app.MapPost("/connections/disconnect", (RequestDelegate)(async ctx =>
        {
            var caller = ctx.GetMistyBerryCaller();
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

        app.MapPost(LadderRefresh.Endpoint, (RequestDelegate)(async ctx =>
        {
            if (!LadderRefresh.IsCron(ctx.Request))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            using var payload = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            if (!payload.RootElement.TryGetProperty("revision", out var revision) || revision.ValueKind != JsonValueKind.String)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            var success = await refreshPlan.RunAsync(revision.GetString(), DateTimeOffset.UtcNow, ctx.RequestAborted);
            ctx.Response.StatusCode = success ? StatusCodes.Status204NoContent : StatusCodes.Status502BadGateway;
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
    private static async Task TryAuditAsync(IMistyBerryKernelSdkClient sdk, string action, string target, CancellationToken ct)
    {
        try
        {
            await sdk.WriteAuditAsync(new MistyBerrySdkAuditWriteRequest("host.network", action, target, "success", "mistyberry-ladder"), ct).ConfigureAwait(false);
        }
        catch (MistyBerrySdkException)
        {
        }
    }
}
