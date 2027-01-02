using System.Diagnostics;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Kernel.SystemTools;

/// <summary>
/// 描述流式 CLI 轮次启动前的身份与可执行文件校验结果
/// </summary>
/// <param name="Actor">目标 Linux 执行用户</param>
/// <param name="ExecutablePath">已解析的 CLI 可执行文件绝对路径</param>
/// <param name="Engine">规范化引擎代码</param>
/// <param name="Model">规范化模型标识</param>
/// <param name="Mode">规范化执行模式</param>
/// <param name="ExecutionMode">规范化运行形态 (workspace 或 cleanroom)</param>
/// <param name="ErrorStatus">校验失败时的 HTTP 状态码</param>
/// <param name="ErrorCode">校验失败时的稳定错误码</param>
/// <param name="ErrorMessage">校验失败时的说明文本</param>
internal sealed record AiCliTurnPreparation(
    AiCliActor? Actor,
    string? ExecutablePath,
    string Engine,
    string Model,
    string Mode,
    string ExecutionMode,
    int ErrorStatus = 0,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    /// <summary>
    /// 指示预检是否全部通过
    /// </summary>
    internal bool Ok => ErrorStatus == 0 && Actor is not null && !string.IsNullOrWhiteSpace(ExecutablePath);
}

/// <summary>
/// 描述一轮流式 CLI 执行结束后的令牌与会话摘要
/// </summary>
/// <param name="PromptTokens">输入令牌统计</param>
/// <param name="CompletionTokens">输出令牌统计</param>
/// <param name="DurationMs">总耗时毫秒数</param>
/// <param name="ExternalSessionId">最新外部会话续接标识</param>
internal sealed record AiCliTurnSummary(
    int PromptTokens,
    int CompletionTokens,
    long DurationMs,
    string? ExternalSessionId);

/// <summary>
/// 为 AiCliService 扩展统一的多轮流式工作区与洁净室执行能力
/// </summary>
public sealed partial class AiCliService
{
    /// <summary>
    /// 在建立 SSE 响应头前完成流式 CLI 请求参数, 引擎启用状态与可执行文件预检
    /// </summary>
    /// <param name="accountId">调用者账号标识</param>
    /// <param name="linuxUid">可选调用者 Linux UID</param>
    /// <param name="sudoActive">是否处于短时提权状态</param>
    /// <param name="request">流式 CLI 轮次请求</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>预检结果快照</returns>
    internal async Task<AiCliTurnPreparation> PrepareTurnAsync(
        long accountId,
        uint? linuxUid,
        bool sudoActive,
        MistyBerrySdkAiCliTurnRequest request,
        CancellationToken ct)
    {
        var engine = (request.Engine ?? string.Empty).Trim().ToLowerInvariant();
        if (!IsEngine(engine))
        {
            return new AiCliTurnPreparation(null, null, engine, "default", "plan", "workspace", 400, "invalid_request", "Unsupported CLI engine");
        }

        if (string.IsNullOrWhiteSpace(request.Prompt) || request.Prompt.Length > 128000)
        {
            return new AiCliTurnPreparation(null, null, engine, "default", "plan", "workspace", 400, "invalid_request", "Prompt length invalid");
        }

        var executionMode = string.IsNullOrWhiteSpace(request.ExecutionMode)
            ? "workspace"
            : request.ExecutionMode.Trim().ToLowerInvariant();
        if (executionMode is not ("workspace" or "cleanroom") || WorkspaceOnly(engine) && executionMode != "workspace")
        {
            return new AiCliTurnPreparation(null, null, engine, "default", "plan", executionMode, 400, "invalid_request", "Unsupported execution mode");
        }

        var mode = string.IsNullOrWhiteSpace(request.Mode)
            ? "plan"
            : request.Mode.Trim().ToLowerInvariant();
        if (mode is not ("plan" or "accept-edits" or "auto" or "default"))
        {
            return new AiCliTurnPreparation(null, null, engine, "default", mode, executionMode, 400, "invalid_request", "Unsupported CLI mode");
        }

        var model = string.IsNullOrWhiteSpace(request.Model) ? "default" : request.Model.Trim();
        var actor = await ResolveActorAsync(accountId, linuxUid, sudoActive, ct).ConfigureAwait(false);
        var configs = await GetConfigItemsAsync(ct).ConfigureAwait(false);
        var cfg = configs.First(item => item.Code == engine);
        if (!cfg.Enabled)
        {
            return new AiCliTurnPreparation(actor, null, engine, model, mode, executionMode, 503, "ai_cli_disabled", $"CLI engine {engine} is disabled");
        }

        var probe = await ProbeSingleAsync(actor, cfg, ct).ConfigureAwait(false);
        if (!probe.Available || string.IsNullOrWhiteSpace(probe.ExecutablePath))
        {
            return new AiCliTurnPreparation(actor, null, engine, model, mode, executionMode, 503, "ai_cli_unavailable", $"CLI executable for {engine} not found");
        }

        if (engine == "cursor" && await CursorRequiresLoginAsync(actor, probe.ExecutablePath, ct))
        {
            return new(actor, null, engine, model, mode, executionMode, 403, "acp_login_required", "Cursor login required");
        }

        if (executionMode == "cleanroom" && ResolveBwrapBinary() is null)
        {
            return new AiCliTurnPreparation(actor, null, engine, model, mode, executionMode, 503, "cleanroom_unavailable", "Bubblewrap (bwrap) is required for cleanroom execution");
        }

        return new AiCliTurnPreparation(actor, probe.ExecutablePath, engine, model, mode, executionMode);
    }

