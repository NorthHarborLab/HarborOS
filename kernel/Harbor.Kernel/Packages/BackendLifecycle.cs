using Harbor.AppSdk;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;

namespace Harbor.Kernel.Packages;

/// <summary>
/// 管理常驻服务的重启策略与开发会话
/// </summary>
public sealed partial class AppProcessSupervisor
{
    /// <summary>
    /// 开发预览仅在当前内核实例有效
    /// </summary>
    internal ConcurrentDictionary<string, HarborDevSessionRequest> DevSessions { get; } = new();

    /// <summary>
    /// 保存请求期间可核验的调用者
    /// </summary>
    private readonly ConcurrentDictionary<(string App, string Trace), HarborCallerIdentity> callers = new();

    /// <summary>
    /// 保存每个软件最近一次已认证的调用者, 供后台任务回退使用
    /// </summary>
    private readonly ConcurrentDictionary<string, HarborCallerIdentity> lastCallers = new();

    /// <summary>
    /// 按请求标识或唯一活跃账号查找调用者
    /// </summary>
    /// <param name="app">软件标识</param>
    /// <param name="trace">调用链路标识</param>
    /// <returns>处理结果</returns>
    internal HarborCallerIdentity? Caller(string app, string? trace)
    {
        if (!string.IsNullOrEmpty(trace))
        {
            return callers.GetValueOrDefault((app, trace));
        }
        var active = callers.Where(pair => pair.Key.App == app).Select(pair => pair.Value)
            .DistinctBy(value => value.AccountId).Take(2).ToArray();
        return active.Length == 1 ? active[0] : null;
    }

    /// <summary>
    /// 查找请求级活跃调用者, 无活跃请求时回退至最近一次已认证调用者
    /// </summary>
    /// <param name="app">软件标识</param>
    /// <param name="trace">调用链路标识</param>
    /// <returns>调用者身份</returns>
    internal HarborCallerIdentity? CallerOrLast(string app, string? trace) =>
        Caller(app, trace) ?? lastCallers.GetValueOrDefault(app);

    /// <summary>
    /// 记录最近一次重启和下一次尝试时间
    /// </summary>
    private readonly Dictionary<string, (int Delay, long Next)> retries = new();

    /// <summary>
    /// 安装期间暂时禁止自动唤醒
    /// </summary>
    private readonly ConcurrentDictionary<string, byte> paused = new();

    /// <summary>
    /// 创建自动恢复调度的作用域
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <returns>处理结果</returns>
    internal IDisposable PauseDaemon(string appId)
    {
        paused[appId] = 1;
        return new PauseScope(() => paused.TryRemove(appId, out _));
    }

    /// <summary>
    /// 结束软件变更后释放暂停标记
    /// </summary>
    /// <param name="resume">恢复后台调度的回调</param>
    private sealed class PauseScope(Action resume) : IDisposable
    {
        /// <summary>
        /// 恢复后台调度
        /// </summary>
        public void Dispose() => resume();
    }

