using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 通过应用 SDK 数据契约返回引擎目录与订阅状态
/// </summary>
internal sealed partial class RuntimeSession
{
    /// <summary>
    /// 查询工作区原生技能与模型列表
    /// </summary>
    /// <param name="command">执行器选择及已解析工作区</param>
    /// <param name="discover">当前引擎的原生目录查询函数</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>可用于 SDK 的目录字段</returns>
    private static async Task<JsonObject> DiscoverAsync(JsonObject command,
        Func<string, string, CancellationToken, Task<MistyBerrySdkAiCliCatalogResponse>> discover, CancellationToken ct)
    {
        var cwd = command["cwd"]!.ToString();
        var captured = command["captured"]!.ToString();
        var catalog = await discover(cwd, captured, ct);
        return JsonSerializer.SerializeToNode(catalog, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiCliCatalogResponse)!.AsObject();
    }

    /// <summary>
    /// 按引擎读取 ACP 会话模型与实际模式并收集异步命令通知
    /// </summary>
    /// <param name="engine">本次探测的 CLI 代码</param>
    /// <param name="cwd">工作目录</param>
    /// <param name="captured">采样时间</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>会话目录</returns>
    private async Task<MistyBerrySdkAiCliCatalogResponse> DiscoverAcpAsync(string engine, string cwd, string captured, CancellationToken ct)
    {
        var discoveredCommands = new List<MistyBerrySdkAiCliCommand>();
        var commandsReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        AiCliRpcClient? client = null;
        using var rpc = new AiCliRpcClient(this,
            (frame, token) =>
            {
                if (frame.TryGetProperty("id", out _))
                {
                    return LiveTurn.RejectAsync(client!, frame, token);
                }
                if (frame.GetString("method") == "session/update")
                {
                    var update = frame.GetField("params").GetField("update");
                    if (update.GetString("sessionUpdate") == "available_commands_update")
                    {
                        foreach (var cmd in update.GetItems("availableCommands"))
                        {
                            var name = cmd.GetString("name");
                            if (!string.IsNullOrWhiteSpace(name))
                            {
                                lock (discoveredCommands)
                                {
                                    if (!discoveredCommands.Any(c => c.Name == name))
                                    {
                                        discoveredCommands.Add(new MistyBerrySdkAiCliCommand(name, cmd.GetString("description") ?? name, cmd.GetField("input").GetString("hint"), "user"));
                                    }
                                }
                            }
                        }
                        commandsReady.TrySetResult();
                    }
                }

                return Task.CompletedTask;
            },
            ct);
        client = rpc;
        var capabilities = await InitializeAcpAsync(rpc, engine, ct);
        var session = await rpc.RequestAsync("session/new", w =>
        {
            w.WriteStartObject();
            w.WriteString("cwd", cwd);
            w.WriteStartArray("mcpServers");
            w.WriteEndArray();
            w.WriteEndObject();
        }, ct).ConfigureAwait(false);

        // OpenCode 在 session/new 响应后另发命令目录, 未提供时仍允许使用已发现的模型
        if (engine == "opencode" && !commandsReady.Task.IsCompleted)
        {
            await Task.WhenAny(commandsReady.Task, Task.Delay(TimeSpan.FromSeconds(1), ct));
            ct.ThrowIfCancellationRequested();
        }
        var (models, modes) = AiCliParsers.ParseAcpSession(session);
        var inputs = AcpInputs(capabilities);
        models = models.Select(model => model with { InputModalities = inputs }).ToArray();
        lock (discoveredCommands)
        {
            return new(engine, "acp", engine == "agy" && models.Length > 0 ? "antigravity" :
                engine == "cursor" && models.Length > 0 ? "cursor" : null, engine == "agy" && models.Length == 0, models,
                WorkspaceModes(engine, modes), discoveredCommands.ToArray(), [], captured, false,
                models.Length == 0 && engine != "agy" ? ["acp_models_unavailable"] : [], AcpOperations(capabilities));
        }
    }

