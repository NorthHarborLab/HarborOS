using System.Text.Json;
using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 在会话操作锁内执行主脑观察, 交互校验与人工移交
/// </summary>
internal sealed partial class BrowserSessionManager
{
    /// <summary>
    /// 在读取页面或检查任何操作参数前阻止主脑访问已接管会话
    /// </summary>
    /// <param name="session">当前账号的目标会话</param>
    private static void RequireMindAccess(Session session)
    {
        if (!session.Collaboration && session.Proxy.Scout is null)
        {
            throw MissingSession();
        }
        if (session.Proxy.Scout is not null || session.State.TakeoverActive)
        {
            throw new BrowserApiException(423, "privacy_curtain_active",
                "当前会话已开启人工接管与隐私幕布, 禁止主脑截图, 读取语义树或执行交互",
                "Privacy Curtain is active during human takeover; Mind observation and interaction are blocked");
        }
    }

    /// <summary>
    /// 优先复核显式会话的隐私幕布, 缺省时在生命周期锁内按账号和仓复用或创建
    /// </summary>
    /// <param name="caller">网关验证的账号</param>
    /// <param name="request">观察动作与会话仓选择</param>
    /// <param name="ct">查库与启动取消信号</param>
    /// <returns>本账号内匹配目标仓的活动会话</returns>
    private async Task<Session> ResolveObservationAsync(MistyBerryCallerIdentity caller, McpObserveRequestDto request, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(request.SessionId))
        {
            var target = Find(caller, request.SessionId);
            RequireMindAccess(target);
            var owned = await _store.ResolveProfileForMcpAsync(caller.AccountId, request.ProfileId, request.ProfileKind, ct);
            if (target.Profile.Id != owned.Id)
            {
                throw MissingSession();
            }
            return target;
        }

