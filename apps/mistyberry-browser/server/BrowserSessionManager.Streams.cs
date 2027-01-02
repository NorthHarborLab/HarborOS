using System.Net.WebSockets;
using System.Text.Json;
using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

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
        /// 当前连接从顶栏开始的左键手势和按下时的原生窗口位置, 在会话锁内读写
        /// </summary>
        public (BrowserWsClientMessageDto Press, int Left, int Top)? Drag { get; set; }

        /// <summary>
        /// 标题栏按下后尚未收到有效位移, 仅首段快速拖动需要为窗口管理器补齐中间位置
        /// </summary>
        public bool FirstMotion { get; set; }

        /// <summary>
        /// 保序转发桌面增量画面, 在下游拥塞时等待队列腾出空间
        /// </summary>
        /// <param name="ct">同屏取消信号</param>
        /// <returns>桌面连接的完成任务, 原生会话不需要额外转发</returns>
        public Task ForwardAsync(CancellationToken ct) => Desktop?.PumpAsync((frame, token) =>
            Video.PushDesktop(frame) ? Task.CompletedTask : _output.WriteStripeAsync(frame, token), ct, Notify) ?? Task.CompletedTask;

        /// <summary>
        /// 回传当前连接发起的手势, 严禁广播给会话的其他观看者
        /// </summary>
        /// <param name="result">单次复制或拖动确认</param>
        public void Notify(BrowserDesktopGestureDto result) => Post(WebSocketMessageType.Text,
            JsonSerializer.SerializeToUtf8Bytes(result, BrowserJsonContext.Default.BrowserDesktopGestureDto));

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
            Video = new VideoRelay(Post, desktop);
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
        /// 仅协作容器持有的扩展状态端点, 关窗时立即终止监听
        /// </summary>
        public System.Net.Sockets.Socket? ConnectListener { get; set; }

        /// <summary>
        /// 同步状态替换和广播入队, 持锁期间不等待网络或控制器命令
        /// </summary>
        private readonly Lock _sync = new();

        /// <summary>
        /// 与会话共生的文件和书签门户, 专用隔离会话没有此连接
        /// </summary>
        public Portal? Portal { get; set; }

        /// <summary>
        /// 关闭时等候最后一批原生书签变更处理结束
        /// </summary>
        public Task PortalEvents { get; set; } = Task.CompletedTask;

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
        /// 启动时固定的会话权限, 人工接管不能改变此值
        /// </summary>
        public bool Collaboration { get; }

        /// <summary>
        /// 个人容器只持有窗口管理通道, 不实例化网页调试控制器
        /// </summary>
        public ISessionTransport Transport { get; }

        /// <summary>
        /// 仅在后端确实具备网页控制通道时提供访问
        /// </summary>
        public ICdpSessionController Cdp => Transport as ICdpSessionController ??
            throw new BrowserApiException(409, "personal_desktop", "请使用个人浏览窗口中的 Chrome 操作",
                "Use Chrome in the personal browsing window");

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
        /// <param name="transport">会话连接实例</param>
        /// <param name="proxy">出站代理实例</param>
        /// <param name="width">初始像素宽度</param>
        /// <param name="height">初始像素高度</param>
        /// <param name="clock">活动时钟</param>
        /// <param name="container">启动时绑定的可选桌面容器</param>
        /// <param name="collaboration">仅主脑协作模式为真</param>
        public Session(string id, string unitId, StoredBrowserProfile profile, string bridge, ISessionTransport transport,
            EgressProxyServer proxy, int width, int height, Func<DateTimeOffset> clock, SelkiesContainer? container, bool collaboration)
        {
            Id = id;
            UnitId = unitId;
            Container = container;
            Profile = profile;
            Bridge = bridge;
            Collaboration = collaboration;
            Transport = transport;
            Proxy = proxy;
            _clock = clock;
            LastActivity = clock();
            var created = BrowserStore.FormatIso(LastActivity.ToUnixTimeMilliseconds());
            _state = new BrowserSessionDto(id, profile.Id, profile.Name, profile.Kind, "running", "", "about:blank",
                "", false, false, [], false, null, false, null, width, height, created, created, container is null ? "native" : "selkies",
                collaboration ? "collaboration" : "personal");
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
                    if (!viewer.Video.Push(frame, Transport is CdpPipeClient { IsMotion: true }))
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
                var tabs = (Transport as ICdpSessionController)?.GetTabState();
                _state = (change?.Invoke(State) ?? State) with
                {
                    ActiveTabId = tabs?.ActiveTabId ?? "",
                    CurrentUrl = tabs?.CurrentUrl ?? "about:blank",
                    Title = tabs?.Title ?? "",
                    Tabs = tabs?.Tabs ?? [],
                    CanGoBack = tabs?.CanGoBack ?? false,
                    CanGoForward = tabs?.CanGoForward ?? false,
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
                _state = State with { Status = "closed" };
                Broadcast(EncodeState());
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
        var session = Find(ctx.GetMistyBerryCaller(), id);
        var ct = ctx.RequestAborted;
        using var desktop = session.Container is null ? null : new SelkiesStream((width, height) =>
        {
            if (session.State.ViewportWidth != width || session.State.ViewportHeight != height)
            {
                session.Update(s => s with { ViewportWidth = width, ViewportHeight = height }, activity: false);
            }
        });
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
        var input = new ViewportInput(msg => RunAsync(session, s => HandleInputAsync(s, msg, viewer, ct), ct));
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
                    viewer.Video.Signal(msg);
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
    /// 在首段快速拖动中补一个路径采样点, 防止鼠标在下一帧前已经越出应用边界
    /// </summary>
    /// <param name="viewer">本次拖动的发起者</param>
    /// <param name="desktop">单个观看者的输入通道</param>
    /// <param name="press">标题栏内的按下事件</param>
    /// <param name="motion">左键保持时的实际移动事件</param>
    /// <param name="ct">当前连接断开信号</param>
    /// <returns>交给原生浏览器的移动采样, 最终释放位置仍使用原始坐标</returns>
    private static async Task<BrowserWsClientMessageDto> PrepareWindowDragAsync(Viewer viewer, SelkiesStream desktop,
        BrowserWsClientMessageDto press, BrowserWsClientMessageDto motion, CancellationToken ct)
    {
        var dx = motion.X - press.X;
        var dy = motion.Y - press.Y;
        var distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
        if (distance < 8)
        {
            return motion;
        }
        viewer.FirstMotion = false;
        // 首次位移触发 Chrome 向 X11 申请拖动, 下一次位移才真正改变位置
        await desktop.InputAsync(motion with
        {
            X = press.X + dx * 5 / distance, Y = press.Y + dy * 5 / distance,
        }, ct);
        await Task.Delay(16, ct);
        // 窗口管理器禁止标题栏越过虚拟屏幕顶边, 用一像素横移辨认纯向上拖动
        return dx == 0 && dy < 0 ? motion with { X = motion.X > 0 ? motion.X - 1 : 1 } : motion;
    }

    /// <summary>
    /// 同步外窗状态, 原生标题栏输入后仅向发起者回传真实的状态变化
    /// </summary>
    /// <param name="state">当前会话显示尺寸</param>
    /// <param name="viewer">输入来源</param>
    /// <param name="desktop">当前观看通道</param>
    /// <param name="pipe">独立的浏览器控制通道</param>
    /// <param name="msg">外窗状态或顶栏鼠标输入</param>
    /// <param name="ct">观看者断开信号</param>
    /// <returns>窗口同步任务</returns>
    private static async Task SyncWindowAsync(BrowserSessionDto state, Viewer viewer, SelkiesStream desktop,
        IDesktopWindow pipe, BrowserWsClientMessageDto msg, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(1));
        try
        {
            if (msg.Type == "desktop-window" && msg.Text is "maximized" or "normal")
            {
                viewer.Drag = null;
                desktop.Maximized = msg.Text == "maximized";
                await pipe.FitWindowAsync(desktop.Maximized.Value, state.ViewportWidth, state.ViewportHeight, deadline.Token);
                return;
            }
            if (desktop.Maximized is not bool maximized)
            {
                return;
            }
            if (msg.EventType == "mousePressed")
            {
                viewer.Drag = null;
                if (msg is { Button: "left", Gesture: > 0, Y: >= 0 and < 80 })
                {
                    var origin = await pipe.WindowBoundsAsync(deadline.Token);
                    if (origin.State is "normal" or "maximized")
                    {
                        viewer.Drag = (msg, origin.X, origin.Y);
                        viewer.FirstMotion = true;
                    }
                }
                return;
            }

            var drag = viewer.Drag;
            var released = msg.EventType == "mouseReleased";
            if (released)
            {
                viewer.Drag = null;
                // Selkies 注入和窗口管理器响应异步, 快速甩动可能在抬手后才报告位移
                await Task.Delay(100, deadline.Token);
            }
            var moved = drag.HasValue && (Math.Abs(msg.X - drag.Value.Press.X) >= 3 ||
                Math.Abs(msg.Y - drag.Value.Press.Y) >= 3);
            if (!moved && !released)
            {
                return;
            }
            if (!released && !viewer.FirstMotion && drag is { } pending &&
                Math.Abs(msg.X - pending.Press.X) <= 32 && Math.Abs(msg.Y - pending.Press.Y) <= 32)
            {
                // 小幅拖动可能只剩下单个移动事件, 等待 X11 确认这一帧的位移
                await Task.Delay(16, deadline.Token);
            }
            var (current, left, top) = await pipe.WindowBoundsAsync(deadline.Token);
            if (moved && drag is { } start && current == "normal" &&
                (left != start.Left || top != start.Top || maximized))
            {
                // 确实是窗口本身移动时才结束 X11 拖动, 随后的屏幕坐标由外窗负责
                viewer.Drag = null;
                if (!released)
                {
                    await desktop.InputAsync(msg with { EventType = "mouseReleased", Button = "left" }, deadline.Token);
                    await Task.Delay(25, deadline.Token);
                }
                desktop.Maximized = false;
                await pipe.FitWindowAsync(false, state.ViewportWidth, state.ViewportHeight, deadline.Token);
                viewer.Notify(new("desktop-drag", start.Press.Gesture));
                return;
            }
            if (!released)
            {
                return;
            }
            if (current == "minimized")
            {
                await pipe.FitWindowAsync(maximized, state.ViewportWidth, state.ViewportHeight, deadline.Token);
            }
            else if (current is "normal" or "maximized" && (current == "maximized") != maximized)
            {
                desktop.Maximized = !maximized;
            }
            else
            {
                return;
            }
            viewer.Post(WebSocketMessageType.Text, current switch
            {
                "minimized" => """{"type":"desktop-window","action":"minimize"}"""u8.ToArray(),
                "maximized" => """{"type":"desktop-window","action":"maximize"}"""u8.ToArray(),
                _ => """{"type":"desktop-window","action":"restore"}"""u8.ToArray(),
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException ||
            ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            // 最后窗口可能刚被关闭, 专属管道结束后由会话管理器统一回收
        }
    }

    /// <summary>
    /// 人工点击, 按键或输入法提交前先开启幕布, 避免主脑观察到人工输入
    /// </summary>
    /// <param name="session">持有控制锁的当前会话</param>
    /// <param name="msg">已反序列化的前端消息</param>
    /// <param name="viewer">仅当前连接可用的观看者</param>
    /// <param name="ct">当前连接取消令牌</param>
    /// <returns>分派完成时的会话状态</returns>
    private static async Task<BrowserSessionDto> HandleInputAsync(Session session, BrowserWsClientMessageDto msg, Viewer viewer, CancellationToken ct)
    {
        if (session.State.MindActive && msg is { Type: "mouse", EventType: "mousePressed" }
            or { Type: "key", EventType: "keyDown" } or { Type: "ime" or "desktop-paste" or "desktop-history" })
        {
            ChangeTakeover(session, true, "人工输入接管");
        }
        if (viewer.Desktop is { } desktop)
        {
            if (viewer.FirstMotion && viewer.Drag is { } drag &&
                msg is { Type: "mouse", EventType: "mouseMoved", Button: "left" })
            {
                msg = await PrepareWindowDragAsync(viewer, desktop, drag.Press, msg, ct);
            }
            if (msg.Type is "desktop-address" or "desktop-open" && session.Transport is not PersonalDesktop)
            {
                throw new JsonException();
            }
            await desktop.InputAsync(msg, ct);
            if (session.Transport is IDesktopWindow pipe && (msg.Type == "desktop-window" ||
                msg is { Type: "mouse", EventType: "mousePressed" } ||
                msg is { Type: "mouse", EventType: "mouseReleased", Y: >= 0 and < 80 } ||
                viewer.Drag is not null && msg is { Type: "mouse", EventType: "mouseMoved" or "mouseReleased" }))
            {
                await SyncWindowAsync(session.State, viewer, desktop, pipe, msg, ct);
            }
            session.Touch();
            return session.State;
        }
        var cdp = session.Cdp;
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
