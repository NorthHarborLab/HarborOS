using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 将交互式轮次限定在发起应用, 账号和实际工作区之内
/// </summary>
internal sealed partial class RuntimeSession
{
    /// <summary>
    /// 仅在流存活期间持有客户端引用, 关闭时原子移除
    /// </summary>
    private static readonly ConcurrentDictionary<string, LiveTurn> _activeTurns = new();

    /// <summary>
    /// 在同一 RPC 写锁下发送控制操作, 服务端请求与客户端请求使用独立编号空间
    /// </summary>
    /// <param name="rpc">当前流拥有的双向客户端</param>
    /// <param name="editable">是否具有工作区写授权</param>
    /// <param name="engine">本次轮次绑定的原生引擎代码</param>
    internal sealed class LiveTurn(AiCliRpcClient rpc, bool editable, string engine = "codex")
    {
        /// <summary>
        /// 待用户决定的请求, 保存原始编号防止重复或跨轮次回复
        /// </summary>
        private readonly ConcurrentDictionary<string, JsonElement> _pending = new();

        /// <summary>
        /// 运行中的线程和轮次编号, 收到启动确认后一次性发布
        /// </summary>
        internal volatile Tuple<string, string>? Target;

        /// <summary>
        /// 标记启动时是否使用可写沙箱, 供每次操作复核
        /// </summary>
        internal bool RequiresWrite => editable;

        /// <summary>
        /// 将受支持的问题和审批转换为无原始 RPC 编号的界面事件, 不阻塞读循环
        /// </summary>
        /// <param name="frame">服务端请求帧</param>
        /// <param name="ct">当前流取消信号</param>
        /// <returns>交互事件或已安全拒绝时的空值</returns>
        internal async Task<MistyBerrySdkAiCliTurnEvent?> ReceiveAsync(JsonElement frame, CancellationToken ct)
        {
            var method = frame.GetString("method");
            var args = frame.GetField("params");
            if (Target is { } target && ((args.GetString("threadId") is { } thread && thread != target.Item1) ||
                (args.GetString("turnId") is { } turn && turn != target.Item2)))
            {
                await RejectAsync(rpc, frame, ct);
                return null;
            }
            var id = Guid.NewGuid().ToString("N");
            var data = new JsonObject { ["inputId"] = id, ["method"] = method };
            var question = method == "item/tool/requestUserInput";
            if (engine != "codex")
            {
                var tool = args.GetField("toolCall");
                var title = tool.GetString("title");
                if (!editable || method != "session/request_permission" || Target is not { } session ||
                    args.GetString("sessionId") != session.Item1 || string.IsNullOrWhiteSpace(title) || title.Length > 4096 ||
                    OnceOption(args, "allow_once") is null)
                {
                    await RejectAsync(rpc, frame, ct);
                    return null;
                }
                data["approvalId"] = id;
                data["kind"] = engine;
                data["command"] = title;
                data["description"] = tool.GetString("kind");
                data["requestedAt"] = DateTimeOffset.UtcNow.ToString("O");
            }
            else if (question && args.GetField("questions") is { ValueKind: JsonValueKind.Array } questions &&
                questions.GetArrayLength() is > 0 and <= 16 && !questions.EnumerateArray().Any(q =>
                    string.IsNullOrWhiteSpace(q.GetString("id")) ||
                    (q.GetField("options") is { ValueKind: JsonValueKind.Array } choices && choices.GetArrayLength() > 32)))
            {
                var list = new JsonArray();
                foreach (var q in questions.EnumerateArray())
                {
                    var options = q.GetField("options");
                    list.Add((JsonNode)new JsonObject
                    {
                        ["header"] = q.GetString("header") ?? "",
                        ["question"] = q.GetString("question") ?? "",
                        ["isSecret"] = q.GetField("isSecret").ValueKind == JsonValueKind.True,
                        ["allowOther"] = q.GetField("isOther").ValueKind == JsonValueKind.True ||
                            options.ValueKind != JsonValueKind.Array || options.GetArrayLength() == 0,
                        ["options"] = options.ValueKind == JsonValueKind.Array ? JsonNode.Parse(options.GetRawText()) : new JsonArray()
                    });
                }
                data["type"] = "dev.input.requested";
                data["questions"] = list;
            }
            else if (editable && method == "item/permissions/requestApproval" &&
                args.GetField("permissions").GetField("fileSystem").ValueKind is JsonValueKind.Undefined or JsonValueKind.Null &&
                args.GetField("permissions").GetField("network").GetField("enabled").ValueKind == JsonValueKind.True)
            {
                data["approvalId"] = id;
                data["kind"] = "codex";
                data["command"] = "network.enabled = true (scope: turn)";
                data["cwd"] = args.GetString("cwd");
                data["description"] = args.GetString("reason");
                data["requestedAt"] = DateTimeOffset.UtcNow.ToString("O");
            }
            else if (editable && method == "mcpServer/elicitation/request" && args.GetString("mode") == "form" &&
                args.GetField("requestedSchema").GetField("properties") is { ValueKind: JsonValueKind.Object } fields && !fields.EnumerateObject().Any())
            {
                data["approvalId"] = id;
                data["kind"] = "codex";
                data["command"] = args.GetString("serverName") + " / " + args.GetString("message");
                data["requestedAt"] = DateTimeOffset.UtcNow.ToString("O");
            }
            else if (editable && method is "item/commandExecution/requestApproval" or "item/fileChange/requestApproval" &&
                args.GetField("additionalPermissions").ValueKind is JsonValueKind.Undefined or JsonValueKind.Null &&
                args.GetString("grantRoot") is null)
            {
                data["approvalId"] = id;
                data["kind"] = "codex";
                data["command"] = args.GetString("command") ?? args.GetString("reason") ?? method;
                data["cwd"] = args.GetString("cwd");
                data["description"] = args.GetString("reason");
                data["title"] = method;
                data["requestedAt"] = DateTimeOffset.UtcNow.ToString("O");
            }
            else
            {
                await RejectAsync(rpc, frame, ct);
                return null;
            }
            _pending[id] = frame.Clone();
            return new MistyBerrySdkAiCliTurnEvent(question ? "question" : "approval", data.ToJsonString());
        }

