using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 管理账号私有浏览器单元, 串行处理会话仓装载与封存
/// </summary>
internal sealed partial class BrowserSessionManager : IAsyncDisposable
{
    /// <summary>
    /// 当前应用私有数据与运行模式
    /// </summary>
    private readonly MistyBerryAppRuntime _runtime;

    /// <summary>
    /// 按账号过滤会话仓与授权的私库
    /// </summary>
    private readonly BrowserStore _store;

    /// <summary>
    /// 每次前台调用前显式绑定追踪编号的内核客户端
    /// </summary>
    private readonly IMistyBerryKernelSdkClient _sdk;

    /// <summary>
    /// 管理宿主机隔离单元与桥接目录的客户端
    /// </summary>
    private readonly ISandboxUnitClient _sandboxClient;

    /// <summary>
    /// 仅负责固定容器规格的读取与实例化
    /// </summary>
    private readonly ISelkiesRuntime _selkies;

    /// <summary>
    /// 可选的管道控制器构造器, 输入为单元桥接目录
    /// </summary>
    private readonly Func<string, ICdpSessionController>? _cdpFactory;

    /// <summary>
    /// 可选的出站连接器, 默认使用经校验的套接字连接
    /// </summary>
    private readonly IEgressUpstreamConnector? _egressConnector;

    /// <summary>
    /// 最后一名观看者离开后允许的空闲时长
    /// </summary>
    private readonly TimeSpan _idleTimeout;

    /// <summary>
    /// 所有会话共用的可替换时钟
    /// </summary>
    private readonly Func<DateTimeOffset> _clock;

    /// <summary>
    /// 仅发布已经完成控制器初始化的会话, 查找必须同时匹配账号与编号
    /// </summary>
    private readonly ConcurrentDictionary<(long Account, string Id), Session> _sessions = new();

    /// <summary>
    /// 排斥会话仓启动, 删除和归档, 防止并发覆盖主密钥或已封存数据
    /// </summary>
    private readonly SemaphoreSlim _lifecycle = new(1, 1);

    /// <summary>
    /// 停机开始后拒绝新建单元, 避免清理快照遗漏并发启动
    /// </summary>
    private bool _stopping;

    /// <summary>
    /// 仅记录后台关闭失败的类别, 不记录会话内容
    /// </summary>
    private readonly ILogger<BrowserSessionManager>? _logger;