        await _lifecycle.WaitAsync(ct);
        try
        {
            var profile = await _store.ResolveProfileForMcpAsync(caller.AccountId, request.ProfileId, request.ProfileKind, ct);
            var current = _sessions.Values.Where(s => s.Collaboration && s.Profile.AccountId == caller.AccountId && s.Profile.Id == profile.Id)
                .OrderByDescending(s => s.State.LastActiveAt, StringComparer.Ordinal).FirstOrDefault();
            if (current is not null)
            {
                RequireMindAccess(current);
                return current;
            }
            if (request.Action == "navigate")
            {
                ValidateUrl(request.Url, allowBlank: false);
            }
            else if (request.Action is not ("snapshot" or "screenshot"))
            {
                throw InvalidMindAction();
            }
            return await StartUnitAsync(caller, profile, new BrowserCreateSessionRequest(profile.Id, Mode: "collaboration"), ct);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// 统一报告不在白名单中的自动化请求
    /// </summary>
    /// <returns>本地化的参数错误</returns>
    private static BrowserApiException InvalidMindAction() =>
        new(400, "invalid_action", "不支持的主脑浏览器动作", "Unsupported browser automation action");

    /// <summary>
    /// 主脑使用页面坐标, 只有容器中的原生 Chrome 需要额外查询网页区域
    /// </summary>
    /// <param name="session">持有操作锁的当前会话</param>
    /// <param name="ct">度量查询取消令牌</param>
    /// <returns>当前网页的可见宽高和缩放倍率</returns>
    private static Task<(int Width, int Height, double Zoom)> PageViewportAsync(Session session, CancellationToken ct) =>
        session.Container is not null && session.Cdp is CdpPipeClient pipe
            ? pipe.DesktopViewportAsync(ct)
            : Task.FromResult((session.State.ViewportWidth, session.State.ViewportHeight, 1d));

    /// <summary>
    /// 按当前标签页的地址与视口清洗新获取的语义树
    /// </summary>
    /// <param name="session">持有控制锁的活动会话</param>
    /// <param name="ct">控制管道取消信号</param>
    /// <returns>带随机边界和稳定节点标识的快照</returns>
    private static async Task<SanitizedAxSnapshot> SnapshotAsync(Session session, CancellationToken ct)
    {
        var nodes = await session.Cdp.GetRawAxNodesAsync(ct);
        var tabs = session.Cdp.GetTabState();
        var page = await PageViewportAsync(session, ct);
        return AxTreeSanitizer.Sanitize(tabs.CurrentUrl, tabs.Title, page.Width, page.Height, nodes);
    }

    /// <summary>
    /// 受隐私幕布保护的导航和观察, 截图请求不额外读取语义内容
    /// </summary>
    /// <param name="caller">网关调用方</param>
    /// <param name="request">目标会话仓和观察动作</param>
    /// <param name="ct">操作取消令牌</param>
    /// <returns>带会话编号的清洗快照或图像载荷</returns>
    public async Task<McpObserveResponseDto> McpObserveAsync(
        MistyBerryCallerIdentity caller, McpObserveRequestDto request, CancellationToken ct = default)
    {
        if (request.SessionId is { } id && id.StartsWith("ext_", StringComparison.Ordinal))
        {
            if (request.ProfileId != id || request.ProfileKind != "authenticated" || request.Action != "snapshot")
            {
                throw MissingSession();
            }
            var text = await SharedPage(caller, id).CallAsync("snapshot", ct);
            var chunks = new List<RawAxNodeInput>();
            for (var start = 0; start < text.Length;)
            {
                var end = Math.Min(start + 400, text.Length);
                if (end < text.Length && char.IsHighSurrogate(text[end - 1]))
                {
                    end--;
                }
                chunks.Add(new RawAxNodeInput("text", "StaticText", text[start..end], null, 0, 0, 1, 1, false, false, false, 0));
                start = end;
            }
            var snapshot = AxTreeSanitizer.Sanitize("about:blank", "", 1, 1, chunks);
            return new McpObserveResponseDto(id, id, "authenticated", "", "", snapshot.WrappedSnapshot, null, null, snapshot.Nonce, []);
        }
        var target = await ResolveObservationAsync(caller, request, ct);
        return await RunAsync(target, async session =>
        {
            RequireMindAccess(session);
            if (session.Cdp is CdpPipeClient pipe && await pipe.SyncDesktopTargetAsync(ct))
            {
                session.Snapshot = null;
            }
            string? image = null;
            string? mime = null;
            SanitizedAxSnapshot? snapshot = null;
            switch (request.Action)
            {
                case "navigate":
                    await session.Cdp.NavigateAsync(ValidateUrl(request.Url, allowBlank: false), ct);
                    goto case "snapshot";
                case "snapshot":
                    snapshot = await SnapshotAsync(session, ct);
                    session.Snapshot = snapshot;
                    break;
                case "screenshot":
                    var capture = await session.Cdp.CaptureScreenshotAsync(ct);
                    image = Convert.ToBase64String(capture.ImageBytes);
                    mime = capture.MimeType;
                    break;
                default:
                    throw InvalidMindAction();
            }

            var state = session.Update(s => s with { MindActive = true, MindSummary = request.Action });
            var sdk = _sdk.WithCallerTrace(caller.TraceId);
            await TryNotifyAsync(() => sdk.SetCompanionStateAsync(
                new MistyBerrySdkCompanionStateRequest("working", $"MistyBerry Browser · {request.Action}"), ct: ct));
            return new McpObserveResponseDto(session.Id, session.Profile.Id, session.Profile.Kind, state.CurrentUrl,
                state.Title, snapshot?.WrappedSnapshot, image, mime, snapshot?.Nonce,
                snapshot?.Entries.Select(n => new McpObserveNodeRefDto(n.RefId, n.Role, n.CleanName, n.NodeDigest,
                    n.CenterX, n.CenterY)).ToArray() ?? []);
        }, ct);
    }

    /// <summary>
    /// 对引用消失, 目标替换与遮罩命中统一拒绝
    /// </summary>
    /// <returns>禁止派发输入的冲突错误</returns>
    private static BrowserApiException TargetChanged() =>
        new(409, "clickjacking_detected",
            "目标页面元素摘要或顶层命中节点已发生变更, 疑似动态遮罩点击劫持, 已拒绝执行",
            "Element digest or top hit-test target changed; blocked potential dynamic overlay clickjacking");

    /// <summary>
    /// 重新采集可见节点, 逐一确认引用, 指纹与浏览器顶层命中结果
    /// </summary>
    /// <param name="session">正在独占交互的会话</param>
    /// <param name="request">含观察指纹的操作</param>
    /// <param name="ct">读取或命中测试的取消令牌</param>
    /// <returns>当前页面已核验的节点</returns>
    private static async Task<SanitizedAxNodeEntry> ValidateTargetAsync(Session session, McpInteractRequestDto request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RefId) || request.ExpectedNodeDigest is not { Length: 64 } digest ||
            !digest.All(char.IsAsciiHexDigit))
        {
            throw new BrowserApiException(400, "invalid_node_reference", "请提供目标引用与完整的节点摘要",
                "A refId and a 64-character hexadecimal expectedNodeDigest are required");
        }