        /// <summary>
        /// 仅选择唯一且不与长期授权复用编号的一次性选项
        /// </summary>
        /// <param name="args">权限请求参数</param>
        /// <param name="kind">一次性选项类型</param>
        /// <returns>安全选项编号或空值</returns>
        internal static string? OnceOption(JsonElement args, string kind)
        {
            var options = args.GetItems("options").ToArray();
            var matches = options.Where(item => item.GetString("kind") == kind).ToArray();
            return matches.Length == 1 && matches[0].GetString("optionId") is { Length: > 0 } id &&
                options.Count(item => item.GetString("optionId") == id) == 1 ? id : null;
        }

        /// <summary>
        /// 安全拒绝无人值守, 超范围及未知的服务端请求
        /// </summary>
        /// <param name="client">所属客户端</param>
        /// <param name="frame">带请求编号的原帧</param>
        /// <param name="ct">流取消信号</param>
        /// <returns>拒绝响应写入任务</returns>
        internal static Task RejectAsync(AiCliRpcClient client, JsonElement frame, CancellationToken ct) =>
            RespondAsync(client, frame, frame.GetString("method") switch
            {
                "session/request_permission" => new JsonObject { ["outcome"] = new JsonObject { ["outcome"] = "cancelled" } },
                "item/commandExecution/requestApproval" or "item/fileChange/requestApproval" => new JsonObject { ["decision"] = "decline" },
                "item/permissions/requestApproval" => new JsonObject { ["permissions"] = new JsonObject(), ["scope"] = "turn" },
                "mcpServer/elicitation/request" => new JsonObject { ["action"] = "decline", ["content"] = null },
                _ => null
            }, ct);

        /// <summary>
        /// 原样保留服务端字符串或数字编号, 不支持的方法返回协议错误
        /// </summary>
        /// <param name="client">所属客户端</param>
        /// <param name="frame">原始请求</param>
        /// <param name="result">允许的响应对象或空值</param>
        /// <param name="ct">取消令牌</param>
        /// <returns>写入任务</returns>
        private static Task RespondAsync(AiCliRpcClient client, JsonElement frame, JsonObject? result, CancellationToken ct) =>
            client.SendFrameAsync(w =>
            {
                w.WriteStartObject();
                w.WriteString("jsonrpc", "2.0");
                w.WritePropertyName("id");
                frame.GetField("id").WriteTo(w);
                w.WritePropertyName(result is null ? "error" : "result");
                (result ?? new JsonObject { ["code"] = -32601, ["message"] = "Unsupported request" }).WriteTo(w);
                w.WriteEndObject();
            }, ct);