    /// <summary>
    /// 绑定应用级依赖, 仅在明确的模拟沙箱模式下默认使用模拟控制器
    /// </summary>
    /// <param name="runtime">应用私有数据目录与托管模式</param>
    /// <param name="store">浏览器私库</param>
    /// <param name="sdk">内核能力入口</param>
    /// <param name="sandboxClient">隔离单元客户端</param>
    /// <param name="cdpFactory">可选控制器工厂</param>
    /// <param name="egressConnector">可选的代理连接实现</param>
    /// <param name="idleTimeout">无观看者时的空闲期限, 默认五分钟</param>
    /// <param name="clock">可选的统一时间源</param>
    /// <param name="scoutHandler">仅由离线测试宿主注入的传输工厂</param>
    /// <param name="selkies">可选容器运行环境, 默认根据真实宿主类型创建</param>
    /// <param name="logger">后台回收错误记录器</param>
    public BrowserSessionManager(
        MistyBerryAppRuntime runtime,
        BrowserStore store,
        IMistyBerryKernelSdkClient sdk,
        ISandboxUnitClient sandboxClient,
        Func<string, ICdpSessionController>? cdpFactory = null,
        IEgressUpstreamConnector? egressConnector = null,
        TimeSpan? idleTimeout = null,
        Func<DateTimeOffset>? clock = null,
        Func<HttpMessageHandler>? scoutHandler = null, ISelkiesRuntime? selkies = null,
        ILogger<BrowserSessionManager>? logger = null)
    {
        _logger = logger;
        _scoutHandler = scoutHandler;
        _runtime = runtime;
        _store = store;
        _sdk = sdk;
        _sandboxClient = sandboxClient;
        _selkies = selkies ?? new SelkiesRuntime(sandboxClient);
        _cdpFactory = cdpFactory;
        _egressConnector = egressConnector;
        _idleTimeout = idleTimeout ?? TimeSpan.FromSeconds(300);
        _clock = clock ?? (static () => DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// 汇总当前账号的配置与活动会话, 不因轮询而延长空闲期限
    /// </summary>
    /// <param name="caller">网关验证的调用方</param>
    /// <param name="english">首次创建默认仓时是否采用英文</param>
    /// <param name="ct">请求取消令牌</param>
    /// <returns>当前账号的工作区与宿主机运行条件</returns>
    public async Task<BrowserStateDto> GetStateAsync(MistyBerryCallerIdentity caller, bool english, CancellationToken ct)
    {
        var account = caller.AccountId;
        var probe = BrowserRuntimeProbe.Probe();
        var setting = await _store.GetEngineAsync(account, ct);
        var profiles = await _store.ListProfilesAsync(account, english, ct);
        var sessions = _sessions.Values.Where(s => s.Profile.AccountId == account)
            .Select(s => s.State).OrderByDescending(s => s.LastActiveAt, StringComparer.Ordinal).ToArray();
        return new BrowserStateDto(profiles, sessions,
            await _store.ListBookmarksAsync(account, ct),
            !_sandboxClient.IsRealKernelSandbox || probe.RuntimeAvailable, probe.BrowserBinary,
            !_sandboxClient.IsRealKernelSandbox || probe.XvfbAvailable, setting.Engine, setting.Desktop);
    }

    /// <summary>
    /// 返回指定账号可见的活动会话快照
    /// </summary>
    /// <param name="caller">已验证的前台调用方</param>
    /// <param name="id">会话编号</param>
    /// <returns>当前状态, 跨账号与不存在时统一拒绝</returns>
    public BrowserSessionDto GetSession(MistyBerryCallerIdentity caller, string id) => Find(caller, id).State;

    /// <summary>
    /// 在同一个字典键内核验账号和会话, 禁止回退至其他账号的同名会话
    /// </summary>
    /// <param name="caller">网关身份</param>
    /// <param name="id">会话标识</param>
    /// <returns>当前账号持有的活动会话</returns>
    private Session Find(MistyBerryCallerIdentity caller, string id) =>
        _sessions.TryGetValue((caller.AccountId, id), out var session) ? session : throw MissingSession();

    /// <summary>
    /// 隐藏其他账号的会话存在性
    /// </summary>
    /// <returns>统一的会话缺失错误</returns>
    private static BrowserApiException MissingSession() =>
        new(404, "session_not_found", "未找到指定浏览器会话", "Browser session was not found");

    /// <summary>
    /// 限制会话仓查询与删除的错误信息范围
    /// </summary>
    /// <returns>统一的会话仓缺失错误</returns>
    private static BrowserApiException MissingProfile() =>
        new(404, "profile_not_found", "未找到指定会话仓", "Browser profile was not found");

    /// <summary>
    /// 保留旧归档归属个人模式, 协作使用独立路径及加密关联标识
    /// </summary>
    /// <param name="profile">已校验账号的规范会话仓</param>
    /// <param name="collaboration">是否为主脑协作</param>
    /// <returns>与归档关联的稳定标识</returns>
    private static string VaultId(StoredBrowserProfile profile, bool collaboration) =>
        collaboration ? profile.Id + ".collaboration" : profile.Id;

    /// <summary>
    /// 仅由私库中的规范标识构造归档路径
    /// </summary>
    /// <param name="profile">经过账号校验的会话仓</param>
    /// <param name="collaboration">是否为主脑协作</param>
    /// <returns>账号专属加密文件绝对路径</returns>
    private string VaultPath(StoredBrowserProfile profile, bool collaboration) =>
        Path.Combine(_runtime.DataDir, "vaults", profile.AccountId.ToString(CultureInfo.InvariantCulture), VaultId(profile, collaboration) + ".vault");

    /// <summary>
    /// 在获取生命周期锁后复核会话仓归属, 防止与删除并发
    /// </summary>
    /// <param name="caller">已验证调用方</param>
    /// <param name="request">会话仓与可选初始页面及像素尺寸</param>
    /// <param name="ct">等待或启动取消令牌</param>
    /// <returns>完成管道初始化的浏览器会话</returns>
    public async Task<BrowserSessionDto> StartSessionAsync(
        MistyBerryCallerIdentity caller, BrowserCreateSessionRequest request, CancellationToken ct = default)
    {
        await _lifecycle.WaitAsync(ct);
        try
        {
            var profile = await _store.GetStoredProfileAsync(caller.AccountId, request.ProfileId, ct) ?? throw MissingProfile();
            return (await StartUnitAsync(caller, profile, request, ct)).State;
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// 在生命周期锁内准备私有桥接与代理, 启动失败时回收单元且不覆盖旧归档
    /// </summary>
    /// <param name="caller">提供密钥库与代理追踪上下文的调用方</param>
    /// <param name="profile">已核验归属的会话仓</param>
    /// <param name="request">会话启动配置</param>
    /// <param name="ct">启动取消信号, 不取消失败回收</param>
    /// <param name="scout">可选的临时人工浏览范围</param>
    /// <returns>已注册的会话</returns>
    private async Task<Session> StartUnitAsync(
        MistyBerryCallerIdentity caller, StoredBrowserProfile profile, BrowserCreateSessionRequest request, CancellationToken ct,
        ScoutSource? scout = null)
    {
        if (_stopping)
        {
            throw new BrowserApiException(503, "shutting_down", "浏览器正在停止", "Browser is shutting down");
        }

        if (request.Mode is not ("personal" or "collaboration"))
        {
            throw new BrowserApiException(400, "invalid_session_mode", "不支持的浏览模式", "Unsupported browsing mode");
        }
        var collaboration = request.Mode == "collaboration" && scout is null;
        if (profile.Kind == "authenticated" && _sessions.Values.Any(s => s.Profile.Id == profile.Id &&
            s.Profile.AccountId == profile.AccountId && s.Collaboration == collaboration))
        {
            throw new BrowserApiException(409, "profile_in_use", "已登录会话仓正在使用中", "Authenticated profile is already in use");
        }

        var width = Math.Clamp(request.ViewportWidth ?? 1280, 320, 3840);
        var height = Math.Clamp(request.ViewportHeight ?? 720, 240, 2160);
        var url = ValidateUrl(request.InitialUrl, allowBlank: true);
        var unitId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12));
        var id = "ses_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        var scoped = _sdk.WithCallerTrace(caller.TraceId);
        Portal? portal = null;
        ISessionTransport? transport = null;
        EgressProxyServer? proxy = null;
        var template = scout is null ? await ApprovedTemplateAsync(caller.AccountId, scoped, ct) : null;
        var desktop = template is not null;
        var container = desktop ? new SelkiesContainer(_sdk.ProxyDockerAsync, unitId, personal: !collaboration) : null;
        if (desktop)
        {
            width = Math.Clamp(width & ~1, 640, 2560);
            height = Math.Clamp(height & ~1, 480, 1440);
        }
        var starting = false;
        try
        {
            var bridge = (await _sandboxClient.PrepareBridgeAsync(unitId, ct)).BridgeHostPath;
            var probe = BrowserRuntimeProbe.Probe();
            if (!desktop && _sandboxClient.IsRealKernelSandbox && !probe.RuntimeAvailable)
            {
                throw new BrowserApiException(503, "browser_runtime_unavailable",
                    "宿主机缺少浏览器或 Xvfb 运行环境", "Browser or Xvfb runtime is unavailable");
            }

            var directory = Path.Combine(bridge, "profile");
            foreach (var name in new[] { "profile", "downloads", "uploads" })
            {
                var path = Directory.CreateDirectory(Path.Combine(bridge, name));
                if (OperatingSystem.IsLinux() && _sandboxClient.IsRealKernelSandbox)
                {
                    path.UnixFileMode |= UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute;
                }
            }

            var archive = VaultPath(profile, collaboration);
            if ((collaboration ? profile.CollaborationArchiveName : profile.SealedArchiveName) is not null && !File.Exists(archive))
            {
                throw new BrowserApiException(409, "vault_missing", "会话仓归档缺失", "Profile archive is missing");
            }
            if (profile.Kind == "authenticated" && File.Exists(archive))
            {
                var key = await ProfileVaultCrypto.GetOrCreateMasterKeyAsync(scoped, ct, allowCreate: false);
                try
                {
                    await ProfileVaultCrypto.UnsealFileToDirectoryAsync(
                        archive, directory, key, caller.AccountId, VaultId(profile, collaboration), ct);
                }
                catch (Exception ex) when (ex is CryptographicException or InvalidDataException)
                {
                    throw new BrowserApiException(409, "vault_invalid", "会话仓归档验证失败", "Profile archive verification failed");
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(key);
                }
            }

            proxy = new EgressProxyServer(Path.Combine(bridge, "egress-proxy.sock"), caller.AccountId,
                profile.Id, profile.UpstreamProxyUrl, _store, scoped, _egressConnector, scout);
            proxy.Start();
            if (template is not null && container is not null)
            {
                try
                {
                    if (container.Personal && url != "about:blank")
                    {
                        var path = Path.Combine(bridge, "launch.url");
                        await File.WriteAllTextAsync(path, url + "\n", ct);
                        if (OperatingSystem.IsLinux())
                        {
                            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.GroupRead);
                        }
                    }
                    await _selkies.StartAsync(container, template, bridge, width, height, ct);
                }
                catch
                {
                    await scoped.WriteAuditAsync(new("host.docker", "browser.start", unitId, "failed"), CancellationToken.None);
                    throw;
                }
                await scoped.WriteAuditAsync(new("host.docker", "browser.start", unitId), ct);
            }
            else
            {
                starting = true;
                await _sandboxClient.StartUnitAsync(new IsolatedUnitStartRequest(
                    unitId, "/bin/bash",
                    ["/sandbox-ro/mistyberry-browser-sandbox-init.sh", probe.BrowserBinary ?? "/usr/bin/chromium",
                        width.ToString(CultureInfo.InvariantCulture), height.ToString(CultureInfo.InvariantCulture), url, scout is null ? "desktop" : "scout"],
                    BridgeSubdir: null, ReadOnlyBindSource: BrowserRuntimeProbe.ResolveReadOnlySandboxAssetsDirectory(),
                    Environment: new Dictionary<string, string>
                    {
                        ["DISPLAY"] = ":99", ["HOME"] = "/tmp/browser-home", ["LANG"] = "C.UTF-8",
                        ["XDG_RUNTIME_DIR"] = "/tmp/xdg-runtime",
                    },
                    PrivateNetwork: true, AllowInnerUserNamespaceSandbox: true, PrivateShmSizeMb: 256,
                    MemoryHighMb: 640, MemoryMaxMb: 896, CpuQuotaPercent: 250, TasksMax: 256), ct);
            }

            using var startup = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (desktop)
            {
                startup.CancelAfter(TimeSpan.FromSeconds(45));
            }
            transport = container is { Personal: true }
                ? await PersonalDesktop.ConnectAsync(bridge, startup.Token)
                : _cdpFactory?.Invoke(bridge) ?? (_sandboxClient.IsRealKernelSandbox
                    ? new CdpPipeClient(Path.Combine(bridge, "cdp.sock"), desktop)
                    : new SimulatedCdpSessionController());
            var session = new Session(id, unitId, profile, bridge, transport, proxy, width, height, _clock, container, collaboration);
            if (transport is ICdpSessionController cdp)
            {
                await cdp.InitializeAsync(width, height, url, session.PublishFrame, session.PublishTabs, startup.Token);
            }
            if (scout is not null)
            {
                ChangeTakeover(session, true, "MistyBerry Scout Pod");
            }
            else
            {
                session.Update();
            }
            var portalPath = Path.Combine(bridge, "portal.sock");
            if (scout is null && (_sandboxClient.IsRealKernelSandbox || File.Exists(portalPath)))
            {
                portal = new Portal();
                await portal.Channel.ConnectAsync(new System.Net.Sockets.UnixDomainSocketEndPoint(portalPath), startup.Token);
                session.Portal = portal;
                session.PortalEvents = WatchPortalAsync(session, portal);
            }
            if (!_sessions.TryAdd((caller.AccountId, id), session))
            {
                throw new InvalidOperationException("会话标识冲突");
            }
            if (desktop)
            {
                if (collaboration)
                {
                    _ = ListenForConnectAsync(session);
                }
                _ = CloseOnDesktopExitAsync(session);
            }
            return session;
        }
        catch (Exception failure)
        {
            portal?.Dispose();
            try
            {
                await StopResourcesAsync(transport, proxy, starting ? unitId : null, container);
            }
            finally
            {
                await _sandboxClient.DeleteUnitAsync(unitId, CancellationToken.None);
            }
            if (desktop && !ct.IsCancellationRequested && failure is not BrowserApiException)
            {
                if (transport is not null)
                {
                    throw new BrowserApiException(503, "selkies_chrome_unavailable",
                        "容器已启动，但未能连接 Chrome，请检查容器内的音频服务和 Chrome 沙箱",
                        "The container started but Chrome did not connect. Check the audio service and Chrome sandbox");
                }
                throw SelkiesContainer.Unavailable();
            }
            throw;
        }
    }

    /// <summary>
    /// 停止管道与网络代理, 即使释放异常也通知宿主机停止写入
    /// </summary>
    /// <param name="transport">已创建的会话连接, 可能为空</param>
    /// <param name="proxy">已创建的出站代理, 可能为空</param>
    /// <param name="unitId">已尝试启动的单元编号, 未启动时为空</param>
    /// <param name="container">可选的会话专属容器, 与系统单元互斥</param>
    /// <returns>保留桥接文件供安全封存的停止任务</returns>
    private async Task StopResourcesAsync(ISessionTransport? transport, EgressProxyServer? proxy, string? unitId, SelkiesContainer? container)
    {
        try
        {
            if (transport is not null)
            {
                await transport.DisposeAsync();
            }
        }
        finally
        {
            try
            {
                if (proxy is not null)
                {
                    await proxy.DisposeAsync();
                }
            }
            finally
            {
                if (container is not null)
                {
                    await container.StopAsync();
                }
                // 回收 Chrome 以 0600 创建的文件后再封存, 容器模式也使用内核准备的桥接目录
                if (unitId is not null)
                {
                    await _sandboxClient.StopUnitAsync(unitId, cleanupBridge: false, CancellationToken.None);
                }
            }
        }
    }

    /// <summary>
    /// 浏览器进程结束时串行回收对应实例, 与手动关闭和停机共用同一条清理路径
    /// </summary>
    /// <param name="session">已注册的容器会话</param>
    /// <returns>结束信号与最终清理的任务</returns>
    private async Task CloseOnDesktopExitAsync(Session session)
    {
        await session.Transport.Disconnected;
        await _lifecycle.WaitAsync();
        try
        {
            if (_sessions.TryGetValue((session.Profile.AccountId, session.Id), out var current) && current == session)
            {
                await CloseLockedAsync(session, false, CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError("浏览器退出后清理会话失败 {ErrorType}", ex.GetType().Name);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// 关闭所属会话, 同时到达的关闭请求只会执行一次清理
    /// </summary>
    /// <param name="caller">已验证调用方</param>
    /// <param name="id">会话编号</param>
    /// <param name="ct">仅在进入不可中断的清理前响应取消</param>
    /// <returns>单元销毁完成任务</returns>
    public async Task CloseSessionAsync(MistyBerryCallerIdentity caller, string id, CancellationToken ct = default)
    {
        var session = Find(caller, id);
        await _lifecycle.WaitAsync(ct);
        try
        {
            await CloseLockedAsync(session, false, ct);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// 仅在当前账号正在运行的普通会话内启用或撤销内网, 不改变同仓其他实例
    /// </summary>
    /// <param name="caller">前台用户身份</param>
    /// <param name="id">本次操作绑定的会话</param>
    /// <param name="allow">是否开启内网</param>
    /// <param name="ct">取消本次授权的信号</param>
    /// <returns>授权生效后的会话状态</returns>
    public Task<BrowserSessionDto> SetIntranetAsync(MistyBerryCallerIdentity caller, string id, bool allow, CancellationToken ct) =>
        RunAsync(Find(caller, id), async session =>
        {
            if (session.Proxy.Scout is not null || (allow && !caller.SudoActive))
            {
                throw new BrowserApiException(403, "intranet_denied", "无法授权此会话访问内网", "Intranet access denied");
            }
            if (session.State.IntranetAllowed != allow)
            {
                await _sdk.WithCallerTrace(caller.TraceId).WriteAuditAsync(
                    new MistyBerrySdkAuditWriteRequest("browser.intranet", allow ? "create" : "revoke", id), ct);
                session.Proxy.SetIntranet(allow);
            }
            return session.Update(state => state with { IntranetAllowed = allow });
        }, ct);

    /// <summary>
    /// 在生命周期锁内等待操作完成, 先停机再封存并始终清理明文目录
    /// </summary>
    /// <param name="session">已验证的会话</param>
    /// <param name="idleOnly">是否跳过忙碌或仍有人观看的会话</param>
    /// <param name="ct">等待操作锁的取消信号</param>
    /// <returns>关闭任务, 已移除会话不会重复封存</returns>
    private async Task CloseLockedAsync(Session session, bool idleOnly, CancellationToken ct)
    {
        if (!await session.Gate.WaitAsync(idleOnly ? 0 : Timeout.Infinite, ct))
        {
            return;
        }

        try
        {
            var expired = session.Proxy.Scout is { } scope && scope.ExpiresAt <= _store.NowMs();
            if (idleOnly && !expired && (session.HasViewers || _clock() - session.LastActivity < _idleTimeout))
            {
                return;
            }
            var profile = session.Profile;
            if (!_sessions.TryRemove((profile.AccountId, session.Id), out _))
            {
                return;
            }

            session.Closed = true;
            session.ConnectListener?.Dispose();
            try
            {
                session.Proxy.SetIntranet(false);
                await session.Proxy.DisconnectScoutAsync();
                await session.CloseViewersAsync();
                await StopResourcesAsync(session.Transport, session.Proxy, session.UnitId, session.Container);
                if (profile.Kind == "authenticated")
                {
                    var vault = VaultPath(profile, session.Collaboration);
                    var key = await ProfileVaultCrypto.GetOrCreateMasterKeyAsync(_sdk, allowCreate: !File.Exists(vault));
                    try
                    {
                        await ProfileVaultCrypto.SealDirectoryToFileAsync(Path.Combine(session.Bridge, "profile"),
                            vault, key, profile.AccountId, VaultId(profile, session.Collaboration));
                        await _store.MarkProfileSealedAsync(profile.AccountId, profile.Id, session.Collaboration, Path.GetFileName(vault));
                    }
                    catch (UnauthorizedAccessException)
                    {
                        throw new BrowserApiException(503, "vault_access_denied",
                            "本次会话未能封存，请检查 HostAgent 文件回收权限和会话仓目录权限",
                            "This session was not saved. Check HostAgent file ownership recovery and profile permissions");
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(key);
                    }
                }
            }
            finally
            {
                try
                {
                    session.Portal?.Dispose();
                    await session.PortalEvents;
                }
                finally
                {
                    await _sandboxClient.DeleteUnitAsync(session.UnitId, CancellationToken.None);
                }
            }
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <summary>
    /// 先关闭当前账号下该仓的全部会话, 删除归档和关联授权
    /// </summary>
    /// <param name="caller">经过网关确认的账号</param>
    /// <param name="id">会话仓标识</param>
    /// <param name="ct">获取锁与查询的取消信号</param>
    /// <returns>删除回执, 不存在时返回统一错误</returns>
    public async Task<BrowserDeleteResultDto> DeleteProfileAsync(MistyBerryCallerIdentity caller, string id, CancellationToken ct)
    {
        await _lifecycle.WaitAsync(ct);
        try
        {
            var profile = await _store.GetStoredProfileAsync(caller.AccountId, id, ct) ?? throw MissingProfile();
            foreach (var session in _sessions.Values.Where(s => s.Profile.Id == profile.Id && s.Profile.AccountId == caller.AccountId))
            {
                await CloseLockedAsync(session, false, ct);
            }

            foreach (var vault in new[] { VaultPath(profile, false), VaultPath(profile, true) })
            {
                if (File.Exists(vault))
                {
                    File.Delete(vault);
                }
            }
            var result = await _store.DeleteProfileAsync(caller.AccountId, profile.Id);
            return new BrowserDeleteResultDto(result.Deleted, profile.Id);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// 扫描无观看者的超时单元并在获得操作锁后复核
    /// </summary>
    /// <param name="ct">本轮扫描取消信号</param>
    /// <returns>空闲会话回收任务</returns>
    public Task ReapIdleSessionsOnceAsync(CancellationToken ct = default) => DrainAsync(true, ct);

    /// <summary>
    /// 禁止新建会话并等待当前全部单元退出
    /// </summary>
    /// <param name="ct">进入停机阶段前的取消令牌</param>
    /// <returns>可重复等待的停机清理任务</returns>
    public Task ShutdownAllAsync(CancellationToken ct = default) => DrainAsync(false, ct);

    /// <summary>
    /// 逐一清理单元, 单个归档异常不会阻断其余会话的销毁
    /// </summary>
    /// <param name="idleOnly">是否仅清理超时会话</param>
    /// <param name="ct">等待进入生命周期锁的取消令牌</param>
    /// <returns>全部尝试后汇总失败原因的清理任务</returns>
    private async Task DrainAsync(bool idleOnly, CancellationToken ct)
    {
        await _lifecycle.WaitAsync(ct);
        try
        {
            _stopping |= !idleOnly;
            List<Exception>? errors = null;
            foreach (var session in _sessions.Values)
            {
                try
                {
                    await CloseLockedAsync(session, idleOnly, idleOnly ? ct : CancellationToken.None);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    (errors ??= []).Add(ex);
                }
            }
            if (errors is not null)
            {
                throw new AggregateException(errors);
            }
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// 宿主释放服务时收回生命周期钩子尚未处理的会话
    /// </summary>
    /// <returns>停止和归档完成任务</returns>
    public ValueTask DisposeAsync() => new(ShutdownAllAsync());
}
