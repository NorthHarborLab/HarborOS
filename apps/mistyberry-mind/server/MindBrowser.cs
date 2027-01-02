using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 通过前台单次票据操作本人匿名会话, 网页内容不进入模型或记忆
/// </summary>
internal sealed partial class MindCortexService
{
    /// <summary>
    /// 仅接受用户直接键入的完整浏览器指令, 权限, 引擎和会话生命周期由浏览器管理
    /// </summary>
    /// <param name="text">本轮用户原文</param>
    /// <param name="trace">内核签发的前台跟踪号</param>
    /// <param name="direct">是否为无附件且非续接的文字输入</param>
    /// <param name="en">是否返回英文提示</param>
    /// <param name="ct">本轮请求取消令牌</param>
    /// <returns>经校验的会话编号与执行状态, 不回显网址或页面数据</returns>
    private async Task<string> RunBrowserCommandAsync(string text, string? trace, bool direct, bool en, CancellationToken ct)
    {
        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (!direct || string.IsNullOrWhiteSpace(trace) || parts.Length < 3 || parts[2].Length > 2048 ||
            text.Any(char.IsControl))
        {
            return en ? "Type a single browser command without attachments." : "请直接键入一条浏览器指令，不要附带引用。";
        }
        var open = parts is [_, "open", _] && Uri.TryCreate(parts[2], UriKind.Absolute, out var url) &&
            url.Scheme is "https" or "http" && url.Host.Length > 0 && url.UserInfo.Length == 0;
        var scroll = parts is [_, "scroll", _, "up" or "down"];
        if (!open && ((!scroll && parts is not [_, "takeover", _]) || !IsBrowserSession(parts[2])))
        {
            return en ? "Check the URL or session ID and command." : "请检查网址、会话编号或浏览器指令。";
        }
        try
        {
            var sdk = _sdk.WithCallerTrace(trace);
            var observe = new JsonObject
            {
                ["profileKind"] = "anonymous", ["profileId"] = "anon-ephemeral", ["action"] = open ? "navigate" : "snapshot",
                [open ? "url" : "sessionId"] = parts[2]
            };
            var page = await BrowserCallAsync(sdk, "browser.observe", observe, ct);
            var id = page["sessionId"]?.GetValue<string>();
            if (!IsBrowserSession(id) || page["profileKind"]?.GetValue<string>() != "anonymous")
            {
                throw new InvalidDataException();
            }
            if (open)
            {
                return en ? $"Navigation requested in browser session {id}" : $"已在浏览器会话中发起导航 {id}";
            }
            if (id != parts[2])
            {
                throw new InvalidDataException();
            }
            if (scroll)
            {
                var op = Guid.NewGuid().ToString("N");
                var result = await BrowserCallAsync(sdk, "browser.interact", new JsonObject
                {
                    ["sessionId"] = id, ["operationId"] = op, ["action"] = "scroll", ["text"] = parts[3]
                }, ct);
                if (result["sessionId"]?.ToString() != id || result["operationId"]?.ToString() != op ||
                    result["status"]?.ToString() != "ok")
                {
                    throw new InvalidDataException();
                }
                return en ? $"Scroll sent to browser session {id}" : $"已发送滚动操作 {id}";
            }
            var handoff = await BrowserCallAsync(sdk, "browser.takeover", new JsonObject
            {
                ["sessionId"] = id, ["reason"] = en ? "User requested control" : "用户请求接管"
            }, ct);
            if (handoff["sessionId"]?.ToString() != id || handoff["takeoverActive"]?.GetValue<bool>() != true)
            {
                throw new InvalidDataException();
            }
            return en ? $"You now control browser session {id}" : $"已转为人工接管 {id}";
        }
        catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException or IOException or
            InvalidDataException or JsonException or InvalidOperationException)
        {
            return en ? "Browser action unconfirmed. Check access and session status in MistyBerry Browser."
                : "未能确认浏览器操作，请检查浏览器授权、会话状态和人工接管状态。";
        }
    }

    /// <summary>
    /// 限定允许显示及复用的浏览器会话标识
    /// </summary>
    /// <param name="id">浏览器返回或用户指定的会话标识</param>
    /// <returns>是否符合会话格式</returns>
    private static bool IsBrowserSession(string? id) => id is { Length: 20 } &&
        id.StartsWith("ses_", StringComparison.Ordinal) && id[4..].All(char.IsAsciiHexDigitLower);

    /// <summary>
    /// 为单个动作申请与参数绑定的一次性票据并核验工具回执
    /// </summary>
    /// <param name="client">绑定当前用户跟踪号的客户端</param>
    /// <param name="tool">静态浏览器工具</param>
    /// <param name="args">当前动作的参数</param>
    /// <param name="ct">本轮取消令牌</param>
    /// <returns>单条成功回执</returns>
    private static async Task<JsonObject> BrowserCallAsync(IMistyBerryKernelSdkClient client, string tool, JsonObject args,
        CancellationToken ct)
    {
        var result = await client.CallSingleTicketMcpToolAsync(MindStore.NewId("batch"), tool, args, ct: ct);
        if (result.IsError || result.Content is not [{ Type: "text" } content] ||
            JsonNode.Parse(content.Text) is not JsonObject receipt)
        {
            throw new InvalidDataException();
        }
        return receipt;
    }
}
