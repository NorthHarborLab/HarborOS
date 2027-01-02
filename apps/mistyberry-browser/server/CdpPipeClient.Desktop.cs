using System.Text.Json.Nodes;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 重新识别用户在原生 Chrome 界面中选中的页面, 不依赖 MistyBerry 工具栏的标签缓存
/// </summary>
internal sealed partial class CdpPipeClient
{
    /// <summary>
    /// 首次关联的原生窗口编号, 切换或关闭页面标签后仍可查询
    /// </summary>
    private int? _windowId;

    /// <summary>
    /// 查询原生窗口状态, 只响应由窗口管理器实际完成的变化
    /// </summary>
    /// <param name="ct">当前输入操作的取消信号</param>
    /// <returns>原生窗口状态</returns>
    internal async Task<string?> WindowStateAsync(CancellationToken ct) =>
        (await WindowBoundsAsync(ct)).State;

    /// <summary>
    /// 查询同一个原生窗口的状态和实际位置, 以窗口位移区分顶栏拖动与网页或标签拖动
    /// </summary>
    /// <param name="ct">本次原生输入的超时或断开信号</param>
    /// <returns>窗口状态和虚拟显示器中的左上角像素坐标</returns>
    public async Task<(string? State, int X, int Y)> WindowBoundsAsync(CancellationToken ct)
    {
        JsonNode? bounds;
        if (_windowId is null)
        {
            var window = await SendCommandAsync("Browser.getWindowForTarget",
                new JsonObject { ["targetId"] = GetTabState().ActiveTabId }, null, ct);
            _windowId = window["windowId"]!.GetValue<int>();
            bounds = window["bounds"];
        }
        else
        {
            var result = await SendCommandAsync("Browser.getWindowBounds", new JsonObject { ["windowId"] = _windowId }, null, ct);
            bounds = result["bounds"];
        }
        return (bounds?["windowState"]?.ToString(), bounds?["left"]?.GetValue<int>() ?? 0,
            bounds?["top"]?.GetValue<int>() ?? 0);
    }

    /// <summary>
    /// 保持原生按钮图标与外窗一致, 普通窗口按虚拟显示器尺寸重新排版
    /// </summary>
    /// <param name="maximized">桌面报告的最大化状态</param>
    /// <param name="width">已确认的显示宽度</param>
    /// <param name="height">已确认的显示高度</param>
    /// <param name="ct">当前输入操作的取消信号</param>
    /// <returns>窗口调整任务</returns>
    public async Task FitWindowAsync(bool maximized, int width, int height, CancellationToken ct)
    {
        var state = await WindowStateAsync(ct);
        if (state == "fullscreen")
        {
            return;
        }
        if (state == "minimized" || (!maximized && state == "maximized"))
        {
            await SetBoundsAsync(new JsonObject { ["windowState"] = "normal" }, ct);
            // Chrome 在 X11 窗口管理器确认还原前会拒绝后续尺寸或最大化请求
            await Task.Delay(100, ct);
            state = await WindowStateAsync(ct);
        }
        if (!maximized)
        {
            await SetBoundsAsync(new JsonObject
            {
                ["left"] = 0, ["top"] = 0, ["width"] = width, ["height"] = height,
            }, ct);
        }
        else if (state != "maximized")
        {
            await SetBoundsAsync(new JsonObject { ["windowState"] = "maximized" }, ct);
        }
    }

    /// <summary>
    /// 独立发送窗口状态和尺寸, 避免提交不兼容的参数组合
    /// </summary>
    /// <param name="bounds">受控窗口参数</param>
    /// <param name="ct">输入取消令牌</param>
    /// <returns>浏览器确认结果</returns>
    private Task SetBoundsAsync(JsonObject bounds, CancellationToken ct) =>
        SendCommandAsync("Browser.setWindowBounds", new JsonObject { ["windowId"] = _windowId, ["bounds"] = bounds }, null, ct);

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
                ["worldName"] = "mistyberry-desktop-visibility",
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
