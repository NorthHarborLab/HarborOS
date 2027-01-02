using System.Security.Cryptography;
using System.Text;

namespace MistyBerry.Agent.Server;

/// <summary>
/// 在前台身份有效时打开只读流, 后台仅消费该流, 再用查询请求的身份复核工作区
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 在网关撤销本请求身份前等待内核完成预算和工作区校验, 被拒绝时直接返回失败回执
    /// </summary>
    /// <param name="workspace">已核准的共享工作区</param>
    /// <param name="record">已按操作号去重的任务记录</param>
    /// <returns>已握手的运行中快照或失败回执</returns>
    private async Task<JsonObject> StartReadOnlyAsync(MistyBerrySdkSharedWorkspace workspace, JsonObject record)
    {
        var id = record.Need("taskId");
        var lifetime = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        DispatchRunning[id] = lifetime;
        try
        {
            using var initial = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.Token);
            var baseline = await GitStateAsync(workspace, initial.Token);
            var request = new MistyBerrySdkAiCliTurnRequest(
                Engine: record.Need("engine"), Prompt: record.Need("prompt"), Model: null, Mode: "plan",
                Effort: null, ExternalSessionId: null, ExecutionMode: "workspace", WorkspaceId: workspace.Id,
                Scene: "mistyberry-agent-dispatch");
            var stream = await sdk.OpenAiCliTurnStreamAsync(request, initial.Token);
            try
            {
                UpdateDispatchTask(id, row =>
                {
                    if (row.Str("status") == "queued")
                    {
                        row["status"] = "running";
                        row["baseline"] = baseline;
                        row["summary"] = "Running read-only analysis";
                    }
                });
                var running = ProjectDispatchTask(db.Find(owner, "dispatch-task", id)!, replayed: false);
                _ = ConsumeReadOnlyAsync(id, stream, lifetime);
                return running;
            }
            catch
            {
                await stream.DisposeAsync();
                throw;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            DispatchRunning.TryRemove(id, out _);
            lifetime.Dispose();
            FailReadOnly(id, ex is OperationCanceledException);
            return ProjectDispatchTask(db.Find(owner, "dispatch-task", id)!, replayed: false);
        }
    }

    /// <summary>
    /// 不发起任何新 SDK 调用, 只接受收到成功终帧且包含助手正文的已有流
    /// </summary>
    /// <param name="id">派工编号</param>
    /// <param name="stream">握手成功的只读流</param>
    /// <param name="lifetime">本次任务的取消和截止信号</param>
    /// <returns>暂存待验证结果并释放连接的任务</returns>
    private async Task ConsumeReadOnlyAsync(string id, MistyBerrySdkAiCliTurnStream stream, CancellationTokenSource lifetime)
    {
        try
        {
            var output = new StringBuilder();
            MistyBerrySdkAiCliTurnEvent? terminal = null;
            await using (stream)
            {
                await foreach (var evt in stream.ReadEventsAsync(lifetime.Token))
                {
                    if (evt.Kind is "error" or "interrupted" || terminal is not null)
                    {
                        throw new InvalidDataException();
                    }
                    if (evt.Kind == "assistant" && output.Length < 1024)
                    {
                        output.Append(evt.Content);
                    }
                    if (evt.Done)
                    {
                        if (evt.Kind != "done")
                        {
                            throw new InvalidDataException();
                        }
                        terminal = evt;
                    }
                }
            }
            var reply = output.ToString().Trim();
            if (terminal is null || reply.Length == 0)
            {
                throw new InvalidDataException();
            }
            UpdateDispatchTask(id, row =>
            {
                if (row.Str("status") == "running")
                {
                    row["pendingReply"] = TruncateText(reply, 1024);
                    row["costDecimal"] = terminal.CostDecimal;
                    row["promptTokens"] = terminal.PromptTokens;
                    row["completionTokens"] = terminal.CompletionTokens;
                }
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            FailReadOnly(id, ex is OperationCanceledException);
        }
        finally
        {
            DispatchRunning.TryRemove(id, out _);
            lifetime.Dispose();
        }
    }

    /// <summary>
    /// 在当前查询重新核权, 验证版本库状态后交付, 保留摘要供用户在半小时内核对变化
    /// </summary>
    /// <param name="record">含待复核回复的本地记录</param>
    /// <returns>复核任务, 变更或无法核权时关闭本次复用</returns>
    private async Task VerifyReadOnlyAsync(JsonObject record)
    {
        var id = record.Need("taskId");
        try
        {
            var workspace = await Resolve(record.Need("workspaceId"));
            if (workspace.RootPath != record.Str("projectRootPath") ||
                await GitStateAsync(workspace, ct) != record.Need("baseline"))
            {
                FailReadOnly(id, false);
                return;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            FailReadOnly(id, false);
            return;
        }
        UpdateDispatchTask(id, row =>
        {
            if (row.Str("status") == "running")
            {
                row["status"] = "completed";
                row["summary"] = row.Need("pendingReply");
                row.Remove("pendingReply");
                row["deliveredAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            }
        });
    }

    /// <summary>
    /// 只记录工作区身份和 Git 状态摘要, 不保存目录内容与主机输出
    /// </summary>
    /// <param name="workspace">当前请求重新解析的工作区</param>
    /// <param name="token">请求取消令牌</param>
    /// <returns>提交, 分支, 暂存区和工作树状态的不可逆摘要</returns>
    private async Task<string> GitStateAsync(MistyBerrySdkSharedWorkspace workspace, CancellationToken token)
    {
        var state = await sdk.ExecHostCommandAsync(new("git",
            ["--no-optional-locks", "-c", "core.fsmonitor=false", "status", "--porcelain=v2", "--branch", "--untracked-files=all"],
            workspace.RootPath, 5, true), token);
        if (state.TimedOut || state.ExitCode != 0 || !state.Stdout.StartsWith("# branch.oid ", StringComparison.Ordinal) ||
            !string.IsNullOrWhiteSpace(state.Stderr))
        {
            throw new InvalidDataException();
        }
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
            FormattableString.Invariant($"{workspace.Id}\n{workspace.CreatedAtMs}\n{state.Stdout}"))));
    }

    /// <summary>
    /// 结束未获批准或复核失败的任务, 丢弃待复核内容且不向调用者透传上游错误
    /// </summary>
    /// <param name="id">当前账号的派工编号</param>
    /// <param name="cancelled">任务是否被主动取消</param>
    private void FailReadOnly(string id, bool cancelled)
    {
        UpdateDispatchTask(id, row =>
        {
            if (row.Str("status") is "queued" or "running")
            {
                row["status"] = cancelled ? "cancelled" : "failed";
                row["summary"] = cancelled ? "Cancelled by caller" : "Read-only analysis unavailable or workspace changed";
                row.Remove("pendingReply");
                row.Remove("baseline");
            }
        });
    }
}
