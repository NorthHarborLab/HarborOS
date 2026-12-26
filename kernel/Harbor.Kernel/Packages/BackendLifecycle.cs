using System.Collections.Concurrent;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using Harbor.AppSdk;

namespace Harbor.Kernel.Packages;

/// <summary>
/// 管理常驻服务的重启策略, 显式调用身份解析与开发会话
/// </summary>
public sealed partial class AppProcessSupervisor
{
    /// <summary>
    /// 保存受托后台任务的显式绑定身份与有效期
    /// </summary>
    /// <param name="Identity">已降权剥离 Sudo 状态的任务执行身份</param>
    /// <param name="ExpiresAtMs">任务委派过期 UTC 毫秒时间戳</param>
    private sealed record DelegatedCallerEntry(HarborCallerIdentity Identity, long ExpiresAtMs);

    /// <summary>
    /// 开发预览仅在当前内核实例有效
    /// </summary>
    internal ConcurrentDictionary<string, HarborDevSessionRequest> DevSessions { get; } = new();

    /// <summary>
    /// 保存请求期间可核验的活跃调用者
    /// </summary>
    private readonly ConcurrentDictionary<(string App, string Trace), HarborCallerIdentity> callers = new();

    /// <summary>
    /// 保留最近一次已认证调用者记录以兼容代理观测, 绝不作为后台鉴权回退来源
    /// </summary>
    private readonly ConcurrentDictionary<string, HarborCallerIdentity> lastCallers = new();

    /// <summary>
    /// 保存已显式注册的受托后台任务身份映射
    /// </summary>
    private readonly ConcurrentDictionary<(string App, string TaskToken), DelegatedCallerEntry> delegatedCallers = new();

    /// <summary>
    /// 为受托后台任务注册带过期时间的显式调用者身份 (强制剥离 Sudo 提权标记)
    /// </summary>
    /// <param name="app">软件标识</param>
    /// <param name="taskToken">后台任务令牌</param>
    /// <param name="caller">原始已认证调用者</param>
    /// <param name="ttl">委派有效时长</param>
    internal void RegisterDelegatedCaller(string app, string taskToken, HarborCallerIdentity caller, TimeSpan ttl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(taskToken);
        ArgumentNullException.ThrowIfNull(caller);

        var safeTtlMs = Math.Clamp((long)ttl.TotalMilliseconds, 1000L, 86_400_000L);
        var scoped = caller with { SudoActive = false, TraceId = taskToken };
        delegatedCallers[(app, taskToken)] = new DelegatedCallerEntry(scoped, Now + safeTtlMs);
    }

    /// <summary>
    /// 吊销指定的受托后台任务身份绑定
    /// </summary>
    /// <param name="app">软件标识</param>
    /// <param name="taskToken">后台任务令牌</param>
    internal void RevokeDelegatedCaller(string app, string taskToken)
    {
        delegatedCallers.TryRemove((app, taskToken), out _);
    }

    /// <summary>
    /// 按显式受托任务令牌解析未过期的后台任务身份
    /// </summary>
    /// <param name="app">软件标识</param>
    /// <param name="taskToken">后台任务令牌</param>
    /// <returns>有效任务身份或空值</returns>
    internal HarborCallerIdentity? ResolveDelegatedCaller(string app, string? taskToken)
    {
        if (string.IsNullOrWhiteSpace(taskToken))
        {
            return null;
        }

        if (!delegatedCallers.TryGetValue((app, taskToken), out var entry))
        {
            return null;
        }

        if (entry.ExpiresAtMs <= Now)
        {
            delegatedCallers.TryRemove((app, taskToken), out _);
            return null;
        }

        return entry.Identity;
    }

    /// <summary>
    /// 按请求链路标识查找当前在途的活跃调用者 (不回退历史静态账号)
    /// </summary>
    /// <param name="app">软件标识</param>
    /// <param name="trace">调用链路标识</param>
    /// <returns>当前请求对应的调用者或空值</returns>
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
    /// 仅解析活跃在途调用者或显式受托任务身份, 彻底禁止使用历史 lastCallers 隐式回退
    /// </summary>
    /// <param name="app">软件标识</param>
    /// <param name="trace">调用链路标识或受托任务令牌</param>
    /// <returns>可核验调用者身份或空值</returns>
    internal HarborCallerIdentity? CallerOrLast(string app, string? trace) =>
        Caller(app, trace) ?? ResolveDelegatedCaller(app, trace);

    /// <summary>
    /// 从请求头按严格顺序解析可核验调用身份 (在途 TraceId 优先, 其次显式受托任务令牌)
    /// </summary>
    /// <param name="app">软件标识</param>
    /// <param name="headers">请求头集合</param>
    /// <returns>可核验调用者身份或空值</returns>
    internal HarborCallerIdentity? ResolveCaller(string app, IHeaderDictionary headers)
    {
        ArgumentNullException.ThrowIfNull(headers);

        var trace = headers[HarborAppHost.HeaderTraceId].ToString();
        if (!string.IsNullOrWhiteSpace(trace))
        {
            var active = Caller(app, trace);
            if (active is not null)
            {
                return active;
            }
        }

        var taskToken = headers[HarborAppHost.HeaderDelegatedTaskToken].ToString();
        if (!string.IsNullOrWhiteSpace(taskToken))
        {
            var delegated = ResolveDelegatedCaller(app, taskToken);
            if (delegated is not null)
            {
                return delegated;
            }
        }

        return string.IsNullOrWhiteSpace(trace) ? Caller(app, null) : null;
    }

    /// <summary>
    /// 解析用于成本账本与审计归属的账号标识 (优先可核验身份, 其次显式账号头, 无身份返回 0)
    /// </summary>
    /// <param name="app">软件标识</param>
    /// <param name="headers">请求头集合</param>
    /// <returns>归属账号标识</returns>
    internal long ResolveAttributionAccountId(string app, IHeaderDictionary headers)
    {
        var verified = ResolveCaller(app, headers);
        if (verified is { AccountId: > 0 })
        {
            return verified.AccountId;
        }

        if (headers.TryGetValue(HarborAppHost.HeaderAccountId, out var rawAccountId) &&
            long.TryParse(rawAccountId.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed > 0)
        {
            return parsed;
        }

        return 0;
    }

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
