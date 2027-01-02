using MistyBerry.AppSdk;
using MistyBerry.Kernel.Contracts;
using MistyBerry.Kernel.Packages;
using MistyBerry.Kernel.SystemTools;
using MistyBerry.Sqlite;
using System.Globalization;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace MistyBerry.Kernel.Core;

/// <summary>
/// 管理模型路由和调试成本
/// </summary>
internal sealed partial class CoreApi
{
    /// <summary>
    /// 仅向管理员返回各作用域的已保存限额, 金额保留十进制文本
    /// </summary>
    /// <returns>按作用域排序的策略列表或访问拒绝响应</returns>
    private async Task<IResult> ListBudgetsAsync()
    {
        if (!User.Profile.IsAdmin)
        {
            return Error(403, "forbidden");
        }
        var policies = await Ops.QueryListAsync("""
            SELECT scope_key,daily_limit_usd,max_output_tokens,max_concurrency,updated_at_ms
            FROM ai_budget_policies ORDER BY scope_key
            """, row => new AiBudgetPolicyRecord(row.GetString(0), row.GetString(1), row.GetInt32(2),
                row.GetInt32(3), row.GetInt64(4)), cancellationToken: Ct);
        return Results.Json(policies.ToArray(), KernelJsonContext.Default.AiBudgetPolicyRecordArray);
    }

