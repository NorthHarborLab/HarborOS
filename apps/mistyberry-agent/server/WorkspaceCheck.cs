namespace MistyBerry.Agent.Server;

/// <summary>
/// 固定的只读工作区服务检查, 不运行模型, 命令或文件读写
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 发起新检查或执行内核已认领的重试, 始终只读取本人的工作区可用性
    /// </summary>
    /// <param name="retry">内核转发的重试任务编号, 新检查为空串</param>
    /// <returns>不含工作区列表和路径的任务快照</returns>
    internal async Task<JsonObject> CheckWorkspacesAsync(string retry)
    {
        const string prefix = "mistyberry-agent:workspace-check-";
        const string title = "工作区可用性检查";
        var id = retry;
        if (id.Length == 0)
        {
            id = prefix + Guid.NewGuid().ToString("N");
            await sdk.UpsertTaskAsync(new(id, title, "running", 0, Cancellable: true), ct);
        }
        else if (!id.StartsWith(prefix, StringComparison.Ordinal) || !Guid.TryParseExact(id[prefix.Length..], "N", out _))
        {
            throw new UnauthorizedAccessException();
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        async Task<bool> CancelledAsync()
        {
            var row = (await sdk.ListTasksAsync(timeout.Token)).Items.SingleOrDefault(task => task.TaskId == id);
            return row is not { AppId: "mistyberry-agent", Status: "running", Cancellable: true, CancelRequested: false };
        }
        var status = "cancelled";
        try
        {
            if (!await CancelledAsync())
            {
                await sdk.ListSharedWorkspacesAsync(timeout.Token);
                if (!await CancelledAsync())
                {
                    status = "completed";
                }
            }
        }
        catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or OperationCanceledException)
        {
            status = ct.IsCancellationRequested ? "cancelled" : "failed";
        }
        using var finish = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var result = await sdk.UpsertTaskAsync(new(id, title, status, 100), finish.Token);
        return new JsonObject { ["taskId"] = id, ["status"] = result.Status, ["updatedAtMs"] = result.UpdatedAtMs };
    }
}

/// <summary>
/// 仅为用户直接触发的文件检索和任务查询申请单次票据, 不向会话或模型开放转发
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 按固定用途和参数摘要调用单个工具, 不保存令牌或文件名
    /// </summary>
    /// <param name="name">已注册的前台只读操作</param>
    /// <param name="arguments">原样绑定到单次票的受限输入</param>
    /// <returns>内核投影后的有界结果</returns>
    internal async Task<JsonObject> CheckToolAsync(string name, JsonObject arguments)
    {
        if (name is not ("files.search" or "files.stat" or "files.locate" or "tasks.get"))
        {
            throw new UnauthorizedAccessException();
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        var token = deadline.Token;
        var ticket = await sdk.IssueMcpTicketAsync(new MistyBerrySdkMcpTicketIssueRequest(
            "check-" + Guid.NewGuid().ToString("N"), [name], McpScope(name, arguments), MaxCalls: 1, TtlSeconds: 120), token);
        var response = await sdk.CallMcpToolAsync(ticket.SignedToken, name, arguments, token);
        if (response.IsError || response.Content is not [{ Type: "text", Text: { Length: > 0 and <= 49152 } json }] ||
            JsonNode.Parse(json) is not JsonObject result)
        {
            throw new KeyNotFoundException();
        }
        return result;
    }
}
