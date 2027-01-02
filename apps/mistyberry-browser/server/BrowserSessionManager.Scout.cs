using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using MistyBerry.AppSdk;

namespace MistyBerry.Browser.Server;

/// <summary>
/// 仅从前台用户入口授权一次外部读取或临时人工浏览, 所有内容都作为不可信数据
/// </summary>
internal sealed partial class BrowserSessionManager
{
    /// <summary>
    /// 固定数量的分区锁保护账号资料的读改写, 避免为每个来访账号常驻对象
    /// </summary>
    private readonly SemaphoreSlim[] _scoutLocks = Enumerable.Range(0, 32).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    /// <summary>
    /// 尚未完成的读取, 允许撤权时立即中断
    /// </summary>
    private readonly ConcurrentDictionary<(long, string), CancellationTokenSource> _scoutReads = new();

    /// <summary>
    /// 仅由测试宿主设置的离线传输工厂
    /// </summary>
    private readonly Func<HttpMessageHandler>? _scoutHandler;

    /// <summary>
    /// 隐藏其他账号的授权和资料是否存在
    /// </summary>
    /// <returns>统一的未找到错误</returns>
    private static BrowserApiException MissingScoutItem() =>
        new(404, "scout_not_found", "未找到授权或资料", "Source or item not found");

