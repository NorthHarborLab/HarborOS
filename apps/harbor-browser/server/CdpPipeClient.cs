using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 描述浏览器会话的标签页集合与当前导航历史快照
/// </summary>
/// <param name="ActiveTabId">当前激活标签页标识</param>
/// <param name="CurrentUrl">当前页面网址</param>
/// <param name="Title">当前页面标题</param>
/// <param name="CanGoBack">是否允许后退</param>
/// <param name="CanGoForward">是否允许前进</param>
/// <param name="Tabs">全部打开标签页列表</param>
public sealed record CdpTabStateSnapshot(
    string ActiveTabId,
    string CurrentUrl,
    string Title,
    bool CanGoBack,
    bool CanGoForward,
    IReadOnlyList<BrowserTabDto> Tabs);

/// <summary>
/// 定义零主世界 JS 污染 的浏览器管道控制器契约
/// </summary>
internal interface ICdpSessionController : ISessionTransport
{
    /// <summary>
    /// 连接沙箱 CDP 管道, 绑定目标页面并开启实时画面推流
    /// </summary>
    /// <param name="viewportWidth">初始视口像素宽度</param>
    /// <param name="viewportHeight">初始视口像素高度</param>
    /// <param name="initialUrl">初始打开地址</param>
    /// <param name="onScreencastFrame">收到二进制 JPEG/PNG 画面帧时的广播回调</param>
    /// <param name="onStateChanged">标签页 URL 或标题变化时的状态通知回调</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>初始化完成任务</returns>
    Task InitializeAsync(
        int viewportWidth,
        int viewportHeight,
        string initialUrl,
        Action<byte[]> onScreencastFrame,
        Action onStateChanged,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 读取当前内存同步的标签页与导航状态快照
    /// </summary>
    /// <returns>标签页快照</returns>
    CdpTabStateSnapshot GetTabState();

    /// <summary>
    /// 驱动当前激活标签页导航至指定网址
    /// </summary>
    /// <param name="url">已校验的 http/https 或 about:blank 地址</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>导航触发完成任务</returns>
    Task NavigateAsync(string url, CancellationToken cancellationToken = default);

    /// <summary>
    /// 在当前标签页历史栈中后退一步
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>后退完成任务</returns>
    Task GoBackAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 在当前标签页历史栈中前进一步
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>前进完成任务</returns>
    Task GoForwardAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 重新加载当前标签页
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>刷新完成任务</returns>
    Task ReloadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 新建标签页并将其设为当前活动标签
    /// </summary>
    /// <param name="initialUrl">新建标签页网址</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>新建完成任务</returns>
    Task CreateTabAsync(string initialUrl, CancellationToken cancellationToken = default);

    /// <summary>
    /// 切换激活指定标签页
    /// </summary>
    /// <param name="tabId">目标标签页标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>切换完成任务</returns>
    Task SwitchTabAsync(string tabId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 关闭指定标签页 (若仅剩最后一个标签页则重置为 about:blank)
    /// </summary>
    /// <param name="tabId">待关闭标签页标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>关闭完成任务</returns>
    Task CloseTabAsync(string tabId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 通过 Accessibility.getFullAXTree 与 DOM.getBoxModel 提取原始无障碍与几何节点
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>原始无障碍节点列表</returns>
    Task<IReadOnlyList<RawAxNodeInput>> GetRawAxNodesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 在派发点击前调用 DOM.getNodeForLocation 核实坐标顶层命中节点未被动态透明层覆盖劫持
    /// </summary>
    /// <param name="x">点击横坐标</param>
    /// <param name="y">点击纵坐标</param>
    /// <param name="expectedBackendNodeId">期望命中的底层 DOM 节点标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>顶层命中节点一致时返回 true</returns>
    Task<bool> VerifyHitTargetAsync(
        double x,
        double y,
        int expectedBackendNodeId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 派发原生鼠标移动, 按下, 释放或滚轮事件
    /// </summary>
    /// <param name="eventType">CDP 鼠标事件名</param>
    /// <param name="x">视口横坐标</param>
    /// <param name="y">视口纵坐标</param>
    /// <param name="button">鼠标按键名</param>
    /// <param name="clickCount">点击次数</param>
    /// <param name="deltaX">滚轮水平偏移</param>
    /// <param name="deltaY">滚轮垂直偏移</param>
    /// <param name="modifiers">修饰键掩码</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>派发完成任务</returns>
    Task DispatchMouseAsync(
        string eventType,
        double x,
        double y,
        string button,
        int clickCount,
        double deltaX,
        double deltaY,
        int modifiers,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 派发原生键盘按下或抬起事件
    /// </summary>
    /// <param name="eventType">keyDown 或 keyUp</param>
    /// <param name="key">逻辑按键名</param>
    /// <param name="code">物理键码</param>
    /// <param name="text">可选字符文本</param>
    /// <param name="keyCode">Windows 虚拟键码</param>
    /// <param name="modifiers">修饰键掩码</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>派发完成任务</returns>
    Task DispatchKeyAsync(
        string eventType,
        string key,
        string code,
        string? text,
        int keyCode,
        int modifiers,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 通过 Input.insertText 注入中文输入法合成文本或单向显式粘贴字符串
    /// </summary>
    /// <param name="text">待插入文本</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>输入完成任务</returns>
    Task InsertTextAsync(string text, CancellationToken cancellationToken = default);

    /// <summary>
    /// 调整远程浏览器视口尺寸
    /// </summary>
    /// <param name="width">新视口宽度</param>
    /// <param name="height">新视口高度</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>调整完成任务</returns>
    Task SetViewportAsync(int width, int height, CancellationToken cancellationToken = default);

    /// <summary>
    /// 通过 Page.captureScreenshot 截取当前视口静态画面
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>JPEG 图像字节数组与 MIME 类型</returns>
    Task<(byte[] ImageBytes, string MimeType)> CaptureScreenshotAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// 经沙箱桥接目录 Unix 域套接字连接 Chromium --remote-debugging-pipe (空字节分隔帧) 的零污染控制器
/// </summary>
internal sealed partial class CdpPipeClient : ICdpSessionController, IDesktopWindow
{
    /// <summary>
    /// 单条 CDP 消息允许缓冲的最大字节上限 (16 MiB, 容纳高分辨率截图帧)
    /// </summary>
    private const int MaxCdpFrameBytes = 16 * 1024 * 1024;

    /// <summary>
    /// 宿主机侧桥接目录内的 cdp.sock 路径
    /// </summary>
    private readonly string _cdpSocketPath;

    /// <summary>
    /// 串行化写入 CDP 管道帧的异步锁
    /// </summary>
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <summary>
    /// 按自增请求 ID 挂起的异步响应等待表
    /// </summary>
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _pending = new();

    /// <summary>
    /// 保护标签页集合与当前活动会话字段的同步锁
    /// </summary>
    private readonly Lock _stateLock = new();

    /// <summary>
    /// 缓存已知页面 Target 标识至标签页元数据的映射
    /// </summary>
    private readonly Dictionary<string, (string Title, string Url, string CdpSessionId)> _tabs = new(StringComparer.Ordinal);

    /// <summary>
    /// 内部读取循环停止取消源
    /// </summary>
    private readonly CancellationTokenSource _shutdown = new();

    /// <summary>
    /// 已连接的 CDP Unix 域套接字
    /// </summary>
    private Socket? _socket;

    /// <summary>
    /// 包装套接字的字节流
    /// </summary>
    private NetworkStream? _stream;

    /// <summary>
    /// 后台逐帧解析循环任务
    /// </summary>
    private Task? _readLoopTask;

    /// <summary>
    /// 完成管道清理后唤醒会话管理器
    /// </summary>
    private readonly TaskCompletionSource _disconnected = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// 控制管道终止时完成, 不受观看者重连影响
    /// </summary>
    public Task Disconnected => _disconnected.Task;

    /// <summary>
    /// 自增 JSON-RPC 命令编号
    /// </summary>
    private int _nextId;

    /// <summary>
    /// 当前激活的页面 TargetId
    /// </summary>
    private string _activeTargetId = string.Empty;

    /// <summary>
    /// 当前激活页面的 flattened CDP sessionId
    /// </summary>
    private string _activeCdpSessionId = string.Empty;

    /// <summary>
    /// 当前标签页是否支持历史后退
    /// </summary>
    private bool _canGoBack;

    /// <summary>
    /// 当前标签页是否支持历史前进
    /// </summary>
    private bool _canGoForward;

    /// <summary>
    /// 当前视口宽度
    /// </summary>
    private int _viewportWidth = 1280;

    /// <summary>
    /// 当前视口高度
    /// </summary>
    private int _viewportHeight = 720;

    /// <summary>
    /// 画面推流二进制帧回调
    /// </summary>
    private Action<byte[]>? _onScreencastFrame;

    /// <summary>
    /// 标签状态变更回调
    /// </summary>
    private Action? _onStateChanged;

    /// <summary>
    /// 由桌面采集画面时保留浏览器原生布局, 管道仅负责受控页面操作
    /// </summary>
    private readonly bool _desktop;

    /// <summary>
    /// 创建绑定指定桥接套接字路径的 CDP 管道控制器
    /// </summary>
    /// <param name="cdpSocketPath">宿主机侧 桥接目录/cdp.sock 绝对路径</param>
    /// <param name="desktop">是否使用外部桌面采集和原生窗口尺寸</param>
    public CdpPipeClient(string cdpSocketPath, bool desktop = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cdpSocketPath);
        _desktop = desktop;
        _cdpSocketPath = Path.GetFullPath(cdpSocketPath);
    }

    /// <summary>
    /// 等待沙箱内微桥接器与浏览器管道就绪, 附加首个页面 Target 并启用 Page/DOM/Accessibility 与实时画面推流
    /// </summary>
    /// <param name="viewportWidth">视口宽度</param>
    /// <param name="viewportHeight">视口高度</param>
    /// <param name="initialUrl">初始网址</param>
    /// <param name="onScreencastFrame">画面帧回调</param>
    /// <param name="onStateChanged">状态更新回调</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>初始化完成任务</returns>
    public async Task InitializeAsync(
        int viewportWidth,
        int viewportHeight,
        string initialUrl,
        Action<byte[]> onScreencastFrame,
        Action onStateChanged,
        CancellationToken cancellationToken = default)
    {
        _viewportWidth = viewportWidth;
        _viewportHeight = viewportHeight;
        _onScreencastFrame = onScreencastFrame;
        _onStateChanged = onStateChanged;

        var socket = await ConnectWithRetryAsync(_cdpSocketPath, cancellationToken).ConfigureAwait(false);
        _socket = socket;
        _stream = new NetworkStream(socket, ownsSocket: true);
        _readLoopTask = RunReadLoopAsync(_stream, _shutdown.Token);

        await SendCommandAsync(
                "Browser.setDownloadBehavior",
                new JsonObject
                {
                    ["behavior"] = "allow",
                    ["downloadPath"] = "/sandbox/downloads",
                    ["eventsEnabled"] = true,
                },
                cdpSessionId: null,
                cancellationToken)
            .ConfigureAwait(false);

        await SendCommandAsync(
                "Target.setDiscoverTargets",
                new JsonObject { ["discover"] = true },
                cdpSessionId: null,
                cancellationToken)
            .ConfigureAwait(false);

        var targetsResult = await SendCommandAsync("Target.getTargets", new JsonObject(), null, cancellationToken)
            .ConfigureAwait(false);
        string? pageTargetId = null;
        if (targetsResult["targetInfos"] is JsonArray infos)
        {
            foreach (var item in infos)
            {
                if (item is JsonObject obj &&
                    string.Equals(obj["type"]?.GetValue<string>(), "page", StringComparison.Ordinal))
                {
                    pageTargetId = obj["targetId"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(pageTargetId))
                    {
                        break;
                    }
                }
            }
        }

        if (string.IsNullOrWhiteSpace(pageTargetId))
        {
            var created = await SendCommandAsync(
                    "Target.createTarget",
                    new JsonObject { ["url"] = string.IsNullOrWhiteSpace(initialUrl) ? "about:blank" : initialUrl },
                    null,
                    cancellationToken)
                .ConfigureAwait(false);
            pageTargetId = created["targetId"]?.GetValue<string>()
                           ?? throw new InvalidOperationException("无法创建初始浏览器页面 Target");
        }

        await AttachAndActivateTargetAsync(pageTargetId, initialUrl, cancellationToken).ConfigureAwait(false);
        if (!_desktop)
        {
            _sampling = AdaptCaptureAsync(_shutdown.Token);
        }
    }

    /// <summary>
    /// 读取当前所有标签页与活动页面历史能力快照
    /// </summary>
    /// <returns>线程安全的标签页状态快照</returns>
    public CdpTabStateSnapshot GetTabState()
    {
        lock (_stateLock)
        {
            var list = new List<BrowserTabDto>(_tabs.Count);
            var activeUrl = "about:blank";
            var activeTitle = "New Tab";

            foreach (var (targetId, meta) in _tabs)
            {
                var isActive = string.Equals(targetId, _activeTargetId, StringComparison.Ordinal);
                if (isActive)
                {
                    activeUrl = meta.Url;
                    activeTitle = meta.Title;
                }

                list.Add(new BrowserTabDto(targetId, meta.Title, meta.Url, isActive));
            }

            if (list.Count == 0)
            {
                list.Add(new BrowserTabDto("tab-1", activeTitle, activeUrl, true));
            }

            return new CdpTabStateSnapshot(
                string.IsNullOrEmpty(_activeTargetId) ? list[0].Id : _activeTargetId,
                activeUrl,
                activeTitle,
                _canGoBack,
                _canGoForward,
                list);
        }
    }

    /// <summary>
    /// 调用 Page.navigate 导航至目标 URL 并刷新历史栈前后退标记
    /// </summary>
    /// <param name="url">目标 URL</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>导航完成任务</returns>
    public async Task NavigateAsync(string url, CancellationToken cancellationToken = default)
    {
        var sessionId = GetActiveCdpSessionId();
        await SendCommandAsync(
                "Page.navigate",
                new JsonObject { ["url"] = url },
                sessionId,
                cancellationToken)
            .ConfigureAwait(false);
        await RefreshNavigationHistoryAsync(sessionId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 查询 Page.getNavigationHistory 并回退至上一历史条目
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>后退完成任务</returns>
    public async Task GoBackAsync(CancellationToken cancellationToken = default)
    {
        var sessionId = GetActiveCdpSessionId();
        var (currentIndex, entries) = await GetHistoryEntriesAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (currentIndex > 0 && currentIndex - 1 < entries.Count)
        {
            var entryId = entries[currentIndex - 1];
            await SendCommandAsync(
                    "Page.navigateToHistoryEntry",
                    new JsonObject { ["entryId"] = entryId },
                    sessionId,
                    cancellationToken)
                .ConfigureAwait(false);
            await RefreshNavigationHistoryAsync(sessionId, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 查询 Page.getNavigationHistory 并前进至下一历史条目
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>前进完成任务</returns>
    public async Task GoForwardAsync(CancellationToken cancellationToken = default)
    {
        var sessionId = GetActiveCdpSessionId();
        var (currentIndex, entries) = await GetHistoryEntriesAsync(sessionId, cancellationToken).ConfigureAwait(false);
        if (currentIndex >= 0 && currentIndex + 1 < entries.Count)
        {
            var entryId = entries[currentIndex + 1];
            await SendCommandAsync(
                    "Page.navigateToHistoryEntry",
                    new JsonObject { ["entryId"] = entryId },
                    sessionId,
                    cancellationToken)
                .ConfigureAwait(false);
            await RefreshNavigationHistoryAsync(sessionId, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 调用 Page.reload 重新加载活动页面
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>刷新完成任务</returns>
    public async Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        var sessionId = GetActiveCdpSessionId();
        await SendCommandAsync("Page.reload", new JsonObject(), sessionId, cancellationToken).ConfigureAwait(false);
        await RefreshNavigationHistoryAsync(sessionId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 通过 Target.createTarget 新建标签页并切换为当前活动视图
    /// </summary>
    /// <param name="initialUrl">初始网址</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>新建完成任务</returns>
    public async Task CreateTabAsync(string initialUrl, CancellationToken cancellationToken = default)
    {
        var safeUrl = string.IsNullOrWhiteSpace(initialUrl) ? "about:blank" : initialUrl;
        var created = await SendCommandAsync(
                "Target.createTarget",
                new JsonObject { ["url"] = safeUrl },
                null,
                cancellationToken)
            .ConfigureAwait(false);
        var targetId = created["targetId"]?.GetValue<string>()
                       ?? throw new InvalidOperationException("Target.createTarget 未返回 targetId");
        await AttachAndActivateTargetAsync(targetId, safeUrl, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 激活并切换实时画面推流到指定标签页
    /// </summary>
    /// <param name="tabId">目标标签页 TargetId</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>切换完成任务</returns>
    public async Task SwitchTabAsync(string tabId, CancellationToken cancellationToken = default)
    {
        lock (_stateLock)
        {
            if (!_tabs.ContainsKey(tabId))
            {
                throw new BrowserApiException(404, "tab_not_found", "未找到指定的浏览器标签页", "Target browser tab was not found");
            }
        }

        await SendCommandAsync("Target.activateTarget", new JsonObject { ["targetId"] = tabId }, null, cancellationToken)
            .ConfigureAwait(false);
        await AttachAndActivateTargetAsync(tabId, null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 关闭指定标签页并在需要时回退激活剩余标签页
    /// </summary>
    /// <param name="tabId">目标标签页标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>关闭完成任务</returns>
    public async Task CloseTabAsync(string tabId, CancellationToken cancellationToken = default)
    {
        int count;
        lock (_stateLock)
        {
            if (!_tabs.ContainsKey(tabId))
            {
                throw new BrowserApiException(404, "tab_not_found", "未找到待关闭的标签页", "Tab to close was not found");
            }

            count = _tabs.Count;
        }

        if (count <= 1)
        {
            await NavigateAsync("about:blank", cancellationToken).ConfigureAwait(false);
            return;
        }

        await SendCommandAsync("Target.closeTarget", new JsonObject { ["targetId"] = tabId }, null, cancellationToken)
            .ConfigureAwait(false);

        string? nextActive = null;
        lock (_stateLock)
        {
            _tabs.Remove(tabId);
            if (string.Equals(_activeTargetId, tabId, StringComparison.Ordinal))
            {
                nextActive = _tabs.Keys.FirstOrDefault();
            }
        }

        if (!string.IsNullOrEmpty(nextActive))
        {
            await SwitchTabAsync(nextActive, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            _onStateChanged?.Invoke();
        }
    }

    /// <summary>
    /// 调用 Accessibility.getFullAXTree 并结合 DOM.getBoxModel 查询元素包围盒
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>原始无障碍与几何节点列表</returns>
    public async Task<IReadOnlyList<RawAxNodeInput>> GetRawAxNodesAsync(CancellationToken cancellationToken = default)
    {
        var sessionId = GetActiveCdpSessionId();
        var axResult = await SendCommandAsync("Accessibility.getFullAXTree", new JsonObject(), sessionId, cancellationToken)
            .ConfigureAwait(false);
        var results = new List<RawAxNodeInput>();
        if (axResult["nodes"] is not JsonArray axNodes)
        {
            return results;
        }

        var geometryBudget = 0;
        foreach (var item in axNodes)
        {
            if (item is not JsonObject nodeObj)
            {
                continue;
            }

            var nodeId = nodeObj["nodeId"]?.GetValue<string>() ?? string.Empty;
            var ignored = nodeObj["ignored"]?.GetValue<bool>() == true;
            var role = nodeObj["role"]?["value"]?.GetValue<string>() ?? string.Empty;
            var name = nodeObj["name"]?["value"]?.GetValue<string>() ?? string.Empty;
            var val = nodeObj["value"]?["value"]?.ToString();
            var backendId = nodeObj["backendDOMNodeId"]?.GetValue<int>() ?? 0;

            var hidden = false;
            if (nodeObj["properties"] is JsonArray props)
            {
                foreach (var prop in props)
                {
                    if (prop is JsonObject propObj &&
                        string.Equals(propObj["name"]?.GetValue<string>(), "hidden", StringComparison.OrdinalIgnoreCase) &&
                        propObj["value"]?["value"]?.GetValue<bool>() == true)
                    {
                        hidden = true;
                        break;
                    }
                }
            }

            if (ignored || hidden || backendId <= 0 || geometryBudget >= 160)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(name) &&
                role is "generic" or "none" or "InlineTextBox" or "RootWebArea" or "WebArea")
            {
                continue;
            }

            geometryBudget++;
            var (hasBox, x, y, w, h) = await TryGetBackendNodeBoundsAsync(sessionId, backendId, cancellationToken)
                .ConfigureAwait(false);
            if (!hasBox)
            {
                results.Add(new RawAxNodeInput(nodeId, role, name, val, 0, 0, 0, 0, hidden, ignored, false, backendId));
                continue;
            }

            results.Add(new RawAxNodeInput(nodeId, role, name, val, x, y, w, h, hidden, ignored, false, backendId));
        }

        return results;
    }

    /// <summary>
    /// 调用 DOM.getNodeForLocation 校验点击中心点顶层 DOM 节点是否仍为预期目标或其文本子节点
    /// </summary>
    /// <param name="x">点击横坐标</param>
    /// <param name="y">点击纵坐标</param>
    /// <param name="expectedBackendNodeId">观察快照记录的 BackendNodeId</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>命中一致时返回 true</returns>
    public async Task<bool> VerifyHitTargetAsync(
        double x,
        double y,
        int expectedBackendNodeId,
        CancellationToken cancellationToken = default)
    {
        if (expectedBackendNodeId <= 0)
        {
            return false;
        }

        var sessionId = GetActiveCdpSessionId();
        var hit = await SendCommandAsync(
                "DOM.getNodeForLocation",
                new JsonObject
                {
                    ["x"] = (int)Math.Round(x),
                    ["y"] = (int)Math.Round(y),
                    ["includeUserAgentShadowDOM"] = false,
                    ["ignorePointerEventsNone"] = true,
                },
                sessionId,
                cancellationToken)
            .ConfigureAwait(false);

        var hitBackendId = hit["backendNodeId"]?.GetValue<int>() ?? 0;
        if (hitBackendId <= 0)
        {
            return false;
        }

        if (hitBackendId == expectedBackendNodeId)
        {
            return true;
        }

        // 若命中的是按钮内部的子文本或图标节点, 通过 DOM.describeNode 向上追溯核实祖先是否包含期望节点
        try
        {
            var desc = await SendCommandAsync(
                    "DOM.describeNode",
                    new JsonObject { ["backendNodeId"] = expectedBackendNodeId, ["depth"] = 3 },
                    sessionId,
                    cancellationToken)
                .ConfigureAwait(false);
            return ContainsBackendNodeInSubtree(desc["node"] as JsonObject, hitBackendId);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// 通过 Input.dispatchMouseEvent 派发鼠标事件, 保持拖动期间按键掩码并在释放时清零
    /// </summary>
    /// <param name="eventType">事件名</param>
    /// <param name="x">横坐标</param>
    /// <param name="y">纵坐标</param>
    /// <param name="button">鼠标键名</param>
    /// <param name="clickCount">点击计数</param>
    /// <param name="deltaX">水平滚轮增量</param>
    /// <param name="deltaY">垂直滚轮增量</param>
    /// <param name="modifiers">修饰键掩码</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>派发完成任务</returns>
    public async Task DispatchMouseAsync(
        string eventType,
        double x,
        double y,
        string button,
        int clickCount,
        double deltaX,
        double deltaY,
        int modifiers,
        CancellationToken cancellationToken = default)
    {
        var sessionId = GetActiveCdpSessionId();
        var payload = new JsonObject
        {
            ["type"] = eventType,
            ["x"] = x,
            ["y"] = y,
            ["button"] = string.IsNullOrWhiteSpace(button) ? "none" : button,
            ["buttons"] = eventType is "mousePressed" or "mouseMoved"
                ? button switch { "left" => 1, "right" => 2, "middle" => 4, _ => 0 }
                : 0,
            ["clickCount"] = clickCount,
            ["modifiers"] = modifiers,
        };
        if (string.Equals(eventType, "mouseWheel", StringComparison.Ordinal))
        {
            payload["deltaX"] = deltaX;
            payload["deltaY"] = deltaY;
        }

        await SendCommandAsync("Input.dispatchMouseEvent", payload, sessionId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 通过 Input.dispatchKeyEvent 派发原生键盘事件
    /// </summary>
    /// <param name="eventType">keyDown 或 keyUp</param>
    /// <param name="key">按键名</param>
    /// <param name="code">物理键码</param>
    /// <param name="text">可选输入字符</param>
    /// <param name="keyCode">虚拟键码</param>
    /// <param name="modifiers">修饰键掩码</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>派发完成任务</returns>
    public async Task DispatchKeyAsync(
        string eventType,
        string key,
        string code,
        string? text,
        int keyCode,
        int modifiers,
        CancellationToken cancellationToken = default)
    {
        var sessionId = GetActiveCdpSessionId();
        var payload = new JsonObject
        {
            ["type"] = eventType,
            ["key"] = key,
            ["code"] = code,
            ["windowsVirtualKeyCode"] = keyCode,
            ["nativeVirtualKeyCode"] = keyCode,
            ["modifiers"] = modifiers,
        };
        if (!string.IsNullOrEmpty(text) && string.Equals(eventType, "keyDown", StringComparison.Ordinal))
        {
            payload["text"] = text;
        }

        await SendCommandAsync("Input.dispatchKeyEvent", payload, sessionId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 通过 Input.insertText 插入中文输入法组合文本或单向显式粘贴内容
    /// </summary>
    /// <param name="text">插入文本</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>插入完成任务</returns>
    public async Task InsertTextAsync(string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var sessionId = GetActiveCdpSessionId();
        await SendCommandAsync("Input.insertText", new JsonObject { ["text"] = text }, sessionId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// 同尺寸重连复用现有画面流, 仅在尺寸变化时停止旧流并按新分辨率启动
    /// </summary>
    /// <param name="width">视口宽度</param>
    /// <param name="height">视口高度</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>设置完成任务</returns>
    public async Task SetViewportAsync(int width, int height, CancellationToken cancellationToken = default)
    {
        await _captureGate.WaitAsync(cancellationToken);
        try
        {
            var sessionId = GetActiveCdpSessionId();
            if (_viewportWidth == width && _viewportHeight == height)
            {
                return;
            }

            await SendCommandAsync(
                    "Emulation.setDeviceMetricsOverride",
                    new JsonObject
                    {
                        ["width"] = width,
                        ["height"] = height,
                        ["deviceScaleFactor"] = 1,
                        ["mobile"] = false,
                    },
                    sessionId,
                    cancellationToken)
                .ConfigureAwait(false);
            await SendCommandAsync("Page.stopScreencast", new JsonObject(), sessionId, cancellationToken).ConfigureAwait(false);
            _viewportWidth = width;
            _viewportHeight = height;
            await StartScreencastOnSessionAsync(sessionId, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _captureGate.Release();
        }
    }

    /// <summary>
    /// 调用 Page.captureScreenshot 截取当前视口 JPEG 图像
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>JPEG 原始字节与 image/jpeg 类型</returns>
    public async Task<(byte[] ImageBytes, string MimeType)> CaptureScreenshotAsync(CancellationToken cancellationToken = default)
    {
        var sessionId = GetActiveCdpSessionId();
        var res = await SendCommandAsync(
                "Page.captureScreenshot",
                new JsonObject
                {
                    ["format"] = "jpeg",
                    ["quality"] = 78,
                },
                sessionId,
                cancellationToken)
            .ConfigureAwait(false);
        var b64 = res["data"]?.GetValue<string>() ?? string.Empty;
        return (string.IsNullOrEmpty(b64) ? [] : Convert.FromBase64String(b64), "image/jpeg");
    }

    /// <summary>
    /// 附加至指定页面 Target, 启用事件并在切换画面前停止上一个标签页的推流
    /// </summary>
    /// <param name="targetId">页面 TargetId</param>
    /// <param name="optionalNavigateUrl">可选导航地址</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>附加完成任务</returns>
    private async Task AttachAndActivateTargetAsync(
        string targetId,
        string? optionalNavigateUrl,
        CancellationToken cancellationToken)
    {
        await _captureGate.WaitAsync(cancellationToken);
        try
        {
            string cdpSessionId;
            string? previousSession;
            var alreadyAttached = false;
            lock (_stateLock)
            {
                previousSession = _activeCdpSessionId;
                if (_tabs.TryGetValue(targetId, out var existing) && !string.IsNullOrEmpty(existing.CdpSessionId))
                {
                    cdpSessionId = existing.CdpSessionId;
                    alreadyAttached = true;
                }
                else
                {
                    cdpSessionId = string.Empty;
                }
            }

            if (!alreadyAttached)
            {
                var attached = await SendCommandAsync(
                        "Target.attachToTarget",
                        new JsonObject
                        {
                            ["targetId"] = targetId,
                            ["flatten"] = true,
                        },
                        null,
                        cancellationToken)
                    .ConfigureAwait(false);
                cdpSessionId = attached["sessionId"]?.GetValue<string>()
                               ?? throw new InvalidOperationException("Target.attachToTarget 未返回 sessionId");

                await SendCommandAsync("Page.enable", new JsonObject(), cdpSessionId, cancellationToken).ConfigureAwait(false);
                await SendCommandAsync("DOM.enable", new JsonObject(), cdpSessionId, cancellationToken).ConfigureAwait(false);
                await SendCommandAsync("Accessibility.enable", new JsonObject(), cdpSessionId, cancellationToken).ConfigureAwait(false);
            }

            // 新建和切换标签页都要结束原有画面流, 避免再次激活时重复启动。
            if (!_desktop && !string.IsNullOrEmpty(previousSession))
            {
                try
                {
                    await SendCommandAsync("Page.stopScreencast", new JsonObject(), previousSession, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (InvalidOperationException) when (previousSession != cdpSessionId)
                {
                    // 关闭活动标签页时旧目标可能已由浏览器销毁。
                }
            }

            lock (_stateLock)
            {
                _activeTargetId = targetId;
                _activeCdpSessionId = cdpSessionId;
                if (!_tabs.ContainsKey(targetId))
                {
                    _tabs[targetId] = ("New Tab", optionalNavigateUrl ?? "about:blank", cdpSessionId);
                }
            }

            if (!_desktop)
            {
                await SendCommandAsync(
                        "Emulation.setDeviceMetricsOverride",
                        new JsonObject
                        {
                            ["width"] = _viewportWidth,
                            ["height"] = _viewportHeight,
                            ["deviceScaleFactor"] = 1,
                            ["mobile"] = false,
                        },
                        cdpSessionId,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            if (!string.IsNullOrWhiteSpace(optionalNavigateUrl) &&
                !string.Equals(optionalNavigateUrl, "about:blank", StringComparison.OrdinalIgnoreCase))
            {
                await SendCommandAsync(
                        "Page.navigate",
                        new JsonObject { ["url"] = optionalNavigateUrl },
                        cdpSessionId,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            await RefreshNavigationHistoryAsync(cdpSessionId, cancellationToken).ConfigureAwait(false);
            if (!_desktop)
            {
                await StartScreencastOnSessionAsync(cdpSessionId, cancellationToken).ConfigureAwait(false);
            }
            _onStateChanged?.Invoke();
        }
        finally
        {
            _captureGate.Release();
        }
    }

    /// <summary>
    /// 在指定页面 CDP 会话上开启 JPEG 实时画面推流
    /// </summary>
    /// <param name="cdpSessionId">页面 CDP 会话标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>启动完成任务</returns>
    private Task StartScreencastOnSessionAsync(string cdpSessionId, CancellationToken cancellationToken)
    {
        var settings = _capture.Settings(_viewportWidth, _viewportHeight);
        return SendCommandAsync(
            "Page.startScreencast",
            new JsonObject
            {
                ["format"] = "jpeg",
                ["quality"] = settings.Quality,
                ["maxWidth"] = settings.Width,
                ["maxHeight"] = settings.Height,
                ["everyNthFrame"] = 1,
            },
            cdpSessionId,
            cancellationToken);
    }

    /// <summary>
    /// 查询当前活动页面的导航历史栈并更新 URL, 标题及前后退可用状态
    /// </summary>
    /// <param name="cdpSessionId">页面 CDP 会话标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>刷新完成任务</returns>
    private async Task RefreshNavigationHistoryAsync(string cdpSessionId, CancellationToken cancellationToken)
    {
        try
        {
            var hist = await SendCommandAsync("Page.getNavigationHistory", new JsonObject(), cdpSessionId, cancellationToken)
                .ConfigureAwait(false);
            var idx = hist["currentIndex"]?.GetValue<int>() ?? 0;
            var entries = hist["entries"] as JsonArray;
            var count = entries?.Count ?? 0;

            string? currentUrl = null;
            string? currentTitle = null;
            if (entries is not null && idx >= 0 && idx < count && entries[idx] is JsonObject cur)
            {
                currentUrl = cur["url"]?.GetValue<string>();
                currentTitle = cur["title"]?.GetValue<string>();
            }

            lock (_stateLock)
            {
                if (_activeCdpSessionId != cdpSessionId)
                {
                    return;
                }
                _canGoBack = idx > 0;
                _canGoForward = idx >= 0 && idx + 1 < count;
                if (!string.IsNullOrEmpty(_activeTargetId) && _tabs.TryGetValue(_activeTargetId, out var prev))
                {
                    _tabs[_activeTargetId] = (
                        string.IsNullOrWhiteSpace(currentTitle) ? prev.Title : currentTitle,
                        string.IsNullOrWhiteSpace(currentUrl) ? prev.Url : currentUrl,
                        prev.CdpSessionId);
                }
            }

            _onStateChanged?.Invoke();
        }
        catch (Exception)
        {
            // 页面尚在早期初始化阶段时忽略
        }
    }

    /// <summary>
    /// 获取导航历史当前下标与全部 entryId 列表
    /// </summary>
    /// <param name="cdpSessionId">页面 CDP 会话标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>当前索引与历史条目 ID 列表</returns>
    private async Task<(int CurrentIndex, List<int> EntryIds)> GetHistoryEntriesAsync(
        string cdpSessionId,
        CancellationToken cancellationToken)
    {
        var hist = await SendCommandAsync("Page.getNavigationHistory", new JsonObject(), cdpSessionId, cancellationToken)
            .ConfigureAwait(false);
        var idx = hist["currentIndex"]?.GetValue<int>() ?? 0;
        var ids = new List<int>();
        if (hist["entries"] is JsonArray arr)
        {
            foreach (var item in arr)
            {
                if (item is JsonObject obj && obj["id"]?.GetValue<int>() is { } id)
                {
                    ids.Add(id);
                }
            }
        }

        return (idx, ids);
    }

    /// <summary>
    /// 调用 DOM.getBoxModel 计算指定 BackendNodeId 的视口轴对齐包围盒
    /// </summary>
    /// <param name="cdpSessionId">页面 CDP 会话标识</param>
    /// <param name="backendNodeId">底层 DOM 节点标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>包围盒坐标与尺寸元组</returns>
    private async Task<(bool HasBox, double X, double Y, double Width, double Height)> TryGetBackendNodeBoundsAsync(
        string cdpSessionId,
        int backendNodeId,
        CancellationToken cancellationToken)
    {
        try
        {
            var box = await SendCommandAsync(
                    "DOM.getBoxModel",
                    new JsonObject { ["backendNodeId"] = backendNodeId },
                    cdpSessionId,
                    cancellationToken)
                .ConfigureAwait(false);
            var quad = (box["model"]?["border"] as JsonArray) ?? (box["model"]?["content"] as JsonArray);
            if (quad is null || quad.Count < 8)
            {
                return (false, 0, 0, 0, 0);
            }

            var xs = new[]
            {
                quad[0]!.GetValue<double>(),
                quad[2]!.GetValue<double>(),
                quad[4]!.GetValue<double>(),
                quad[6]!.GetValue<double>(),
            };
            var ys = new[]
            {
                quad[1]!.GetValue<double>(),
                quad[3]!.GetValue<double>(),
                quad[5]!.GetValue<double>(),
                quad[7]!.GetValue<double>(),
            };
            var minX = xs.Min();
            var maxX = xs.Max();
            var minY = ys.Min();
            var maxY = ys.Max();
            return (true, minX, minY, Math.Max(0, maxX - minX), Math.Max(0, maxY - minY));
        }
        catch (Exception)
        {
            return (false, 0, 0, 0, 0);
        }
    }

    /// <summary>
    /// 递归检查 DOM.describeNode 子树内是否包含命中的子级 BackendNodeId
    /// </summary>
    /// <param name="node">当前检查的 DOM 节点描述</param>
    /// <param name="targetBackendId">待查找的命中 BackendNodeId</param>
    /// <returns>子树中包含目标节点时返回 true</returns>
    private static bool ContainsBackendNodeInSubtree(JsonObject? node, int targetBackendId)
    {
        if (node is null)
        {
            return false;
        }

        if ((node["backendNodeId"]?.GetValue<int>() ?? 0) == targetBackendId)
        {
            return true;
        }

        if (node["children"] is JsonArray children)
        {
            foreach (var child in children)
            {
                if (ContainsBackendNodeInSubtree(child as JsonObject, targetBackendId))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 获取当前活动标签页的 CDP 会话标识
    /// </summary>
    /// <returns>非空 CDP sessionId</returns>
    private string GetActiveCdpSessionId()
    {
        lock (_stateLock)
        {
            if (string.IsNullOrEmpty(_activeCdpSessionId))
            {
                throw new InvalidOperationException("当前无已附加的活动浏览器页面会话");
            }

            return _activeCdpSessionId;
        }
    }

    /// <summary>
    /// 向 --remote-debugging-pipe 发送一条以 \0 结尾的 UTF-8 JSON-RPC 命令并等待响应
    /// </summary>
    /// <param name="method">CDP 方法全名</param>
    /// <param name="parameters">方法参数对象</param>
    /// <param name="cdpSessionId">可选 flattened 页面会话标识</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>CDP 返回的 result JSON 对象</returns>
    private async Task<JsonObject> SendCommandAsync(
        string method,
        JsonObject parameters,
        string? cdpSessionId,
        CancellationToken cancellationToken)
    {
        var stream = _stream ?? throw new ObjectDisposedException(nameof(CdpPipeClient));
        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;

        var envelope = new JsonObject
        {
            ["id"] = id,
            ["method"] = method,
            ["params"] = parameters,
        };
        if (!string.IsNullOrEmpty(cdpSessionId))
        {
            envelope["sessionId"] = cdpSessionId;
        }

        var jsonText = envelope.ToJsonString();
        var byteCount = Encoding.UTF8.GetByteCount(jsonText) + 1;
        var rented = ArrayPool<byte>.Shared.Rent(byteCount);
        try
        {
            var written = Encoding.UTF8.GetBytes(jsonText, rented);
            rented[written] = 0;

            await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await stream.WriteAsync(rented.AsMemory(0, written + 1), cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }
        }
        catch
        {
            _pending.TryRemove(id, out _);
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        // 容器里的 CDP 套接字会先于 Chrome 就绪, 首个命令需等待浏览器冷启动。
        timeout.CancelAfter(TimeSpan.FromSeconds(_desktop && method == "Browser.setDownloadBehavior" ? 40 : 15));
        await using var reg = timeout.Token.Register(() =>
        {
            if (_pending.TryRemove(id, out var pendingTcs))
            {
                pendingTcs.TrySetCanceled(timeout.Token);
            }
        });

        return await tcs.Task.ConfigureAwait(false);
    }

    /// <summary>
    /// 持续从 CDP 管道流读取 \0 分隔的 JSON 帧, 分发 RPC 响应并处理实时推流与目标状态事件
    /// </summary>
    /// <param name="stream">CDP 字节流</param>
    /// <param name="cancellationToken">停止信号</param>
    /// <returns>读取循环任务</returns>
    private async Task RunReadLoopAsync(Stream stream, CancellationToken cancellationToken)
    {
        var readBuf = ArrayPool<byte>.Shared.Rent(65536);
        using var frameAccumulator = new MemoryStream(65536);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var read = await stream.ReadAsync(readBuf.AsMemory(0, 65536), cancellationToken).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                var segStart = 0;
                for (var i = 0; i < read; i++)
                {
                    if (readBuf[i] != 0)
                    {
                        continue;
                    }

                    var chunkLen = i - segStart;
                    if (chunkLen > 0)
                    {
                        frameAccumulator.Write(readBuf, segStart, chunkLen);
                    }

                    if (frameAccumulator.Length > MaxCdpFrameBytes)
                    {
                        throw new InvalidDataException("CDP 单帧载荷超出 16 MiB 安全上限");
                    }

                    if (frameAccumulator.Length > 0)
                    {
                        DispatchIncomingFrame(frameAccumulator.GetBuffer().AsSpan(0, (int)frameAccumulator.Length));
                        frameAccumulator.SetLength(0);
                    }

                    segStart = i + 1;
                }

                if (segStart < read)
                {
                    frameAccumulator.Write(readBuf, segStart, read - segStart);
                    if (frameAccumulator.Length > MaxCdpFrameBytes)
                    {
                        throw new InvalidDataException("CDP 累积帧超出 16 MiB 安全上限");
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // 管道关闭时结束循环并唤醒全部挂起请求
        }
        finally
        {
            _disconnected.TrySetResult();
            ArrayPool<byte>.Shared.Return(readBuf);
            foreach (var kv in _pending)
            {
                if (_pending.TryRemove(kv.Key, out var tcs))
                {
                    tcs.TrySetException(new IOException("CDP 调试管道已断开"));
                }
            }
        }
    }

    /// <summary>
    /// 解析单条完整的 CDP UTF-8 JSON 帧并投递响应或异步事件
    /// </summary>
    /// <param name="utf8Frame">不含末尾 \0 的临时 UTF-8 片段, 仅在本次解析内有效</param>
    private void DispatchIncomingFrame(ReadOnlySpan<byte> utf8Frame)
    {
        JsonObject? msg;
        try
        {
            msg = JsonNode.Parse(utf8Frame) as JsonObject;
        }
        catch (JsonException)
        {
            return;
        }

        if (msg is null)
        {
            return;
        }

        if (msg["id"]?.GetValue<int>() is { } id)
        {
            if (_pending.TryRemove(id, out var tcs))
            {
                if (msg["error"] is JsonObject errObj)
                {
                    var errText = errObj["message"]?.GetValue<string>() ?? "CDP error";
                    tcs.TrySetException(new InvalidOperationException(errText));
                }
                else
                {
                    tcs.TrySetResult((msg["result"] as JsonObject) ?? new JsonObject());
                }
            }

            return;
        }

        var method = msg["method"]?.GetValue<string>();
        var evtParams = msg["params"] as JsonObject;
        var evtSessionId = msg["sessionId"]?.GetValue<string>();
        if (string.IsNullOrEmpty(method) || evtParams is null)
        {
            return;
        }

        if (_verification is { } verification && evtSessionId == verification.Session)
        {
            verification.Observe(method, evtParams);
        }

        if (string.Equals(method, "Page.screencastFrame", StringComparison.Ordinal))
        {
            var ackId = evtParams["sessionId"]?.GetValue<int>();
            // 直接解码 UTF-8 数据, 避免每帧分配大段 UTF-16 字符串。损坏的图像也要确认。
            if (evtParams["data"] is JsonValue value && value.TryGetValue<JsonElement>(out var data) &&
                data.ValueKind == JsonValueKind.String && data.TryGetBytesFromBase64(out var image) && image.Length > 0)
            {
                Interlocked.Increment(ref _frameCount);
                _onScreencastFrame?.Invoke(image);
            }

            if (ackId is { } frameSessionId && !string.IsNullOrEmpty(evtSessionId))
            {
                _ = SendCommandAsync(
                    "Page.screencastFrameAck",
                    new JsonObject { ["sessionId"] = frameSessionId },
                    evtSessionId,
                    _shutdown.Token);
            }
        }
        else if (string.Equals(method, "Target.targetInfoChanged", StringComparison.Ordinal))
        {
            if (evtParams["targetInfo"] is JsonObject info &&
                string.Equals(info["type"]?.GetValue<string>(), "page", StringComparison.Ordinal))
            {
                var targetId = info["targetId"]?.GetValue<string>() ?? string.Empty;
                var title = info["title"]?.GetValue<string>() ?? "New Tab";
                var url = info["url"]?.GetValue<string>() ?? "about:blank";
                var updated = false;
                lock (_stateLock)
                {
                    if (_tabs.TryGetValue(targetId, out var existing))
                    {
                        _tabs[targetId] = (
                            string.IsNullOrWhiteSpace(title) ? existing.Title : title,
                            string.IsNullOrWhiteSpace(url) ? existing.Url : url,
                            existing.CdpSessionId);
                        updated = true;
                    }
                }

                if (updated)
                {
                    _onStateChanged?.Invoke();
                }
            }
        }
        else if (string.Equals(method, "Page.frameNavigated", StringComparison.Ordinal))
        {
            if (!string.IsNullOrEmpty(evtSessionId))
            {
                _ = RefreshNavigationHistoryAsync(evtSessionId, _shutdown.Token);
            }
        }
    }

    /// <summary>
    /// 短退避轮询等待沙箱内 cdp.sock 出现并建立 Unix 域连接
    /// </summary>
    /// <param name="socketPath">cdp.sock 绝对路径</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>已连接的 Unix 域套接字</returns>
    private async Task<Socket> ConnectWithRetryAsync(string socketPath, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(_desktop ? 24 : 12));

        while (true)
        {
            deadline.Token.ThrowIfCancellationRequested();
            if (File.Exists(socketPath))
            {
                var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                try
                {
                    await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), deadline.Token)
                        .ConfigureAwait(false);
                    return socket;
                }
                catch (SocketException)
                {
                    socket.Dispose();
                }
            }

            await Task.Delay(60, deadline.Token).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 关闭 CDP 套接字流并回收挂起任务
    /// </summary>
    /// <returns>异步释放完成任务</returns>
    public async ValueTask DisposeAsync()
    {
        await _shutdown.CancelAsync().ConfigureAwait(false);
        if (_stream is not null)
        {
            await _stream.DisposeAsync().ConfigureAwait(false);
            _stream = null;
        }

        _socket?.Dispose();
        _socket = null;

        if (_readLoopTask is not null)
        {
            try
            {
                await _readLoopTask.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 停机清理阶段忽略读取退出异常
            }
        }

        await _sampling;
        _captureGate.Dispose();
        _writeLock.Dispose();
        _shutdown.Dispose();
    }
}

/// <summary>
/// 用于脱离宿主机浏览器环境时的确定性内存 CDP 模拟控制器, 完整支持多标签历史, 无障碍树注入, 点击劫持命中模拟与实时帧回放
/// </summary>
internal sealed class SimulatedCdpSessionController : ICdpSessionController
{
    /// <summary>
    /// 模拟当前浏览器控制管道的结束
    /// </summary>
    private TaskCompletionSource _disconnected = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// 提供当前模拟会话独立的关闭信号
    /// </summary>
    public Task Disconnected => _disconnected.Task;

    /// <summary>
    /// 最小有效 1x1 JPEG 占位帧字节数组, 供同屏画布与截图端点验证二进制传输
    /// </summary>
    private static readonly byte[] MinimalJpegFrame =
    [
        0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01,
        0x01, 0x01, 0x00, 0x48, 0x00, 0x48, 0x00, 0x00, 0xFF, 0xD9,
    ];

    /// <summary>
    /// 保护内存标签页栈与模拟 DOM 状态的同步锁
    /// </summary>
    private readonly Lock _gate = new();

    /// <summary>
    /// 按标签页 ID 存放的历史网址栈与当前下标
    /// </summary>
    private readonly Dictionary<string, (List<(string Url, string Title)> History, int Index)> _tabHistories =
        new(StringComparer.Ordinal);

    /// <summary>
    /// 记录派发过的所有输入文本 (用于单元测试断言 IME 与单向粘贴行为)
    /// </summary>
    private readonly List<string> _insertedTexts = [];

    /// <summary>
    /// 当前激活标签页 ID
    /// </summary>
    private string _activeTabId = "tab-1";

    /// <summary>
    /// 自增标签页序号
    /// </summary>
    private int _nextTabSeq = 1;

    /// <summary>
    /// 当前模拟页面返回的原始无障碍节点列表
    /// </summary>
    private IReadOnlyList<RawAxNodeInput> _simulatedAxNodes =
    [
        new RawAxNodeInput("ax-1", "heading", "MistyBerry Isolated Workspace", null, 24, 24, 420, 36, false, false, false, 101),
        new RawAxNodeInput("ax-2", "textbox", "Search query", "", 24, 80, 360, 34, false, false, false, 102),
        new RawAxNodeInput("ax-3", "button", "Search", null, 396, 80, 96, 34, false, false, false, 103),
    ];

    /// <summary>
    /// 可选覆盖顶层命中检测结果的委托, 用于单元测试精确模拟动态透明遮罩点击劫持
    /// </summary>
    public Func<double, double, int, bool>? HitTargetOverride { get; set; }

    /// <summary>
    /// 获取已记录的插入文本副本列表
    /// </summary>
    public IReadOnlyList<string> InsertedTexts
    {
        get
        {
            lock (_gate)
            {
                return _insertedTexts.ToArray();
            }
        }
    }

    /// <summary>
    /// 画面帧回调
    /// </summary>
    private Action<byte[]>? _onScreencastFrame;

    /// <summary>
    /// 状态变更回调
    /// </summary>
    private Action? _onStateChanged;

    /// <summary>
    /// 覆盖模拟当前页面的原始无障碍树节点集合
    /// </summary>
    /// <param name="nodes">待返回的原始无障碍节点列表</param>
    public void SetSimulatedAxNodes(IReadOnlyList<RawAxNodeInput> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        lock (_gate)
        {
            _simulatedAxNodes = nodes.ToArray();
        }
    }

    /// <summary>
    /// 初始化首个模拟标签页并立即推送首帧 JPEG 画面
    /// </summary>
    /// <param name="viewportWidth">视口宽度</param>
    /// <param name="viewportHeight">视口高度</param>
    /// <param name="initialUrl">初始网址</param>
    /// <param name="onScreencastFrame">画面帧回调</param>
    /// <param name="onStateChanged">状态更新回调</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task InitializeAsync(
        int viewportWidth,
        int viewportHeight,
        string initialUrl,
        Action<byte[]> onScreencastFrame,
        Action onStateChanged,
        CancellationToken cancellationToken = default)
    {
        _disconnected = new(TaskCreationOptions.RunContinuationsAsynchronously);
        cancellationToken.ThrowIfCancellationRequested();
        _onScreencastFrame = onScreencastFrame;
        _onStateChanged = onStateChanged;

        var startUrl = string.IsNullOrWhiteSpace(initialUrl) ? "about:blank" : initialUrl;
        lock (_gate)
        {
            _tabHistories["tab-1"] = ([(startUrl, DeriveTitle(startUrl))], 0);
            _activeTabId = "tab-1";
        }

        _onScreencastFrame?.Invoke(MinimalJpegFrame);
        _onStateChanged?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 读取当前模拟标签页与历史状态
    /// </summary>
    /// <returns>标签页快照</returns>
    public CdpTabStateSnapshot GetTabState()
    {
        lock (_gate)
        {
            var tabs = new List<BrowserTabDto>(_tabHistories.Count);
            var activeUrl = "about:blank";
            var activeTitle = "New Tab";
            var canBack = false;
            var canFwd = false;

            foreach (var (id, entry) in _tabHistories)
            {
                var cur = entry.History[entry.Index];
                var isActive = string.Equals(id, _activeTabId, StringComparison.Ordinal);
                if (isActive)
                {
                    activeUrl = cur.Url;
                    activeTitle = cur.Title;
                    canBack = entry.Index > 0;
                    canFwd = entry.Index + 1 < entry.History.Count;
                }

                tabs.Add(new BrowserTabDto(id, cur.Title, cur.Url, isActive));
            }

            return new CdpTabStateSnapshot(_activeTabId, activeUrl, activeTitle, canBack, canFwd, tabs);
        }
    }

    /// <summary>
    /// 在当前活动模拟标签页追加新历史记录并推送画面帧
    /// </summary>
    /// <param name="url">目标网址</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task NavigateAsync(string url, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var (hist, idx) = _tabHistories[_activeTabId];
            if (idx + 1 < hist.Count)
            {
                hist.RemoveRange(idx + 1, hist.Count - idx - 1);
            }

            hist.Add((url, DeriveTitle(url)));
            _tabHistories[_activeTabId] = (hist, hist.Count - 1);
        }

        _onScreencastFrame?.Invoke(MinimalJpegFrame);
        _onStateChanged?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 模拟标签页历史后退
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task GoBackAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var (hist, idx) = _tabHistories[_activeTabId];
            if (idx > 0)
            {
                _tabHistories[_activeTabId] = (hist, idx - 1);
            }
        }

        _onScreencastFrame?.Invoke(MinimalJpegFrame);
        _onStateChanged?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 模拟标签页历史前进
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task GoForwardAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var (hist, idx) = _tabHistories[_activeTabId];
            if (idx + 1 < hist.Count)
            {
                _tabHistories[_activeTabId] = (hist, idx + 1);
            }
        }

        _onScreencastFrame?.Invoke(MinimalJpegFrame);
        _onStateChanged?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 模拟刷新当前标签页
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task ReloadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _onScreencastFrame?.Invoke(MinimalJpegFrame);
        _onStateChanged?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 新建模拟标签页并激活
    /// </summary>
    /// <param name="initialUrl">初始网址</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task CreateTabAsync(string initialUrl, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var url = string.IsNullOrWhiteSpace(initialUrl) ? "about:blank" : initialUrl;
        lock (_gate)
        {
            _nextTabSeq++;
            var id = "tab-" + _nextTabSeq.ToString(CultureInfo.InvariantCulture);
            _tabHistories[id] = ([(url, DeriveTitle(url))], 0);
            _activeTabId = id;
        }

        _onScreencastFrame?.Invoke(MinimalJpegFrame);
        _onStateChanged?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 切换激活模拟标签页
    /// </summary>
    /// <param name="tabId">目标标签页 ID</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task SwitchTabAsync(string tabId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_tabHistories.ContainsKey(tabId))
            {
                throw new BrowserApiException(404, "tab_not_found", "未找到指定标签页", "Target browser tab was not found");
            }

            _activeTabId = tabId;
        }

        _onScreencastFrame?.Invoke(MinimalJpegFrame);
        _onStateChanged?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 关闭指定模拟标签页
    /// </summary>
    /// <param name="tabId">待关闭标签页 ID</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task CloseTabAsync(string tabId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_tabHistories.ContainsKey(tabId))
            {
                throw new BrowserApiException(404, "tab_not_found", "未找到指定标签页", "Target browser tab was not found");
            }

            if (_tabHistories.Count <= 1)
            {
                _tabHistories[tabId] = ([("about:blank", "New Tab")], 0);
            }
            else
            {
                _tabHistories.Remove(tabId);
                if (string.Equals(_activeTabId, tabId, StringComparison.Ordinal))
                {
                    _activeTabId = _tabHistories.Keys.First();
                }
            }
        }

        _onScreencastFrame?.Invoke(MinimalJpegFrame);
        _onStateChanged?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 返回当前模拟页面的原始无障碍节点集合
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>原始无障碍节点列表</returns>
    public Task<IReadOnlyList<RawAxNodeInput>> GetRawAxNodesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(_simulatedAxNodes);
        }
    }

    /// <summary>
    /// 核实点击坐标是否仍落在期望的模拟节点矩形上且未被 HitTargetOverride 遮挡
    /// </summary>
    /// <param name="x">横坐标</param>
    /// <param name="y">纵坐标</param>
    /// <param name="expectedBackendNodeId">期望 BackendNodeId</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>命中一致返回 true</returns>
    public Task<bool> VerifyHitTargetAsync(
        double x,
        double y,
        int expectedBackendNodeId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (HitTargetOverride is { } custom)
        {
            return Task.FromResult(custom(x, y, expectedBackendNodeId));
        }

        lock (_gate)
        {
            var match = _simulatedAxNodes.FirstOrDefault(n => n.BackendNodeId == expectedBackendNodeId);
            if (match is null || match.Hidden || match.Ignored || match.Width <= 0 || match.Height <= 0)
            {
                return Task.FromResult(false);
            }

            var inside = x >= match.X && x <= match.X + match.Width &&
                         y >= match.Y && y <= match.Y + match.Height;
            return Task.FromResult(inside);
        }
    }

    /// <summary>
    /// 记录并响应模拟鼠标事件
    /// </summary>
    /// <param name="eventType">事件类型</param>
    /// <param name="x">横坐标</param>
    /// <param name="y">纵坐标</param>
    /// <param name="button">按键</param>
    /// <param name="clickCount">点击计数</param>
    /// <param name="deltaX">滚轮 X</param>
    /// <param name="deltaY">滚轮 Y</param>
    /// <param name="modifiers">修饰键</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task DispatchMouseAsync(
        string eventType,
        double x,
        double y,
        string button,
        int clickCount,
        double deltaX,
        double deltaY,
        int modifiers,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 记录并响应模拟键盘事件
    /// </summary>
    /// <param name="eventType">事件类型</param>
    /// <param name="key">按键名</param>
    /// <param name="code">物理码</param>
    /// <param name="text">文本</param>
    /// <param name="keyCode">键码</param>
    /// <param name="modifiers">修饰键</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task DispatchKeyAsync(
        string eventType,
        string key,
        string code,
        string? text,
        int keyCode,
        int modifiers,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    /// <summary>
    /// 记录通过 Input.insertText 注入的输入法或单向粘贴文本
    /// </summary>
    /// <param name="text">输入文本</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task InsertTextAsync(string text, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _insertedTexts.Add(text);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 模拟调整视口尺寸并重新推送一帧画面
    /// </summary>
    /// <param name="width">宽度</param>
    /// <param name="height">高度</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>完成任务</returns>
    public Task SetViewportAsync(int width, int height, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _onScreencastFrame?.Invoke(MinimalJpegFrame);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 返回模拟视口 JPEG 截图帧
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>占位 JPEG 字节与 MIME</returns>
    public Task<(byte[] ImageBytes, string MimeType)> CaptureScreenshotAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult((MinimalJpegFrame.ToArray(), "image/jpeg"));
    }

    /// <summary>
    /// 根据 URL 派生可读模拟页面标题
    /// </summary>
    /// <param name="url">页面地址</param>
    /// <returns>可读标题</returns>
    private static string DeriveTitle(string url)
    {
        if (string.Equals(url, "about:blank", StringComparison.OrdinalIgnoreCase))
        {
            return "New Tab";
        }

        return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : url;
    }

    /// <summary>
    /// 释放模拟控制器资源
    /// </summary>
    /// <returns>已完成任务</returns>
    public ValueTask DisposeAsync()
    {
        _disconnected.TrySetResult();
        return ValueTask.CompletedTask;
    }
}
