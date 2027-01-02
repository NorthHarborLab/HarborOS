using System.Collections.Concurrent;

namespace MistyBerry.Agent.Server;

/// <summary>
/// 只向同账号前台窗口交付当前轮次的临时预览
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 只保存当前待审请求的内容和一次性答复
    /// </summary>
    /// <param name="Id">审批标识</param>
    /// <param name="Kind">授权类别</param>
    /// <param name="Preview">内容快照</param>
    /// <param name="Reply">审批结果</param>
    private sealed record ToolReview(string Id, string Kind, JsonObject Preview, TaskCompletionSource<string> Reply);

    /// <summary>
    /// 按账号及会话隔离未持久化的审批内容
    /// </summary>
    private static readonly ConcurrentDictionary<(string, string), ToolReview> ToolReviews = new();

    /// <summary>
    /// 发布审批状态并限时等待用户确认, 不向事件或模型写入待审内容
    /// </summary>
    /// <param name="session">轮次快照</param>
    /// <param name="kind">审批类别</param>
    /// <param name="preview">仅在审核窗口显示的内容</param>
    /// <param name="token">轮次取消信号</param>
    /// <returns>授权范围</returns>
    private async Task<string> AskTool(JsonObject session, string kind, JsonObject preview, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var id = session.Need("id");
        var pending = new ToolReview(NewId, kind, preview, new(TaskCreationOptions.RunContinuationsAsynchronously));
        preview["revision"] = NewId;
        var approval = new JsonObject
        {
            ["approvalId"] = pending.Id, ["kind"] = kind, ["requestedAt"] = Now,
            ["command"] = preview.Str("path", preview.Str("command")),
            ["title"] = kind switch
            {
                "workspace-edit" => "审阅文件变更",
                "workspace-run" => "确认隔离测试",
                _ => "审阅测试结果"
            }
        };
        Check(ToolReviews.TryAdd((owner, id), pending));
        try
        {
            db.Atomic(() =>
            {
                var current = Get("session", id);
                Check(current.Str("turnKey") == session.Need("turnKey") && current.Str("status") == "running");
                current["status"] = "waiting-approval";
                current["pendingApproval"] = approval;
                return db.Append(current, "approval", approval.Need("title"), payload: approval);
            });
            return await pending.Reply.Task.WaitAsync(TimeSpan.FromMinutes(3), token);
        }
        finally
        {
            ToolReviews.TryRemove((owner, id), out _);
        }
    }

    /// <summary>
    /// 按当前审批类型验证一次性版本, 在唤醒执行器前撤销审批入口
    /// </summary>
    /// <param name="operation">预览或确认操作</param>
    /// <param name="args">会话和审批参数</param>
    /// <returns>预览或会话状态</returns>
    private JsonObject ReviewTool(string operation, JsonArray args)
    {
        var id = args[0]!.GetValue<string>();
        var session = Get("session", id);
        if (!ToolReviews.TryGetValue((owner, id), out var pending) || pending.Id != args[1]!.ToString())
        {
            throw new KeyNotFoundException();
        }
        var edit = pending.Kind == "workspace-edit";
        if (operation != "approveAction")
        {
            Check((operation == "previewEdit") == edit && session["pendingApproval"]?.Str("approvalId") == pending.Id);
            return pending.Preview.DeepClone().AsObject();
        }
        var approved = args[2]!.GetValue<bool>();
        var task = args.ElementAtOrDefault(5);
        var output = pending.Kind == "workspace-output";
        if (approved)
        {
            var revision = pending.Preview.Need("revision");
            Check(edit ? task is null && args.ElementAtOrDefault(4)?.ToString() == revision :
                task?.Str("revision") == revision && (output || !task.Flag("shareOutput")));
        }
        var decision = !approved ? "deny" : output && task!.Flag("shareOutput") ? "share" : "allow";
        var updated = db.Atomic(() =>
        {
            var current = Get("session", id);
            Check(current.Str("status") == "waiting-approval" && current["pendingApproval"]?.Str("approvalId") == pending.Id);
            current["pendingApproval"] = null;
            current["status"] = "running";
            return db.Append(current, "status", "running", payload: new JsonObject
            {
                ["type"] = "permission.result", ["approvalId"] = pending.Id, ["kind"] = pending.Kind, ["decision"] = decision
            });
        });
        Check(pending.Reply.TrySetResult(decision));
        return updated;
    }
}
