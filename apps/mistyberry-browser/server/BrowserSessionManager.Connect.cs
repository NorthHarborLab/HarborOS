using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;
using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 供当前账号在前台选择的协作目标, 不含网页标题, 地址或登录信息
/// </summary>
/// <param name="Id">本次共享或容器会话的随机编号</param>
/// <param name="Engine">当前引擎或本机扩展</param>
/// <param name="Name">账号自己设置的设备名或仓名</param>
/// <param name="ProfileId">观察时必须匹配的仓引用</param>
/// <param name="ProfileKind">决定是否禁止后台任务的仓类型</param>
/// <param name="Mode">读权限, 滚动权限或接管状态</param>
internal sealed record ConnectTarget(string Id, string Engine, string Name, string ProfileId, string ProfileKind, string Mode);

/// <summary>
/// 单条扩展通道消息, 不接受脚本或任意导航
/// </summary>
/// <param name="Kind">连接, 授权, 命令或回执</param>
/// <param name="Mode">当前文档授权</param>
/// <param name="Name">配对时指定的设备名</param>
/// <param name="Generation">扩展内单调递增的授权代次</param>
/// <param name="Id">同一连接内的命令编号</param>
/// <param name="Action">可执行动作</param>
/// <param name="Ok">仅成功回执可返回正文</param>
/// <param name="Text">当前可见的限长纯文本</param>
internal sealed record ConnectMessage(string Kind, string? Mode = null, string? Name = null, long Generation = 0,
    long Id = 0, string? Action = null, bool Ok = false, string? Text = null);

/// <summary>
/// 区分主动分享的本机文档与既有协作容器, 一次共享只对应一个目标
/// </summary>
internal sealed partial class BrowserSessionManager
{
    /// <summary>
    /// 同步发布和撤销共享, 不在持锁时进行网络读写
    /// </summary>
    private readonly Lock _connectGate = new();

    /// <summary>
    /// 进程内独立连接集合, 随窗口断开删除
    /// </summary>
    private readonly HashSet<LocalPeer> _peers = [];

    /// <summary>
    /// 单个前台连接, 仅允许一个未完成动作
    /// </summary>
    /// <param name="account">由内核绑定的账号</param>
    /// <param name="socket">前台 SDK 票据对应的套接字</param>
    private sealed class LocalPeer(long account, WebSocket socket)
    {
        /// <summary>
        /// 列表和调用都按此账号隔离
        /// </summary>
        internal long Account => account;

        /// <summary>
        /// 未分享时为空, 换页时替换整个授权对象
        /// </summary>
        internal SharedTab? Tab { get; set; }

        /// <summary>
        /// 连接内唯一的请求序号, 不跨授权复用
        /// </summary>
        internal long Sequence;

        /// <summary>
        /// 整条连接共用的发送锁
        /// </summary>
        internal SemaphoreSlim Gate { get; } = new(1, 1);

