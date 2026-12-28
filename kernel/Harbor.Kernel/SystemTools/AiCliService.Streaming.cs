using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Harbor.AppSdk;

namespace Harbor.Kernel.SystemTools;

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
        HarborSdkAiCliTurnRequest request,
        CancellationToken ct)
    {
        var engine = (request.Engine ?? string.Empty).Trim().ToLowerInvariant();
        if (engine is not (EngineAgy or EngineCodex))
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
        if (executionMode is not ("workspace" or "cleanroom"))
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
    /// <returns>本轮执行的令牌与会话摘要</returns>
    internal async Task<AiCliTurnSummary> StreamTurnAsync(
        AiCliTurnPreparation prepared,
        HarborSdkAiCliTurnRequest request,
        string? resolvedWorkspaceRoot,
        long? reservationInvocationId,
        Func<Task>? onDispatched,
        Func<HarborSdkAiCliTurnEvent, CancellationToken, Task> emit,
        CancellationToken ct,
        Func<string, CancellationToken, Task<AiCliCleanroomMcpSession?>>? cleanroomMcpFactory = null)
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
            sandboxRoot = Path.Combine(Path.GetTempPath(), $"harbor-ai-cli-turn-{Guid.NewGuid():N}");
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
            if (onDispatched is not null)
            {
                await onDispatched();
            }
            var mcpDescriptor = mcpSession?.Descriptor;
            var (promptTokens, completionTokens, externalSessionId) = prepared.Engine switch
            {
                EngineCodex => await StreamCodexTurnAsync(
                    actor,
                    effectiveExe,
                    bwrapPrefix,
                    workingDirectory,
                    cleanroom,
                    prepared.Model,
                    prepared.Mode,
                    request.Effort,
                    request.ExternalSessionId,
                    request.Prompt,
                    request.SystemInstructions,
                    emit,
                    effectiveCt,
                    mcpDescriptor).ConfigureAwait(false),
                EngineAgy when cleanroom => await StreamAgyCleanroomTurnAsync(
                    actor,
                    effectiveExe,
                    bwrapPrefix,
                    workingDirectory,
                    prepared.Model,
                    request.Prompt,
                    request.SystemInstructions,
                    emit,
                    effectiveCt,
                    mcpDescriptor).ConfigureAwait(false),
                _ => await StreamAgyWorkspaceTurnAsync(
                    actor,
                    executable,
                    workingDirectory,
                    prepared.Model,
                    prepared.Mode,
                    request.Effort,
                    request.ExternalSessionId,
                    request.Prompt,
                    emit,
                    effectiveCt).ConfigureAwait(false),
            };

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
                new HarborSdkAiCliTurnEvent(
                    Kind: "done",
                    ExternalSessionId: externalSessionId,
                    PromptTokens: promptTokens,
                    CompletionTokens: completionTokens,
                    Done: true),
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
            list.Add("/run/harbor-mcp/bin");
            list.Add("--bind");
            list.Add(descriptor.HostSocketDirectory);
            list.Add("/run/harbor-mcp/sock");
            return list.ToArray();
        }

        for (var i = 0; i < sepIndex; i++)
        {
            list.Add(bwrapPrefix[i]);
        }

        list.Add("--ro-bind");
        list.Add(bridgeDir);
        list.Add("/run/harbor-mcp/bin");
        list.Add("--bind");
        list.Add(descriptor.HostSocketDirectory);
        list.Add("/run/harbor-mcp/sock");
        for (var i = sepIndex; i < bwrapPrefix.Length; i++)
        {
            list.Add(bwrapPrefix[i]);
        }

        return list.ToArray();
    }

    /// <summary>
    /// 通过 agy stream-json 运行一轮工作区流式会话并持续推送归一化事件
    /// </summary>
    /// <param name="actor">目标执行用户</param>
    /// <param name="executable">agy 可执行文件绝对路径</param>
    /// <param name="workingDirectory">已校验的工作区根目录</param>
    /// <param name="model">模型标识</param>
    /// <param name="mode">执行模式</param>
    /// <param name="effort">可选思考强度</param>
    /// <param name="externalSessionId">可选已有 conversation_id</param>
    /// <param name="prompt">用户输入</param>
    /// <param name="emit">事件推送回调</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>输入输出令牌统计与最新会话标识</returns>
    private async Task<(int PromptTokens, int CompletionTokens, string? ExternalSessionId)> StreamAgyWorkspaceTurnAsync(
        AiCliActor actor,
        string executable,
        string workingDirectory,
        string model,
        string mode,
        string? effort,
        string? externalSessionId,
        string prompt,
        Func<HarborSdkAiCliTurnEvent, CancellationToken, Task> emit,
        CancellationToken ct)
    {
        var args = new List<string> { "-p", prompt, "--output-format", "stream-json" };
        if (!string.IsNullOrWhiteSpace(externalSessionId))
        {
            args.Add("--conversation");
            args.Add(externalSessionId.Trim());
        }

        if (!string.IsNullOrWhiteSpace(mode))
        {
            args.Add("--mode");
            args.Add(mode);
        }

        if (!string.IsNullOrWhiteSpace(model) && !string.Equals(model, "default", StringComparison.OrdinalIgnoreCase))
        {
            args.Add("--model");
            args.Add(model);
        }

        var normalizedEffort = (effort ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedEffort is "low" or "medium" or "high" or "xhigh" or "max")
        {
            args.Add("--effort");
            args.Add(normalizedEffort);
        }

        var streamedAssistant = false;
        var promptTokens = EstimateTokenCount(prompt);
        var completionTokens = 0;
        var latestSessionId = string.IsNullOrWhiteSpace(externalSessionId) ? null : externalSessionId.Trim();

        async Task RecordSessionAsync(string? convId, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(convId))
            {
                return;
            }

            var trimmed = convId.Trim();
            if (string.Equals(latestSessionId, trimmed, StringComparison.Ordinal))
            {
                return;
            }

            latestSessionId = trimmed;
            await emit(new HarborSdkAiCliTurnEvent("session", ExternalSessionId: trimmed), token).ConfigureAwait(false);
        }

        async Task HandleLineAsync(string rawLine, CancellationToken token)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                return;
            }

            if (!line.StartsWith('{'))
            {
                streamedAssistant = true;
                completionTokens += Math.Max(1, line.Length / 4);
                await emit(new HarborSdkAiCliTurnEvent("assistant", Content: line + "\n"), token).ConfigureAwait(false);
                return;
            }

            JsonNode? parsed;
            try
            {
                parsed = JsonNode.Parse(line);
            }
            catch (JsonException)
            {
                streamedAssistant = true;
                await emit(new HarborSdkAiCliTurnEvent("assistant", Content: rawLine + "\n"), token).ConfigureAwait(false);
                return;
            }

            if (parsed is not JsonObject data)
            {
                return;
            }

            await RecordSessionAsync(ReadJsonString(data, "conversation_id", ReadJsonString(data, "session_id")), token).ConfigureAwait(false);
            var kind = ReadJsonString(data, "event", ReadJsonString(data, "type")).ToLowerInvariant();
            if (kind is "init" or "system")
            {
                return;
            }

            if (kind == "step_update")
            {
                var step = data["step_update"] as JsonObject ?? data;
                await RecordSessionAsync(ReadJsonString(step, "conversation_id"), token).ConfigureAwait(false);
                UpdateTokenCounters(step["usage"] as JsonObject, ref promptTokens, ref completionTokens);

                var stepType = ReadJsonString(step, "step_type").ToLowerInvariant();
                var delta = ReadJsonString(step, "text_delta", ReadJsonString(step, "thinking_delta", ReadJsonString(step, "delta")));
                if (stepType is "thought" or "thinking" or "reasoning")
                {
                    if (delta.Length > 0)
                    {
                        await emit(new HarborSdkAiCliTurnEvent("thinking", Content: delta), token).ConfigureAwait(false);
                    }
                }
                else if (stepType is "agent_response" or "assistant" or "message" or "")
                {
                    if (delta.Length > 0)
                    {
                        streamedAssistant = true;
                        completionTokens += Math.Max(1, delta.Length / 4);
                        await emit(new HarborSdkAiCliTurnEvent("assistant", Content: delta), token).ConfigureAwait(false);
                    }
                }
                else if (ReadJsonString(step, "state").Equals("DONE", StringComparison.OrdinalIgnoreCase))
                {
                    var toolLabel = ReadJsonString(step, "tool_name", ReadJsonString(step, "summary", stepType));
                    await emit(new HarborSdkAiCliTurnEvent("tool", Content: toolLabel, ToolName: stepType), token).ConfigureAwait(false);
                }

                return;
            }

            if (kind is "thinking" or "thought" or "reasoning")
            {
                var text = ReadJsonString(data, "thinking", ReadJsonString(data, "text", ReadJsonString(data, "delta", ReadJsonString(data, "content"))));
                if (text.Length > 0)
                {
                    await emit(new HarborSdkAiCliTurnEvent("thinking", Content: text), token).ConfigureAwait(false);
                }

                return;
            }

            if (kind is "assistant" or "assistant_delta" or "message" or "text" or "content_block_delta")
            {
                var text = ReadJsonString(data, "text", ReadJsonString(data, "delta", ReadJsonString(data, "content", ReadJsonString(data, "response"))));
                if (text.Length > 0)
                {
                    streamedAssistant = true;
                    completionTokens += Math.Max(1, text.Length / 4);
                    await emit(new HarborSdkAiCliTurnEvent("assistant", Content: text), token).ConfigureAwait(false);
                }

                return;
            }

            if (kind is "tool" or "tool_call" or "tool_use" or "tool_result" or "step" or "command_result")
            {
                var toolName = ReadJsonString(data, "tool_name", ReadJsonString(data, "tool", ReadJsonString(data, "name", kind)));
                var summary = ReadJsonString(data, "summary", ReadJsonString(data, "output", ReadJsonString(data, "text", toolName)));
                await emit(new HarborSdkAiCliTurnEvent("tool", Content: summary, ToolName: toolName), token).ConfigureAwait(false);
                return;
            }

            if (kind == "error")
            {
                var err = ReadJsonString(data, "error", ReadJsonString(data, "message", line));
                throw new InvalidOperationException(err);
            }

            if (kind == "result")
            {
                var resObj = data["result"] as JsonObject ?? data;
                await RecordSessionAsync(ReadJsonString(resObj, "conversation_id"), token).ConfigureAwait(false);
                UpdateTokenCounters(resObj["usage"] as JsonObject, ref promptTokens, ref completionTokens);

                var status = ReadJsonString(resObj, "status", "SUCCESS");
                var err = ReadJsonString(resObj, "error");
                if (string.Equals(status, "ERROR", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(err))
                {
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(err) ? "agy returned ERROR" : err);
                }

                var finalReply = ReadJsonString(resObj, "response");
                if (!streamedAssistant && finalReply.Length > 0)
                {
                    streamedAssistant = true;
                    completionTokens += Math.Max(1, finalReply.Length / 4);
                    await emit(new HarborSdkAiCliTurnEvent("assistant", Content: finalReply), token).ConfigureAwait(false);
                }
            }
        }

        var (exitCode, stderr) = await AiCliRpcClient.StreamLinesAsync(
            _options.HostAgentSocketPath,
            actor,
            executable,
            args.ToArray(),
            workingDirectory,
            HandleLineAsync,
            ct).ConfigureAwait(false);

        if (exitCode != 0 && !streamedAssistant)
        {
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr) ? $"agy exited with code {exitCode}" : stderr);
        }

        return (promptTokens, completionTokens, latestSessionId);
    }

    /// <summary>
    /// 通过 agy acp 洁净室模式流式执行一轮只读推理并拒绝原生写或终端权限请求
    /// </summary>
    /// <param name="actor">目标执行用户</param>
    /// <param name="executable">bwrap 绝对路径</param>
    /// <param name="bwrapPrefix">洁净室前缀参数</param>
    /// <param name="sandboxDir">洁净室宿主机目录</param>
    /// <param name="model">模型标识</param>
    /// <param name="prompt">用户输入</param>
    /// <param name="systemInstructions">可选统帅洁净室系统指令前缀</param>
    /// <param name="emit">事件推送回调</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="mcpDescriptor">可选洁净室 MCP 桥接挂载描述符</param>
    /// <returns>输入输出令牌统计与会话标识</returns>
    private async Task<(int PromptTokens, int CompletionTokens, string? ExternalSessionId)> StreamAgyCleanroomTurnAsync(
        AiCliActor actor,
        string executable,
        string[]? bwrapPrefix,
        string sandboxDir,
        string model,
        string prompt,
        string? systemInstructions,
        Func<HarborSdkAiCliTurnEvent, CancellationToken, Task> emit,
        CancellationToken ct,
        AiCliCleanroomMcpDescriptor? mcpDescriptor = null)
    {
        int? reportedPrompt = null;
        int? reportedCompletion = null;
        var completionTokens = 0;
        AiCliRpcClient? clientRef = null;
        string[] cliArgs = ["acp", "--stdio", "--disable-telemetry", "--sandbox"];
        var startArgs = bwrapPrefix is null ? cliArgs : [.. bwrapPrefix, .. cliArgs];
        var rpcCwd = bwrapPrefix is null ? sandboxDir : "/workspace";
        var effectivePrompt = string.IsNullOrWhiteSpace(systemInstructions)
            ? prompt
            : $"<harbor_commander_instructions>\n{systemInstructions.Trim()}\n</harbor_commander_instructions>\n\n{prompt}";

        await using (var rpc = await AiCliRpcClient.StartAsync(
            _options.HostAgentSocketPath,
            actor,
            executable,
            startArgs,
            sandboxDir,
            async (frame, token) =>
            {
                var method = frame.GetString("method");
                if (method == "session/request_permission" &&
                    frame.TryGetProperty("id", out var reqId) &&
                    clientRef is not null)
                {
                    await clientRef.SendFrameAsync(w =>
                    {
                        w.WriteStartObject();
                        w.WriteString("jsonrpc", "2.0");
                        w.WritePropertyName("id");
                        reqId.WriteTo(w);
                        w.WriteStartObject("result");
                        w.WriteStartObject("outcome");
                        w.WriteString("outcome", "cancelled");
                        w.WriteEndObject();
                        w.WriteEndObject();
                        w.WriteEndObject();
                    }, token).ConfigureAwait(false);
                    return;
                }

                if (method == "session/update")
                {
                    var update = frame.GetField("params").GetField("update");
                    ExtractReportedTokenUsage(update, ref reportedPrompt, ref reportedCompletion);
                    var kind = update.GetString("sessionUpdate");
                    var text = update.GetField("content").GetString("text") ?? update.GetString("text");
                    if (kind == "agent_thought_chunk" && !string.IsNullOrEmpty(text))
                    {
                        await emit(new HarborSdkAiCliTurnEvent("thinking", Content: text), token).ConfigureAwait(false);
                    }
                    else if (kind == "agent_message_chunk" && !string.IsNullOrEmpty(text))
                    {
                        completionTokens += Math.Max(1, text.Length / 4);
                        await emit(new HarborSdkAiCliTurnEvent("assistant", Content: text), token).ConfigureAwait(false);
                    }
                }
            },
            ct).ConfigureAwait(false))
        {
            clientRef = rpc;
            _ = await rpc.RequestAsync("initialize", w =>
            {
                w.WriteStartObject();
                w.WriteNumber("protocolVersion", 1);
                w.WriteStartObject("clientCapabilities");
                w.WriteEndObject();
                w.WriteStartObject("clientInfo");
                w.WriteString("name", "harbor-ai");
                w.WriteString("version", "1.0.0");
                w.WriteEndObject();
                w.WriteEndObject();
            }, ct).ConfigureAwait(false);

            var session = await rpc.RequestAsync("session/new", w =>
            {
                w.WriteStartObject();
                w.WriteString("cwd", rpcCwd);
                w.WriteStartArray("mcpServers");
                if (mcpDescriptor is not null)
                {
                    w.WriteStartObject();
                    w.WriteString("name", mcpDescriptor.ServerName);
                    w.WriteString("command", "/run/harbor-mcp/bin/harbor-mcp-bridge");
                    w.WriteStartArray("args");
                    w.WriteStringValue("--socket");
                    w.WriteStringValue("/run/harbor-mcp/sock/mcp.sock");
                    w.WriteEndArray();
                    w.WriteStartArray("env");
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }, ct).ConfigureAwait(false);
            var sessionId = session.GetString("sessionId") ?? throw new InvalidOperationException("ACP session missing");
            await emit(new HarborSdkAiCliTurnEvent("session", ExternalSessionId: sessionId), ct).ConfigureAwait(false);

            foreach (var (configId, value) in new[] { ("model", model), ("mode", "plan") })
            {
                if (string.IsNullOrWhiteSpace(value) || string.Equals(value, "default", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var opt = session.GetItems("configOptions").FirstOrDefault(item => item.GetString("id") == configId);
                if (opt.ValueKind != JsonValueKind.Undefined &&
                    opt.GetString("currentValue") != value &&
                    opt.GetItems("options").Any(item => item.GetString("value") == value))
                {
                    session = await rpc.RequestAsync("session/set_config_option", w =>
                    {
                        w.WriteStartObject();
                        w.WriteString("sessionId", sessionId);
                        w.WriteString("configId", configId);
                        w.WriteString("value", value);
                        w.WriteEndObject();
                    }, ct).ConfigureAwait(false);
                }
            }

            var promptResult = await rpc.RequestAsync("session/prompt", w =>
            {
                w.WriteStartObject();
                w.WriteString("sessionId", sessionId);
                w.WriteStartArray("prompt");
                w.WriteStartObject();
                w.WriteString("type", "text");
                w.WriteString("text", effectivePrompt);
                w.WriteEndObject();
                w.WriteEndArray();
                w.WriteEndObject();
            }, ct).ConfigureAwait(false);
            ExtractReportedTokenUsage(promptResult, ref reportedPrompt, ref reportedCompletion);

            var finalPrompt = reportedPrompt is > 0 ? reportedPrompt.Value : EstimateTokenCount(effectivePrompt);
            var finalCompletion = reportedCompletion is > 0 ? reportedCompletion.Value : completionTokens;
            return (finalPrompt, finalCompletion, sessionId);
        }
    }

    /// <summary>
    /// 通过 Codex app-server 双向 JSON-RPC 流式执行工作区或洁净室轮次并支持 thread 续接
    /// </summary>
    /// <param name="actor">目标执行用户</param>
    /// <param name="executable">codex 或 bwrap 绝对路径</param>
    /// <param name="bwrapPrefix">洁净室前缀参数</param>
    /// <param name="workingDirectory">工作区或洁净室目录</param>
    /// <param name="cleanroom">是否处于洁净室隔离态</param>
    /// <param name="model">模型标识</param>
    /// <param name="mode">执行模式</param>
    /// <param name="effort">可选推理强度</param>
    /// <param name="externalSessionId">可选已有 threadId</param>
    /// <param name="prompt">用户输入</param>
    /// <param name="systemInstructions">可选洁净室系统指令覆写</param>
    /// <param name="emit">事件推送回调</param>
    /// <param name="ct">取消令牌</param>
    /// <param name="mcpDescriptor">可选洁净室 MCP 桥接挂载描述符</param>
    /// <returns>输入输出令牌统计与最新线程标识</returns>
    private async Task<(int PromptTokens, int CompletionTokens, string? ExternalSessionId)> StreamCodexTurnAsync(
        AiCliActor actor,
        string executable,
        string[]? bwrapPrefix,
        string workingDirectory,
        bool cleanroom,
        string model,
        string mode,
        string? effort,
        string? externalSessionId,
        string prompt,
        string? systemInstructions,
        Func<HarborSdkAiCliTurnEvent, CancellationToken, Task> emit,
        CancellationToken ct,
        AiCliCleanroomMcpDescriptor? mcpDescriptor = null)
    {
        var sandbox = cleanroom || mode == "plan" ? "read-only" : "workspace-write";
        var rpcCwd = bwrapPrefix is null ? workingDirectory : "/workspace";
        string[] cliArgs = cleanroom && mcpDescriptor is not null
            ? [
                "-c", $"mcp_servers.{mcpDescriptor.ServerName}.command=\"/run/harbor-mcp/bin/harbor-mcp-bridge\"",
                "-c", $"mcp_servers.{mcpDescriptor.ServerName}.args=[\"--socket\",\"/run/harbor-mcp/sock/mcp.sock\"]",
                "app-server", "--stdio"
            ]
            : ["app-server", "--stdio"];
        var startArgs = bwrapPrefix is null ? cliArgs : [.. bwrapPrefix, .. cliArgs];

        var turnDone = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var streamedAssistant = false;
        var streamedThinking = false;
        var promptTokens = EstimateTokenCount(prompt);
        var completionTokens = 0;
        AiCliRpcClient? clientRef = null;

        await using (var rpc = await AiCliRpcClient.StartAsync(
            _options.HostAgentSocketPath,
            actor,
            executable,
            startArgs,
            workingDirectory,
            async (frame, token) =>
            {
                var method = frame.GetString("method");
                if (string.IsNullOrWhiteSpace(method))
                {
                    return;
                }

                if (frame.TryGetProperty("id", out var reqId) && clientRef is not null)
                {
                    var decision = cleanroom || mode == "plan" ? "decline" : "accept";
                    await clientRef.SendFrameAsync(w =>
                    {
                        w.WriteStartObject();
                        w.WriteString("jsonrpc", "2.0");
                        w.WritePropertyName("id");
                        reqId.WriteTo(w);
                        w.WriteStartObject("result");
                        w.WriteString("decision", decision);
                        w.WriteEndObject();
                        w.WriteEndObject();
                    }, token).ConfigureAwait(false);
                    return;
                }

                var parameters = frame.GetField("params");
                if (method == "item/agentMessage/delta")
                {
                    var delta = parameters.GetString("delta");
                    if (!string.IsNullOrEmpty(delta))
                    {
                        streamedAssistant = true;
                        completionTokens += Math.Max(1, delta.Length / 4);
                        await emit(new HarborSdkAiCliTurnEvent("assistant", Content: delta), token).ConfigureAwait(false);
                    }
                }
                else if (method is "item/reasoning/summaryTextDelta" or "item/reasoning/textDelta")
                {
                    var delta = parameters.GetString("delta");
                    if (!string.IsNullOrEmpty(delta))
                    {
                        streamedThinking = true;
                        await emit(new HarborSdkAiCliTurnEvent("thinking", Content: delta), token).ConfigureAwait(false);
                    }
                }
                else if (method == "item/completed")
                {
                    var item = parameters.GetField("item");
                    var itemType = item.GetString("type");
                    if (itemType == "agentMessage" && !streamedAssistant)
                    {
                        var text = item.GetString("text");
                        if (!string.IsNullOrEmpty(text))
                        {
                            streamedAssistant = true;
                            completionTokens += Math.Max(1, text.Length / 4);
                            await emit(new HarborSdkAiCliTurnEvent("assistant", Content: text), token).ConfigureAwait(false);
                        }
                    }
                    else if (itemType == "reasoning" && !streamedThinking)
                    {
                        var text = item.GetString("text");
                        if (!string.IsNullOrEmpty(text))
                        {
                            streamedThinking = true;
                            await emit(new HarborSdkAiCliTurnEvent("thinking", Content: text), token).ConfigureAwait(false);
                        }
                    }
                    else if (itemType is "commandExecution" or "fileChange" or "mcpToolCall" or "webSearch")
                    {
                        var label = item.GetString("command")
                            ?? item.GetString("tool")
                            ?? item.GetString("name")
                            ?? itemType;
                        await emit(new HarborSdkAiCliTurnEvent("tool", Content: label, ToolName: itemType), token).ConfigureAwait(false);
                    }
                }
                else if (method == "thread/tokenUsage/updated")
                {
                    var total = parameters.GetField("tokenUsage").GetField("total");
                    if (total.ValueKind == JsonValueKind.Object)
                    {
                        if (total.TryGetProperty("inputTokens", out var inpEl) && inpEl.TryGetInt32(out var inp) && inp > 0)
                        {
                            promptTokens = inp;
                        }

                        if (total.TryGetProperty("outputTokens", out var outEl) && outEl.TryGetInt32(out var outp) && outp > 0)
                        {
                            completionTokens = outp;
                        }
                    }
                }
                else if (method == "turn/completed")
                {
                    var turn = parameters.GetField("turn");
                    var status = turn.GetString("status") ?? "completed";
                    if (status is "failed" or "error")
                    {
                        var message = turn.GetField("error").GetString("message") ?? "Codex turn failed";
                        turnDone.TrySetException(new InvalidOperationException(message));
                    }
                    else
                    {
                        turnDone.TrySetResult(status);
                    }
                }
            },
            ct).ConfigureAwait(false))
        {
            clientRef = rpc;
            await InitializeCodexAsync(rpc, ct).ConfigureAwait(false);

            void WriteThreadStartParams(Utf8JsonWriter w)
            {
                w.WriteStartObject();
                w.WriteString("cwd", rpcCwd);
                w.WriteString("sandbox", sandbox);
                w.WriteString("approvalPolicy", "never");
                if (cleanroom)
                {
                    w.WriteBoolean("ephemeral", true);
                }

                if (!string.IsNullOrWhiteSpace(model) && !string.Equals(model, "default", StringComparison.OrdinalIgnoreCase))
                {
                    w.WriteString("model", model);
                }

                if (cleanroom && !string.IsNullOrWhiteSpace(systemInstructions))
                {
                    w.WriteString("developerInstructions", systemInstructions.Trim());
                }

                w.WriteEndObject();
            }

            JsonElement threadResp;
            if (!cleanroom && !string.IsNullOrWhiteSpace(externalSessionId))
            {
                try
                {
                    var resumeId = externalSessionId.Trim();
                    threadResp = await rpc.RequestAsync("thread/resume", w =>
                    {
                        w.WriteStartObject();
                        w.WriteString("threadId", resumeId);
                        w.WriteString("cwd", rpcCwd);
                        w.WriteString("sandbox", sandbox);
                        w.WriteString("approvalPolicy", "never");
                        w.WriteEndObject();
                    }, ct).ConfigureAwait(false);
                }
                catch (InvalidOperationException)
                {
                    threadResp = await rpc.RequestAsync("thread/start", WriteThreadStartParams, ct).ConfigureAwait(false);
                }
            }
            else
            {
                threadResp = await rpc.RequestAsync("thread/start", WriteThreadStartParams, ct).ConfigureAwait(false);
            }

            var threadId = threadResp.GetField("thread").GetString("id") ?? threadResp.GetString("threadId");
            if (string.IsNullOrWhiteSpace(threadId))
            {
                throw new InvalidOperationException("Codex did not return threadId");
            }

            await emit(new HarborSdkAiCliTurnEvent("session", ExternalSessionId: threadId), ct).ConfigureAwait(false);

            var normalizedEffort = (effort ?? "medium").Trim().ToLowerInvariant();
            if (normalizedEffort == "max")
            {
                normalizedEffort = "xhigh";
            }

            _ = await rpc.RequestAsync("turn/start", w =>
            {
                w.WriteStartObject();
                w.WriteString("threadId", threadId);
                w.WriteString("cwd", rpcCwd);
                w.WriteString("approvalPolicy", "never");
                if (normalizedEffort is "minimal" or "low" or "medium" or "high" or "xhigh")
                {
                    w.WriteString("effort", normalizedEffort);
                }

                if (!string.IsNullOrWhiteSpace(model) && !string.Equals(model, "default", StringComparison.OrdinalIgnoreCase))
                {
                    w.WriteString("model", model);
                }

                w.WriteStartArray("input");
                w.WriteStartObject();
                w.WriteString("type", "text");
                w.WriteString("text", prompt);
                w.WriteStartArray("text_elements");
                w.WriteEndArray();
                w.WriteEndObject();
                w.WriteEndArray();
                w.WriteEndObject();
            }, ct).ConfigureAwait(false);

            using (ct.Register(() => turnDone.TrySetCanceled(ct)))
            {
                _ = await turnDone.Task.ConfigureAwait(false);
            }

            return (promptTokens, completionTokens, threadId);
        }
    }

    /// <summary>
    /// 从 JsonObject 读取指定键的字符串值并在缺失时返回回退文本
    /// </summary>
    /// <param name="obj">源 JSON 对象</param>
    /// <param name="key">字段名</param>
    /// <param name="fallback">缺省回退值</param>
    /// <returns>字符串值</returns>
    private static string ReadJsonString(JsonObject obj, string key, string fallback = "")
    {
        if (obj[key] is JsonValue val && val.TryGetValue<string>(out var text) && text is not null)
        {
            return text;
        }

        return fallback;
    }

    /// <summary>
    /// 从用量对象中提取有效的输入输出令牌计数并覆盖估算值
    /// </summary>
    /// <param name="usage">可选用量 JSON 对象</param>
    /// <param name="promptTokens">输入令牌计数器</param>
    /// <param name="completionTokens">输出令牌计数器</param>
    private static void UpdateTokenCounters(JsonObject? usage, ref int promptTokens, ref int completionTokens)
    {
        if (usage is null)
        {
            return;
        }

        if (usage["input_tokens"] is JsonValue inpVal && inpVal.TryGetValue<int>(out var inp) && inp > 0)
        {
            promptTokens = inp;
        }

        if (usage["output_tokens"] is JsonValue outVal && outVal.TryGetValue<int>(out var outp) && outp > 0)
        {
            completionTokens = outp;
        }
    }
}
