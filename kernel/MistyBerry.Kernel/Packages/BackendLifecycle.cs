using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using MistyBerry.AppSdk;

namespace MistyBerry.Kernel.Packages;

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
    /// <param name="TaskId">显式绑定的业务任务, 为空时不得调用付费渠道</param>
    private sealed record DelegatedCallerEntry(MistyBerryCallerIdentity Identity, long ExpiresAtMs, string? TaskId);

    /// <summary>
    /// 开发预览仅在当前内核实例有效
    /// </summary>
    internal ConcurrentDictionary<string, MistyBerryDevSessionRequest> DevSessions { get; } = new();

    /// <summary>
    /// 仅使用已登记的业务任务编号归集费用, 不持久化任务令牌
    /// </summary>
    /// <param name="app">调用应用</param>
    /// <param name="headers">内核签发的请求身份</param>
    /// <returns>后台任务计费范围, 缺少明确委托时为空</returns>
    internal string? BillingTask(string app, IHeaderDictionary headers)
    {
        var token = headers[MistyBerryAppHost.HeaderDelegatedTaskToken].ToString();
        return ResolveCaller(app, headers) is { AccountId: > 0 } &&
            delegatedCallers.TryGetValue((app, token), out var entry) && entry.TaskId is { Length: > 0 } id
            && id.StartsWith($"task:{app}:", StringComparison.Ordinal) ? id : null;
    }

    /// <summary>
    /// 保存请求期间可核验的活跃调用者
    /// </summary>
    private readonly ConcurrentDictionary<(string App, string Trace), MistyBerryCallerIdentity> callers = new();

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
    /// <param name="taskId">可选且由内核指定的业务任务编号</param>
    internal void RegisterDelegatedCaller(string app, string taskToken, MistyBerryCallerIdentity caller, TimeSpan ttl, string? taskId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(taskToken);
        ArgumentNullException.ThrowIfNull(caller);

        ArgumentOutOfRangeException.ThrowIfLessThan(ttl, TimeSpan.FromMilliseconds(1));
        var safeTtlMs = Math.Min((long)ttl.TotalMilliseconds, 86_400_000L);
        var scoped = caller with { SudoActive = false, TraceId = taskToken };
        delegatedCallers[(app, taskToken)] = new DelegatedCallerEntry(scoped, Now + safeTtlMs, taskId);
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
    internal MistyBerryCallerIdentity? ResolveDelegatedCaller(string app, string? taskToken)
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
    internal MistyBerryCallerIdentity? Caller(string app, string? trace)
    {
        return string.IsNullOrWhiteSpace(trace) ? null : callers.GetValueOrDefault((app, trace));
    }

    /// <summary>
    /// 在单次代理请求内登记不可复用的链路, 即使转发失败也撤销身份
    /// </summary>
    /// <param name="app">已认证应用标识</param>
    /// <param name="caller">网关验证后的用户快照</param>
    /// <param name="forward">仅在本次转发期间接收新链路的回调</param>
    /// <returns>转发完成且在途身份已撤销的任务</returns>
    internal async Task WithCallerAsync(string app, MistyBerryCallerIdentity caller, Func<MistyBerryCallerIdentity, Task> forward)
    {
        var scoped = caller with { TraceId = Guid.NewGuid().ToString("N") };
        callers[(app, scoped.TraceId)] = scoped;
        try
        {
            await forward(scoped).ConfigureAwait(false);
        }
        finally
        {
            callers.TryRemove((app, scoped.TraceId), out _);
        }
    }

    /// <summary>
    /// 只接受一种显式凭据, 拒绝空值, 重复头和混用任务与在途标识的请求
    /// </summary>
    /// <param name="app">经过实例令牌认证的应用</param>
    /// <param name="headers">本次 SDK 请求头</param>
    /// <returns>在途或受托身份, 无有效凭据时返回空值</returns>
    internal MistyBerryCallerIdentity? ResolveCaller(string app, IHeaderDictionary headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        var trace = headers[MistyBerryAppHost.HeaderTraceId];
        var task = headers[MistyBerryAppHost.HeaderDelegatedTaskToken];
        return (trace.Count, task.Count) switch
        {
            (1, 0) => Caller(app, trace[0]),
            (0, 1) => ResolveDelegatedCaller(app, task[0]),
            _ => null,
        };
    }

    /// <summary>
    /// 解析用于成本账本, 票据归属与事件隔离的可核验账号标识 (拒绝信任未验签请求头, 无身份返回 0)
    /// </summary>
    /// <param name="app">软件标识</param>
    /// <param name="headers">请求头集合</param>
    /// <returns>经内核核验的归属账号标识</returns>
    internal long ResolveAttributionAccountId(string app, IHeaderDictionary headers)
    {
        var verified = ResolveCaller(app, headers);
        return verified is { AccountId: > 0 } ? verified.AccountId : 0;
    }

    /// <summary>
    /// 记录最近一次重启和下一次尝试时间
    /// </summary>
    private readonly ConcurrentDictionary<string, (int Delay, long Next)> retries = new();

    /// <summary>
    /// 在备份和回退期间独占软件启动锁并确保进程已退出
    /// </summary>
    /// <param name="appId">已验证的目标软件</param>
    /// <param name="ct">取消信号</param>
    /// <returns>使用结束时允许软件重新启动的停机作用域</returns>
    internal async Task<IDisposable> HoldStoppedAsync(string appId, CancellationToken ct)
    {
        var gate = gates.GetOrAdd(appId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            await RemoveAsync(appId);
            return new PauseScope(() => gate.Release());
        }
        catch
        {
            gate.Release();
            throw;
        }
    }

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
        lock (registry)
        {
            if (appId == RuntimeId && (runtimeCalls > 0 || paused.ContainsKey(appId)))
            {
                throw new MbpkgInstallException(409, "ai_runtime_busy", "AI runtime is processing requests");
            }
            paused[appId] = 1;
        }
        return new PauseScope(() =>
        {
            // 计划内的停机不应让新版本继承上一实例的崩溃退避
            retries.TryRemove(appId, out _);
            paused.TryRemove(appId, out _);
        });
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
            using var response = await client.PostAsync("http://mistyberry-app.local/" + path.TrimStart('/'),
                new StringContent("{}", Encoding.UTF8, "application/json"), timeout.Token);
            response.EnsureSuccessStatusCode();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException or UriFormatException)
        {
            logger.LogWarning(ex, "Application hook failed for {AppId}", appId);
        }
    }

    /// <summary>
    /// 仅内核构造的回调特性, 避免将外部同名请求头作为任务凭据
    /// </summary>
    /// <param name="Token">投递结束即撤销的单次委托标识</param>
    private sealed record CronDelegation(string Token);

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
        // 定时回调只授予应用身份, 不借用当前在线用户或其 Sudo 状态
        var token = Guid.NewGuid().ToString("N");
        var task = new MistyBerryCallerIdentity(0, "cron", null, false, false, token);
        RegisterDelegatedCaller(appId, token, task, TimeSpan.FromMinutes(1));
        ctx.Features.Set(new CronDelegation(token));
        try
        {
            await ProxyHttpAsync(ctx, appId, path, task);
        }
        finally
        {
            RevokeDelegatedCaller(appId, token);
        }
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
        string? query, MistyBerryCallerIdentity caller)
    {
        using var upstream = new ClientWebSocket();
        var ws = upstream.Options;
        ws.SetRequestHeader(MistyBerryAppHost.HeaderAccountId, caller.AccountId.ToString());
        ws.SetRequestHeader(MistyBerryAppHost.HeaderUsername, caller.Username);
        ws.SetRequestHeader(MistyBerryAppHost.HeaderIsAdmin, caller.IsAdmin ? "1" : "0");
        ws.SetRequestHeader(MistyBerryAppHost.HeaderSudoActive, caller.SudoActive ? "1" : "0");
        ws.SetRequestHeader(MistyBerryAppHost.HeaderTraceId, caller.TraceId);
        if (caller.LinuxUid is { } uid)
        {
            ws.SetRequestHeader(MistyBerryAppHost.HeaderLinuxUid, uid.ToString());
        }
        foreach (var protocol in context.WebSockets.WebSocketRequestedProtocols)
        {
            ws.AddSubProtocol(protocol);
        }
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        await upstream.ConnectAsync(new Uri("ws://mistyberry-app.local/" + subPath.TrimStart('/') + query), client, stop.Token);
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
