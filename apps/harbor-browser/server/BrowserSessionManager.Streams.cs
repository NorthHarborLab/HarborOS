using System.Net.WebSockets;
using System.Text.Json;
using Harbor.AppSdk;

namespace Harbor.Browser.Server;

/// <summary>
/// 管理同屏观看者与输入通道, 管道回调不等待慢速网络写入
/// </summary>
internal sealed partial class BrowserSessionManager
{
    /// <summary>
    /// 单个观看者的有界输出队列, 唯一发送任务保证消息与关闭帧不交错
    /// </summary>
    private sealed class Viewer
    {
        /// <summary>
        /// 此连接独占的网络端点, 由请求处理器负责释放
        /// </summary>
        private readonly WebSocket _socket;

        /// <summary>
        /// 有界消息队列, 慢速接收端不会无限积压截图
        /// </summary>
        private readonly ViewportOutput _output = new();

        /// <summary>
        /// 发送循环完成后可安全释放网络连接
        /// </summary>
        public Task Completion { get; }

        /// <summary>
        /// 当前观看者的可选视频通道, 仅通过本连接协商
        /// </summary>
        public VideoRelay Video { get; }

        /// <summary>
        /// 绑定当前观看者的容器通道, 由请求生命周期释放
        /// </summary>
        public SelkiesStream? Desktop { get; }

        /// <summary>
        /// 保序转发桌面增量画面, 在下游拥塞时等待队列腾出空间
        /// </summary>
        /// <param name="ct">同屏取消信号</param>
        /// <returns>桌面连接的完成任务, 原生会话不需要额外转发</returns>
        public Task ForwardAsync(CancellationToken ct) => Desktop?.PumpAsync(_output.WriteStripeAsync, ct) ?? Task.CompletedTask;

        /// <summary>
        /// 创建观看者并启动唯一写入循环
        /// </summary>
        /// <param name="socket">已完成升级的连接</param>
        /// <param name="ct">请求终止信号</param>
        /// <param name="desktop">容器桌面的私有输入输出连接</param>
        public Viewer(WebSocket socket, CancellationToken ct, SelkiesStream? desktop)
        {
            Desktop = desktop;
            _socket = socket;
            Video = new VideoRelay(Post);
            Completion = SendAsync(ct);
        }

        /// <summary>
        /// 按顺序写入状态并替换队尾旧画面, 无法入队时断开失速连接
        /// </summary>
        /// <param name="type">文本或二进制消息类型</param>
        /// <param name="data">不再变更的消息内容</param>
        public void Post(WebSocketMessageType type, byte[] data)
        {
            if (!_output.TryPost(type, data))
            {
                _socket.Abort();
            }
        }

        /// <summary>
        /// 停止接收新的广播并等待发送端完成关闭握手的发送阶段
        /// </summary>
        /// <returns>发送循环终止任务</returns>
        public Task FinishAsync()
        {
            _output.Complete();
            return Task.WhenAll(Completion, Video.CloseAsync());
        }

