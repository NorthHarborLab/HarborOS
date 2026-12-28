using System.Security.Cryptography;
using System.Text;

namespace Harbor.Agent.Server;

/// <summary>
/// 对用户直接发起的媒体查询仅传递一次性引用, 不进入对话或项目存储
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 为应用端固定字段的只读调用生成用途和精确参数摘要, 不将正文写入票据
    /// </summary>
    /// <param name="name">服务端固定的工具名</param>
    /// <param name="arguments">只有标量字段的参数对象</param>
    /// <returns>供签发单次票使用的范围约束</returns>
    internal static string McpScope(string name, JsonObject arguments)
    {
        if (arguments.Any(pair => pair.Value is not JsonValue))
        {
            throw new ArgumentException();
        }
        var canonical = new JsonObject(arguments.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => KeyValuePair.Create(pair.Key, pair.Value?.DeepClone())));
        return new JsonObject
        {
            ["purpose"] = name,
            ["argumentDigest"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToJsonString())))
        }.ToJsonString();
    }

    /// <summary>
    /// 申请单次工具票据并固定交由相册处理, 检索结果只允许在相册中兑换
    /// </summary>
    /// <param name="input">用户手动输入的检索词</param>
    /// <param name="id">客户端逻辑任务号</param>
    /// <param name="token">限时操作令牌</param>
    /// <returns>供桌面意图使用的不透明结果引用</returns>
    private async Task<JsonObject> SearchPhotosAsync(JsonObject input, string id, CancellationToken token)
    {
        if (input.Count != 2 || input["query"] is not JsonValue text || !text.TryGetValue<string>(out var value) ||
            value.Trim() is not { Length: > 0 and <= 120 } query || query.Any(char.IsControl))
        {
            throw new ArgumentException();
        }
        var arguments = new JsonObject { ["provider"] = "harbor-photos", ["query"] = query };
        var ticket = await sdk.IssueMcpTicketAsync(new HarborSdkMcpTicketIssueRequest(
            "photos-" + id, ["media.search"], McpScope("media.search", arguments), MaxCalls: 1, TtlSeconds: 120), token);
        var result = await sdk.CallMcpToolAsync(ticket.SignedToken, "media.search", arguments, token);
        if (result.IsError || result.Content is not [{ Type: "text", Text: { Length: > 0 and <= 256 } response }] ||
            JsonNode.Parse(response) is not JsonObject { Count: 1 } data ||
            !Guid.TryParseExact(data["reference"]?.ToString(), "N", out var reference))
        {
            throw new KeyNotFoundException();
        }
        return new JsonObject { ["reference"] = reference.ToString("N"), ["expiresAtMs"] = ticket.ExpiresAtMs };
    }
}
