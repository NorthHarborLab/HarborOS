using System.Text.Json.Nodes;

namespace Harbor.Browser.Server;

/// <summary>
/// 重新识别用户在原生 Chrome 界面中选中的页面, 不依赖 Harbor 工具栏的标签缓存
/// </summary>
internal sealed partial class CdpPipeClient
{
    /// <summary>
    /// 读取当前页面的 CSS 视口和缩放比例, 避免把原生地址栏和标签栏算入可见网页范围
    /// </summary>
    /// <param name="ct">取消页面度量查询的令牌</param>
    /// <returns>页面可见宽高与 CSS 坐标到桌面像素的倍率</returns>
    internal async Task<(int Width, int Height, double Zoom)> DesktopViewportAsync(CancellationToken ct)
    {
        var metrics = await SendCommandAsync("Page.getLayoutMetrics", new JsonObject(), GetActiveCdpSessionId(), ct);
        var viewport = metrics["cssVisualViewport"];
        var width = (int)(viewport?["clientWidth"]?.GetValue<double>() ?? 0);
        var height = (int)(viewport?["clientHeight"]?.GetValue<double>() ?? 0);
        var zoom = viewport?["zoom"]?.GetValue<double>() ?? 1;
        if (width <= 0 || height <= 0 || zoom <= 0)
        {
            throw AmbiguousPage();
        }
        return (width, height, zoom);
    }

    /// <summary>
    /// 仅在桌面模式下同步可见页面, 不切换焦点, 多个窗口目标不明确时拒绝操作
    /// </summary>
    /// <param name="ct">会话控制锁持有者的取消信号</param>
    /// <returns>可见页面与旧目标不同时为真, 调用方须丢弃原有节点引用</returns>
    internal async Task<bool> SyncDesktopTargetAsync(CancellationToken ct)
    {
        if (!_desktop)
        {
            return false;
        }
        var targets = await SendCommandAsync("Target.getTargets", new JsonObject(), null, ct);
        var pages = (targets["targetInfos"] as JsonArray ?? [])
            .Where(p => p?["type"]?.ToString() == "page" && p["subtype"] is null)
            .Select(p => p!["targetId"]!.ToString()).ToArray();
        string? selected = null;
        lock (_stateLock)
        {
            foreach (var closed in _tabs.Keys.Except(pages).ToArray())
            {
                _tabs.Remove(closed);
            }
        }
        foreach (var id in pages)
        {
            if (pages.Length > 1 && !await VisibleAsync(id, ct))
            {
                continue;
            }
            if (selected is not null)
            {
                throw AmbiguousPage();
            }
            selected = id;
        }
        if (selected is null)
        {
            throw AmbiguousPage();
        }
        if (selected == GetTabState().ActiveTabId)
        {
            return false;
        }
        await AttachAndActivateTargetAsync(selected, null, ct);
        return true;
    }

    /// <summary>
    /// 在与网页隔离的执行环境只读检查可见性, 使用后释放临时附加的调试会话
    /// </summary>
    /// <param name="id">由浏览器实时列出的页面编号</param>
    /// <param name="ct">页面查询取消信号</param>
    /// <returns>页面处于可见状态时为真</returns>
    private async Task<bool> VisibleAsync(string id, CancellationToken ct)
    {
        string? session;
        lock (_stateLock)
        {
            session = _tabs.GetValueOrDefault(id).CdpSessionId;
        }
        var temporary = string.IsNullOrEmpty(session);
        if (temporary)
        {
            var attached = await SendCommandAsync("Target.attachToTarget",
                new JsonObject { ["targetId"] = id, ["flatten"] = true }, null, ct);
            session = attached["sessionId"]!.ToString();
        }
        try
        {
            var tree = await SendCommandAsync("Page.getFrameTree", new JsonObject(), session, ct);
            var world = await SendCommandAsync("Page.createIsolatedWorld", new JsonObject
            {
                ["frameId"] = tree["frameTree"]!["frame"]!["id"]!.ToString(),
                ["worldName"] = "harbor-desktop-visibility",
            }, session, ct);
            var result = await SendCommandAsync("Runtime.evaluate", new JsonObject
            {
                ["contextId"] = world["executionContextId"]!.GetValue<int>(),
                ["expression"] = "document.visibilityState === 'visible'",
                ["returnByValue"] = true,
            }, session, ct);
            return result["result"]?["value"]?.GetValue<bool>() == true;
        }
        finally
        {
            if (temporary)
            {
                await SendCommandAsync("Target.detachFromTarget", new JsonObject { ["sessionId"] = session }, null, ct);
            }
        }
    }

    /// <summary>
    /// 无法确定唯一页面时不向后台标签页派发操作
    /// </summary>
    /// <returns>要求用户选定单一窗口的冲突错误</returns>
    private static BrowserApiException AmbiguousPage() => new(409, "browser_target_ambiguous",
        "请保留一个可见的 Chrome 窗口后重试", "Keep one Chrome window visible and retry");
}
