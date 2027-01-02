using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.AiRuntime;

/// <summary>
/// 以工作区为边界处理 ACP 历史, 仅返回对话文本和受限元数据
/// </summary>
internal sealed partial class RuntimeSession
{
    /// <summary>
    /// 过滤不属于本工作区的原生记录
    /// </summary>
    /// <param name="rpc">已协商的连接</param>
    /// <param name="operations">声明的会话操作</param>
    /// <param name="cwd">内核确认的工作区目录</param>
    /// <param name="cursor">上一页的不透明游标</param>
    /// <param name="ct">取消信号</param>
    /// <returns>工作区内的分页结果</returns>
    private static async Task<JsonObject> AcpPageAsync(AiCliRpcClient rpc, string[] operations, string cwd, string? cursor, CancellationToken ct)
    {
        if (!operations.Contains("list"))
        {
            throw new InvalidOperationException("acp_list_unavailable");
        }
        var args = new JsonObject { ["cwd"] = cwd };
        if (!string.IsNullOrWhiteSpace(cursor))
        {
            args["cursor"] = cursor;
        }
        var page = await rpc.RequestAsync("session/list", w => args.WriteTo(w), ct);
        var items = new JsonArray();
        foreach (var row in page.GetItems("sessions"))
        {
            if (row.GetString("cwd") != cwd || row.GetString("sessionId") is not { Length: > 0 } id)
            {
                continue;
            }
            var title = row.GetString("title")?.Trim();
            items.Add((JsonNode)new JsonObject
            {
                ["externalId"] = id, ["updatedAt"] = row.GetString("updatedAt"),
                ["title"] = string.IsNullOrEmpty(title) ? id : title[..Math.Min(120, title.Length)]
            });
        }
        return new JsonObject
        {
            ["items"] = items, ["nextCursor"] = page.GetString("nextCursor"),
            ["canLoad"] = operations.Contains("load"), ["canFork"] = operations.Contains("load") && operations.Contains("fork")
        };
    }

    /// <summary>
    /// 重新核实原生会话归属, 避免仅凭外部标识跨工作区加载
    /// </summary>
    /// <param name="rpc">当前连接</param>
    /// <param name="operations">代理声明的操作</param>
    /// <param name="cwd">工作区根目录</param>
    /// <param name="id">原生会话编号</param>
    /// <param name="ct">取消信号</param>
    /// <returns>已验证的历史条目</returns>
    private static async Task<JsonObject> FindAcpSessionAsync(AiCliRpcClient rpc, string[] operations, string cwd, string id, CancellationToken ct)
    {
        string? cursor = null;
        var seen = new HashSet<string>();
        do
        {
            var page = await AcpPageAsync(rpc, operations, cwd, cursor, ct);
            if (page["items"]!.AsArray().FirstOrDefault(row => row!["externalId"]!.ToString() == id) is JsonObject entry)
            {
                return entry.DeepClone().AsObject();
            }
            cursor = page["nextCursor"]?.ToString();
        } while (!string.IsNullOrEmpty(cursor) && seen.Count < 100 && seen.Add(cursor));
        throw new UnauthorizedAccessException();
    }

    /// <summary>
    /// 只处理显式声明的列表, 预览与整段历史分叉
    /// </summary>
    /// <param name="command">经内核验证的目录请求</param>
    /// <param name="ct">前台调用取消信号</param>
    /// <returns>与 Agent 统一的历史响应</returns>
    private async Task<JsonObject> AcpCatalogAsync(JsonObject command, CancellationToken ct)
    {
        var cwd = command["cwd"]!.ToString();
        var input = command["request"].Deserialize(MistyBerryAppSdkJsonContext.Default.MistyBerrySdkCodexRequest) ?? throw new ArgumentException();
        var rows = new JsonArray();
        var remaining = 262144;
        var truncated = false;
        var loading = false;
        AiCliRpcClient? client = null;
        using var rpc = new AiCliRpcClient(this, async (frame, token) =>
        {
            if (frame.TryGetProperty("id", out _))
            {
                await LiveTurn.RejectAsync(client!, frame, token);
                return;
            }
            var args = frame.GetField("params");
            if (!loading || frame.GetString("method") != "session/update" || args.GetString("sessionId") != input.ThreadId)
            {
                return;
            }
            var update = args.GetField("update");
            var kind = update.GetString("sessionUpdate");
            if (kind is not ("user_message_chunk" or "agent_message_chunk") ||
                update.GetField("content").GetString("text") is not { Length: > 0 } text)
            {
                return;
            }
            if (rows.Count >= 500 || remaining < text.Length)
            {
                truncated = true;
                return;
            }
            remaining -= text.Length;
            rows.Add((JsonNode)new JsonObject { ["role"] = kind == "user_message_chunk" ? "user" : "assistant", ["text"] = text });
        }, ct);
        client = rpc;
        if (input.Engine != command["engine"]?.ToString())
        {
            throw new UnauthorizedAccessException();
        }
        var operations = AcpOperations(await InitializeAcpAsync(rpc, input.Engine, ct));
        if (input.Action == "list")
        {
            return await AcpPageAsync(rpc, operations, cwd, input.Text, ct);
        }
        var canLoad = operations.Contains("load");
        if ((!canLoad && !operations.Contains("resume")) || input.Action is not ("read" or "fork") || input.ThroughTurnId is not null ||
            input.Action == "fork" && (!canLoad || !operations.Contains("fork")))
        {
            throw new InvalidOperationException("acp_history_unavailable");
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(input.ThreadId);
        var entry = await FindAcpSessionAsync(rpc, operations, cwd, input.ThreadId, ct);
        var args = new JsonObject { ["sessionId"] = input.ThreadId, ["cwd"] = cwd, ["mcpServers"] = new JsonArray() };
        if (canLoad)
        {
            loading = true;
            await rpc.RequestAsync("session/load", w => args.WriteTo(w), ct);
            loading = false;
        }
        var revision = CatalogRevision(entry.ToJsonString() + rows.ToJsonString());
        if (input.Action == "fork")
        {
            if (revision != input.Revision || truncated)
            {
                throw new InvalidOperationException("state_changed");
            }
            var fork = await rpc.RequestAsync("session/fork", w => args.WriteTo(w), ct);
            if (fork.GetString("sessionId") is not { Length: > 0 } thread || thread == input.ThreadId)
            {
                throw new InvalidDataException();
            }
            entry["externalId"] = thread;
        }
        return new JsonObject
        {
            ["entry"] = entry, ["messages"] = rows, ["revision"] = revision,
            ["truncated"] = truncated, ["canLoad"] = canLoad, ["canFork"] = canLoad && !truncated && operations.Contains("fork")
        };
    }
}