    /// <summary>
    /// 按计费端生成的键格式验证作用域, 避免保存无法命中的策略
    /// </summary>
    /// <param name="scope">全局, 应用, 账号或应用任务键</param>
    /// <returns>键结构和标识满足计费约束时返回真</returns>
    private static bool ValidBudgetScope(string? scope)
    {
        if (scope is not { Length: > 0 and <= 120 })
        {
            return false;
        }
        return scope.Split(':', 3) switch
        {
            ["global"] => true,
            ["app", var app] => MbpkgPackageInstaller.ValidCatalogId(app),
            ["account", var id] => !id.StartsWith('0') &&
                long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var account) && account > 0,
            ["task", var app, var task] => MbpkgPackageInstaller.ValidCatalogId(app) &&
                task.Length is > 0 and <= 100 && task.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.' or ':'),
            _ => false
        };
    }

    /// <summary>
    /// 按提权管理员确认的作用域和版本写入限额, 旧客户端未提供版本时保留覆盖语义
    /// </summary>
    /// <returns>写入成功时返回空响应, 并发修改时返回冲突</returns>
    private async Task<IResult> SaveBudgetAsync()
    {
        if (!User.Profile.IsAdmin || (User.Until ?? 0) <= Now)
        {
            return Error(403, "sudo_elevation_required");
        }
        var input = await Read(KernelJsonContext.Default.AiBudgetPolicyRecord);
        if (!ValidBudgetScope(input.ScopeKey) || input.UpdatedAtMs < 0 ||
            !decimal.TryParse(input.DailyLimitUsd, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) ||
            amount < 0 || input.MaxConcurrency is < 1 or > 128 || input.MaxOutputTokens is < 1 or > 1000000)
        {
            return Error();
        }
        AuditTarget = input.ScopeKey;
        var createOnly = context.Request.Headers.IfNoneMatch == "*";
        var changed = await Ops.ExecuteWriteAsync("""
            INSERT INTO ai_budget_policies(scope_key,daily_limit_usd,max_output_tokens,max_concurrency,updated_at_ms)
            SELECT $scope,$limit,$tokens,$concurrent,$now
            WHERE $version=0 OR EXISTS(SELECT 1 FROM ai_budget_policies WHERE scope_key=$scope AND updated_at_ms=$version)
            ON CONFLICT(scope_key) DO UPDATE SET daily_limit_usd=$limit,max_output_tokens=$tokens,
              max_concurrency=$concurrent,updated_at_ms=max($now,updated_at_ms+1)
            WHERE $create=0 AND ($version=0 OR updated_at_ms=$version)
            """, p =>
        {
            p.AddWithValue("$scope", input.ScopeKey);
            p.AddWithValue("$limit", amount.ToString(CultureInfo.InvariantCulture));
            p.AddWithValue("$tokens", input.MaxOutputTokens);
            p.AddWithValue("$concurrent", input.MaxConcurrency);
            p.AddWithValue("$version", input.UpdatedAtMs);
            p.AddWithValue("$create", createOnly ? 1 : 0);
            p.AddWithValue("$now", Now);
        }, Ct);
        if (changed != 1)
        {
            return Error(409, "ai_budget_changed");
        }
        ResolveRealtimeHub()?.PublishTransientInvalidation("ai.usage", null, TimeSpan.FromSeconds(2));
        return Results.NoContent();
    }

    /// <summary>
    /// 经在场提权后仅删除管理员看到的策略版本, 不影响历史账单或其他范围的约束
    /// </summary>
    /// <returns>删除成功时返回空响应, 记录不存在或已更新时返回冲突</returns>
    private async Task<IResult> DeleteBudgetAsync()
    {
        if (!User.Profile.IsAdmin || (User.Until ?? 0) <= Now)
        {
            return Error(403, "sudo_elevation_required");
        }
        var key = context.Request.Query["scopeKey"].ToString();
        if (string.IsNullOrWhiteSpace(key) || key.Length > 120 ||
            !long.TryParse(context.Request.Query["updatedAtMs"], out var version) || version <= 0)
        {
            return Error();
        }
        AuditTarget = key;
        var count = await Ops.ExecuteWriteAsync(
            "DELETE FROM ai_budget_policies WHERE scope_key=$scope AND updated_at_ms=$version",
            p =>
            {
                p.AddWithValue("$scope", key);
                p.AddWithValue("$version", version);
            }, Ct);
        if (count != 1)
        {
            return Error(409, "ai_budget_changed");
        }
        ResolveRealtimeHub()?.PublishTransientInvalidation("ai.usage", null, TimeSpan.FromSeconds(2));
        return Results.NoContent();
    }

    /// <summary>
    /// 审核命令行调用预占上界
    /// </summary>
    /// <returns>策略保存结果</returns>
    private async Task<IResult> SaveCliCeilingAsync()
    {
        if (!User.Profile.IsAdmin || (User.Until ?? 0) <= Now)
        {
            return Error(403, "sudo_elevation_required");
        }
        var input = await Read(KernelJsonContext.Default.JsonObject);
        var engine = input["engine"]?.ToString();
        var model = input["model"]?.ToString();
        if (engine is not { Length: > 0 and <= 64 } || model is not { Length: > 0 and <= 160 } ||
            !decimal.TryParse(input["ceilingUsd"]?.ToString(), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var amount) || amount < 0)
        {
            return Error();
        }
        AuditTarget = $"{engine}/{model}";
        await Ai.ExecuteWriteAsync("""
            INSERT OR REPLACE INTO ai_cli_reservations(engine,model,ceiling_usd) VALUES($engine,$model,$cost)
            """, p =>
        {
            p.AddWithValue("$engine", engine);
            p.AddWithValue("$model", model);
            p.AddWithValue("$cost", amount.ToString(CultureInfo.InvariantCulture));
        }, Ct);
        ResolveRealtimeHub()?.PublishTransientInvalidation("ai.usage", null, TimeSpan.FromSeconds(2));
        return Results.NoContent();
    }

    /// <summary>
    /// 只允许管理员将待核对调用结算一次, 零金额表示确认没有扣费
    /// </summary>
    /// <returns>核对回执</returns>
    private async Task<IResult> SettleBudgetAsync()
    {
        if (!User.Profile.IsAdmin || (User.Until ?? 0) <= Now)
        {
            return Error(403, "sudo_elevation_required");
        }
        var input = await Read(KernelJsonContext.Default.JsonObject);
        if (!decimal.TryParse(input["cost"]?.ToString(), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var cost) || cost < 0 || !long.TryParse(TargetId, out var id))
        {
            return Error();
        }
        var count = await Ai.ExecuteWriteAsync("""
            UPDATE ai_invocations SET status='success',cost_decimal=$cost,error_message=NULL
            WHERE id=$id AND status='unconfirmed'
            """, p =>
        {
            p.AddWithValue("$cost", cost.ToString(CultureInfo.InvariantCulture));
            p.AddWithValue("$id", id);
        }, Ct);
        if (count == 1)
        {
            ResolveRealtimeHub()?.PublishTransientInvalidation("ai.usage", null, TimeSpan.FromSeconds(2));
            return Results.NoContent();
        }
        return Error(409, "invalid_request");
    }

    /// <summary>
    /// 注册模型路由接口
    /// </summary>
    /// <param name="routes">路由组</param>
    /// <param name="invoke">请求处理器</param>
    private static void MapAi(RouteGroupBuilder routes, Func<Func<CoreApi, Task<IResult>>, RequestDelegate> invoke)
    {
        routes.MapPut("/system/ai/cli-reservations", invoke(api =>
            api.WithAccess("ai-settings", () => api.SaveCliCeilingAsync(), "ai.cli.budget.updated")));
        routes.MapPut("/system/ai/budgets/{id}/settlement", invoke(api =>
            api.WithAccess("ai-settings", () => api.SettleBudgetAsync(), "ai.budget.settled")));
        routes.MapGet("/system/ai/routing", invoke(api =>
            api.WithAccess("ai-settings", () => api.RoutingSnapshotAsync())));
        routes.MapPut("/system/ai/routing", invoke(api =>
            api.WithAccess("ai-settings", () => api.SaveRoutingPolicyAsync(), "ai.routing.updated")));
        routes.MapPost("/system/ai/routing/test", invoke(api =>
            api.WithAccess("ai-playground", () => api.TestRoutingAsync(), "ai.routing.tested")));
        routes.MapGet("/system/ai/routing/usage", invoke(api =>
            api.WithAccess("ai-invocations", () => api.RoutingUsageAsync())));
        routes.MapGet("/system/ai/budgets", invoke(api =>
            api.WithAccess("ai-settings", () => api.ListBudgetsAsync())));
        routes.MapDelete("/system/ai/budgets", invoke(api =>
            api.WithAccess("ai-settings", () => api.DeleteBudgetAsync(), "ai.budget.deleted")));
        routes.MapPut("/system/ai/budgets", invoke(api =>
            api.WithAccess("ai-settings", () => api.SaveBudgetAsync(), "ai.budget.updated")));
        routes.MapGet("/ai/jobs", invoke(api => api.WithAccess(null, () => Task.FromResult(Json(new()
        {
            ["items"] = new System.Text.Json.Nodes.JsonArray(), ["total"] = 0, ["page"] = api.Number("page"),
            ["pageSize"] = api.Number("pageSize", 20, 500),
            ["readableFields"] = new System.Text.Json.Nodes.JsonArray("id", "status", "createdAt", "completedAt"),
            ["exportableFields"] = new System.Text.Json.Nodes.JsonArray("id", "status", "createdAt", "completedAt")
        })))));
        routes.MapGet("/ai/jobs/{id}", invoke(api => api.WithAccess(null, () => Task.FromResult(api.Error(404, "not_found")))));
        routes.MapGet("/system/ai/config", invoke(api =>
            api.WithAccess("ai-playground", () => api.AiConfiguration())));
        routes.MapPost("/system/ai/providers", invoke(api =>
            api.WithAccess("ai-settings", async () => await api.SaveProvider(await api.Read(KernelJsonContext.Default.ProviderInput)), "ai.provider.created")));
        routes.MapPut("/system/ai/providers/{id}", invoke(api =>
            api.WithAccess("ai-settings", async () => await api.SaveProvider(await api.Read(KernelJsonContext.Default.ProviderInput)), "ai.provider.updated")));
        routes.MapDelete("/system/ai/providers/{id}", invoke(api =>
            api.WithAccess("ai-settings", () => api.DeleteProvider(), "ai.provider.deleted")));
        routes.MapPost("/system/ai/models", invoke(api =>
            api.WithAccess("ai-settings", async () => await api.SaveModel(await api.Read(KernelJsonContext.Default.ModelInput)), "ai.model.created")));
        routes.MapPut("/system/ai/models/{id}", invoke(api =>
            api.WithAccess("ai-settings", async () => await api.SaveModel(await api.Read(KernelJsonContext.Default.ModelInput)), "ai.model.updated")));
        routes.MapDelete("/system/ai/models/{id}", invoke(api =>
            api.WithAccess("ai-settings", () => api.DeleteModel(), "ai.model.deleted")));
        routes.MapGet("/system/ai/invocations", invoke(api =>
            api.WithAccess("ai-settings", () => api.Invocations())));
        routes.MapPost("/system/ai/chat", invoke(api =>
            api.WithAccess("ai-playground", async () => await api.Chat(await api.Read(KernelJsonContext.Default.ChatInput)), "ai.chat")));
        routes.MapPut("/system/ai/cli/engines", invoke(api =>
            api.WithAccess("ai-settings", async () => await api.UpdateCliEngines(await api.Read(KernelJsonContext.Default.AiCliEnginesConfigUpdateRequest)), "ai.cli.config.updated")));
        routes.MapGet("/system/ai/cli/engines", invoke(api =>
            api.WithAccess("ai-settings", () => api.ProbeCliEngines())));
        routes.MapPost("/system/ai/cli/engines/{engine}/discover", invoke(api =>
            api.WithAccess("ai-settings", () => api.DiscoverCliEngine())));
        routes.MapGet("/system/ai/cli/quotas", invoke(api =>
            api.WithAccess("ai-invocations", () => api.CliQuotas())));
        routes.MapPost("/system/ai/cli/engines/{engine}/extensions/{kind}", invoke(api =>
            api.WithAccess("ai-settings", () => api.ListCliExtensions())));
        routes.MapPost("/system/ai/cli/engines/{engine}/extensions/{kind}/change", invoke(api =>
            api.WithAccess("ai-settings", async () => await api.ChangeCliExtension(await api.Read(KernelJsonContext.Default.AiCliExtensionChangeRequest)), "ai.cli.extension.changed")));
        routes.MapPost("/system/ai/cli/engines/{engine}/extensions/{kind}/lifecycle", invoke(api =>
            api.WithAccess("ai-settings", () => Task.FromResult(api.Error(501, "unsupported")))));
    }

    /// <summary>
    /// 本机 CLI 托管服务
    /// </summary>
    private AiCliService AiCli => context.RequestServices.GetRequiredService<AiCliService>();

    /// <summary>
    /// 解析当前认证用户的数值账号标识
    /// </summary>
    /// <returns>雪花账号数值标识</returns>
    private long CurrentAccountId => long.TryParse(User.Profile.Id, CultureInfo.InvariantCulture, out var id) ? id : 0L;

    /// <summary>
    /// 模型服务数据库
    /// </summary>
    private SqliteDatabase Ai => context.RequestServices.GetRequiredKeyedService<SqliteDatabase>("Ai");

    /// <summary>
    /// 定义查询模型供应商时读取的列及顺序
    /// </summary>
    private const string ProvidersSql = "SELECT id,name,protocol,base_url,secret_key_ref,enabled,updated_at_ms,metadata_json FROM ai_providers";

    /// <summary>
    /// 模型与所属供应商
    /// </summary>
    private const string ModelsSql = """
        SELECT m.id,m.provider_id,p.name,m.logical_name,m.upstream_model,m.input_price_per_1m,
            m.output_price_per_1m,m.is_default,m.enabled,m.metadata_json,p.protocol,p.base_url,p.secret_key_ref
        FROM ai_models m JOIN ai_providers p ON p.id=m.provider_id
        """;

    /// <summary>
    /// 转换模型记录
    /// </summary>
    /// <param name="r">模型数据</param>
    /// <returns>模型配置</returns>
    private static AiModelDto MapModel(SqliteRow r) => new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
        r.GetString(4), r.GetString(5), r.GetString(6), r.GetBoolean(7), r.GetBoolean(8), r.GetNullableString(9));

    /// <summary>
    /// 读取供应商与模型
    /// </summary>
    /// <returns>路由配置</returns>
    private async Task<IResult> AiConfiguration()
    {
        var providers = await Ai.QueryListAsync(ProvidersSql + " ORDER BY id DESC",
            r => new AiProviderDto(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.GetNullableString(4), r.GetBoolean(5), r.GetInt64(6), r.GetNullableString(7)), cancellationToken: Ct);
        var models = await Ai.QueryListAsync(ModelsSql + " ORDER BY m.is_default DESC,m.id DESC", MapModel, cancellationToken: Ct);
        var cliEngines = await AiCli.GetConfigItemsAsync(Ct);
        return Results.Json(new AiConfig(providers.ToArray(), models.ToArray(), cliEngines), KernelJsonContext.Default.AiConfig);
    }

    /// <summary>
    /// 更新本机 CLI 引擎配置
    /// </summary>
    /// <param name="input">目标配置集合</param>
    /// <returns>更新后的配置集合</returns>
    private async Task<IResult> UpdateCliEngines(AiCliEnginesConfigUpdateRequest input)
    {
        if (input.CliEngines is not { Length: > 0 })
        {
            return Error();
        }

        try
        {
            var saved = await AiCli.UpdateConfigItemsAsync(input.CliEngines, Ct);
            return Results.Json(saved, KernelJsonContext.Default.AiCliEngineConfigItemArray);
        }
        catch (ArgumentException)
        {
            return Error();
        }
    }

    /// <summary>
    /// 探测本机已登记 CLI 的可用状态
    /// </summary>
    /// <returns>探测汇总结果</returns>
    private async Task<IResult> ProbeCliEngines()
    {
        var refresh = string.Equals(context.Request.Query["refresh"], "true", StringComparison.OrdinalIgnoreCase);
        var sudoActive = User.Until is { } until && until > Now;
        var result = await AiCli.ProbeEnginesAsync(CurrentAccountId, User.Profile.LinuxUid, sudoActive, refresh, Ct);
        return Results.Json(result, KernelJsonContext.Default.AiCliEnginesResultDto);
    }

    /// <summary>
    /// 发现指定 CLI 引擎的模型, 模式, 技能与配额
    /// </summary>
    /// <returns>完整引擎目录</returns>
    private async Task<IResult> DiscoverCliEngine()
    {
        var engine = context.Request.RouteValues["engine"]?.ToString() ?? string.Empty;
        var refresh = string.Equals(context.Request.Query["refresh"], "true", StringComparison.OrdinalIgnoreCase);
        var sudoActive = User.Until is { } until && until > Now;
        try
        {
            var result = await AiCli.DiscoverEngineAsync(CurrentAccountId, User.Profile.LinuxUid, sudoActive, engine, null, refresh, Ct);
            return Results.Json(result, KernelJsonContext.Default.AiCliCatalogDto);
        }
        catch (ArgumentException)
        {
            return Error();
        }
    }

    /// <summary>
    /// 查询本机 CLI 引擎订阅额度窗口
    /// </summary>
    /// <returns>额度汇总结果</returns>
    private async Task<IResult> CliQuotas()
    {
        var engine = context.Request.Query["engine"].ToString();
        var refresh = string.Equals(context.Request.Query["refresh"], "true", StringComparison.OrdinalIgnoreCase);
        var sudoActive = User.Until is { } until && until > Now;
        var result = await AiCli.QuotasAsync(CurrentAccountId, User.Profile.LinuxUid, sudoActive, engine, refresh, Ct);
        return Results.Json(result, KernelJsonContext.Default.AiCliQuotasResultDto);
    }

    /// <summary>
    /// 列出指定 CLI 引擎的扩展清单
    /// </summary>
    /// <returns>扩展列表</returns>
    private async Task<IResult> ListCliExtensions()
    {
        var engine = context.Request.RouteValues["engine"]?.ToString() ?? string.Empty;
        var kind = context.Request.RouteValues["kind"]?.ToString() ?? string.Empty;
        var sudoActive = User.Until is { } until && until > Now;
        try
        {
            var result = await AiCli.ListExtensionsAsync(CurrentAccountId, User.Profile.LinuxUid, sudoActive, engine, kind, null, Ct);
            return Results.Json(result, KernelJsonContext.Default.AiCliExtensionsResultDto);
        }
        catch (ArgumentException)
        {
            return Error();
        }
    }

    /// <summary>
    /// 执行两阶段确认的 CLI 扩展启停变更
    /// </summary>
    /// <param name="input">变更请求</param>
    /// <returns>确认码或完成结果</returns>
    private async Task<IResult> ChangeCliExtension(AiCliExtensionChangeRequest input)
    {
        var engine = context.Request.RouteValues["engine"]?.ToString() ?? string.Empty;
        var kind = context.Request.RouteValues["kind"]?.ToString() ?? string.Empty;
        var sudoActive = User.Until is { } until && until > Now;
        try
        {
            var result = await AiCli.ChangeExtensionAsync(CurrentAccountId, User.Profile.LinuxUid, sudoActive, engine, kind, input, Ct);
            return Results.Json(result, KernelJsonContext.Default.AiCliExtensionChangeResultDto);
        }
        catch (ArgumentException)
        {
            return Error();
        }
        catch (InvalidOperationException ex) when (ex.Message == "review_expired")
        {
            return Error(409, "ai_cli_review_expired");
        }
        catch (NotSupportedException)
        {
            return Error(501, "unsupported");
        }
    }

    /// <summary>
    /// 识别本地模拟协议
    /// </summary>
    /// <param name="protocol">协议</param>
    /// <param name="url">服务地址</param>
    /// <returns>是否离线</returns>
    private static bool Mock(string protocol, string url) => protocol == "mock" || url.StartsWith("mock://", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 写入供应商配置
    /// </summary>
    /// <param name="input">供应商参数</param>
    /// <returns>保存的供应商</returns>
    private async Task<IResult> SaveProvider(ProviderInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name) || string.IsNullOrWhiteSpace(input.BaseUrl) ||
            string.IsNullOrWhiteSpace(input.Protocol) || (!Mock(input.Protocol, input.BaseUrl) &&
            (input.Protocol != "openai-compatible" || !WebUrl(input.BaseUrl) || input.BaseUrl.IndexOfAny(['?', '#']) >= 0)))
        {
            return Error();
        }

        var create = HttpMethods.IsPost(context.Request.Method);
        var id = AuditTarget = create ? NewId() : TargetId;
        var now = Now;
        var changed = await Ai.ExecuteWriteAsync(create ? """
            INSERT INTO ai_providers(id,name,protocol,base_url,secret_key_ref,enabled,metadata_json,created_at_ms,updated_at_ms)
            VALUES($id,$name,$protocol,$url,$key,$enabled,$meta,$now,$now)
            """ : """
            UPDATE ai_providers SET name=$name,protocol=$protocol,base_url=$url,secret_key_ref=$key,
                enabled=$enabled,metadata_json=coalesce($meta,metadata_json),updated_at_ms=$now WHERE id=$id
            """, p =>
        {
            p.AddWithValue("$id", id);
            p.AddWithValue("$name", input.Name);
            p.AddWithValue("$protocol", input.Protocol);
            p.AddWithValue("$url", input.BaseUrl);
            p.AddWithValue("$key", (object?)input.SecretKeyRef ?? DBNull.Value);
            p.AddWithValue("$enabled", input.Enabled);
            p.AddWithValue("$meta", (object?)input.MetadataJson ?? DBNull.Value);
            p.AddWithValue("$now", now);
        }, Ct);
        return changed == 0 ? Error(404, "not_found") : Results.Json(new AiProviderDto(id, input.Name, input.Protocol,
            input.BaseUrl, input.SecretKeyRef, input.Enabled, now, input.MetadataJson), KernelJsonContext.Default.AiProviderDto, statusCode: create ? 201 : 200);
    }

    /// <summary>
    /// 检查十进制单价
    /// </summary>
    /// <param name="text">价格文本</param>
    /// <returns>价格是否合法</returns>
    private static bool Price(string text) => decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _);

    /// <summary>
    /// 原子切换默认模型并保存价格
    /// </summary>
    /// <param name="input">模型参数</param>
    /// <returns>保存的模型</returns>
    private async Task<IResult> SaveModel(ModelInput input)
    {
        if (!SnowflakeId.TryParse(input.ProviderId, out var provider) || string.IsNullOrWhiteSpace(input.LogicalName) ||
            string.IsNullOrWhiteSpace(input.UpstreamModel) || !Price(input.InputPricePer1M) || !Price(input.OutputPricePer1M))
        {
            return Error();
        }

        var create = HttpMethods.IsPost(context.Request.Method);
        var id = AuditTarget = create ? NewId() : TargetId;
        return await Ai.ExecuteInWriteTransactionAsync<IResult>(async (tx, token) =>
        {
            if (await tx.QueryScalarInt64Async("SELECT COUNT(*) FROM ai_providers WHERE id=$id",
                p => p.AddWithValue("$id", provider), token) == 0)
            {
                return Error(404, "not_found");
            }

            var changed = await tx.ExecuteAsync(create ? """
                INSERT INTO ai_models(id,provider_id,logical_name,upstream_model,input_price_per_1m,output_price_per_1m,
                    is_default,enabled,metadata_json,created_at_ms,updated_at_ms)
                VALUES($id,$provider,$logical,$upstream,$input,$output,$default,$enabled,$meta,$now,$now)
                """ : """
                UPDATE ai_models SET provider_id=$provider,logical_name=$logical,upstream_model=$upstream,
                    input_price_per_1m=$input,output_price_per_1m=$output,is_default=$default,
                    enabled=$enabled,metadata_json=coalesce($meta,metadata_json),updated_at_ms=$now WHERE id=$id
                """, p =>
            {
                p.AddWithValue("$id", id);
                p.AddWithValue("$provider", provider);
                p.AddWithValue("$logical", input.LogicalName);
                p.AddWithValue("$upstream", input.UpstreamModel);
                p.AddWithValue("$input", input.InputPricePer1M);
                p.AddWithValue("$output", input.OutputPricePer1M);
                p.AddWithValue("$default", input.IsDefault);
                p.AddWithValue("$enabled", input.Enabled);
                p.AddWithValue("$meta", (object?)input.MetadataJson ?? DBNull.Value);
                p.AddWithValue("$now", Now);
            }, token);
            if (changed == 0)
            {
                return Error(404, "not_found");
            }

            if (input.IsDefault)
            {
                await tx.ExecuteAsync("UPDATE ai_models SET is_default=0 WHERE id<>$id AND is_default=1",
                    p => p.AddWithValue("$id", id), token);
            }

            var model = await tx.QuerySingleOrDefaultAsync(ModelsSql + " WHERE m.id=$id", MapModel,
                p => p.AddWithValue("$id", id), token);
            return Results.Json(model!, KernelJsonContext.Default.AiModelDto, statusCode: create ? 201 : 200);
        }, Ct);
    }

    /// <summary>
    /// 删除供应商及所属模型
    /// </summary>
    /// <returns>操作结果</returns>
    private Task<IResult> DeleteProvider() => DeleteRecord(Ai, "DELETE FROM ai_providers WHERE id=$id");

    /// <summary>
    /// 移除指定模型的注册记录
    /// </summary>
    /// <returns>操作结果</returns>
    private Task<IResult> DeleteModel() => DeleteRecord(Ai, "DELETE FROM ai_models WHERE id=$id");

    /// <summary>
    /// 读取最近调用并按十进制合计
    /// </summary>
    /// <returns>调用账本</returns>
    private async Task<IResult> Invocations()
    {
        var items = await Ai.QueryListAsync("""
            SELECT id,caller_source,model_logical_name,upstream_model,prompt_tokens,completion_tokens,
                cost_decimal,duration_ms,status,error_message,created_at_ms
            FROM ai_invocations ORDER BY created_at_ms DESC,id DESC LIMIT 100
            """, r => new AiInvocationDto(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4),
                r.GetInt32(5), r.GetString(6), r.GetInt64(7), r.GetString(8), r.GetNullableString(9), r.GetInt64(10)), cancellationToken: Ct);
        var total = items.Sum(i => decimal.Parse(i.CostDecimal, CultureInfo.InvariantCulture));
        return Results.Json(new AiLedger(items.ToArray(), total.ToString(CultureInfo.InvariantCulture)), KernelJsonContext.Default.AiLedger);
    }

    /// <summary>
    /// 调用启用的逻辑模型并记录开销
    /// </summary>
    /// <param name="input">对话内容</param>
    /// <returns>模型回复</returns>
    private async Task<IResult> Chat(ChatInput input)
    {
        if (input.Messages is not { Length: > 0 } || input.Messages.Any(m => m == null ||
            m.Role is not ("system" or "user" or "assistant") || m.Content == null) ||
            input.Temperature is < 0 or > 2 || string.IsNullOrWhiteSpace(input.ModelLogicalName))
        {
            return Error();
        }

        var route = await Ai.QuerySingleOrDefaultAsync(ModelsSql + " WHERE m.enabled=1 AND p.enabled=1 AND m.logical_name=$name",
            r => new { Model = MapModel(r), Protocol = r.GetString(10), Url = r.GetString(11), Key = r.GetNullableString(12) },
            p => p.AddWithValue("$name", input.ModelLogicalName), Ct);
        if (route == null)
        {
            return Error(404, "not_found");
        }

        var model = route.Model;
        AuditTarget = model.LogicalName;
        var watch = Stopwatch.StartNew();
        AiChatCompletionDto result;
        try
        {
            string? key = null;
            if (!string.IsNullOrWhiteSpace(route.Key))
            {
                var rawKey = await Vault.TryResolveReferenceAsync(route.Key, null, Ct);
                key = SecretVaultService.ExtractCredentialField(rawKey, "apiKey", "api_key", "token", "value") ?? throw new InvalidDataException();
            }

            var (reply, usage) = Mock(route.Protocol, route.Url)
                ? Simulate(input)
                : await Complete(route.Url, key, new UpstreamRequest(model.UpstreamModel, input.Messages, input.Temperature));
            var amount = (usage.PromptTokens * decimal.Parse(model.InputPricePer1M, CultureInfo.InvariantCulture) +
                usage.CompletionTokens * decimal.Parse(model.OutputPricePer1M, CultureInfo.InvariantCulture)) / 1_000_000m;
            result = new(model.LogicalName, reply, usage.PromptTokens, usage.CompletionTokens,
                amount.ToString(CultureInfo.InvariantCulture), watch.ElapsedMilliseconds);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or
            InvalidDataException or JsonException or CryptographicException or FormatException or OverflowException or InvalidOperationException)
        {
            await LogInvocation(model, new(model.LogicalName, "", 0, 0, "0", watch.ElapsedMilliseconds), KernelSdkSocketHost.AiFailureCode(ex, Ct.IsCancellationRequested));
            return Error(502, "ai_upstream_failed");
        }

        await LogInvocation(model, result, null);
        return Results.Json(result, KernelJsonContext.Default.AiChatCompletionDto);
    }

    /// <summary>
    /// 生成确定性的本地回复
    /// </summary>
    /// <param name="input">对话内容</param>
    /// <returns>回复和估算用量</returns>
    private static (string, UpstreamUsage) Simulate(ChatInput input)
    {
        var text = input.Messages.LastOrDefault(m => m.Role == "user")?.Content ?? "";
        var reply = "Mock: " + string.Concat(text.EnumerateRunes().Take(256));
        return (reply, new UpstreamUsage(Math.Max(1, (input.Messages.Sum(m => m.Content.Length) + 3) / 4), (reply.Length + 3) / 4));
    }

    /// <summary>
    /// 使用源生成契约调用上游服务
    /// </summary>
    /// <param name="url">服务地址</param>
    /// <param name="key">接口凭据</param>
    /// <param name="input">请求体</param>
    /// <returns>回复和实际用量</returns>
    private async Task<(string, UpstreamUsage)> Complete(string url, string? key, UpstreamRequest input)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url.TrimEnd('/') + "/chat/completions");
        if (key != null)
        {
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
        }

        var chat = new MistyBerrySdkAiChatRequest(Messages: input.Messages.Select(m => new MistyBerrySdkAiMessage(m.Role, m.Content)).ToArray(),
            Temperature: input.Temperature);
        var policy = KernelSdkSocketHost.ChatPolicy(input.Model, chat, false);
        var (reply, usage, _, _, _) = await Supervisor.ChatRuntimeAsync(chat, policy, body =>
        {
            request.Content = JsonContent.Create(body, KernelJsonContext.Default.JsonObject);
            return Client.SendAsync(request, Ct);
        }, null, Ct, requireUsage: true);
        return (reply, usage);
    }

    /// <summary>
    /// 持久化去除上游敏感内容的账本条目
    /// </summary>
    /// <param name="model">调用模型</param>
    /// <param name="result">计费结果</param>
    /// <param name="error">失败代码</param>
    /// <returns>写入任务</returns>
    private async Task LogInvocation(AiModelDto model, AiChatCompletionDto result, string? error)
    {
        await Ai.ExecuteWriteAsync("""
            INSERT INTO ai_invocations(id,account_id,caller_source,model_logical_name,upstream_model,prompt_tokens,
                completion_tokens,cost_decimal,duration_ms,status,error_message,created_at_ms)
            VALUES($id,$account,'ai-playground',$name,$upstream,$prompt,$completion,$cost,$duration,$status,$error,$now)
            """, p =>
        {
            p.AddWithValue("$id", SnowflakeId.NewId());
            p.AddWithValue("$account", User.Profile.Id);
            p.AddWithValue("$name", model.LogicalName);
            p.AddWithValue("$upstream", model.UpstreamModel);
            p.AddWithValue("$prompt", result.PromptTokens);
            p.AddWithValue("$completion", result.CompletionTokens);
            p.AddWithValue("$cost", result.CostDecimal);
            p.AddWithValue("$duration", result.DurationMs);
            p.AddWithValue("$status", error == null ? "success" : "failed");
            p.AddWithValue("$error", (object?)error ?? DBNull.Value);
            p.AddWithValue("$now", Now);
        });
        ResolveRealtimeHub()?.PublishTransientInvalidation("ai.usage", CurrentAccountId > 0 ? CurrentAccountId : null, TimeSpan.FromSeconds(2));
    }
}