        /// <summary>
        /// 逐条发送有界消息并在结束时主动发出正常关闭帧
        /// </summary>
        /// <param name="ct">请求取消令牌</param>
        /// <returns>连接写入与关闭任务</returns>
        private async Task SendAsync(CancellationToken ct)
        {
            try
            {
                await foreach (var message in _output.ReadAllAsync(ct))
                {
                    if (_socket.State != WebSocketState.Open)
                    {
                        break;
                    }
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    deadline.CancelAfter(TimeSpan.FromSeconds(3));
                    await _socket.SendAsync(message.Data.AsMemory(), message.Type, true, deadline.Token);
                }
                if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);
                }
            }
            catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException or ObjectDisposedException)
            {
                _socket.Abort();
            }
        }
    }

    /// <summary>
    /// 持有单元资源和不可变状态快照, 同步管道回调与观看者注册
    /// </summary>
    private sealed class Session
    {
        /// <summary>
        /// 同步状态替换和广播入队, 持锁期间不等待网络或控制器命令
        /// </summary>
        private readonly Lock _sync = new();

        /// <summary>
        /// 会话专属观看者集合, 仅在同步锁内修改
        /// </summary>
        private readonly HashSet<Viewer> _viewers = [];

        /// <summary>
        /// 最近一张管道图像, 新连接首帧使用
        /// </summary>
        private byte[]? _frame;

        /// <summary>
        /// 管理器注入的活动计时时钟
        /// </summary>
        private readonly Func<DateTimeOffset> _clock;

        /// <summary>
        /// 会话编号在进程内唯一
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// 宿主机隔离单元的随机标识
        /// </summary>
        public string UnitId { get; }

        /// <summary>
        /// 仅容器引擎持有的会话资源, 停止时不重新读取用户配置
        /// </summary>
        public SelkiesContainer? Container { get; }

        /// <summary>
        /// 会话始终绑定的账号与会话仓
        /// </summary>
        public StoredBrowserProfile Profile { get; }

        /// <summary>
        /// 仅限当前单元使用的临时可写目录
        /// </summary>
        public string Bridge { get; }

        /// <summary>
        /// 访问本单元浏览器的控制管道
        /// </summary>
        public ICdpSessionController Cdp { get; }

        /// <summary>
        /// 绑定本账号和仓授权的出站代理
        /// </summary>
        public EgressProxyServer Proxy { get; }

        /// <summary>
        /// 串行化会话命令, 幕布切换和销毁
        /// </summary>
        public SemaphoreSlim Gate { get; } = new(1, 1);

        /// <summary>
        /// 操作锁内标记销毁开始, 使已排队的操作失效
        /// </summary>
        public bool Closed { get; set; }

        /// <summary>
        /// 最后一次允许主脑读取的语义快照, 接管时清空
        /// </summary>
        public SanitizedAxSnapshot? Snapshot { get; set; }

        /// <summary>
        /// 已导出的文件内容标识, 仅在会话存活期间有效
        /// </summary>
        public HashSet<string> Exported { get; } = new(StringComparer.Ordinal);

        /// <summary>
        /// 最新不可变视图, 仅在同步锁内替换
        /// </summary>
        private volatile BrowserSessionDto _state;

        /// <summary>
        /// 供列表与会话接口无等待读取的状态快照
        /// </summary>
        public BrowserSessionDto State => _state;

        /// <summary>
        /// 最近一次显式交互或断开时间, 后台画面不延长寿命
        /// </summary>
        public DateTimeOffset LastActivity { get; private set; }

        /// <summary>
        /// 在操作锁内检查是否存在观看者
        /// </summary>
        public bool HasViewers
        {
            get
            {
                lock (_sync)
                {
                    return _viewers.Count != 0;
                }
            }
        }

        /// <summary>
        /// 构造尚未公开的初始会话快照
        /// </summary>
        /// <param name="id">随机会话编号</param>
        /// <param name="unitId">宿主机单元编号</param>
        /// <param name="profile">所属会话仓</param>
        /// <param name="bridge">共享目录绝对路径</param>
        /// <param name="cdp">控制器实例</param>
        /// <param name="proxy">出站代理实例</param>
        /// <param name="width">初始像素宽度</param>
        /// <param name="height">初始像素高度</param>
        /// <param name="clock">活动时钟</param>
        /// <param name="container">启动时绑定的可选桌面容器</param>
        public Session(string id, string unitId, StoredBrowserProfile profile, string bridge, ICdpSessionController cdp,
            EgressProxyServer proxy, int width, int height, Func<DateTimeOffset> clock, SelkiesContainer? container)
        {
            Id = id;
            UnitId = unitId;
            Container = container;
            Profile = profile;
            Bridge = bridge;
            Cdp = cdp;
            Proxy = proxy;
            _clock = clock;
            LastActivity = clock();
            var created = BrowserStore.FormatIso(LastActivity.ToUnixTimeMilliseconds());
            _state = new BrowserSessionDto(id, profile.Id, profile.Name, profile.Kind, "running", "", "about:blank",
                "", false, false, [], false, null, false, null, width, height, created, created, container is null ? "native" : "selkies");
        }

        /// <summary>
        /// 缓存最新画面并广播原始图像字节
        /// </summary>
        /// <param name="frame">管道已解码的图像文件</param>
        public void PublishFrame(byte[] frame)
        {
            lock (_sync)
            {
                _frame = frame;
                foreach (var viewer in _viewers)
                {
                    if (!viewer.Video.Push(frame, Cdp is CdpPipeClient { IsMotion: true }))
                    {
                        viewer.Post(WebSocketMessageType.Binary, frame);
                    }
                }
            }
        }

        /// <summary>
        /// 将会话消息按前端约定编码为文本帧
        /// </summary>
        /// <returns>包含会话快照的 UTF8 消息</returns>
        private byte[] EncodeState() => JsonSerializer.SerializeToUtf8Bytes(
            new BrowserWsSessionEnvelopeDto("session", State), BrowserJsonContext.Default.BrowserWsSessionEnvelopeDto);

        /// <summary>
        /// 向全部已注册观看者发布同一份不可变控制帧
        /// </summary>
        /// <param name="bytes">已序列化的文本内容</param>
        public void Broadcast(byte[] bytes)
        {
            lock (_sync)
            {
                foreach (var viewer in _viewers)
                {
                    viewer.Post(WebSocketMessageType.Text, bytes);
                }
            }
        }

        /// <summary>
        /// 响应管道状态变化, 不改变活动时间
        /// </summary>
        public void PublishTabs() => Update(activity: false);

        /// <summary>
        /// 原子合并管道与控制状态并发布, 防止并发回调覆盖隐私幕布
        /// </summary>
        /// <param name="change">可选的控制字段更新</param>
        /// <param name="activity">是否由显式操作触发</param>
        /// <returns>本次发布的会话快照</returns>
        public BrowserSessionDto Update(Func<BrowserSessionDto, BrowserSessionDto>? change = null, bool activity = true)
        {
            lock (_sync)
            {
                if (activity)
                {
                    Touch();
                }
                var tabs = Cdp.GetTabState();
                _state = (change?.Invoke(State) ?? State) with
                {
                    ActiveTabId = tabs.ActiveTabId,
                    CurrentUrl = tabs.CurrentUrl,
                    Title = tabs.Title,
                    Tabs = tabs.Tabs,
                    CanGoBack = tabs.CanGoBack,
                    CanGoForward = tabs.CanGoForward,
                };
                if (_viewers.Count > 0)
                {
                    Broadcast(EncodeState());
                }
                return State;
            }
        }

        /// <summary>
        /// 在操作锁内刷新空闲计时, 不为每次指针移动发送控制帧
        /// </summary>
        public void Touch()
        {
            lock (_sync)
            {
                LastActivity = _clock();
                _state = State with { LastActiveAt = BrowserStore.FormatIso(LastActivity.ToUnixTimeMilliseconds()) };
            }
        }

        /// <summary>
        /// 先排队状态和缓存画面再加入广播, 保证首帧顺序
        /// </summary>
        /// <param name="viewer">已升级的观看者</param>
        public void Attach(Viewer viewer)
        {
            lock (_sync)
            {
                Touch();
                viewer.Post(WebSocketMessageType.Text, EncodeState());
                if (_frame is not null)
                {
                    viewer.Post(WebSocketMessageType.Binary, _frame);
                }
                _viewers.Add(viewer);
            }
        }

        /// <summary>
        /// 移除断开的观看者并重新起算空闲时间
        /// </summary>
        /// <param name="viewer">待移除的观看者</param>
        public void Detach(Viewer viewer)
        {
            lock (_sync)
            {
                if (_viewers.Remove(viewer))
                {
                    Touch();
                }
            }
        }

        /// <summary>
        /// 停止所有广播并等待各观看者写出关闭帧
        /// </summary>
        /// <returns>所有发送任务的完成信号</returns>
        public Task CloseViewersAsync()
        {
            lock (_sync)
            {
                var viewers = _viewers.ToArray();
                _viewers.Clear();
                _frame = null;
                return Task.WhenAll(viewers.Select(v => v.FinishAsync()));
            }
        }
    }

    /// <summary>
    /// 在升级前校验会话归属, 支持分片输入与双向关闭
    /// </summary>
    /// <param name="ctx">当前请求与网关上下文</param>
    /// <param name="id">请求连接的会话编号</param>
    /// <returns>持续到会话关闭或客户端断开的处理任务</returns>
    public async Task HandleSessionWebSocketAsync(HttpContext ctx, string id)
    {
        if (!ctx.WebSockets.IsWebSocketRequest)
        {
            throw new BrowserApiException(400, "websocket_required", "需要升级为同屏连接", "WebSocket upgrade required");
        }
        var session = Find(ctx.GetHarborCaller(), id);
        var ct = ctx.RequestAborted;
        using var desktop = session.Container is null ? null : new SelkiesStream();
        var connection = await RunAsync(session, async s =>
        {
            if (desktop is not null)
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    await desktop.ConnectAsync(s.Bridge, s.State.ViewportWidth, s.State.ViewportHeight, deadline.Token);
                }
                catch (Exception ex) when (ex is WebSocketException or HttpRequestException or OperationCanceledException)
                {
                    throw SelkiesContainer.Unavailable();
                }
            }
            var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            var viewer = new Viewer(socket, ct, desktop);
            s.Attach(viewer);
            return (socket, viewer);
        }, ct);

        using var socket = connection.socket;
        var viewer = connection.viewer;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            var receive = ReceiveAsync(session, socket, viewer, lifetime.Token);
            var forward = viewer.ForwardAsync(lifetime.Token);
            if (desktop is null)
            {
                await Task.WhenAny(receive, viewer.Completion);
            }
            else
            {
                await Task.WhenAny(receive, forward, viewer.Completion);
            }
            await lifetime.CancelAsync();
            await Task.WhenAll(receive, forward);
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or OperationCanceledException
            or ObjectDisposedException or System.Threading.Channels.ChannelClosedException or InvalidDataException)
        {
            // 两个方向共同结束, 断开时不再向另一端转发输入或图像
        }
        finally
        {
            session.Detach(viewer);
            await viewer.FinishAsync();
        }
    }

    /// <summary>
    /// 组装有界文本帧, 非法消息仅向发送者报告且不影响其他观看者
    /// </summary>
    /// <param name="session">所属会话</param>
    /// <param name="socket">当前连接</param>
    /// <param name="viewer">单一写入端</param>
    /// <param name="ct">断开请求信号</param>
    /// <returns>输入循环结束任务</returns>
    private static async Task ReceiveAsync(Session session, WebSocket socket, Viewer viewer, CancellationToken ct)
    {
        var input = new ViewportInput(msg => RunAsync(session, s => HandleInputAsync(s, msg, viewer.Desktop, ct), ct));
        try
        {
            await ReadMessagesAsync(input, socket, viewer, ct);
        }
        finally
        {
            await input.Completion;
        }
    }

    /// <summary>
    /// 保留分片边界和消息大小限制, 按连接顺序接收并提交输入
    /// </summary>
    /// <param name="input">本连接专属输入调度器</param>
    /// <param name="socket">同屏连接</param>
    /// <param name="viewer">错误消息接收端</param>
    /// <param name="ct">连接断开信号</param>
    /// <returns>消息读取循环结束任务</returns>
    private static async Task ReadMessagesAsync(ViewportInput input, WebSocket socket, Viewer viewer, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        while (socket.State == WebSocketState.Open)
        {
            var size = 0;
            ValueWebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer.AsMemory(size), ct);
                if (result.MessageType != WebSocketMessageType.Text)
                {
                    return;
                }
                size += result.Count;
                if (size == buffer.Length && !result.EndOfMessage)
                {
                    return;
                }
            }
            while (!result.EndOfMessage);

            try
            {
                var msg = JsonSerializer.Deserialize(buffer.AsSpan(0, size), BrowserJsonContext.Default.BrowserWsClientMessageDto)
                    ?? throw new JsonException();
                if (msg.Type is "rtc-start" or "rtc-answer" or "rtc-ready" or "rtc-stop")
                {
                    if (viewer.Desktop is null)
                    {
                        viewer.Video.Signal(msg);
                    }
                    continue;
                }
                if (msg.Type == "viewport")
                {
                    if (viewer.Desktop is null)
                    {
                        viewer.Video.Signal(msg);
                    }
                }
                await input.SubmitAsync(msg);
            }
            catch (JsonException)
            {
                viewer.Post(WebSocketMessageType.Text, JsonSerializer.SerializeToUtf8Bytes(
                    new BrowserWsErrorEnvelopeDto("error", "invalid_message", "Invalid input message"),
                    BrowserJsonContext.Default.BrowserWsErrorEnvelopeDto));
            }
            catch (BrowserApiException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// 人工点击, 按键或输入法提交前先开启幕布, 避免主脑观察到人工输入
    /// </summary>
    /// <param name="session">持有控制锁的当前会话</param>
    /// <param name="msg">已反序列化的前端消息</param>
    /// <param name="desktop">仅当前连接可用的桌面输入通道</param>
    /// <param name="ct">当前连接取消令牌</param>
    /// <returns>分派完成时的会话状态</returns>
    private static async Task<BrowserSessionDto> HandleInputAsync(Session session, BrowserWsClientMessageDto msg, SelkiesStream? desktop, CancellationToken ct)
    {
        var cdp = session.Cdp;
        if (session.State.MindActive && msg is { Type: "mouse", EventType: "mousePressed" }
            or { Type: "key", EventType: "keyDown" } or { Type: "ime" })
        {
            ChangeTakeover(session, true, "人工输入接管");
        }
        if (desktop is not null)
        {
            await desktop.InputAsync(msg, ct);
            session.Touch();
            return session.State;
        }
        switch (msg.Type)
        {
            case "mouse" when msg.EventType is "mousePressed" or "mouseReleased" or "mouseMoved" or "mouseWheel":
                await cdp.DispatchMouseAsync(msg.EventType, msg.X, msg.Y, msg.Button ?? "none", msg.ClickCount,
                    msg.DeltaX, msg.DeltaY, msg.Modifiers, ct);
                break;
            case "key" when msg.EventType is "keyDown" or "keyUp":
                await cdp.DispatchKeyAsync(msg.EventType, msg.Key ?? "", msg.Code ?? "", msg.Text, msg.KeyCode, msg.Modifiers, ct);
                break;
            case "ime":
                await cdp.InsertTextAsync(msg.Text ?? "", ct);
                break;
            case "viewport":
                var width = Math.Clamp(msg.Width, 320, 3840);
                var height = Math.Clamp(msg.Height, 240, 2160);
                await cdp.SetViewportAsync(width, height, ct);
                return session.Update(s => s with { ViewportWidth = width, ViewportHeight = height });
            default:
                throw new JsonException();
        }
        session.Touch();
        return session.State;
    }
}
