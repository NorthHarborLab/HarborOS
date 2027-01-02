using Cronos;
using MistyBerry.AppSdk;
using System.Globalization;

namespace MistyBerry.Ladder.Server;

/// <summary>
/// 由内核唤醒执行巡检, 只在私库中合并到期订阅, 不负责发布或控制网络
/// </summary>
/// <param name="store">当前实例的草稿存储</param>
/// <param name="sdk">仅用于登记和查询本软件的系统任务</param>
/// <param name="download">可注入的受限下载入口</param>
internal sealed class LadderRefresh(LadderStore store, IMistyBerryKernelSdkClient sdk,
    Func<string?, CancellationToken, Task<string>>? download = null) : IDisposable
{
    /// <summary>
    /// 已登记的内部回调路径
    /// </summary>
    internal const string Endpoint = "/internal/cron/refresh";

    /// <summary>
    /// 在应用安装范围内保持唯一的内核任务键
    /// </summary>
    private const string JobKey = "ladder-refresh";

    /// <summary>
    /// 串行化计划变更和回调, 订阅草稿另外通过数据库版本号保护
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// 释放并发门控
    /// </summary>
    public void Dispose() => _gate.Dispose();

    /// <summary>
    /// 仅接收内核在应用专属套接字上注入的无用户委托, 不借用桌面会话
    /// </summary>
    /// <param name="request">内核转发并清洗身份头后的请求</param>
    /// <returns>是否满足定时任务调用条件</returns>
    internal static bool IsCron(HttpRequest request)
    {
        var headers = request.Headers;
        return HttpMethods.IsPost(request.Method) && request.Path == Endpoint &&
            headers[MistyBerryAppHost.HeaderAccountId] == "0" && headers[MistyBerryAppHost.HeaderUsername] == "cron" &&
            headers[MistyBerryAppHost.HeaderIsAdmin] == "0" && headers[MistyBerryAppHost.HeaderSudoActive] == "0" &&
            !headers.ContainsKey(MistyBerryAppHost.HeaderLinuxUid) && !headers.ContainsKey(MistyBerryAppHost.HeaderTraceId) &&
            headers[MistyBerryAppHost.HeaderDelegatedTaskToken].Count == 1 &&
            Guid.TryParseExact(headers[MistyBerryAppHost.HeaderDelegatedTaskToken], "N", out var token) && token != Guid.Empty;
    }

    /// <summary>
    /// 接受五段 Unix 调度和既有分钟级 Quartz 草稿, 星期数字转换为从周日零起算
    /// </summary>
    /// <param name="raw">界面时区表达式</param>
    /// <returns>可按时区计算下次运行时间的表达式</returns>
    private static CronExpression Parse(string? raw)
    {
        var fields = raw?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (fields is not { Length: 5 or 6 } || raw!.Length > 256)
        {
            throw new ArgumentException("请输入分钟级表达式");
        }

        if (raw.Contains('?') && (fields.Length != 6 || raw.Count(c => c == '?') != 1 ||
            fields[3] != "?" && fields[5] != "?"))
        {
            throw new ArgumentException("仅允许在日期或星期字段使用一次问号");
        }

        if (fields.Length == 6)
        {
            if (fields[0] != "0")
            {
                throw new ArgumentException("内核只支持分钟级检查");
            }

            fields = fields[1..];
            var dow = fields[4].ToCharArray();
            for (var i = 0; i < dow.Length; i++)
            {
                if (char.IsAsciiDigit(dow[i]) && (i == 0 || dow[i - 1] is '-' or ','))
                {
                    if (dow[i] is < '1' or > '7' || i + 1 < dow.Length && char.IsAsciiDigit(dow[i + 1]))
                    {
                        throw new ArgumentException("无效的星期值");
                    }

                    dow[i]--;
                }
            }

            fields[4] = new string(dow);
        }

        if (!CronExpression.TryParse(string.Join(' ', fields).Replace('?', '*'), out var cron))
        {
            throw new ArgumentException("无效的调度表达式");
        }

        return cron;
    }

    /// <summary>
    /// 固定间隔以原计划为锚点合并错过的轮次, 日历计划按所选时区处理夏令时
    /// </summary>
    /// <param name="plan">经过版本检查的计划</param>
    /// <param name="now">本次检查时间</param>
    /// <returns>下一次到期时间</returns>
    internal static DateTimeOffset Next(LadderRefreshScheduleDto plan, DateTimeOffset now)
    {
        if (plan.IntervalSeconds is < 60 or > 31536000 ||
            !TimeZoneInfo.TryFindSystemTimeZoneById(plan.TimeZoneId, out var zone))
        {
            throw new ArgumentException("无效的检查间隔或时区");
        }

        if (plan.ScheduleKind == "cron")
        {
            return Parse(plan.CronExpression).GetNextOccurrence(now, zone)
                ?? throw new ArgumentException("当前表达式没有可执行的日期");
        }

        if (plan.ScheduleKind != "interval")
        {
            throw new ArgumentException("未知的计划类型");
        }

        var interval = TimeSpan.FromSeconds(plan.IntervalSeconds);
        if (!DateTimeOffset.TryParse(plan.NextRunAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var anchor))
        {
            return now + interval;
        }

        return anchor > now ? anchor : anchor.AddTicks(((now - anchor).Ticks / interval.Ticks + 1) * interval.Ticks);
    }

    /// <summary>
    /// 周期可直接表达为整点或分钟边界时减少不必要的唤醒, 其余计划按分钟核对到期时间
    /// </summary>
    /// <param name="plan">保存的应用计划</param>
    /// <returns>符合内核五段世界时契约的任务</returns>
    internal static MistyBerrySdkCronJobRequest Registration(LadderRefreshScheduleDto plan)
    {
        var seconds = plan.IntervalSeconds;
        var expression = "* * * * *";
        if (plan.ScheduleKind == "interval" && seconds >= 60 && seconds % 60 == 0 && 3600 % seconds == 0)
        {
            expression = seconds == 3600 ? "0 * * * *" : $"*/{seconds / 60} * * * *";
        }

        return new MistyBerrySdkCronJobRequest(JobKey, expression, Endpoint,
            "{\"revision\":\"" + plan.Revision + "\"}", plan.AutoRefreshEnabled, "MistyBerry Ladder 订阅与规则集巡检");
    }

    /// <summary>
    /// 读取实际同步状态, 避免把过期任务的成功记录当成当前计划的执行结果
    /// </summary>
    /// <param name="ct">请求取消信号</param>
    /// <returns>带有巡检结果的计划</returns>
    internal async Task<LadderRefreshScheduleDto> ReadAsync(CancellationToken ct)
    {
        var plan = await store.ReadScheduleAsync(ct);
        var expected = Registration(plan);
        try
        {
            var job = (await sdk.ListCronJobsAsync(ct)).Items.FirstOrDefault(j => j.JobKey == JobKey);
            var synced = !plan.AutoRefreshEnabled ? job?.Enabled != true :
                job is { Enabled: true, NextRunMs: not null } && job.TargetEndpoint == Endpoint &&
                job.CronExpression == expected.CronExpression && job.PayloadJson == expected.PayloadJson;
            return plan with { Synced = synced };
        }
        catch (MistyBerrySdkException)
        {
            return plan with { Synced = false };
        }
    }

    /// <summary>
    /// 校验后先登记任务, 未获内核确认不得保存为已启用
    /// </summary>
    /// <param name="input">应用调度设置</param>
    /// <param name="ct">请求取消信号</param>
    /// <returns>实际持久化的计划</returns>
    internal async Task<LadderRefreshScheduleDto> SaveAsync(LadderRefreshScheduleUpdateRequest input, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var previous = await store.ReadScheduleAsync(ct);
            if (input.Revision != previous.Revision)
            {
                throw new InvalidOperationException("ladder_schedule_conflict");
            }

            var revision = (long.Parse(previous.Revision, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture);
            var plan = new LadderRefreshScheduleDto(input.AutoRefreshEnabled, input.ScheduleKind, input.IntervalSeconds,
                input.CronExpression, input.TimeZoneId, revision, "");
            var next = Next(plan, DateTimeOffset.UtcNow);
            var registration = Registration(plan);
            var job = await sdk.UpsertCronJobAsync(registration, ct);
            if (job.Enabled != plan.AutoRefreshEnabled || job.JobKey != JobKey || job.TargetEndpoint != Endpoint ||
                job.Enabled && job.NextRunMs == null)
            {
                throw new LadderException(502, "ladder_schedule_sync", "内核调度状态不一致");
            }

            if (job.NextRunMs is { } first && registration.CronExpression != "* * * * *")
            {
                next = DateTimeOffset.FromUnixTimeMilliseconds(first);
            }

            try
            {
                return await store.SaveScheduleAsync(input, CancellationToken.None, job.Enabled ? next : null);
            }
            catch
            {
                await sdk.UpsertCronJobAsync(Registration(previous), CancellationToken.None);
                throw;
            }
        }
        catch (MistyBerrySdkException ex)
        {
            throw new LadderException(502, "ladder_schedule_sync", "内核登记任务失败", ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 在委托有效期内完成一次到期检查, 失败项保留原数据, 重复回调和过期计划不重复执行
    /// </summary>
    /// <param name="revision">内核登记载荷中的修订号</param>
    /// <param name="now">内核实际触发时间</param>
    /// <param name="ct">内核请求截止信号</param>
    /// <returns>是否完成巡检且无下载失败</returns>
    internal async Task<bool> RunAsync(string? revision, DateTimeOffset now, CancellationToken ct)
    {
        if (!await _gate.WaitAsync(0, ct))
        {
            return true;
        }

        try
        {
            var plan = await store.ReadScheduleAsync(ct);
            if (!plan.AutoRefreshEnabled || revision != plan.Revision ||
                !DateTimeOffset.TryParse(plan.NextRunAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var due) ||
                due > now)
            {
                return true;
            }

            var next = Next(plan, now);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(43));
            var ok = 0;
            var failed = 0;
            var status = "idle";
            try
            {
                var profile = await store.ReadProfileAsync(deadline.Token);
                var sources = profile.Subscriptions.Where(x => x.Interval > 0)
                    .Select(x => (x.Id, x.Interval, x.Updated, IsSet: false))
                    .Concat((profile.Policy.Sets ?? []).Where(x => x.Remote && x.Interval > 0)
                        .Select(x => (x.Id, x.Interval, x.Updated, IsSet: true)))
                    .Where(x => !DateTimeOffset.TryParse(x.Updated, CultureInfo.InvariantCulture, DateTimeStyles.None, out var last)
                        || now - last >= TimeSpan.FromHours(Math.Min(720, x.Interval)))
                    .OrderBy(x => x.Updated, StringComparer.Ordinal).ToArray();
                var version = profile.Version;
                var meteredNodes = LadderTrafficUsage.MeteredNodeIds();
                foreach (var batch in sources.Chunk(3))
                {
                    var ids = batch.Where(x => !x.IsSet).Select(x => x.Id).ToArray();
                    if (ids.Length > 0)
                    {
                        var result = await LadderBatch.RefreshAsync(new LadderBatchRequest(version, ids), store,
                            download ?? LadderSubscriptionSource.DownloadAsync, deadline.Token, meteredNodes);
                        version = result.Version;
                        ok += result.Items.Count(x => x.Error.Length == 0);
                        failed += result.Items.Count(x => x.Error.Length != 0);
                    }

                    foreach (var set in batch.Where(x => x.IsSet))
                    {
                        try
                        {
                            version = await RefreshSetAsync(version, set.Id, deadline.Token);
                            ok++;
                        }
                        catch (Exception ex) when (ex is LadderException or ArgumentException or HttpRequestException or IOException)
                        {
                            failed++;
                        }
                    }
                }

                status = failed > 0 ? ok > 0 ? "partial" : "failed" : ok > 0 ? "success" : "idle";
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                status = "timeout";
            }
            catch (InvalidOperationException ex) when (ex.Message == "ladder_conflict")
            {
                status = "conflict";
            }

            await store.RecordRefreshAsync(plan, now, next, status, ok, failed, ct);
            return status is "success" or "idle";
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// 受限下载单个远程域名或网段集合, 沿用现有快照身份和差异计数
    /// </summary>
    /// <param name="version">预期草稿版本</param>
    /// <param name="id">规则集标识</param>
    /// <param name="ct">巡检预算到期信号</param>
    /// <returns>刷新后的草稿版本</returns>
    internal async Task<int> RefreshSetAsync(int version, string id, CancellationToken ct)
    {
        var profile = await store.ReadProfileAsync(ct);
        if (profile.Version != version)
        {
            throw new InvalidOperationException("ladder_conflict");
        }

        var set = profile.Policy.Sets?.FirstOrDefault(x => x.Id == id && x.Remote);
        if (set == null || !profile.Sources.TryGetValue(id, out var url))
        {
            throw new ArgumentException("缺少远程规则集或地址");
        }

        var text = await (download ?? LadderSubscriptionSource.DownloadAsync)(url, ct);
        var entries = LadderLogic.ParseRuleSet(text, set.Kind);
        if (entries.Length == 0)
        {
            throw new ArgumentException("拒绝空规则集");
        }

        var updated = set with
        {
            Entries = entries, Updated = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            Added = entries.Except(set.Entries, StringComparer.Ordinal).Count(),
            Removed = set.Entries.Except(entries, StringComparer.Ordinal).Count()
        };
        var sets = profile.Policy.Sets!.Select(s => s.Id == id ? updated : s).ToArray();
        var policy = profile.Policy with { Sets = sets };
        _ = LadderDns.Providers(LadderMappers.ToEnginePolicy(policy));
        var saved = await store.SaveProfileAsync(version, profile with { Policy = policy }, ct,
            onlyChecked: entries.SequenceEqual(set.Entries, StringComparer.Ordinal));
        return saved.Version;
    }
}
