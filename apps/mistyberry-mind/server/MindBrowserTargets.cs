using System.Text.Json;
using System.Text.Json.Nodes;
using MistyBerry.AppSdk;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 前台服务总线返回的协作会话目录, 仓引用只在服务端核对
/// </summary>
/// <param name="Id">生命周期内唯一的目标</param>
/// <param name="Engine">隔离引擎或本机扩展</param>
/// <param name="Name">用户指定的名称</param>
/// <param name="ProfileId">观察时引用的实际会话仓</param>
/// <param name="ProfileKind">匿名或已登录仓类型</param>
/// <param name="Mode">当前允许的页面操作</param>
internal sealed record MindBrowserTarget(string Id, string Engine, string Name, string ProfileId, string ProfileKind, string Mode);

/// <summary>
/// 仅来自前台按钮的单次明确操作, 不接受网页正文或自动切换目标
/// </summary>
/// <param name="Id">已选协作目标</param>
/// <param name="Action">预览, 单次滚动或人工接管</param>
internal sealed record MindBrowserAction(string Id, string Action);

/// <summary>
/// 通过服务目录和现有的静态 MCP 票据操作选定目标, 不将网页内容发送到模型或存档
/// </summary>
internal sealed partial class MindCortexService
{
    /// <summary>
    /// 仅使用当前前台跟踪号读取可见协作目标, 失败时不使用旧列表
    /// </summary>
    /// <param name="trace">经内核验证的前台身份</param>
    /// <param name="ct">面板关闭或请求取消信号</param>
    /// <returns>当前账号的短期目标列表</returns>
    internal async Task<MindBrowserTarget[]> BrowserTargetsAsync(string? trace, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(trace))
        {
            throw TargetUnavailable();
        }
        try
        {
            using var response = await _sdk.WithCallerTrace(trace).InvokeAppServiceAsync(
                "mistyberry-browser", "browser-mcp", HttpMethod.Get, "targets", ct: ct);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > 131072)
            {
                throw TargetUnavailable();
            }
            var data = await response.Content.ReadFromJsonAsync(MindJsonContext.Default.MindBrowserTargetArray, ct);
            if (data is null || data.Length > 256 || data.Any(item => item is null ||
                item.Mode is not ("paused" or "read" or "scroll") || item.ProfileKind is not ("anonymous" or "authenticated") ||
                item.Engine is not ("chrome" or "selkies" or "native") ||
                string.IsNullOrEmpty(item.Id) || string.IsNullOrEmpty(item.ProfileId) ||
                (item.Engine == "chrome" ? item.Id.Length != 36 || !item.Id.StartsWith("ext_", StringComparison.Ordinal) ||
                    !item.Id[4..].All(char.IsAsciiHexDigitLower) || item.ProfileId != item.Id || item.ProfileKind != "authenticated"
                    : !IsBrowserSession(item.Id))))
            {
                throw TargetUnavailable();
            }
            return data;
        }
        catch (Exception error) when (error is MistyBerrySdkException or HttpRequestException or JsonException or IOException)
        {
            throw TargetUnavailable();
        }
    }

    /// <summary>
    /// 每次复核在线目标和授权, 分别签发前台单次票据并核对回执
    /// </summary>
    /// <param name="trace">本次前台请求的跟踪号</param>
    /// <param name="request">唯一目标及动作</param>
    /// <param name="ct">前台取消令牌</param>
    /// <returns>只含确认状态及按需返回的可见正文, 不含原始网页和凭据</returns>
    internal async Task<JsonObject> BrowserActionAsync(string? trace, MindBrowserAction request, CancellationToken ct)
    {
        if (request.Action is not ("read" or "up" or "down" or "takeover"))
        {
            throw TargetUnavailable();
        }
        var list = await BrowserTargetsAsync(trace, ct);
        var item = Array.Find(list, t => t.Id == request.Id);
        if (item is null || item.Mode == "paused" || (item.Mode == "read" && request.Action is "up" or "down"))
        {
            throw TargetUnavailable();
        }
        try
        {
            var client = _sdk.WithCallerTrace(trace!);
            var receipt = new JsonObject { ["id"] = item.Id, ["action"] = request.Action };
            if (request.Action == "takeover")
            {
                var result = await BrowserCallAsync(client, "browser.takeover", new JsonObject
                {
                    ["sessionId"] = item.Id, ["reason"] = "MistyBerry Mind"
                }, ct);
                if (result["sessionId"]?.ToString() != item.Id || result["takeoverActive"]?.GetValue<bool>() != true)
                {
                    throw TargetUnavailable();
                }
                return receipt;
            }
            if (request.Action == "read")
            {
                var page = await BrowserCallAsync(client, "browser.observe", new JsonObject
                {
                    ["action"] = "snapshot", ["profileKind"] = item.ProfileKind,
                    ["sessionId"] = item.Id, ["profileId"] = item.ProfileId
                }, ct);
                if (page["sessionId"]?.ToString() != item.Id || page["profileKind"]?.ToString() != item.ProfileKind ||
                    page["profileId"]?.ToString() != item.ProfileId || page["snapshot"]?.GetValue<string>() is not { } content)
                {
                    throw TargetUnavailable();
                }
                var lines = new List<string>();
                foreach (var line in content.Split('\n').Take(100))
                {
                    var start = line.IndexOf(" name=\"", StringComparison.Ordinal);
                    if (!line.StartsWith("[ref=", StringComparison.Ordinal) || start < 0)
                    {
                        continue;
                    }
                    var end = line.IndexOf('"', start + 7);
                    if (end > start + 7)
                    {
                        lines.Add(System.Net.WebUtility.HtmlDecode(line[(start + 7)..end]));
                    }
                }
                var text = string.Join('\n', lines);
                receipt["text"] = text[..Math.Min(4000, text.Length)];
                return receipt;
            }
            var operation = Guid.NewGuid().ToString("N");
            var ack = await BrowserCallAsync(client, "browser.interact", new JsonObject
            {
                ["sessionId"] = item.Id, ["operationId"] = operation, ["action"] = "scroll", ["text"] = request.Action
            }, ct);
            if (ack["sessionId"]?.ToString() != item.Id || ack["operationId"]?.ToString() != operation ||
                ack["status"]?.ToString() != "ok")
            {
                throw TargetUnavailable();
            }
            return receipt;
        }
        catch (Exception error) when (error is MistyBerrySdkException or HttpRequestException or JsonException or IOException or
            InvalidOperationException or InvalidDataException)
        {
            throw TargetUnavailable();
        }
    }

    /// <summary>
    /// 屏蔽目标权限, 页面内容和服务端内部错误
    /// </summary>
    /// <returns>引导用户重新核对授权的固定消息</returns>
    private static MindApiException TargetUnavailable() => new(409, "browser_target_unavailable",
        "操作未确认，请刷新浏览器列表并检查共享权限", "Action unconfirmed. Refresh the browser list and check sharing permissions.");
}
