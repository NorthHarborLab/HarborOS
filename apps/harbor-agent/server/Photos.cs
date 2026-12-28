namespace Harbor.Agent.Server;

/// <summary>
/// 对用户直接发起的媒体查询仅传递一次性引用, 不进入对话或项目存储
/// </summary>
internal sealed partial class Agent
{
    /// <summary>
    /// 申请单次工具票据并固定交由相册处理, 检索结果只允许在相册中兑换
    /// </summary>
    /// <param name="input">用户手动输入的检索词</param>
    /// <returns>供桌面意图使用的不透明结果引用</returns>
    internal async Task<JsonObject> SearchPhotosAsync(JsonObject input)
    {
        if (input.Count != 1 || input["query"] is not JsonValue text || !text.TryGetValue<string>(out var value) ||
            value.Trim() is not { Length: > 0 and <= 120 } query || query.Any(char.IsControl))
        {
            throw new ArgumentException();
        }
        var ticket = await sdk.IssueMcpTicketAsync(new HarborSdkMcpTicketIssueRequest(
            "photos-" + NewId, ["media.search"], MaxCalls: 1, TtlSeconds: 120), ct);
        var result = await sdk.CallMcpToolAsync(ticket.SignedToken, "media.search",
            new JsonObject { ["provider"] = "harbor-photos", ["query"] = query }, ct);
        if (result.IsError || result.Content is not [{ Type: "text", Text: { Length: > 0 and <= 256 } response }] ||
            JsonNode.Parse(response) is not JsonObject { Count: 1 } data ||
            !Guid.TryParseExact(data["reference"]?.ToString(), "N", out var reference))
        {
            throw new KeyNotFoundException();
        }
        return new JsonObject { ["reference"] = reference.ToString("N") };
    }
}