    /// <summary>
    /// 针对当前账号发起指定操作, 网络读取前持久化预扣, 网络等待不阻塞撤权
    /// </summary>
    /// <param name="caller">当前前台用户</param>
    /// <param name="command">单次用户指令</param>
    /// <param name="ct">当前请求取消信号</param>
    /// <returns>最新探索资料和仍在运行的人工会话</returns>
    internal async Task<ScoutState> ScoutAsync(MistyBerryCallerIdentity caller, ScoutCommand command, CancellationToken ct)
    {
        var account = caller.AccountId;
        var gate = _scoutLocks[account % _scoutLocks.Length];
        await gate.WaitAsync(ct);
        try
        {
            var journal = await _store.ReadScoutAsync(account, ct);
            var current = _sessions.Values.FirstOrDefault(s => s.Profile.AccountId == account && s.Proxy.Scout is not null);
            if (command.Action == "list")
            {
                return new ScoutState(journal, current?.State);
            }
            var now = _store.NowMs();
            var id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            switch (command.Action)
            {
                case "allow":
                    var url = ScoutReader.Validate(command.Url).AbsoluteUri;
                    if (command.Kind is not ("feed" or "api" or "page") || command.IntervalMinutes is < 1 or > 720 ||
                        command.Budget is < 1 or > 24 || journal.Sources.Count >= 8 || journal.Sources.Any(s => s.Url == url))
                    {
                        throw ScoutReader.Invalid();
                    }
                    await AuditScoutAsync(caller, command.Action, id, ct);
                    journal.Sources.Insert(0, new ScoutSource(id, url, command.Kind, command.IntervalMinutes,
                        command.Budget, now + 86_400_000));
                    break;

                case "share":
                    journal.Inbox.Insert(0, PrepareShare(command, journal, id, now));
                    await AuditScoutAsync(caller, command.Action, id, ct);
                    break;

                case "forget":
                    if (journal.Inbox.RemoveAll(x => x.Id == command.Id) == 0)
                    {
                        throw MissingScoutItem();
                    }
                    break;

                case "revoke":
                    var removed = journal.Sources.SingleOrDefault(x => x.Id == command.Id) ?? throw MissingScoutItem();
                    journal.Sources.Remove(removed);
                    if (_scoutReads.TryGetValue((account, removed.Id), out var pending))
                    {
                        await pending.CancelAsync();
                    }
                    await _store.SaveScoutAsync(account, journal, CancellationToken.None);
                    if (current?.Proxy.Scout?.Id == removed.Id)
                    {
                        await CloseScoutAsync(current);
                        current = null;
                    }
                    await AuditScoutAsync(caller, command.Action, removed.Id, ct);
                    return new ScoutState(journal, current?.State);

                case "read":
                case "verify":
                case "open":
                    var source = ReserveScout(journal, command, current, now);
                    await AuditScoutAsync(caller, command.Action, source.Id, ct);
                    await _store.SaveScoutAsync(account, journal, ct);
                    if (source.Kind == "page")
                    {
                        current = await StartScoutAsync(caller, source, ct);
                    }
                    else
                    {
                        journal = await FetchScoutAsync(account, source, gate, ct);
                    }
                    return new ScoutState(journal, current?.State);

                case "collect":
                    if (current is null || current.Id != command.SessionId || current.Proxy.Scout?.Id != command.Id)
                    {
                        throw MissingSession();
                    }
                    try
                    {
                        await AuditScoutAsync(caller, command.Action, current.Proxy.Scout!.Id, ct);
                        var evidence = await RunAsync(current, session => CollectScoutAsync(session, ct), ct);
                        RecordScout(journal, current.Proxy.Scout.Id, evidence);
                    }
                    finally
                    {
                        await CloseScoutAsync(current);
                    }
                    current = null;
                    break;

                default:
                    throw ScoutReader.Invalid();
            }

            await _store.SaveScoutAsync(account, journal, ct);
            return new ScoutState(journal, current?.State);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// 仅审计动作与不含地址和正文的随机授权编号
    /// </summary>
    /// <param name="caller">当前前台用户</param>
    /// <param name="action">固定的动作</param>
    /// <param name="id">资料或授权编号</param>
    /// <param name="ct">取消信号</param>
    /// <returns>审计写入任务</returns>
    private Task AuditScoutAsync(MistyBerryCallerIdentity caller, string action, string id, CancellationToken ct) =>
        _sdk.WithCallerTrace(caller.TraceId).WriteAuditAsync(new MistyBerrySdkAuditWriteRequest("browser.scout", action, id), ct);

    /// <summary>
    /// 仅整理明确选择的文字, 链接或受限截图, 不读取设备历史或请求分享中的网址
    /// </summary>
    /// <param name="command">用户选择的内容</param>
    /// <param name="journal">检查配额的当前资料</param>
    /// <param name="id">本次分享编号</param>
    /// <param name="now">本次接收时间</param>
    /// <returns>本地待保存的单条资料</returns>
    private static ScoutShare PrepareShare(ScoutCommand command, ScoutJournal journal, string id, long now)
    {
        var text = command.Text?.Trim().ReplaceLineEndings("\n") ?? "";
        if (text.Length > 4000 || journal.Inbox.Count >= 24)
        {
            throw TooLarge();
        }
        if (command.Kind == "image")
        {
            var image = command.Image;
            if (image is null || image.Length > 700_000 || journal.Inbox.Count(s => s.Kind == "image") >= 4)
            {
                throw TooLarge();
            }
            var bytes = new byte[Math.Min(512 * 1024, image.Length / 4 * 3)];
            if (!Convert.TryFromBase64String(image, bytes, out var count) || count < 16 ||
                bytes[0] != 255 || bytes[1] != 216 || bytes[2] != 255 || bytes[count - 2] != 255 || bytes[count - 1] != 217)
            {
                throw ScoutReader.Invalid();
            }
            return new ScoutShare(id, "image", now, text, Convert.ToBase64String(bytes, 0, count));
        }
        if (text.Length == 0 || command.Kind is not ("text" or "link") || command.Image is not null ||
            (command.Kind == "link" && !IpSecurityGuard.TryValidateHttpUrl(text, out _)))
        {
            throw ScoutReader.Invalid();
        }
        return new ScoutShare(id, command.Kind, now, text, null);
    }

    /// <summary>
    /// 原子检查访问间隔, 总次数与动作范围, 失败不退还已经使用的网络尝试
    /// </summary>
    /// <param name="journal">当前用户资料</param>
    /// <param name="command">请求的单次动作</param>
    /// <param name="current">当前正在人工浏览的会话</param>
    /// <param name="now">检查时间戳</param>
    /// <returns>已扣额度的授权</returns>
    private static ScoutSource ReserveScout(ScoutJournal journal, ScoutCommand command, Session? current, long now)
    {
        var source = journal.Sources.SingleOrDefault(x => x.Id == command.Id) ?? throw MissingScoutItem();
        var expected = source.Kind == "page" ? "open" : source.First is null ? "read" : "verify";
        if (command.Action != expected || (expected == "open" && current is not null))
        {
            throw ScoutReader.Invalid();
        }
        if (source.NextAt > now || source.Remaining <= 0 || source.ExpiresAt <= now)
        {
            throw new BrowserApiException(429, "scout_limit", "未到读取时间、次数已用完或授权已过期",
                "Not due yet, budget used up or permission expired");
        }
        var reserved = source with { Remaining = source.Remaining - 1, NextAt = now + source.IntervalMinutes * 60_000 };
        journal.Sources[journal.Sources.IndexOf(source)] = reserved;
        return reserved;
    }

    /// <summary>
    /// 释放账号锁等待网络并在返回后重新获取授权, 拒绝写入已撤回或到期的结果
    /// </summary>
    /// <param name="account">账号编号</param>
    /// <param name="source">已扣额度的来源</param>
    /// <param name="gate">当前持有的账号分区锁</param>
    /// <param name="ct">请求中断信号</param>
    /// <returns>完成时重新加载的账号资料</returns>
    private async Task<ScoutJournal> FetchScoutAsync(long account, ScoutSource source, SemaphoreSlim gate, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(TimeSpan.FromMilliseconds(Math.Clamp(source.ExpiresAt - _store.NowMs(), 0, 12_000)));
        if (!_scoutReads.TryAdd((account, source.Id), stop))
        {
            throw ScoutReader.Invalid();
        }

        ScoutEvidence evidence;
        gate.Release();
        try
        {
            evidence = await ScoutReader.ReadAsync(source, _store.NowMs, _scoutHandler, stop.Token);
        }
        finally
        {
            await gate.WaitAsync(CancellationToken.None);
            _scoutReads.TryRemove((account, source.Id), out _);
        }
        var journal = await _store.ReadScoutAsync(account, ct);
        RecordScout(journal, source.Id, evidence);
        await _store.SaveScoutAsync(account, journal, ct);
        return journal;
    }

    /// <summary>
    /// 首次保存基准资料, 后续复核即使冲突也保留基准
    /// </summary>
    /// <param name="journal">用户当前资料</param>
    /// <param name="id">本次读取的原始授权编号</param>
    /// <param name="evidence">读取的证据</param>
    private void RecordScout(ScoutJournal journal, string id, ScoutEvidence evidence)
    {
        var index = journal.Sources.FindIndex(x => x.Id == id && x.ExpiresAt > _store.NowMs());
        if (index < 0)
        {
            throw MissingScoutItem();
        }
        var source = journal.Sources[index];
        journal.Sources[index] = source.First is null ? source with { First = evidence } : source with { Latest = evidence };
    }

    /// <summary>
    /// 只为指定用户开启无凭据的隔离浏览, 网络始终由人工掌控且最多十分钟
    /// </summary>
    /// <param name="caller">当前用户</param>
    /// <param name="source">已经扣减次数的来源</param>
    /// <param name="ct">取消信号</param>
    /// <returns>自创建起即处于隐私幕布下的临时会话</returns>
    private async Task<Session> StartScoutAsync(MistyBerryCallerIdentity caller, ScoutSource source, CancellationToken ct)
    {
        await _lifecycle.WaitAsync(ct);
        try
        {
            var now = _store.NowMs();
            if (source.ExpiresAt <= now)
            {
                throw MissingScoutItem();
            }
            var profile = new StoredBrowserProfile("scout_" + source.Id, caller.AccountId,
                "MistyBerry Scout Pod", "anonymous", null, null, now);
            return await StartUnitAsync(caller, profile, new BrowserCreateSessionRequest(profile.Id, source.Url), ct,
                source with { ExpiresAt = Math.Min(source.ExpiresAt, now + 600_000) });
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// 断开全部隧道后复核原始地址, 只提取可见静态文字, 不记录表单值
    /// </summary>
    /// <param name="session">已经锁定的临时会话</param>
    /// <param name="ct">取消信号</param>
    /// <returns>离线取证结果</returns>
    private async Task<ScoutEvidence> CollectScoutAsync(Session session, CancellationToken ct)
    {
        var scope = session.Proxy.Scout ?? throw MissingSession();
        await session.Proxy.DisconnectScoutAsync();
        if (scope.ExpiresAt <= _store.NowMs() || !session.State.TakeoverActive ||
            session.Cdp.GetTabState().CurrentUrl != scope.Url)
        {
            throw MissingScoutItem();
        }
        var snapshot = await SnapshotAsync(session, ct);
        var text = string.Join('\n', snapshot.Entries
            .Where(x => x.Role is "StaticText" or "heading" or "paragraph")
            .Select(x => x.CleanName).Where(s => !string.IsNullOrWhiteSpace(s)));
        if (scope.ExpiresAt <= _store.NowMs() || session.Cdp.GetTabState().CurrentUrl != scope.Url || text.Length == 0)
        {
            throw MissingScoutItem();
        }
        return ScoutReader.Evidence(text, Encoding.UTF8.GetBytes(text), _store.NowMs());
    }

    /// <summary>
    /// 撤权或交还后即使用户请求已经中断也回收隔离环境
    /// </summary>
    /// <param name="session">原始会话对象</param>
    /// <returns>回收完成任务</returns>
    private async Task CloseScoutAsync(Session session)
    {
        await _lifecycle.WaitAsync(CancellationToken.None);
        try
        {
            await CloseLockedAsync(session, false, CancellationToken.None);
        }
        finally
        {
            _lifecycle.Release();
        }
    }
}