        var fresh = await SnapshotAsync(session, ct);
        var node = fresh.Entries.FirstOrDefault(n => n.RefId == request.RefId);
        var previous = session.Snapshot?.Entries.FirstOrDefault(n => n.RefId == request.RefId);
        if (node is null || previous is null || previous.NodeDigest != node.NodeDigest ||
            previous.BackendNodeId != node.BackendNodeId || !string.Equals(node.NodeDigest, digest, StringComparison.OrdinalIgnoreCase) ||
            !await session.Cdp.VerifyHitTargetAsync(node.CenterX, node.CenterY, node.BackendNodeId, ct))
        {
            throw TargetChanged();
        }
        return node;
    }

    /// <summary>
    /// 敏感动作须同时具备内核核销标记与票据编号, 单独提交编号不能代替审批
    /// </summary>
    /// <param name="sdk">绑定当前请求追踪编号的客户端</param>
    /// <param name="request">交互动作与内核传入的批准凭据</param>
    /// <param name="url">当前活动页地址</param>
    /// <param name="node">通过实时命中测试的节点</param>
    /// <param name="ct">提交提议的取消信号</param>
    /// <returns>无需审批或已确认时返回的完成任务</returns>
    private async Task RequireApprovalAsync(IMistyBerryKernelSdkClient sdk, McpInteractRequestDto request,
        string url, SanitizedAxNodeEntry node, CancellationToken ct)
    {
        if (!AxTreeSanitizer.IsSensitiveInteraction(url, request.Action, request.Sensitivity, node, out var reason) ||
            (request.ConsentVerified && !string.IsNullOrWhiteSpace(request.ConsentId)))
        {
            return;
        }

        try
        {
            await sdk.SubmitCompanionProposalAsync(new MistyBerrySdkCompanionProposalRequest(
                DedupeKey: $"browser-sensitive:{request.OperationId}", Kind: "warning",
                Title: "MistyBerry Browser 敏感操作待确认", Summary: $"{reason} ({IpSecurityGuard.SanitizeUrlForAudit(url)})",
                TtlSeconds: 900), ct: ct);
        }
        catch (MistyBerrySdkException ex) when (!_runtime.IsKernelHosted && ex.StatusCode is 403 or 404 or 501)
        {
            // 独立开发环境缺少伴生能力也不得放行敏感动作
        }
        throw new BrowserApiException(403, "sensitive_approval_required", $"敏感网页操作需人工治理批准: {reason}",
            $"Sensitive browser action requires human governance approval: {reason}");
    }

    /// <summary>
    /// 通过校验后分派主脑指针与点击, 鼠标移入触发页面变化时再次阻断
    /// </summary>
    /// <param name="session">持有操作锁的活动会话</param>
    /// <param name="node">通过治理校验的目标</param>
    /// <param name="request">已审核动作与可选输入</param>
    /// <param name="url">审批时使用的页面地址</param>
    /// <param name="ct">操作取消信号</param>
    /// <returns>目标交互完成任务</returns>
    private static async Task ClickAsync(Session session, SanitizedAxNodeEntry node, McpInteractRequestDto request,
        string url, CancellationToken ct)
    {
        var x = node.CenterX;
        var y = node.CenterY;
        var cdp = session.Cdp;
        var page = await PageViewportAsync(session, ct);
        var top = Math.Max(0, session.State.ViewportHeight - page.Height * page.Zoom);
        session.Broadcast(JsonSerializer.SerializeToUtf8Bytes(
            new BrowserWsMindCursorEnvelopeDto("mind_cursor", x * page.Zoom, top + y * page.Zoom, request.Action),
            BrowserJsonContext.Default.BrowserWsMindCursorEnvelopeDto));
        await cdp.DispatchMouseAsync("mouseMoved", x, y, "none", 0, 0, 0, 0, ct);
        if (!await cdp.VerifyHitTargetAsync(x, y, node.BackendNodeId, ct) || cdp.GetTabState().CurrentUrl != url)
        {
            throw TargetChanged();
        }
        await cdp.DispatchMouseAsync("mousePressed", x, y, "left", 1, 0, 0, 0, ct);
        await cdp.DispatchMouseAsync("mouseReleased", x, y, "left", 1, 0, 0, 0, ct);
        if (request.Action == "type")
        {
            await cdp.InsertTextAsync(request.Text ?? "", ct);
        }
    }

    /// <summary>
    /// 在隐私与治理检查后执行一次页面交互, 审计仅记录动作和去参地址
    /// </summary>
    /// <param name="caller">显式调用方</param>
    /// <param name="request">当前账号下的页面交互请求</param>
    /// <param name="ct">管道与内核请求取消信号</param>
    /// <returns>交互完成后的清洗语义快照</returns>
    public Task<McpInteractResponseDto> McpInteractAsync(
        MistyBerryCallerIdentity caller, McpInteractRequestDto request, CancellationToken ct = default)
    {
        if (request.SessionId.StartsWith("ext_", StringComparison.Ordinal))
        {
            return ScrollSharedAsync(caller, request, ct);
        }
        var target = Find(caller, request.SessionId);
        RequireMindAccess(target);
        return RunAsync(target, async session =>
        {
            RequireMindAccess(session);
            if (session.Cdp is CdpPipeClient pipe && await pipe.SyncDesktopTargetAsync(ct))
            {
                session.Snapshot = null;
            }
            var sdk = _sdk.WithCallerTrace(caller.TraceId);
            var cdp = session.Cdp;
            var url = cdp.GetTabState().CurrentUrl;
            switch (request.Action)
            {
                case "scroll":
                    var delta = string.Equals(request.Text, "up", StringComparison.OrdinalIgnoreCase) ? -360 : 360;
                    var page = await PageViewportAsync(session, ct);
                    await cdp.DispatchMouseAsync("mouseWheel", page.Width / 2.0,
                        page.Height / 2.0, "none", 0, 0, delta, 0, ct);
                    break;
                case "click":
                case "type":
                case "submit_sensitive":
                    var node = await ValidateTargetAsync(session, request, ct);
                    url = cdp.GetTabState().CurrentUrl;
                    await RequireApprovalAsync(sdk, request, url, node, ct);
                    await ClickAsync(session, node, request, url, ct);
                    break;
                default:
                    throw InvalidMindAction();
            }

            await sdk.WriteAuditAsync(new MistyBerrySdkAuditWriteRequest("browser.mcp", request.Action,
                IpSecurityGuard.SanitizeUrlForAudit(url), Detail: $"session:{session.Id}"), ct);
            session.Snapshot = await SnapshotAsync(session, ct);
            var state = session.Update(s => s with { MindActive = true, MindSummary = request.Action });
            return new McpInteractResponseDto(session.Id, request.OperationId, request.Action, "ok",
                state.CurrentUrl, state.Title, session.Snapshot.WrappedSnapshot);
        }, ct);
    }

    /// <summary>
    /// 先锁定隐私幕布再通知桌面用户, 通知不可用时保持锁定
    /// </summary>
    /// <param name="caller">经过网关验证的调用方</param>
    /// <param name="request">接管目标和原因</param>
    /// <param name="ct">操作取消信号</param>
    /// <returns>已生效的人工接管回执</returns>
    public Task<McpTakeoverResponseDto> McpTakeoverAsync(
        MistyBerryCallerIdentity caller, McpTakeoverRequestDto request, CancellationToken ct = default) =>
        request.SessionId.StartsWith("ext_", StringComparison.Ordinal)
            ? StopSharedAsync(caller, request, ct)
            : RunAsync(Find(caller, request.SessionId), async session =>
        {
            if (!session.Collaboration || session.Proxy.Scout is not null)
            {
                throw MissingSession();
            }
            var state = ChangeTakeover(session, true, request.Reason);
            var reason = state.TakeoverReason!;
            var sdk = _sdk.WithCallerTrace(caller.TraceId);
            var title = "MistyBerry Browser 请求人工接管";
            await TryNotifyAsync(() => sdk.SubmitCompanionProposalAsync(
                new MistyBerrySdkCompanionProposalRequest($"browser-takeover:{session.Id}", "warning", title, reason, 900), ct: ct));
            await TryNotifyAsync(() => sdk.SendNotificationAsync(new MistyBerrySdkNotificationRequest(title, reason), ct));
            return new McpTakeoverResponseDto(session.Id, true, reason);
        }, ct);

    /// <summary>
    /// 隔离可选伴生提示的传输或能力异常, 保留请求取消语义
    /// </summary>
    /// <param name="send">本次可选提示的发送操作</param>
    /// <returns>单次提示尝试任务</returns>
    private static async Task TryNotifyAsync(Func<Task> send)
    {
        try
        {
            await send();
        }
        catch (Exception ex) when (ex is MistyBerrySdkException or HttpRequestException)
        {
            // 提示失败不改变已生效的浏览器权限
        }
    }
}
