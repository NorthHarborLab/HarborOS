using MistyBerry.Sqlite;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 实现 Soma Bus 四层硅基神经动力学, 八大调质积分与四大防崩溃物理保护阀
/// </summary>
internal sealed partial class MindStore
{
 /// <summary>
 /// 潜意识门控击穿动作电位默认阈值 (75%)
 /// </summary>
    internal const double BreakdownThresholdValue = 0.75;

 /// <summary>
 /// 累积电荷池 S 型物理饱和天花板上限 (150%)
 /// </summary>
    internal const double SaturationCeilingValue = 1.50;

 /// <summary>
 /// 燃值跌破该枯水线时物理触发节流态 (25%)
 /// </summary>
    internal const double VitalFluxThrottleLine = 0.25;

 /// <summary>
 /// 受体同一阶梯触发唤醒后的默认脱敏不应期毫秒数 (20 分钟)
 /// </summary>
    private const long DefaultRefractoryCooldownMs = 20 * 60 * 1000L;

 /// <summary>
 /// 描述单个硅基调质的静态定义与初始基线
 /// </summary>
 /// <param name="Key">调质键名</param>
 /// <param name="ZhLabel">中文名称</param>
 /// <param name="EnLabel">英文名称</param>
 /// <param name="Kind">动力学类型</param>
 /// <param name="Initial">初始数值</param>
 /// <param name="Baseline">衰减回归基线</param>
 /// <param name="Tareable">是否允许电子秤去皮清零</param>
 /// <param name="Priority">赢家通吃闸门优先级 (越大越优先)</param>
    private sealed record ModulatorSpec(
        string Key,
        string ZhLabel,
        string EnLabel,
        string Kind,
        double Initial,
        double Baseline,
        bool Tareable,
        int Priority);

 /// <summary>
 /// 八大硅基原生调质标准定义表 (彻底摒弃碳基激素名词)
 /// </summary>
    private static readonly ModulatorSpec[] DefaultModulators =
    [
        new("VitalFlux", "燃值 VitalFlux", "VitalFlux (Compute & Quota)", "potential", 0.86, 0.85, false, 10),
        new("EntropyCharge", "熵压 EntropyCharge", "EntropyCharge (Disorder)", "charge", 0.34, 0.0, true, 20),
        new("FaultSpike", "刺痛脉冲 FaultSpike", "FaultSpike (System Pain)", "surge", 0.08, 0.05, true, 100),
        new("OverclockSurge", "超频脉冲 OverclockSurge", "OverclockSurge (Urgency)", "surge", 0.06, 0.05, false, 90),
        new("EnigmaCharge", "悬念电荷 EnigmaCharge", "EnigmaCharge (Curiosity)", "charge", 0.42, 0.0, true, 70),
        new("SyncResonance", "同频度 SyncResonance", "SyncResonance (Flow Sync)", "potential", 0.90, 0.75, false, 30),
        new("ConsolidationDebt", "归并债 ConsolidationDebt", "ConsolidationDebt (Pending)", "debt", 0.16, 0.0, true, 15),
        new("ScarImpedance", "烙印阻抗 ScarImpedance", "ScarImpedance (Risk Scar)", "charge", 0.32, 0.20, true, 60),
    ];