        /// <summary>
        /// 校验输入并一次性消费审批或回答, 追问绑定到确切的当前轮次
        /// </summary>
        /// <param name="input">已核验的前台请求</param>
        /// <param name="ct">短时控制请求取消信号</param>
        /// <returns>协议确认任务</returns>
        internal async Task ApplyAsync(MistyBerrySdkCodexRequest input, CancellationToken ct)
        {
            if (input.Engine != engine)
            {
                throw new InvalidOperationException();
            }
            if (engine != "codex" && input.Action == "interrupt")
            {
                var session = Target ?? throw new InvalidOperationException();
                await rpc.SendFrameAsync(w => new JsonObject
                {
                    ["jsonrpc"] = "2.0", ["method"] = "session/cancel",
                    ["params"] = new JsonObject { ["sessionId"] = session.Item1 }
                }.WriteTo(w), ct);
                return;
            }
            if (input.Action is "steer" or "interrupt")
            {
                var target = Target ?? throw new InvalidOperationException();
                var steer = input.Action == "steer";
                if (steer && (string.IsNullOrWhiteSpace(input.Text) || input.Text.Length > 32000))
                {
                    throw new ArgumentException();
                }
                await rpc.RequestAsync(steer ? "turn/steer" : "turn/interrupt", w =>
                {
                    w.WriteStartObject();
                    w.WriteString("threadId", target.Item1);
                    w.WriteString(steer ? "expectedTurnId" : "turnId", target.Item2);
                    if (steer)
                    {
                        w.WriteStartArray("input");
                        w.WriteStartObject();
                        w.WriteString("type", "text");
                        w.WriteString("text", input.Text);
                        w.WriteEndObject();
                        w.WriteEndArray();
                    }
                    w.WriteEndObject();
                }, ct);
                return;
            }
            if (input.RequestId is not { } key || !_pending.TryGetValue(key, out var frame))
            {
                throw new InvalidOperationException();
            }
            var result = new JsonObject();
            if (frame.GetString("method") == "item/tool/requestUserInput")
            {
                var questions = frame.GetField("params").GetField("questions");
                if (input.Action != "answer" || input.Answers is not { } rows || rows.Length != questions.GetArrayLength())
                {
                    throw new ArgumentException();
                }
                var answers = new JsonObject();
                var remaining = 16384;
                for (var i = 0; i < rows.Length; i++)
                {
                    var row = rows[i];
                    if (row is not { Length: > 0 and <= 32 } || row.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 4096 || s.Contains('\0')) ||
                        (remaining -= row.Sum(s => s.Length)) < 0)
                    {
                        throw new ArgumentException();
                    }
                    answers[questions[i].GetString("id")!] = new JsonObject { ["answers"] = new JsonArray(row.Select(s => (JsonNode?)JsonValue.Create(s)).ToArray()) };
                }
                result["answers"] = answers;
            }
            else if (input.Action is "approve" or "decline")
            {
                if (engine != "codex")
                {
                    var option = OnceOption(frame.GetField("params"), input.Action == "approve" ? "allow_once" : "reject_once");
                    result["outcome"] = option is null ? new JsonObject { ["outcome"] = "cancelled" }
                        : new JsonObject { ["outcome"] = "selected", ["optionId"] = option };
                }
                else if (frame.GetString("method") == "item/permissions/requestApproval")
                {
                    result["scope"] = "turn";
                    result["permissions"] = input.Action == "approve"
                        ? new JsonObject { ["network"] = new JsonObject { ["enabled"] = true } }
                        : new JsonObject();
                }
                else if (frame.GetString("method") == "mcpServer/elicitation/request")
                {
                    result["action"] = input.Action == "approve" ? "accept" : "decline";
                    result["content"] = input.Action == "approve" ? new JsonObject() : null;
                }
                else
                {
                    result["decision"] = input.Action == "approve" ? "accept" : "decline";
                }
            }
            else
            {
                throw new ArgumentException();
            }
            if (!_pending.TryRemove(key, out _))
            {
                throw new InvalidOperationException();
            }
            await RespondAsync(rpc, frame, result, ct);
        }
    }

    /// <summary>
    /// 从受信通道读取控制指令
    /// </summary>
    /// <param name="command">绑定键和当前权限</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>操作确认</returns>
    private async Task<JsonObject> ControlAsync(JsonObject command, CancellationToken ct)
    {
        var input = command["request"].Deserialize(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkCodexRequest) ?? throw new ArgumentException();
        await ControlAsync(command["key"]!.ToString(), input, command["canWrite"]!.GetValue<bool>(), ct);
        return new JsonObject();
    }

    /// <summary>
    /// 对仍在运行的同一工作区轮次执行控制, 授权撤销后只能停止或拒绝
    /// </summary>
    /// <param name="key">已校验的绑定键</param>
    /// <param name="request">操作参数</param>
    /// <param name="canWrite">当前仍持有工作区写能力</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>控制确认任务</returns>
    internal Task ControlAsync(string key, MistyBerrySdkCodexRequest request, bool canWrite, CancellationToken ct)
    {
        if (!_activeTurns.TryGetValue(key, out var live) || (!canWrite && request.Action is not ("decline" or "interrupt") && live.RequiresWrite))
        {
            throw new InvalidOperationException();
        }
        return live.ApplyAsync(request, ct);
    }
}