        /// <summary>
        /// 在发送锁内派发一次有界消息
        /// </summary>
        /// <param name="command">经白名单核对的动作</param>
        /// <param name="ct">请求截止时间</param>
        /// <returns>套接字发送任务</returns>
        internal Task SendAsync(ConnectMessage command, CancellationToken ct) =>
            socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(command, BrowserJsonContext.Default.ConnectMessage),
                WebSocketMessageType.Text, true, ct);
    }

    /// <summary>
    /// 单个已授权文档, 撤销时待处理的操作也一并失效
    /// </summary>
    /// <param name="peer">持有单一设备连接的对象</param>
    /// <param name="target">供前台选择的随机编号和权限摘要</param>
    /// <param name="generation">扩展复核的文档代次</param>
    private sealed class SharedTab(LocalPeer peer, ConnectTarget target, long generation)
    {
        /// <summary>
        /// 在管理器锁内发布到目标列表的只读信息
        /// </summary>
        internal ConnectTarget Target => target;

        /// <summary>
        /// 当前代次的取消和回执同步
        /// </summary>
        private readonly Lock _gate = new();

        /// <summary>
        /// 撤销后不再允许排队操作使用同一引用
        /// </summary>
        private bool _revoked;

        /// <summary>
        /// 当前命令序号与唯一回执, 不保留已交付正文
        /// </summary>
        private (long Id, TaskCompletionSource<string> Reply)? _pending;

        /// <summary>
        /// 撤销立即生效, 迟到的消息无法完成下一条指令
        /// </summary>
        internal void Revoke()
        {
            lock (_gate)
            {
                _revoked = true;
                _pending?.Reply.TrySetException(MissingSession());
            }
        }

        /// <summary>
        /// 核对本次连接的回执序号与内容长度
        /// </summary>
        /// <param name="message">客户端提交的回执</param>
        internal void Reply(ConnectMessage message)
        {
            lock (_gate)
            {
                if (!_revoked && _pending is { } pending && message.Id == pending.Id)
                {
                    if (message.Ok && message.Text is not { Length: > 3500 })
                    {
                        pending.Reply.TrySetResult(message.Text ?? "");
                    }
                    else
                    {
                        pending.Reply.TrySetException(MissingSession());
                    }
                }
            }
        }

        /// <summary>
        /// 序列化同一设备上的请求, 超时不重试, 队列中的已撤销引用失效
        /// </summary>
        /// <param name="action">服务端固定的页面操作名</param>
        /// <param name="ct">前台请求取消信号</param>
        /// <returns>仅观察动作使用的限长正文</returns>
        internal async Task<string> CallAsync(string action, CancellationToken ct)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(6));
            try
            {
                await peer.Gate.WaitAsync(limit.Token);
                try
                {
                    var id = ++peer.Sequence;
                    var reply = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                    lock (_gate)
                    {
                        if (_revoked || (action is "up" or "down" && target.Mode != "scroll"))
                        {
                            throw MissingSession();
                        }
                        _pending = (id, reply);
                    }
                    await peer.SendAsync(new("command", Generation: generation, Id: id, Action: action), limit.Token);
                    return await reply.Task.WaitAsync(limit.Token);
                }
                finally
                {
                    lock (_gate)
                    {
                        _pending = null;
                    }
                    peer.Gate.Release();
                }
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
            {
                throw MissingSession();
            }
        }
    }

    /// <summary>
    /// 只列出本人当前主动分享或可协作的目标, 排除个人窗口和专用任务
    /// </summary>
    /// <param name="ctx">由内核认证的前台请求</param>
    /// <returns>不含页面内容的可选目标</returns>
    internal ConnectTarget[] ListTargets(HttpContext ctx)
    {
        var caller = ctx.GetMistyBerryCaller();
        if (string.IsNullOrWhiteSpace(caller.TraceId) || ctx.Request.Headers.ContainsKey("X-MistyBerry-Browser-Mcp"))
        {
            throw MissingSession();
        }
        var list = _sessions.Values.Where(s => s.Collaboration && s.Profile.AccountId == caller.AccountId &&
            !s.Closed && s.Proxy.Scout is null).Select(s => new ConnectTarget(s.Id, s.State.Engine, s.Profile.Name,
            s.Profile.Id, s.Profile.Kind, s.State.TakeoverActive ? "paused" : "scroll")).ToList();
        lock (_connectGate)
        {
            list.AddRange(_peers.Where(p => p.Account == caller.AccountId).Select(p => p.Tab?.Target).OfType<ConnectTarget>());
        }
        return list.OrderBy(t => t.Id, StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// 通过内核前台票据建立浏览器与扩展之间的短期桥接, 限制连接数及单帧长度
    /// </summary>
    /// <param name="ctx">已通过应用网关和来源检查的请求</param>
    /// <returns>直至关闭或协议错误的接收循环</returns>
    internal async Task ConnectAsync(HttpContext ctx)
    {
        var caller = ctx.GetMistyBerryCaller();
        if (!ctx.WebSockets.IsWebSocketRequest || ctx.Request.Headers.ContainsKey("X-MistyBerry-Browser-Mcp"))
        {
            throw MissingSession();
        }
        using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
        var peer = new LocalPeer(caller.AccountId, socket);
        lock (_connectGate)
        {
            if (_peers.Count >= 128 || _peers.Count(p => p.Account == caller.AccountId) >= 12)
            {
                return;
            }
            _peers.Add(peer);
        }
        try
        {
            var data = new byte[24576];
            string? label = null;
            long last = 0;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            limit.CancelAfter(TimeSpan.FromSeconds(15));
            while (socket.State == WebSocketState.Open)
            {
                var size = 0;
                ValueWebSocketReceiveResult part;
                do
                {
                    part = await socket.ReceiveAsync(data.AsMemory(size), limit.Token);
                    if (part.MessageType != WebSocketMessageType.Text || part.Count == 0 || (size += part.Count) >= data.Length)
                    {
                        return;
                    }
                }
                while (!part.EndOfMessage);
                var message = JsonSerializer.Deserialize(data.AsSpan(0, size), BrowserJsonContext.Default.ConnectMessage);
                if (label is null)
                {
                    if (message is not { Kind: "hello", Name: { Length: > 0 and <= 40 } name } || name.Any(char.IsControl))
                    {
                        return;
                    }
                    label = name;
                    limit.CancelAfter(TimeSpan.FromHours(8));
                    await peer.SendAsync(new("ready"), limit.Token);
                }
                else if (message is { Kind: "state" })
                {
                    lock (_connectGate)
                    {
                        peer.Tab?.Revoke();
                        peer.Tab = null;
                        if (message.Mode is "read" or "scroll" && message.Generation > last)
                        {
                            last = message.Generation;
                            var id = "ext_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
                            peer.Tab = new SharedTab(peer, new(id, "chrome", label, id, "authenticated", message.Mode), last);
                        }
                        else if (message.Mode != "idle")
                        {
                            return;
                        }
                    }
                }
                else if (message is { Kind: "reply" })
                {
                    peer.Tab?.Reply(message);
                }
                else
                {
                    return;
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or JsonException)
        {
            // 切断异常连接, 不记录页面或配对数据
        }
        finally
        {
            lock (_connectGate)
            {
                peer.Tab?.Revoke();
                _peers.Remove(peer);
            }
        }
    }

    /// <summary>
    /// 调用时重新检查账号与当前授权, 不回退到其他页面
    /// </summary>
    /// <param name="caller">网关验证的调用者</param>
    /// <param name="id">一次性文档编号</param>
    /// <returns>独占该授权的对象</returns>
    private SharedTab SharedPage(MistyBerryCallerIdentity caller, string id)
    {
        lock (_connectGate)
        {
            return _peers.FirstOrDefault(p => p.Account == caller.AccountId && p.Tab?.Target.Id == id)?.Tab
                ?? throw MissingSession();
        }
    }

    /// <summary>
    /// 本机扩展只接受两个固定方向, 无任意脚本和导航
    /// </summary>
    /// <param name="caller">受控网关调用者</param>
    /// <param name="request">受控滚动动作</param>
    /// <param name="ct">调用取消信号</param>
    /// <returns>仅含动作状态的回执</returns>
    private async Task<McpInteractResponseDto> ScrollSharedAsync(MistyBerryCallerIdentity caller, McpInteractRequestDto request,
        CancellationToken ct)
    {
        if (request.Action != "scroll" || request.Text is not ("up" or "down") || request.Sensitivity == "sensitive")
        {
            throw InvalidMindAction();
        }
        await SharedPage(caller, request.SessionId).CallAsync(request.Text, ct);
        await _sdk.WithCallerTrace(caller.TraceId).WriteAuditAsync(new MistyBerrySdkAuditWriteRequest(
            "browser.mcp", "scroll", "connect", Detail: $"session:{request.SessionId}"), ct);
        return new(request.SessionId, request.OperationId, "scroll", "ok", "", "", null);
    }

    /// <summary>
    /// 人工接管只能撤销请求所指共享, 不能重开
    /// </summary>
    /// <param name="caller">前台账号</param>
    /// <param name="request">明确的扩展目标</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>扩展确认后的接管状态</returns>
    private async Task<McpTakeoverResponseDto> StopSharedAsync(MistyBerryCallerIdentity caller, McpTakeoverRequestDto request,
        CancellationToken ct)
    {
        var tab = SharedPage(caller, request.SessionId);
        await tab.CallAsync("takeover", ct);
        lock (_connectGate)
        {
            tab.Revoke();
            var owner = _peers.FirstOrDefault(p => p.Tab == tab);
            if (owner is not null)
            {
                owner.Tab = null;
            }
        }
        await _sdk.WithCallerTrace(caller.TraceId).WriteAuditAsync(new MistyBerrySdkAuditWriteRequest(
            "browser.mcp", "takeover", "connect", Detail: $"session:{request.SessionId}"), ct);
        return new(request.SessionId, true, request.Reason);
    }

    /// <summary>
    /// 仅为协作容器提供状态与收紧权限的本地通道, 关闭会话时释放监听器
    /// </summary>
    /// <param name="session">单一容器会话</param>
    /// <returns>不接受页面数据或解除接管指令的本地监听任务</returns>
    private static async Task ListenForConnectAsync(Session session)
    {
        using var server = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        session.ConnectListener = server;
        try
        {
            var path = Path.Combine(session.Bridge, "connect.sock");
            server.Bind(new UnixDomainSocketEndPoint(path));
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite);
            }
            server.Listen(4);
            var frame = new byte[1];
            while (!session.Closed)
            {
                using var client = await server.AcceptAsync();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                try
                {
                    if (await client.ReceiveAsync(frame, SocketFlags.None, timeout.Token) == 1 && frame[0] is 83 or 84)
                    {
                        var state = frame[0] == 'T'
                            ? await RunAsync(session, s => Task.FromResult(ChangeTakeover(s, true, "MistyBerry Connect")), timeout.Token)
                            : session.State;
                        frame[0] = state.TakeoverActive ? (byte)'P' : (byte)'C';
                        await client.SendAsync(frame, SocketFlags.None, timeout.Token);
                    }
                }
                catch (Exception ex) when (ex is OperationCanceledException or SocketException or BrowserApiException)
                {
                    // 单次失效消息不得影响后续查询
                }
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException or IOException or UnauthorizedAccessException)
        {
            // 不允许连接失败改变会话权限
        }
    }
}