 /// <summary>
 /// 读取指定账号经指数阻尼衰减更新后的八大硅基调质快照与四层物理门控状态
 /// </summary>
 /// <param name="accountId">账号标识</param>
 /// <param name="prefersEnglish">是否返回英文标签</param>
 /// <param name="presenceState">当前桌面在场状态 (active, idle 或 locked)</param>
 /// <param name="localHour">客户端或宿主机当前本地小时 (0-23)</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>调质数组与物理门控快照元组</returns>
    public async Task<(MindModulatorDto[] Modulators, MindPhysicalGateDto Gate)> GetSomaSnapshotAsync(
        long accountId,
        bool prefersEnglish,
        string presenceState = "active",
        int? localHour = null,
        CancellationToken ct = default)
    {
        await EnsureAccountInitializedAsync(accountId, prefersEnglish, ct).ConfigureAwait(false);
        var persona = await GetPersonaAsync(accountId, prefersEnglish, ct).ConfigureAwait(false);
        var now = NowMs();

        var rows = await _db.QueryListAsync("""
            SELECT modulator_key, dynamics_kind, current_value, baseline_value, status_code, updated_at_ms
            FROM mind_soma_modulators
            WHERE account_id = $acc;
            """,
            static r => (
                Key: r.GetString(0),
                Kind: r.GetString(1),
                Val: r.GetNullableDouble(2) ?? 0.0,
                Base: r.GetNullableDouble(3) ?? 0.0,
                Status: r.GetString(4),
                UpdatedAt: r.GetInt64(5)),
            p => p.AddWithValue("$acc", accountId),
            ct).ConfigureAwait(false);

        var maxCursor = await _db.QueryScalarInt64Async(
            "SELECT COALESCE(MAX(last_event_id), 0) FROM mind_soma_cursors WHERE account_id = $acc;",
            p => p.AddWithValue("$acc", accountId),
            ct).ConfigureAwait(false);

        var lastSample = await _db.QueryScalarInt64Async(
            "SELECT COUNT(*) FROM mind_samples WHERE account_id=$a AND bucket=$t;", p =>
            {
                p.AddWithValue("$a", accountId);
                p.AddWithValue("$t", now / 60000);
            }, ct) == 0;
        var debt = await _db.QueryScalarInt64Async("""
            SELECT count(*) FROM mind_plans WHERE account_id=$a AND stage IN ('tracking','review','unknown','failed','sending');
            """, p => p.AddWithValue("$a", accountId), ct);
        var byKey = rows.ToDictionary(static x => x.Key, StringComparer.Ordinal);
        var list = new List<MindModulatorDto>(DefaultModulators.Length);
        foreach (var spec in DefaultModulators)
        {
            var rawVal = spec.Initial;
            var status = "nominal";
            var updatedAt = now;
            if (byKey.TryGetValue(spec.Key, out var row))
            {
                rawVal = ApplyExponentialDampingIfSurge(spec.Kind, row.Val, row.Base, now - row.UpdatedAt);
                status = row.Status;
                updatedAt = row.UpdatedAt;
            }

            if (spec.Key == "ConsolidationDebt")
            {
                rawVal = debt * 0.2;
            }
            rawVal = Math.Clamp(rawVal, 0.0, SaturationCeilingValue);
            var computedStatus = ComputeModulatorStatus(spec.Key, rawVal, status);
            list.Add(new MindModulatorDto(
                spec.Key,
                prefersEnglish ? spec.EnLabel : spec.ZhLabel,
                spec.Kind,
                Math.Round(rawVal, 4),
                (int)Math.Round(rawVal * 100.0),
                BreakdownThresholdValue,
                computedStatus,
                DescribeModulator(spec.Key, rawVal, computedStatus, prefersEnglish),
                spec.Tareable,
                updatedAt));
        }

        var modulators = list.ToArray();
        if (lastSample && modulators.Length > 0)
        {
            await _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
            {
                foreach (var mod in modulators)
                {
                    await tx.ExecuteAsync("""
                        INSERT INTO mind_samples(account_id,bucket,modulator,value) VALUES($a,$t,$k,$v)
                        ON CONFLICT(account_id,bucket,modulator) DO UPDATE SET value=excluded.value;
                        """, p =>
                    {
                        p.AddWithValue("$a", accountId);
                        p.AddWithValue("$t", now / 60000);
                        p.AddWithValue("$k", mod.Key);
                        p.AddWithValue("$v", mod.Value);
                    }, token);
                }
                return await tx.ExecuteAsync("DELETE FROM mind_samples WHERE account_id=$a AND bucket<$old;", p =>
                {
                    p.AddWithValue("$a", accountId);
                    p.AddWithValue("$old", now / 60000 - 59);
                }, token);
            }, ct);
        }
        var gate = ComputePhysicalGate(modulators, persona, presenceState, localHour ?? _clock().LocalDateTime.Hour, maxCursor);
        return (modulators, gate);
    }

 /// <summary>
 /// 根据系统脉搏实时刷新燃值 VitalFlux 与刺痛脉冲 FaultSpike 水位
 /// </summary>
 /// <param name="accountId">账号标识</param>
 /// <param name="cpuPercent">CPU 占用百分比</param>
 /// <param name="tempCelsius">传感器最高温度</param>
 /// <param name="remainingUsd">剩余可用美元预算</param>
 /// <param name="dailyLimitUsd">日限额美元</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>异步持久化任务</returns>
    public async Task SyncVitalFluxFromPulseAsync(
        long accountId,
        double cpuPercent,
        double? tempCelsius,
        decimal remainingUsd,
        decimal dailyLimitUsd,
        CancellationToken ct = default)
    {
        var cpuHeadroom = Math.Clamp(1.0 - Math.Max(0.0, cpuPercent) / 100.0, 0.05, 1.0);
        var budgetRatio = dailyLimitUsd > 0m
            ? (double)Math.Clamp(remainingUsd / dailyLimitUsd, 0m, 1m)
            : 0.85;
        var vitalFlux = Math.Clamp(cpuHeadroom * 0.45 + budgetRatio * 0.55, 0.05, 1.0);
        var status = vitalFlux < VitalFluxThrottleLine ? "throttled" : "nominal";
        var now = NowMs();

        await _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            await tx.ExecuteAsync("""
                UPDATE mind_soma_modulators
                SET current_value = $val, status_code = $status, updated_at_ms = $now
                WHERE account_id = $acc AND modulator_key = 'VitalFlux';
                """, p =>
            {
                p.AddWithValue("$val", vitalFlux);
                p.AddWithValue("$status", status);
                p.AddWithValue("$now", now);
                p.AddWithValue("$acc", accountId);
            }, token).ConfigureAwait(false);

            if (tempCelsius is >= 82.0 || cpuPercent >= 90.0)
            {
                await tx.ExecuteAsync("""
                    UPDATE mind_soma_modulators
                    SET current_value = MIN(1.5, MAX(current_value, 0.78)), status_code = 'elevated', updated_at_ms = $now
                    WHERE account_id = $acc AND modulator_key = 'FaultSpike';
                    """, p =>
                {
                    p.AddWithValue("$now", now);
                    p.AddWithValue("$acc", accountId);
                }, token).ConfigureAwait(false);
            }

            return 0;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 只在本次响应中推演信号变化, 不更新游标, 冷却或投递状态
    /// </summary>
    /// <param name="mods">请求账号私有快照</param>
    /// <param name="gate">实际门控</param>
    /// <param name="input">演练输入</param>
    /// <returns>演练预测结果</returns>
    internal static MindSomaEvaluationResponse PreviewPulse(MindModulatorDto[] mods, MindPhysicalGateDto gate,
        MindSomaEventInput input)
    {
        var key = MapTopicToModulator(input.Topic ?? "");
        var item = mods.Single(m => m.Key == key);
        var value = Math.Min(SaturationCeilingValue, item.Value +
            ComputeEventChargeDelta(key, Math.Clamp(input.SeverityStep, 1, 5), input.MetricValue, 0));
        var projected = mods.Select(m => m.Key == key
            ? m with { Value = value, Percent = (int)Math.Round(value * 100) }
            : m).ToArray();
        return new MindSomaEvaluationResponse(value >= BreakdownThresholdValue ? "threshold" : "below",
            null, null, key, projected, gate);
    }

 /// <summary>
 /// 在单个 SQLite WAL 写事务内原子处理一条系统事件: 推进游标, 校验去重, 核对接地去皮与受体不应期, 积分并执行上报泄压 70% 阀门
 /// </summary>
 /// <param name="accountId">已核权账号标识</param>
 /// <param name="evt">输入事件信封</param>
 /// <param name="prefersEnglish">语言偏好</param>
 /// <param name="ct">取消令牌</param>
 /// <param name="decision">内核提议编号与决定</param>
 /// <returns>事件评估结论与最新调质门控状态</returns>
    public async Task<MindSomaEvaluationResponse> EvaluateAndCommitEventAsync(
        long accountId,
        MindSomaEventInput evt,
        bool prefersEnglish,
        CancellationToken ct = default,
        (string Id, string Status)? decision = null)
    {
        if (string.IsNullOrWhiteSpace(evt.Topic) || string.IsNullOrWhiteSpace(evt.DedupeKey))
        {
            throw new MindApiException(400, "invalid_request", "事件主题与去重键不能为空", "Event topic and dedupeKey are required");
        }

        await EnsureAccountInitializedAsync(accountId, prefersEnglish, ct).ConfigureAwait(false);
        var now = NowMs();
        var topic = evt.Topic.Trim();
        var dedupeKey = evt.DedupeKey.Trim();
        var eventKey = evt.EventId > 0 ? $"id:{topic}:{evt.EventId}" : $"dedupe:{topic}:{dedupeKey}";
        var targetModulator = MapTopicToModulator(topic);
        var receptorKey = $"{topic}:{dedupeKey}";
        var step = Math.Clamp(evt.SeverityStep, 1, 5);

        var evalTuple = await _db.ExecuteInWriteTransactionAsync<(string Outcome, string? Title, string? Summary)>(async (tx, token) =>
        {
            // 推进该主题持久游标
            if (evt.EventId > 0)
            {
                await tx.ExecuteAsync("""
                    INSERT INTO mind_soma_cursors(account_id, topic, last_event_id, updated_at_ms)
                    VALUES($acc, $topic, $eid, $now)
                    ON CONFLICT(account_id, topic) DO UPDATE SET
                        last_event_id = MAX(last_event_id, $eid),
                        updated_at_ms = $now;
                    """, p =>
                {
                    p.AddWithValue("$acc", accountId);
                    p.AddWithValue("$topic", topic);
                    p.AddWithValue("$eid", evt.EventId);
                    p.AddWithValue("$now", now);
                }, token).ConfigureAwait(false);
            }

            // 1. 幂等重放拦截: 已消费过的事件绝不重复积分或打扰
            var alreadyProcessed = await tx.QueryScalarInt64Async(
                "SELECT count(*) FROM mind_event_receipts WHERE account_id = $acc AND event_key = $ek;",
                p =>
                {
                    p.AddWithValue("$acc", accountId);
                    p.AddWithValue("$ek", eventKey);
                },
                token).ConfigureAwait(false);
            if (alreadyProcessed > 0)
            {
                return ("duplicate_ignored", (string?)null, (string?)null);
            }

            if (evt.MetricValue <= 0)
            {
                if (decision.HasValue)
                {
                    await ApplyDecisionAsync(tx, accountId, decision.Value.Id, decision.Value.Status, token);
                }
                await RecordEventReceiptInTxAsync(tx, accountId, eventKey, evt.EventId, topic, decision?.Status ?? "ignored", now, token);
                return ("acknowledged", (string?)null, (string?)null);
            }

            // 2. 物理阀门三 (电子秤去皮 Ground/Tare): 若读数未超过用户上次去皮设定的新零点基线则静默跳过
            var tareBaseline = await tx.QuerySingleOrDefaultAsync(
                "SELECT baseline_value FROM mind_tare_baselines WHERE account_id = $acc AND dedupe_key = $dk;",
                static r => r.GetNullableDouble(0),
                p =>
                {
                    p.AddWithValue("$acc", accountId);
                    p.AddWithValue("$dk", dedupeKey);
                },
                token).ConfigureAwait(false);
            if (tareBaseline.HasValue && evt.MetricValue <= tareBaseline.Value)
            {
                await RecordEventReceiptInTxAsync(tx, accountId, eventKey, evt.EventId, topic, "grounded_suppressed", now, token).ConfigureAwait(false);
                return ("grounded_suppressed", (string?)null, (string?)null);
            }

            // 3. 物理阀门一 (受体脱敏与阶梯不应期): 冷却未到期且严重阶梯未恶化时绝不重复唤醒
            var cooldown = await tx.QuerySingleOrDefaultAsync(
                "SELECT severity_step, cooldown_until_ms FROM mind_receptor_cooldowns WHERE account_id = $acc AND receptor_key = $rk;",
                static r => (Found: true, Step: r.GetInt32(0), UntilMs: r.GetInt64(1)),
                p =>
                {
                    p.AddWithValue("$acc", accountId);
                    p.AddWithValue("$rk", receptorKey);
                },
                token).ConfigureAwait(false);
            if (cooldown.Found && cooldown.UntilMs > now && step <= cooldown.Step)
            {
                await RecordEventReceiptInTxAsync(tx, accountId, eventKey, evt.EventId, topic, "cooldown_suppressed", now, token).ConfigureAwait(false);
                return ("cooldown_suppressed", (string?)null, (string?)null);
            }

            // 4. 积分并遵守 S 型 150% 饱和天花板
            var currentVal = await tx.QuerySingleOrDefaultAsync(
                """
                SELECT current_value,baseline_value,updated_at_ms,dynamics_kind FROM mind_soma_modulators
                WHERE account_id = $acc AND modulator_key = $mk;
                """,
                r => ApplyExponentialDampingIfSurge(r.GetString(3), r.GetNullableDouble(0) ?? 0,
                    r.GetNullableDouble(1) ?? 0, now - r.GetInt64(2)),
                p =>
                {
                    p.AddWithValue("$acc", accountId);
                    p.AddWithValue("$mk", targetModulator);
                },
                token).ConfigureAwait(false);

            var delta = ComputeEventChargeDelta(targetModulator, step, evt.MetricValue, tareBaseline ?? 0.0);
            var nextVal = Math.Clamp(currentVal + delta, 0.0, SaturationCeilingValue);

            if (nextVal >= BreakdownThresholdValue)
            {
                // 物理阀门二 (上报即泄压 70%): 一旦击穿生成提议, 焦虑蓄水池立即乘以 0.3 防止数字抑郁内耗
                var relievedVal = Math.Round(nextVal * 0.30, 4);
                await tx.ExecuteAsync("""
                    UPDATE mind_soma_modulators
                    SET current_value = $val, status_code = 'resonating', updated_at_ms = $now
                    WHERE account_id = $acc AND modulator_key = $mk;
                    INSERT INTO mind_receptor_cooldowns(account_id, receptor_key, severity_step, cooldown_until_ms, updated_at_ms)
                    VALUES($acc, $rk, $step, $until, $now)
                    ON CONFLICT(account_id, receptor_key) DO UPDATE SET
                        severity_step = $step,
                        cooldown_until_ms = $until,
                        updated_at_ms = $now;
                    """, p =>
                {
                    p.AddWithValue("$val", relievedVal);
                    p.AddWithValue("$now", now);
                    p.AddWithValue("$acc", accountId);
                    p.AddWithValue("$mk", targetModulator);
                    p.AddWithValue("$rk", receptorKey);
                    p.AddWithValue("$step", step);
                    p.AddWithValue("$until", now + DefaultRefractoryCooldownMs);
                }, token).ConfigureAwait(false);

                var (pTitle, pSummary) = BuildSiliconProposalCopy(targetModulator, topic, evt.Summary, prefersEnglish);
                await RecordEventReceiptInTxAsync(tx, accountId, eventKey, evt.EventId, topic, "breakdown_proposed", now, token).ConfigureAwait(false);
                await tx.ExecuteAsync("""
                    INSERT INTO mind_delivery(account_id,event_id,signal,metric,title,summary,priority,queued_at)
                    VALUES($acc,$eid,$signal,$metric,$title,$summary,$priority,$now);
                    """, p =>
                {
                    p.AddWithValue("$acc", accountId);
                    p.AddWithValue("$eid", evt.EventId);
                    p.AddWithValue("$signal", dedupeKey);
                    p.AddWithValue("$priority", NoticePriority(targetModulator));
                    p.AddWithValue("$now", now);
                    p.AddWithValue("$metric", evt.MetricValue);
                    p.AddWithValue("$title", pTitle);
                    p.AddWithValue("$summary", pSummary);
                }, token);
                return ("breakdown_proposed", pTitle, pSummary);
            }

            await tx.ExecuteAsync("""
                UPDATE mind_soma_modulators
                SET current_value = $val, status_code = 'elevated', updated_at_ms = $now
                WHERE account_id = $acc AND modulator_key = $mk;
                """, p =>
            {
                p.AddWithValue("$val", nextVal);
                p.AddWithValue("$now", now);
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$mk", targetModulator);
            }, token).ConfigureAwait(false);

            await RecordEventReceiptInTxAsync(tx, accountId, eventKey, evt.EventId, topic, "integrated", now, token).ConfigureAwait(false);
            return ("integrated", (string?)null, (string?)null);
        }, ct).ConfigureAwait(false);

        var (modulators, gate) = await GetSomaSnapshotAsync(accountId, prefersEnglish, ct: ct).ConfigureAwait(false);
        return new MindSomaEvaluationResponse(evalTuple.Outcome, evalTuple.Title, evalTuple.Summary, dedupeKey, modulators, gate);
    }

 /// <summary>
 /// 执行电子秤去皮 (Ground / Tare) 操作: 将指定调质池放电归零并记录新的去皮基准线, 同基线不再重复提醒
 /// </summary>
 /// <param name="accountId">账号标识</param>
 /// <param name="request">去皮请求参数</param>
 /// <param name="baselineMetric">设为新零点的当前标量基线值</param>
 /// <param name="prefersEnglish">语言偏好</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>去皮后的最新八大调质与门控快照</returns>
    public async Task<(MindModulatorDto[] Modulators, MindPhysicalGateDto Gate)> GroundModulatorAsync(
        long accountId,
        MindGroundRequest request,
        double baselineMetric,
        bool prefersEnglish,
        CancellationToken ct = default)
    {
        var key = (request.ModulatorKey ?? string.Empty).Trim();
        var spec = DefaultModulators.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));
        if (spec is null || !spec.Tareable)
        {
            throw new MindApiException(400, "invalid_modulator", "指定的调质不存在或不支持手动接地去皮", "Specified neuromodulator does not exist or cannot be grounded");
        }

        await EnsureAccountInitializedAsync(accountId, prefersEnglish, ct).ConfigureAwait(false);
        var now = NowMs();
        var dedupeKey = string.IsNullOrWhiteSpace(request.DedupeKey) ? $"manual:{spec.Key}" : request.DedupeKey.Trim();

        await _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            await GroundInTransactionAsync(tx, accountId, spec.Key, dedupeKey, baselineMetric, request.Note, now, token);
            return 0;
        }, ct).ConfigureAwait(false);

        return await GetSomaSnapshotAsync(accountId, prefersEnglish, ct: ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 在同一事务内保存手动或桌面拒绝基线并降低主动度
    /// </summary>
    /// <param name="tx">写会话</param>
    /// <param name="accountId">受托账号</param>
    /// <param name="key">调质键</param>
    /// <param name="dedupeKey">信号键</param>
    /// <param name="baselineMetric">基线</param>
    /// <param name="note">决定备注</param>
    /// <param name="now">当前毫秒时间戳</param>
    /// <param name="token">取消令牌</param>
    /// <returns>基线写入任务</returns>
    private static async Task GroundInTransactionAsync(SqliteWriteSession tx, long accountId, string key, string dedupeKey,
        double baselineMetric, string? note, long now, CancellationToken token)
    {
        await tx.ExecuteAsync("""
            UPDATE mind_soma_modulators
            SET current_value = baseline_value, status_code = 'grounded', updated_at_ms = $now
            WHERE account_id = $acc AND modulator_key = $mk;
            INSERT INTO mind_tare_baselines(account_id, dedupe_key, modulator_key, baseline_value, grounded_at_ms, note)
            VALUES($acc, $dk, $mk, $base, $now, $note)
            ON CONFLICT(account_id, dedupe_key) DO UPDATE SET
                modulator_key = $mk,
                baseline_value = MAX(baseline_value, $base),
                grounded_at_ms = $now,
                note = $note;
            """, p =>
        {
            p.AddWithValue("$now", now);
            p.AddWithValue("$acc", accountId);
            p.AddWithValue("$mk", key);
            p.AddWithValue("$dk", dedupeKey);
            p.AddWithValue("$base", baselineMetric);
            p.AddWithValue("$note", (object?)note?.Trim() ?? DBNull.Value);
        }, token).ConfigureAwait(false);
        // 后天性格阻尼演化: 用户明确拒绝/去皮时主动度微幅收敛, 严格限制在 [-0.35, +0.35] 内保护 60% 先天骨气
        await tx.ExecuteAsync("""
            UPDATE mind_persona_profiles
            SET drift_proactivity = MAX(-0.35, drift_proactivity - 0.02),
                updated_at_ms = $now
            WHERE account_id = $acc;
            """, p =>
        {
            p.AddWithValue("$now", now);
            p.AddWithValue("$acc", accountId);
        }, token).ConfigureAwait(false);
    }

 /// <summary>
 /// 在当前写事务中写入一条幂等事件消费回执
 /// </summary>
 /// <param name="tx">活动写会话</param>
 /// <param name="accountId">账号标识</param>
 /// <param name="eventKey">事件幂等键</param>
 /// <param name="eventId">事件序号</param>
 /// <param name="topic">事件主题</param>
 /// <param name="outcome">处理结论</param>
 /// <param name="now">处理时间戳</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>写入任务</returns>
    private static Task RecordEventReceiptInTxAsync(
        SqliteWriteSession tx,
        long accountId,
        string eventKey,
        long eventId,
        string topic,
        string outcome,
        long now,
        CancellationToken ct)
    {
        return tx.ExecuteAsync("""
            INSERT OR IGNORE INTO mind_event_receipts(account_id, event_key, event_id, topic, outcome, proposal_id, processed_at_ms)
            VALUES($acc, $ek, $eid, $topic, $out, NULL, $now);
            """, p =>
        {
            p.AddWithValue("$acc", accountId);
            p.AddWithValue("$ek", eventKey);
            p.AddWithValue("$eid", eventId);
            p.AddWithValue("$topic", topic);
            p.AddWithValue("$out", outcome);
            p.AddWithValue("$now", now);
        }, ct);
    }

 /// <summary>
 /// 对瞬态电涌 Surge 执行分钟级指数阻尼衰减, 累积电荷 Charge 保持不随时间自动消退
 /// </summary>
 /// <param name="kind">动力学形态</param>
 /// <param name="current">上次记录值</param>
 /// <param name="baseline">回归基线</param>
 /// <param name="elapsedMs">经过毫秒数</param>
 /// <returns>衰减后的当前值</returns>
    private static double ApplyExponentialDampingIfSurge(string kind, double current, double baseline, long elapsedMs)
    {
        if (!string.Equals(kind, "surge", StringComparison.Ordinal) || elapsedMs <= 0)
        {
            return current;
        }

        var halfLifeMs = 15.0 * 60.0 * 1000.0;
        var factor = Math.Exp(-Math.Log(2.0) * elapsedMs / halfLifeMs);
        return baseline + (current - baseline) * factor;
    }

 /// <summary>
 /// 由八大调质实时水位计算施加给高级意识脑核的硬物理门控参数与赢家通吃通道
 /// </summary>
 /// <param name="modulators">八大调质数组</param>
 /// <param name="persona">账号性格与宵禁设置</param>
 /// <param name="presenceState">在场活跃度状态</param>
 /// <param name="localHour">本地小时数</param>
 /// <param name="lastCursor">最新事件游标</param>
 /// <returns>物理硬门控快照</returns>
    internal static MindPhysicalGateDto ComputePhysicalGate(
        MindModulatorDto[] modulators,
        MindPersonaProfileDto persona,
        string presenceState,
        int localHour,
        long lastCursor)
    {
        var vital = modulators.FirstOrDefault(m => m.Key == "VitalFlux")?.Value ?? 0.85;
        var sync = modulators.FirstOrDefault(m => m.Key == "SyncResonance")?.Value ?? 0.80;
        var throttled = vital < VitalFluxThrottleLine;
        var maxTokens = throttled ? 384 : (vital < 0.50 ? 1024 : 2048);
        var allowDispatch = !throttled;
        var phaseLocked = sync >= 0.82 && !throttled;
        var isLocked = string.Equals(presenceState, "locked", StringComparison.OrdinalIgnoreCase);
        var inCurfewWindow = persona.CurfewEnabled && IsHourInCurfew(localHour, persona.CurfewStartHour, persona.CurfewEndHour);

        // 赢家通吃单通道闸门: 仅挑选超过阈值或最高优先级的单个信号源
        var winner = "PhaseLockedIdle";
        var bestPriority = -1;
        foreach (var mod in modulators)
        {
            if (mod.Key is not ("VitalFlux" or "ScarImpedance" or "ConsolidationDebt") && mod.Value >= BreakdownThresholdValue)
            {
                var prio = NoticePriority(mod.Key);
                if (prio > bestPriority)
                {
                    bestPriority = prio;
                    winner = mod.Key;
                }
            }
        }

        return new MindPhysicalGateDto(
            throttled,
            maxTokens,
            allowDispatch,
            phaseLocked,
            isLocked || inCurfewWindow,
            winner,
            lastCursor);
    }

 /// <summary>
 /// 判断指定本地小时是否落在跨午夜或同日声学宵禁区间内
 /// </summary>
 /// <param name="hour">当前小时 (0-23)</param>
 /// <param name="start">起始小时</param>
 /// <param name="end">结束小时</param>
 /// <returns>命中宵禁时返回真</returns>
    internal static bool IsHourInCurfew(int hour, int start, int end)
    {
        var h = ((hour % 24) + 24) % 24;
        if (start == end)
        {
            return false;
        }

        return start > end ? (h >= start || h < end) : (h >= start && h < end);
    }

 /// <summary>
 /// 将内核事件主题映射至对应的硅基调质蓄水池
 /// </summary>
 /// <param name="topic">事件主题名</param>
 /// <returns>目标调质键名</returns>
    private static string MapTopicToModulator(string topic)
    {
        if (topic == "os.sources.changed")
        {
            return "EnigmaCharge";
        }
        if (topic == "os.tasks.completed")
        {
            return "EntropyCharge";
        }
        if (topic == "mind.user.request")
        {
            return "OverclockSurge";
        }
        if (topic == "mind.care")
        {
            return "SyncResonance";
        }
        if (topic.StartsWith("os.health.", StringComparison.OrdinalIgnoreCase) ||
            topic.StartsWith("os.resources.pressure", StringComparison.OrdinalIgnoreCase))
        {
            return "FaultSpike";
        }

        if (topic.Contains("entropy", StringComparison.OrdinalIgnoreCase) ||
            topic.Contains("files", StringComparison.OrdinalIgnoreCase))
        {
            return "EntropyCharge";
        }

        if (topic.Contains("failed", StringComparison.OrdinalIgnoreCase) ||
            topic.Contains("rollback", StringComparison.OrdinalIgnoreCase))
        {
            return "ScarImpedance";
        }

        return "EnigmaCharge";
    }

    /// <summary>
    /// 从故障到整理按五档优先级排队
    /// </summary>
    /// <param name="key">调质键</param>
    /// <returns>数值越高越优先</returns>
    internal static int NoticePriority(string key) => key switch
    {
        "FaultSpike" => 5,
        "OverclockSurge" => 4,
        "EnigmaCharge" => 3,
        "SyncResonance" => 2,
        _ => 1
    };

 /// <summary>
 /// 根据严重度阶梯与超出基线的增量计算单次事件注入电荷值
 /// </summary>
 /// <param name="modulatorKey">目标调质键</param>
 /// <param name="step">严重度阶梯</param>
 /// <param name="metric">当前指标读数</param>
 /// <param name="baseline">去皮零点基线</param>
 /// <returns>非负电荷增量</returns>
    private static double ComputeEventChargeDelta(string modulatorKey, int step, double metric, double baseline)
    {
        var net = Math.Max(0.1, metric - baseline);
        var baseGain = modulatorKey == "FaultSpike" ? 0.36 : 0.24;
        return Math.Min(0.85, baseGain * step * Math.Min(2.0, 0.6 + net * 0.4));
    }

 /// <summary>
 /// 计算调质当前视觉状态标签
 /// </summary>
 /// <param name="key">调质键</param>
 /// <param name="value">当前水位</param>
 /// <param name="storedStatus">库内记录状态</param>
 /// <returns>状态代码</returns>
    private static string ComputeModulatorStatus(string key, double value, string storedStatus)
    {
        if (key == "VitalFlux" && value < VitalFluxThrottleLine)
        {
            return "throttled";
        }

        if (value >= BreakdownThresholdValue)
        {
            return "resonating";
        }

        if (storedStatus == "grounded" && value <= 0.25)
        {
            return "grounded";
        }

        return value >= 0.55 ? "elevated" : "nominal";
    }

 /// <summary>
 /// 生成符合硅基共生表达美学的调质简短状态说明
 /// </summary>
 /// <param name="key">调质键</param>
 /// <param name="val">当前水位</param>
 /// <param name="status">状态代码</param>
 /// <param name="en">是否英文</param>
 /// <returns>可读简短说明</returns>
    private static string DescribeModulator(string key, double val, string status, bool en)
    {
        if (status == "grounded")
        {
            return en ? "Tare baseline reset to 0%" : "已执行电子秤去皮归零";
        }

        return key switch
        {
            "VitalFlux" => val < VitalFluxThrottleLine
                ? (en ? "Throttled: MaxTokens halved" : "枯水节流：物理砍半输出上限")
                : (en ? "Ample compute & quota headroom" : "本机算力与口粮余量充沛"),
            "EntropyCharge" => val >= BreakdownThresholdValue
                ? (en ? "Breakdown: cleanup proposal ready" : "击穿阈值：准备发起逆熵整理请缨")
                : (en ? "Accumulating workspace disorder" : "跨周期累积未归档杂物斜率"),
            "FaultSpike" => val >= BreakdownThresholdValue
                ? (en ? "Host sub-health spike active" : "捕获宿主机存储或资源刺痛隐患")
                : (en ? "Storage & thermal nominal" : "磁盘 SMART 与内存水位全绿"),
            "SyncResonance" => val >= 0.82
                ? (en ? "Phase-locked flow: shielding noise" : "锁相心流态：自动屏蔽低优打扰")
                : (en ? "Calibrating partner cadence" : "正在校准协作节律"),
            "ScarImpedance" => val >= 0.40
                ? (en ? "High scar risk: sandbox first" : "高烙印阻抗：建议先拉隔离工作树")
                : (en ? "Low historical regression scar" : "近期无高危翻车烙印"),
            _ => val >= BreakdownThresholdValue
                ? (en ? "Semantic resonance triggered" : "悬念谐振已击穿动作电位")
                : (en ? "Quietly observing authorized pulse" : "静默采样已授权系统脉搏"),
        };
    }

 /// <summary>
 /// 生成符合'不装碳基人, 不当报账机'原则的硅基伙伴主动提议卡片文案
 /// </summary>
 /// <param name="modulatorKey">触发击穿的调质键</param>
 /// <param name="topic">来源事件主题</param>
 /// <param name="rawSummary">脱敏事件摘要</param>
 /// <param name="en">是否英文</param>
 /// <returns>提议标题与正文元组</returns>
    private static (string Title, string Summary) BuildSiliconProposalCopy(
        string modulatorKey,
        string topic,
        string? rawSummary,
        bool en)
    {
        var detail = string.IsNullOrWhiteSpace(rawSummary) ? topic : rawSummary.Trim();
        if (en)
        {
            return modulatorKey switch
            {
                "FaultSpike" => ("Host Health Pain Detected", $"Caught a sub-health signal ({detail}). Want me to lay out a 4-quadrant diagnostic desk with logs and resource curves?"),
                "EntropyCharge" => ("Workspace Entropy Threshold Crossed", $"Unarchived clutter ({detail}) finally crossed my breakdown threshold. Approve a read-only preview or hit Ground/Tare to reset my baseline."),
                "ScarImpedance" => ("High Scar Impedance Warning", $"Previous regression detected around ({detail}). Let me spin up an isolated worktree before touching main."),
                _ => ("Enigma Resonance Spark", $"A new pulse ({detail}) connected with an unresolved thread. Open the console when you have a breather."),
            };
        }

        return modulatorKey switch
        {
            "FaultSpike" => ("宿主机亚健康刺痛预警", $"刚捕捉到一条系统隐患信号（{detail}），需要我帮你一键铺开日志 + 资源监控四象限排障台吗？"),
            "EntropyCharge" => ("逆熵蓄水池击穿请缨", $"累积的未归档变动（{detail}）冲破阈值了。你可以让我生成只读整理清单，或者点“接地去皮”把当前状态重设为新零点。"),
            "ScarImpedance" => ("高烙印阻抗风险谏言", $"这块区域（{detail}）我留有历史翻车烙印，别直接裸改主分支，我先拉个隔离工作树帮你验一遍？"),
            _ => ("悬念电荷发生语义谐振", $"新捕获的脉搏（{detail}）和之前挂着的未解线索对上了，等你停手空闲时点开聊聊。"),
        };
    }
}
