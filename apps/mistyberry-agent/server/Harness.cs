using System.Text;

namespace MistyBerry.Agent.Server;

/// <summary>
/// 约束编程助手每轮的推理开销, 文件版本和工具权限
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 每轮允许的最大推理次数
    /// </summary>
    private const int MaxCalls = 6;

    /// <summary>
    /// 每轮允许的最大工具次数
    /// </summary>
    private const int MaxTools = 12;

    /// <summary>
    /// 单次请求的最大生成令牌数
    /// </summary>
    private const int CallTokens = 4096;

    /// <summary>
    /// 覆盖工具回传在内的整轮生成预算
    /// </summary>
    private const int OutputTokens = 16384;

    /// <summary>
    /// 单次读取和编辑的文本上限
    /// </summary>
    private const int ToolChars = 16384;

    /// <summary>
    /// 仅向模型声明当前轮次可用的工具
    /// </summary>
    /// <param name="mode">用户选择的授权范围</param>
    /// <returns>工具定义</returns>
    private static List<MistyBerrySdkAiToolDefinition> Definitions(string mode)
    {
        var definitions = new List<MistyBerrySdkAiToolDefinition>
        {
            new("read_file", "Read a small UTF-8 file, required before patching.",
                """{"type":"object","properties":{"path":{"type":"string"}},"required":["path"]}"""),
            new("list_files", "List one relative directory.",
                """{"type":"object","properties":{"path":{"type":"string"}}}""")
        };
        if (mode == "accept-edits")
        {
            definitions.Add(new("apply_patch", "Propose one exact, unique replacement in a file you read. Use empty before for new or empty files. Each change requires user review.",
                """{"type":"object","properties":{"path":{"type":"string"},"before":{"type":"string"},"after":{"type":"string"}},"required":["path","before","after"]}"""));
        }
        if (mode == "sandbox")
        {
            definitions.Add(new("run_tests", "Request one offline test. List the Python script or Node test first, followed by all required source files. The user reviews results separately.",
                """{"type":"object","properties":{"runner":{"type":"string","enum":["python","node"]},"files":{"type":"array","items":{"type":"string"},"minItems":1,"maxItems":16}},"required":["runner","files"],"additionalProperties":false}"""));
        }
        return definitions;
    }

    /// <summary>
    /// 限制累计请求文本, 模型输出和工具批次, 保留上游实际用量事件
    /// </summary>
    /// <param name="session">本次会话</param>
    /// <param name="workspace">已确认工作区</param>
    /// <param name="messages">裁剪后的完整问答</param>
    /// <param name="tools">是否授权工具</param>
    /// <param name="emit">事件写入回调</param>
    /// <param name="token">轮次取消信号</param>
    /// <returns>对话任务</returns>
    private async Task Chat(JsonObject session, MistyBerrySdkSharedWorkspace workspace, List<MistyBerrySdkAiMessage> messages,
        bool tools, Action<string, string, string?> emit, CancellationToken token)
    {
        var definitions = tools ? Definitions(session.Str("mode")) : null;
        var versions = new Dictionary<string, MistyBerrySdkSharedWorkspaceFileResponse>();
        var ids = new HashSet<string>();
        var tested = false;
        var remaining = 384000;
        var outputBudget = OutputTokens;
        for (var round = 1; round <= MaxCalls; round++)
        {
            var size = CodingPrompt.Length + messages.Sum(m => m.Content.Length +
                (m.ToolCalls?.Sum(c => c.Id.Length + c.Name.Length + c.ArgumentsJson.Length) ?? 0));
            remaining -= size;
            if (size > 128000 || remaining < 0 || outputBudget <= 0)
            {
                throw new InvalidOperationException("assistant_budget_exhausted");
            }
            var maxTokens = Math.Min(CallTokens, outputBudget);
            var request = new MistyBerrySdkAiChatRequest(ModelLogicalName: session.Need("model"),
                SystemPrompt: CodingPrompt, Messages: messages, Tools: definitions, MaxTokens: maxTokens);
            var answer = new StringBuilder();
            var calls = new List<MistyBerrySdkAiToolCall>();
            var spent = maxTokens;
            await foreach (var chunk in ModelStream(session, request, token))
            {
                if (!string.IsNullOrEmpty(chunk.Delta))
                {
                    if (answer.Length + chunk.Delta.Length > ContextChars)
                    {
                        throw new InvalidOperationException("assistant_response_limit");
                    }
                    answer.Append(chunk.Delta);
                    emit("assistant", chunk.Delta, null);
                }
                if (chunk.ToolCalls is { } batch)
                {
                    calls.AddRange(batch);
                    if (calls.Count > 4)
                    {
                        throw new InvalidOperationException("tool_batch_limit");
                    }
                }
                if (chunk.Done && chunk.CompletionTokens is > 0)
                {
                    spent = (int)Math.Min(int.MaxValue, chunk.CompletionTokens.Value);
                }
            }
            outputBudget -= spent;
            if (calls.Count == 0)
            {
                return;
            }
            if (round == MaxCalls || outputBudget <= 0 || ids.Count + calls.Count > MaxTools ||
                calls.Any(c => c.Id.Length is 0 or > 256 || !ids.Add(c.Id) || c.ArgumentsJson.Length > 40000 ||
                    definitions?.Any(d => d.Name == c.Name) != true))
            {
                throw new InvalidOperationException("tool_not_allowed_or_budget_exhausted");
            }
            messages.Add(new("assistant", answer.ToString(), ToolCalls: calls));
            foreach (var call in calls)
            {
                token.ThrowIfCancellationRequested();
                ToolState(session, call, "running", call.Name);
                try
                {
                    var args = Decode(call.ArgumentsJson);
                    var path = args.Str("path");
                    if (path.Length != 0 || call.Name is "read_file" or "apply_patch")
                    {
                        ToolPath(path);
                    }
                    string output;
                    switch (call.Name)
                    {
                        case "list_files":
                            var tree = await sdk.GetSharedWorkspaceTreeAsync(workspace.Id, path, false, token);
                            output = string.Join("\n", tree.Items.Take(256).Select(f => f.RelativePath + (f.IsDirectory ? "/" : "")));
                            if (tree.Items.Count > 256 || output.Length > ToolChars)
                            {
                                output = output[..Math.Min(output.Length, ToolChars)] + "\n[truncated]";
                            }
                            break;
                        case "read_file":
                            var read = await sdk.ReadSharedWorkspaceFileAsync(workspace.Id, path, token);
                            versions.Remove(path);
                            output = "File too large or binary";
                            if (!read.IsBinary && read.Content.Length <= ToolChars)
                            {
                                versions[path] = read;
                                output = read.Content;
                            }
                            break;
                        case "apply_patch":
                            output = await ApplyPatch(session, workspace, args, versions.GetValueOrDefault(path), token);
                            versions.Remove(path);
                            break;
                        case "run_tests" when !tested:
                            tested = true;
                            output = await RunTests(session, workspace, args, token);
                            break;
                        default:
                            throw new InvalidOperationException("tool_not_authorized");
                    }
                    ToolState(session, call, "completed", path.Length == 0 ? call.Name : path);
                    messages.Add(new("tool", output, call.Id));
                }
                catch (Exception)
                {
                    ToolState(session, call, token.IsCancellationRequested ? "interrupted" : "failed", call.Name);
                    throw;
                }
            }
        }
    }

    /// <summary>
    /// 拒绝控制字符, 目录穿越和容易误传的凭据目录
    /// </summary>
    /// <param name="path">模型传入的文件名</param>
    /// <returns>工作区相对路径</returns>
    private static string ToolPath(string path)
    {
        if (path.Length > 512 || path.Any(char.IsControl) || path.Contains('\\') ||
            path.Split('/').Any(p => p is ".ssh" or ".aws" or ".gnupg" or ".env" || p.StartsWith(".env.", StringComparison.Ordinal)))
        {
            throw new ArgumentException();
        }
        return Relative(path);
    }

    /// <summary>
    /// 基于已读版本提出唯一变更, 取得本次确认后再以租约和版本写入
    /// </summary>
    /// <param name="session">轮次信息</param>
    /// <param name="workspace">工作区</param>
    /// <param name="args">路径和替换片段</param>
    /// <param name="read">本轮读取的文件</param>
    /// <param name="token">轮次取消信号</param>
    /// <returns>操作结果</returns>
    private async Task<string> ApplyPatch(JsonObject session, MistyBerrySdkSharedWorkspace workspace, JsonObject args,
        MistyBerrySdkSharedWorkspaceFileResponse? read, CancellationToken token)
    {
        var path = args.Need("path");
        var before = args["before"]?.GetValue<string>() ?? throw new ArgumentException();
        var after = args["after"]?.GetValue<string>() ?? throw new ArgumentException();
        if (read is null)
        {
            try
            {
                await sdk.ReadSharedWorkspaceFileAsync(workspace.Id, path, token);
                return "Read the file before editing";
            }
            catch (MistyBerrySdkException ex) when (ex.StatusCode == 404)
            {
                // 仅允许在租约内再次确认不存在后新建文件
            }
        }
        var text = read?.Content ?? "";
        var start = text.IndexOf(before, StringComparison.Ordinal);
        if (before == after || after.Contains('\0') || start < 0 || before.Length == 0 && text.Length > 0 ||
            before.Length != 0 && start != text.LastIndexOf(before, StringComparison.Ordinal) ||
            text.Length - before.Length + after.Length > ToolChars)
        {
            return "Patch must change one unique fragment of a small UTF-8 file";
        }
        var updated = text[..start] + after + text[(start + before.Length)..];
        var first = text[..start].LastIndexOf('\n') + 1;
        var end = text.IndexOf('\n', start + before.Length);
        end = end < 0 ? text.Length : end;
        var preview = new JsonObject
        {
            ["path"] = path, ["before"] = text[first..end],
            ["after"] = updated[first..(end + after.Length - before.Length)],
            ["startLine"] = 1 + text[..first].Count(c => c == '\n'),
            ["endLine"] = 1 + text[..end].Count(c => c == '\n')
        };
        if (await AskTool(session, "workspace-edit", preview, token) == "deny")
        {
            return "Patch declined";
        }
        token.ThrowIfCancellationRequested();
        Check(await Resolve(workspace.Id) == workspace);
        if (read is not null)
        {
            var latest = await sdk.ReadSharedWorkspaceFileAsync(workspace.Id, path, token);
            Check(latest.Etag == read.Etag && latest.Content == read.Content);
        }
        var saved = await Write(workspace.Id, path, updated, read?.Etag, token, createOnly: read is null);
        await Report(t => sdk.WriteAuditAsync(new("agent", "apply_patch", workspace.Id + "/" + path), t));
        return "Saved " + saved.RelativePath;
    }
}