    /// <summary>
    /// 按已校验的预检上下文流式运行一轮本机 CLI 会话并实时回调归一化事件
    /// </summary>
    /// <param name="prepared">通过校验的预检结果</param>
    /// <param name="request">原始流式轮次请求</param>
    /// <param name="resolvedWorkspaceRoot">workspace 模式下的规范化工作区根目录</param>
    /// <param name="reservationInvocationId">可选内核预占调用编号</param>
    /// <param name="onDispatched">在真正启动外部 CLI 子进程前触发的回调</param>
    /// <param name="emit">向 SSE 流推送归一化事件的异步回调</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="cleanroomMcpFactory">可选洁净室 MCP stdio 桥接宿主工厂 (接收专用套接字目录与联动取消令牌)</param>
    /// <param name="control">可选前台身份绑定, 由内核网关构造</param>
    /// <returns>本轮执行的令牌与会话摘要</returns>
    internal async Task<AiCliTurnSummary> StreamTurnAsync(
        AiCliTurnPreparation prepared,
        MistyBerrySdkAiCliTurnRequest request,
        string? resolvedWorkspaceRoot,
        long? reservationInvocationId,
        Func<Task>? onDispatched,
        Func<MistyBerrySdkAiCliTurnEvent, CancellationToken, Task> emit,
        CancellationToken ct,
        Func<string, CancellationToken, Task<AiCliCleanroomMcpSession?>>? cleanroomMcpFactory = null,
        ControlKey? control = null)
    {
        var actor = prepared.Actor ?? throw new InvalidOperationException("CLI actor missing");
        var executable = prepared.ExecutablePath ?? throw new InvalidOperationException("CLI executable missing");
        var cleanroom = prepared.ExecutionMode == "cleanroom";
        var sw = Stopwatch.StartNew();
        string? sandboxRoot = null;
        string workingDirectory;
        var effectiveExe = executable;
        string[]? bwrapPrefix = null;
        AiCliCleanroomMcpSession? mcpSession = null;
        CancellationTokenSource? linkedCts = null;
        var effectiveCt = ct;

        if (cleanroom)
        {
            sandboxRoot = Path.Combine(Path.GetTempPath(), $"mistyberry-ai-cli-turn-{Guid.NewGuid():N}");
            var sandboxDir = Path.Combine(sandboxRoot, "work");
            var tempHome = Path.Combine(sandboxRoot, "home");
            Directory.CreateDirectory(sandboxDir);
            Directory.CreateDirectory(tempHome);
            if (!string.IsNullOrWhiteSpace(request.SystemInstructions))
            {
                var agentsFile = Path.Combine(sandboxDir, "AGENTS.md");
                await File.WriteAllTextAsync(agentsFile, request.SystemInstructions.Trim() + "\n", ct).ConfigureAwait(false);
                if (OperatingSystem.IsLinux())
                {
                    try
                    {
                        File.SetUnixFileMode(agentsFile, UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                }
            }

            if (OperatingSystem.IsLinux())
            {
                try
                {
                    File.SetUnixFileMode(sandboxDir, UnixFileMode.UserRead | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                    File.SetUnixFileMode(tempHome, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }

            if (cleanroomMcpFactory is not null)
            {
                var sandboxMcpDir = Path.Combine(sandboxRoot, "mcp");
                mcpSession = await cleanroomMcpFactory(sandboxMcpDir, ct).ConfigureAwait(false);
                if (mcpSession is not null)
                {
                    linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, mcpSession.CircuitBreakerToken);
                    effectiveCt = linkedCts.Token;
                }
            }

            var bwrapPath = ResolveBwrapBinary()
                ?? throw new InvalidOperationException("Bubblewrap (bwrap) is required for cleanroom execution");
            var effectivePath = AiCliRpcClient.BuildPathVar(actor.HomeDirectory);
            var baseBwrapPrefix = BuildCleanroomArguments(
                executable,
                [],
                sandboxDir,
                tempHome,
                new AiCliCleanroomOptions(DisableNetwork: false, RequireBubblewrap: true),
                effectivePath);
            bwrapPrefix = mcpSession is null
                ? baseBwrapPrefix
                : InjectCleanroomMcpMounts(baseBwrapPrefix, mcpSession.Descriptor);
            effectiveExe = bwrapPath;
            workingDirectory = sandboxDir;
        }
        else
        {
            workingDirectory = resolvedWorkspaceRoot ?? throw new ArgumentException("Workspace root required");
        }

        try
        {
            var mcpDescriptor = mcpSession?.Descriptor;
            var command = new JsonObject
            {
                ["operation"] = "turn", ["engine"] = prepared.Engine, ["model"] = prepared.Model,
                ["mode"] = prepared.Mode, ["cleanroom"] = cleanroom, ["cwd"] = cleanroom ? "/workspace" : workingDirectory,
                ["images"] = request.Images is { Count: > 0 } images ? new JsonArray(images.Select(image =>
                    new JsonObject { ["mimeType"] = image.MimeType, ["data"] = image.Data }).ToArray()) : null,
                ["thread"] = request.ExternalSessionId, ["effort"] = request.Effort, ["prompt"] = request.Prompt,
                ["instructions"] = cleanroom ? request.SystemInstructions : null, ["mcp"] = mcpDescriptor?.ServerName,
                ["key"] = control is null ? null : ControlBinding(control)
            };
            if (!cleanroom && prepared.Engine == "deepseek-harness")
            {
                command["actorHome"] = actor.HomeDirectory;
            }
            string[] cliArgs = prepared.Engine == EngineCodex && cleanroom && mcpDescriptor is not null
                ? [
                    "-c", $"mcp_servers.{mcpDescriptor.ServerName}.command=\"/run/mistyberry-mcp/bin/mistyberry-mcp-bridge\"",
                    "-c", $"mcp_servers.{mcpDescriptor.ServerName}.args=[\"--socket\",\"/run/mistyberry-mcp/sock/mcp.sock\"]",
                    "app-server", "--stdio"
                ]
                : Launch(prepared.Engine).Arguments;
            var reply = await RpcAsync(command, actor, effectiveExe, [.. bwrapPrefix ?? [], .. cliArgs],
                workingDirectory, effectiveCt, emit, onDispatched);
            var promptTokens = reply["promptTokens"]!.GetValue<int>();
            var completionTokens = reply["completionTokens"]!.GetValue<int>();
            var externalSessionId = reply["session"]?.ToString();
            var reported = reply["costDecimal"]?.ToString();
            var cost = reported is { Length: > 0 and <= 28 } && decimal.TryParse(reported,
                System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out _)
                ? reported : null;

            if (reservationInvocationId is { } invocationId)
            {
                await _aiDb.ExecuteWriteAsync("""
                    UPDATE ai_invocations SET prompt_tokens=$prompt,completion_tokens=$completion,duration_ms=$duration
                    WHERE id=$id AND account_id=$account AND status='reserved' AND meter='cli'
                    """, p =>
                {
                    p.AddWithValue("$id", invocationId);
                    p.AddWithValue("$account", actor.AccountId);
                    p.AddWithValue("$prompt", promptTokens);
                    p.AddWithValue("$completion", completionTokens);
                    p.AddWithValue("$duration", sw.ElapsedMilliseconds);
                }, CancellationToken.None).ConfigureAwait(false);
            }

            await emit(
                new MistyBerrySdkAiCliTurnEvent(
                    Kind: "done",
                    ExternalSessionId: externalSessionId,
                    PromptTokens: promptTokens,
                    CompletionTokens: completionTokens,
                    CostDecimal: cost, Done: true),
                ct).ConfigureAwait(false);

            return new AiCliTurnSummary(promptTokens, completionTokens, sw.ElapsedMilliseconds, externalSessionId);
        }
        catch (OperationCanceledException) when (mcpSession?.TrippedReason is { } tripReason && !ct.IsCancellationRequested)
        {
            throw new InvalidOperationException($"mcp_circuit_breaker:{tripReason}");
        }
        finally
        {
            linkedCts?.Dispose();
            if (mcpSession is not null)
            {
                await mcpSession.DisposeAsync().ConfigureAwait(false);
            }

            if (sandboxRoot is not null)
            {
                CleanupDirectoryTree(sandboxRoot);
            }
        }
    }

    /// <summary>
    /// 在 Bubblewrap 参数的分隔符之前注入只读桥接器目录与单轮 Unix 套接字目录挂载
    /// </summary>
    /// <param name="bwrapPrefix">基础洁净室 bwrap 参数数组</param>
    /// <param name="descriptor">单轮 MCP 桥接挂载描述符</param>
    /// <returns>追加挂载参数后的 bwrap 参数数组</returns>
    internal static string[] InjectCleanroomMcpMounts(string[] bwrapPrefix, AiCliCleanroomMcpDescriptor descriptor)
    {
        var bridgeDir = Path.GetDirectoryName(descriptor.HostBridgeBinaryPath)
            ?? throw new InvalidOperationException("Bridge binary directory missing");
        var list = new List<string>(bwrapPrefix.Length + 8);
        var sepIndex = Array.IndexOf(bwrapPrefix, "--");
        if (sepIndex < 0)
        {
            list.AddRange(bwrapPrefix);
            list.Add("--ro-bind");
            list.Add(bridgeDir);
            list.Add("/run/mistyberry-mcp/bin");
            list.Add("--bind");
            list.Add(descriptor.HostSocketDirectory);
            list.Add("/run/mistyberry-mcp/sock");
            return list.ToArray();
        }

        for (var i = 0; i < sepIndex; i++)
        {
            list.Add(bwrapPrefix[i]);
        }

        list.Add("--ro-bind");
        list.Add(bridgeDir);
        list.Add("/run/mistyberry-mcp/bin");
        list.Add("--bind");
        list.Add(descriptor.HostSocketDirectory);
        list.Add("/run/mistyberry-mcp/sock");
        for (var i = sepIndex; i < bwrapPrefix.Length; i++)
        {
            list.Add(bwrapPrefix[i]);
        }

        return list.ToArray();
    }
}