    /// <summary>
    /// 启动已启用的常驻服务并对短时反复退出执行退避
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    private async Task StartDaemonsAsync(CancellationToken ct)
    {
        var ids = await coreDb.QueryListAsync("""
            SELECT app_id FROM installed_apps WHERE enabled=1 AND has_backend=1
            AND json_valid(manifest_json) AND json_extract(manifest_json,'$.backend.lifecycle')='daemon'
            """, r => r.GetString(0), cancellationToken: ct);
        foreach (var id in ids)
        {
            var last = retries.GetValueOrDefault(id);
            if (paused.ContainsKey(id) || last.Next > Now || GetSessionSnapshot(id) != null)
            {
                continue;
            }
            var delay = Now - last.Next > 60000 ? 5 : Math.Clamp(last.Delay * 2, 5, 120);
            try
            {
                await EnsureRunningAsync(id, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Daemon start failed for {AppId}", id);
            }
            retries[id] = (delay, Now + delay * 1000L);
        }
    }

    /// <summary>
    /// 安装或卸载时调用可选的生命周期回调
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <param name="path">目标路径</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    internal async Task HookAsync(string appId, string? path, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }
        try
        {
            await EnsureRunningAsync(appId, ct);
            Instance? instance;
            lock (registry)
            {
                instance = instances.GetValueOrDefault(appId);
            }
            if (instance != null)
            {
                await SendHookAsync(instance.Client, appId, path);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Cannot start hook for {AppId}", appId);
        }
    }

    /// <summary>
    /// 限时调用应用自身的套接字接口
    /// </summary>
    /// <param name="client">套接字客户端</param>
    /// <param name="appId">软件标识</param>
    /// <param name="path">目标路径</param>
    /// <returns>异步任务</returns>
    private async Task SendHookAsync(HttpClient client, string appId, string path)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            using var response = await client.PostAsync("http://harbor-app.local/" + path.TrimStart('/'),
                new StringContent("{}", Encoding.UTF8, "application/json"), timeout.Token);
            response.EnsureSuccessStatusCode();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException or UriFormatException)
        {
            logger.LogWarning(ex, "Application hook failed for {AppId}", appId);
        }
    }

    /// <summary>
    /// 通过应用套接字投递定时任务
    /// </summary>
    /// <param name="appId">软件标识</param>
    /// <param name="path">目标路径</param>
    /// <param name="payload">请求载荷</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    internal async Task RunCronAsync(string appId, string path, string? payload, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(1));
        var ctx = new DefaultHttpContext { RequestAborted = timeout.Token };
        ctx.Request.Method = "POST";
        ctx.Request.ContentType = "application/json";
        using var body = new MemoryStream(Encoding.UTF8.GetBytes(payload ?? "{}"));
        ctx.Request.Body = body;
        ctx.Request.ContentLength = body.Length;
        ctx.Response.Body = Stream.Null;
        await ProxyHttpAsync(ctx, appId, path, new(0, "cron", null, false, false, ctx.TraceIdentifier));
        if (ctx.Response.StatusCode is < 200 or >= 300)
        {
            throw new HttpRequestException("Application callback failed");
        }
    }

    /// <summary>
    /// 使用同一套接字连接器建立双向升级通道
    /// </summary>
    /// <param name="context">HTTP 上下文</param>
    /// <param name="client">套接字客户端</param>
    /// <param name="subPath">后端相对路径</param>
    /// <param name="query">查询条件</param>
    /// <param name="caller">可信账号身份</param>
    /// <returns>异步任务</returns>
    private static async Task ProxyWebSocketAsync(HttpContext context, HttpClient client, string subPath,
        string? query, HarborCallerIdentity caller)
    {
        using var upstream = new ClientWebSocket();
        var ws = upstream.Options;
        ws.SetRequestHeader(HarborAppHost.HeaderAccountId, caller.AccountId.ToString());
        ws.SetRequestHeader(HarborAppHost.HeaderUsername, caller.Username);
        ws.SetRequestHeader(HarborAppHost.HeaderIsAdmin, caller.IsAdmin ? "1" : "0");
        ws.SetRequestHeader(HarborAppHost.HeaderSudoActive, caller.SudoActive ? "1" : "0");
        ws.SetRequestHeader(HarborAppHost.HeaderTraceId, caller.TraceId);
        if (caller.LinuxUid is { } uid)
        {
            ws.SetRequestHeader(HarborAppHost.HeaderLinuxUid, uid.ToString());
        }
        foreach (var protocol in context.WebSockets.WebSocketRequestedProtocols)
        {
            ws.AddSubProtocol(protocol);
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        await upstream.ConnectAsync(new Uri("ws://harbor-app.local/" + subPath.TrimStart('/') + query), client, stop.Token);
        using var downstream = await context.WebSockets.AcceptWebSocketAsync(upstream.SubProtocol);
        var send = RelayAsync(downstream, upstream, stop.Token);
        var receive = RelayAsync(upstream, downstream, stop.Token);
        await Task.WhenAny(send, receive);
        stop.CancelAfter(1000);
        await Task.WhenAll(send, receive).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>
    /// 保留二进制和文本帧的分片边界
    /// </summary>
    /// <param name="source">来源套接字</param>
    /// <param name="target">目标</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>异步任务</returns>
    private static async Task RelayAsync(WebSocket source, WebSocket target, CancellationToken ct)
    {
        var buffer = new byte[65536];
        while (true)
        {
            var frame = await source.ReceiveAsync(buffer.AsMemory(), ct);
            if (frame.MessageType == WebSocketMessageType.Close)
            {
                await target.CloseOutputAsync(source.CloseStatus ?? WebSocketCloseStatus.NormalClosure, source.CloseStatusDescription, ct);
                return;
            }
            await target.SendAsync(buffer.AsMemory(0, frame.Count), frame.MessageType, frame.EndOfMessage, ct);
        }
    }
}