    /// <summary>
    /// 分页读取 Codex 模型, 可见技能与订阅状态
    /// </summary>
    /// <param name="cwd">工作目录</param>
    /// <param name="captured">采样时间</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>会话目录</returns>
    private async Task<MistyBerrySdkAiCliCatalogResponse> DiscoverCodexAsync(string cwd, string captured, CancellationToken ct)
    {
        var warnings = new List<string>();
        var models = new List<MistyBerrySdkAiCliModelOption>();
        MistyBerrySdkAiCliCommand[] commands = [];
        MistyBerrySdkAiCliQuotaWindow[] quotas = [];
        string? accountType = null;
        var loginRequired = false;

        try
        {
            using var rpc = new AiCliRpcClient(this, null, ct);
            await InitializeCodexAsync(rpc, ct).ConfigureAwait(false);

            var accountResp = await rpc.RequestAsync("account/read", w =>
            {
                w.WriteStartObject();
                w.WriteBoolean("refreshToken", false);
                w.WriteEndObject();
            }, ct).ConfigureAwait(false);
            (loginRequired, accountType) = AiCliParsers.ParseCodexAccount(accountResp);

            if (!loginRequired)
            {
                string? cursor = null;
                var seenCursors = new HashSet<string>(StringComparer.Ordinal);
                do
                {
                    var currentCursor = cursor;
                    var page = await rpc.RequestAsync("model/list", w =>
                    {
                        w.WriteStartObject();
                        if (currentCursor is not null)
                        {
                            w.WriteString("cursor", currentCursor);
                        }

                        w.WriteNumber("limit", 100);
                        w.WriteBoolean("includeHidden", false);
                        w.WriteEndObject();
                    }, ct).ConfigureAwait(false);
                    models.AddRange(AiCliParsers.ParseCodexModels(page));
                    cursor = page.GetString("nextCursor");
                }
                while (cursor is not null && seenCursors.Count < 10 && seenCursors.Add(cursor));

                try
                {
                    var skillsResp = await rpc.RequestAsync("skills/list", w =>
                    {
                        w.WriteStartObject();
                        w.WriteStartArray("cwds");
                        w.WriteStringValue(cwd);
                        w.WriteEndArray();
                        w.WriteEndObject();
                    }, ct).ConfigureAwait(false);
                    commands = AiCliParsers.ParseCodexSkills(skillsResp);
                }
                catch (InvalidOperationException)
                {
                    warnings.Add("Codex 未返回技能列表");
                }

                try
                {
                    var limitsResp = await rpc.RequestAsync("account/rateLimits/read", w =>
                    {
                        w.WriteNullValue();
                    }, ct).ConfigureAwait(false);
                    quotas = AiCliParsers.ParseCodexRateLimits(limitsResp);
                }
                catch (InvalidOperationException)
                {
                    warnings.Add("未能读取 Codex 订阅额度");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException)
        {
            warnings.Add($"Codex app-server 探测未完成: {ex.Message}");
        }

        return new("codex", "app-server", accountType, loginRequired, models.ToArray(), ["plan", "accept-edits", "auto"],
            commands, quotas, captured, false, warnings.ToArray(), ["list", "load", "resume", "fork", "archive", "unarchive"]);
    }

    /// <summary>
    /// 归一化配额查询, Codex 空窗口时仅刷新一次账号
    /// </summary>
    /// <param name="ct">请求取消信号</param>
    /// <returns>配额窗口与订阅状态</returns>
    private async Task<JsonObject> CodexQuotaAsync(CancellationToken ct)
    {
        MistyBerrySdkAiCliQuotaWindow[] quotas = [];
        string? accountType = null;
        var loginRequired = false;
        string? warning = null;

        {
            using var rpc = new AiCliRpcClient(this, null, ct);
            await InitializeCodexAsync(rpc, ct).ConfigureAwait(false);
            var accountResp = await rpc.RequestAsync("account/read", w =>
            {
                w.WriteStartObject();
                w.WriteBoolean("refreshToken", false);
                w.WriteEndObject();
            }, ct).ConfigureAwait(false);
            (loginRequired, accountType) = AiCliParsers.ParseCodexAccount(accountResp);

            if (!loginRequired)
            {
                try
                {
                    var limitsResp = await rpc.RequestAsync("account/rateLimits/read", w => w.WriteNullValue(), ct).ConfigureAwait(false);
                    quotas = AiCliParsers.ParseCodexRateLimits(limitsResp);
                }
                catch (InvalidOperationException ex)
                {
                    warning = $"Codex 配额读取失败: {ex.Message}";
                }

                if (quotas.Length == 0)
                {
                    var refreshedAccount = await rpc.RequestAsync("account/read", w =>
                    {
                        w.WriteStartObject();
                        w.WriteBoolean("refreshToken", true);
                        w.WriteEndObject();
                    }, ct).ConfigureAwait(false);
                    (loginRequired, accountType) = AiCliParsers.ParseCodexAccount(refreshedAccount);
                    if (!loginRequired)
                    {
                        var retryLimits = await rpc.RequestAsync("account/rateLimits/read", w => w.WriteNullValue(), ct).ConfigureAwait(false);
                        quotas = AiCliParsers.ParseCodexRateLimits(retryLimits);
                        if (quotas.Length > 0)
                        {
                            warning = null;
                        }
                    }
                }
            }
        }
        return QuotaResult(quotas, accountType, loginRequired, warning);
    }

    /// <summary>
    /// 将各平台实际可见的额度窗口转换为稳定的响应
    /// </summary>
    /// <param name="quotas">时间窗口</param>
    /// <param name="accountType">平台账号类型</param>
    /// <param name="loginRequired">是否需要登录</param>
    /// <param name="warning">探测警告</param>
    /// <returns>统一额度快照</returns>
    private static JsonObject QuotaResult(MistyBerrySdkAiCliQuotaWindow[] quotas, string? accountType, bool loginRequired, string? warning)
    {
        return new JsonObject
        {
            ["quotas"] = JsonSerializer.SerializeToNode(quotas, MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiCliQuotaWindowArray),
            ["accountType"] = accountType, ["loginRequired"] = loginRequired, ["warning"] = warning
        };
    }

    /// <summary>
    /// 查询 Codex 插件或钩子, 兼容旧版插件目录方法
    /// </summary>
    /// <param name="command">工作目录和扩展类型</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>已过滤的扩展列表</returns>
    private async Task<JsonObject> ExtensionsAsync(JsonObject command, CancellationToken ct)
    {
        using var rpc = new AiCliRpcClient(this, null, ct);
        await InitializeCodexAsync(rpc, ct);
        var cwd = command["cwd"]!.ToString();
        var kind = command["kind"]!.ToString();
        void WriteDirectory(Utf8JsonWriter writer)
        {
            writer.WriteStartObject();
            writer.WriteStartArray("cwds");
            writer.WriteStringValue(cwd);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        MistyBerrySdkAiCliExtensionItem[] items;
        if (kind == "plugin")
        {
            try
            {
                items = AiCliParsers.ParseCodexPlugins(await rpc.RequestAsync("plugin/installed", WriteDirectory, ct));
            }
            catch (InvalidOperationException)
            {
                items = AiCliParsers.ParseCodexPlugins(await rpc.RequestAsync("plugin/list", WriteDirectory, ct));
            }
        }
        else
        {
            items = AiCliParsers.ParseCodexHooks(await rpc.RequestAsync("hooks/list", WriteDirectory, ct));
        }
        return JsonSerializer.SerializeToNode(new MistyBerrySdkAiCliExtensionsResponse("codex", kind, items),
            MistyBerryAppSdkJsonContext.Default.MistyBerrySdkAiCliExtensionsResponse)!.AsObject();
    }
}
