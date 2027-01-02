using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 串行调度同一会话的人工操作与自动化操作, 不阻塞其他会话的输入
/// </summary>
internal sealed partial class BrowserSessionManager
{
    /// <summary>
    /// 对会话操作加锁并复核是否在等待期间被销毁
    /// </summary>
    /// <typeparam name="T">操作返回的结果类型</typeparam>
    /// <param name="session">经过账号验证的目标会话</param>
    /// <param name="operation">独占当前会话的异步操作</param>
    /// <param name="ct">排队取消信号</param>
    /// <returns>操作结果, 关闭后不再调用控制器</returns>
    private static async Task<T> RunAsync<T>(Session session, Func<Session, Task<T>> operation, CancellationToken ct)
    {
        await session.Gate.WaitAsync(ct);
        try
        {
            if (session.Closed)
            {
                throw MissingSession();
            }
            return await operation(session);
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <summary>
    /// 限制导航协议与用户信息, 仅为人工空白页允许缺省地址
    /// </summary>
    /// <param name="url">用户或主脑提交的地址</param>
    /// <param name="allowBlank">是否允许空白页</param>
    /// <returns>规范化的绝对地址</returns>
    private static string ValidateUrl(string? url, bool allowBlank)
    {
        if (allowBlank && (string.IsNullOrWhiteSpace(url) || url.Trim() == "about:blank"))
        {
            return "about:blank";
        }
        if (!IpSecurityGuard.TryValidateHttpUrl(url, out var uri))
        {
            throw new BrowserApiException(400, "invalid_url", "仅支持有效的 HTTP 或 HTTPS 网页地址",
                "A valid HTTP or HTTPS URL is required");
        }
        return uri.AbsoluteUri;
    }

    /// <summary>
    /// 导航当前账号的活动标签页并发布最新状态
    /// </summary>
    /// <param name="caller">已验证调用方</param>
    /// <param name="id">活动会话编号</param>
    /// <param name="request">目标地址</param>
    /// <param name="ct">导航取消信号</param>
    /// <returns>导航后的会话快照</returns>
    public Task<BrowserSessionDto> NavigateAsync(
        MistyBerryCallerIdentity caller, string id, BrowserNavigateRequest request, CancellationToken ct = default) =>
        RunAsync(Find(caller, id), async session =>
        {
            if (session.Proxy.Scout is { } scope && !string.Equals(scope.Url, request.Url, StringComparison.Ordinal))
            {
                throw ScoutReader.Invalid();
            }
            if (session.Cdp is CdpPipeClient pipe && await pipe.SyncDesktopTargetAsync(ct))
            {
                session.Snapshot = null;
            }
            await session.Cdp.NavigateAsync(ValidateUrl(request.Url, request.Url?.Trim() == "about:blank"), ct);
            return session.Update();
        }, ct);

    /// <summary>
    /// 分派白名单标签页命令, 主脑活跃期间用户粘贴先开启幕布且不回传剪贴板
    /// </summary>
    /// <param name="caller">已验证调用方</param>
    /// <param name="id">目标会话标识</param>
    /// <param name="request">工具栏动作与可选参数</param>
    /// <param name="ct">命令取消信号</param>
    /// <returns>执行后的标签页与会话状态</returns>
    public Task<BrowserSessionDto> ExecuteActionAsync(
        MistyBerryCallerIdentity caller, string id, BrowserSessionActionRequest request, CancellationToken ct = default) =>
        RunAsync(Find(caller, id), async session =>
        {
            var cdp = session.Cdp;
            if (cdp is CdpPipeClient pipe && await pipe.SyncDesktopTargetAsync(ct))
            {
                session.Snapshot = null;
            }
            switch (request.Action)
            {
                case "current-page":
                    // 仅返回上面已同步的真实活动标签, 不执行导航
                    break;
                case "back":
                    await cdp.GoBackAsync(ct);
                    break;
                case "forward":
                    await cdp.GoForwardAsync(ct);
                    break;
                case "reload":
                    await cdp.ReloadAsync(ct);
                    break;
                case "new-tab":
                    if (session.Proxy.Scout is not null)
                    {
                        throw ScoutReader.Invalid();
                    }
                    await cdp.CreateTabAsync(ValidateUrl(request.Url, allowBlank: true), ct);
                    break;
                case "switch-tab":
                case "close-tab":
                    if (string.IsNullOrWhiteSpace(request.TabId))
                    {
                        throw new BrowserApiException(400, "tab_id_required", "请指定标签页", "A tab ID is required");
                    }
                    if (request.Action == "switch-tab")
                    {
                        await cdp.SwitchTabAsync(request.TabId, ct);
                    }
                    else
                    {
                        await cdp.CloseTabAsync(request.TabId, ct);
                    }
                    break;
                case "paste":
                    if (session.State.MindActive)
                    {
                        ChangeTakeover(session, true, "人工粘贴接管");
                    }
                    await cdp.InsertTextAsync(request.Text ?? "", ct);
                    break;
                default:
                    throw new BrowserApiException(400, "invalid_action", "不支持的浏览器操作", "Unsupported browser action");
            }
            return session.Update();
        }, ct);

    /// <summary>
    /// 由当前账号的人工界面切换隐私幕布, 解除后等待下次观察再恢复主脑状态
    /// </summary>
    /// <param name="caller">显式调用方</param>
    /// <param name="id">目标会话编号</param>
    /// <param name="request">接管状态与原因</param>
    /// <param name="ct">等待控制权的取消令牌</param>
    /// <returns>更新后的接管状态</returns>
    public Task<BrowserSessionDto> SetTakeoverAsync(
        MistyBerryCallerIdentity caller, string id, BrowserTakeoverRequest request, CancellationToken ct = default) =>
        RunAsync(Find(caller, id), session => Task.FromResult(ChangeTakeover(session, request.Active, request.Reason)), ct);

    /// <summary>
    /// 同步撤销主脑活动并清除接管前的语义快照, 广播同一份状态
    /// </summary>
    /// <param name="session">持有操作锁的会话</param>
    /// <param name="active">是否开启隐私幕布</param>
    /// <param name="reason">可选接管原因</param>
    /// <returns>发布的接管状态快照</returns>
    private static BrowserSessionDto ChangeTakeover(Session session, bool active, string? reason)
    {
        if (!session.Collaboration && session.Proxy.Scout is null)
        {
            throw new BrowserApiException(409, "personal_session", "个人浏览不能交给主脑", "Personal browsing cannot be handed to Mind");
        }
        if (!active && session.Proxy.Scout is not null)
        {
            throw new BrowserApiException(409, "scout_return_required", "请到探索舱核对来源后交还",
                "Review the source and return control from Scout Pod");
        }
        if (active)
        {
            session.Snapshot = null;
        }
        return session.Update(state => state with
        {
            TakeoverActive = active,
            TakeoverReason = active ? reason ?? "人工接管" : null,
            MindActive = !active && state.MindActive,
            MindSummary = active ? null : state.MindSummary,
        });
    }
}
