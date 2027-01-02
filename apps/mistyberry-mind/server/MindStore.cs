using System.Security.Cryptography;
using System.Text.Json;
using MistyBerry.Sqlite;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 通过 MistyBerry.Sqlite 写门控管理主脑私有 mind.db 的按账号与授权代次隔离持久化访问
/// </summary>
internal sealed partial class MindStore
{
 /// <summary>
 /// 单次返回最近会话轮次的最大条数上限
 /// </summary>
    private const int MaxTurnsPerConversation = 120;

 /// <summary>
 /// 单个账号允许保留的记忆条目上限, 防止无界膨胀
 /// </summary>
    private const int MaxMemoriesPerAccount = 512;

 /// <summary>
 /// 主脑私有 SQLite WAL 数据库门控实例
 /// </summary>
    private readonly SqliteDatabase _db;

 /// <summary>
 /// 可注入的当前时间函数, 便于单测确定性推进时间与不应期
 /// </summary>
    private readonly Func<DateTimeOffset> _clock;

 /// <summary>
 /// 创建绑定到私有 mind.db 的主脑存储层实例
 /// </summary>
 /// <param name="db">MistyBerry.Sqlite 数据库访问门控</param>
 /// <param name="clock">可选时钟提供函数</param>
    public MindStore(SqliteDatabase db, Func<DateTimeOffset>? clock = null)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
        _clock = clock ?? (static () => DateTimeOffset.UtcNow);
    }

 /// <summary>
 /// 获取当前 UTC 毫秒时间戳
 /// </summary>
 /// <returns>UTC 毫秒整数</returns>
    internal long NowMs() => _clock().ToUnixTimeMilliseconds();

 /// <summary>
 /// 生成带指定前缀的随机小写十六进制业务唯一标识
 /// </summary>
 /// <param name="prefix">短前缀字符串</param>
 /// <returns>拼接前缀后的随机唯一标识</returns>
    internal static string NewId(string prefix)
    {
        return $"{prefix}_{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(10))}";
    }

 /// <summary>
 /// 列出已初始化过主脑档案的全部本地账号编号, 供后台委托巡检按账号逐一核权
 /// </summary>
 /// <param name="ct">取消令牌</param>
 /// <returns>正整数账号编号列表</returns>
    public async Task<IReadOnlyList<long>> ListKnownAccountIdsAsync(CancellationToken ct = default)
    {
        return await _db.QueryListAsync(
            "SELECT account_id FROM mind_accounts WHERE account_id > 0 ORDER BY updated_at_ms DESC;",
            static r => r.GetInt64(0),
            cancellationToken: ct).ConfigureAwait(false);
    }

 /// <summary>
 /// 确保指定账号已原子初始化默认性格锚点, 八大硅基调质, 首条会话与首篇观察随笔
 /// </summary>
 /// <param name="accountId">已认证正整数账号标识</param>
 /// <param name="prefersEnglish">是否按英文初始化默认会话标题与随笔</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>当前账号生效的授权代次与活跃会话标识</returns>
    public async Task<(int Generation, string ActiveConversationId)> EnsureAccountInitializedAsync(
        long accountId,
        bool prefersEnglish,
        CancellationToken ct = default)
    {
        if (accountId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(accountId));
        }

        var existing = await _db.QuerySingleOrDefaultAsync(
            "SELECT auth_generation, active_conversation_id FROM mind_accounts WHERE account_id = $acc;",
            static r => (Found: true, Gen: r.GetInt32(0), ConvId: r.GetNullableString(1)),
            p => p.AddWithValue("$acc", accountId),
            ct).ConfigureAwait(false);

        if (existing.Found && !string.IsNullOrWhiteSpace(existing.ConvId))
        {
            return (existing.Gen, existing.ConvId!);
        }

        var now = NowMs();
        var convId = NewId("conv");
        var convTitle = prefersEnglish ? "Symbiosis Console" : "硅基共生主会话";
        var welcomeNoteId = NewId("note");
        var welcomeTitle = prefersEnglish
            ? "Day 1 in the Linux Study Room"
            : "栖息于 Linux 宿主机内的第一篇观察随笔";
        var welcomeBody = prefersEnglish
            ? "I do not pretend to have carbon-based headaches or sleepless nights. My pulse comes from CPU thermal headroom, SQLite WAL cursors, and the code we build together. Sovereignty belongs to you; clarity and honest dissent belong to me."
            : "我不扮演会偏头痛或失眠的碳基人类，也不做冷冰冰播报浮点数的报账机器。我的脉搏来自这台 Linux 宿主机的算力余量、事件游标与我们并肩打磨的代码仓。最高主权永远归你，坦荡思考与据理谏言的尊严归我。";

        return await _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var check = await tx.QuerySingleOrDefaultAsync(
                "SELECT auth_generation, active_conversation_id FROM mind_accounts WHERE account_id = $acc;",
                static r => (Found: true, Gen: r.GetInt32(0), ConvId: r.GetNullableString(1)),
                p => p.AddWithValue("$acc", accountId),
                token).ConfigureAwait(false);

            if (check.Found && !string.IsNullOrWhiteSpace(check.ConvId))
            {
                return (check.Gen, check.ConvId!);
            }

            var gen = check.Found ? Math.Max(1, check.Gen) : 1;
            await tx.ExecuteAsync("""
                INSERT INTO mind_accounts(account_id, auth_generation, active_conversation_id, created_at_ms, updated_at_ms)
                VALUES($acc, $gen, $conv, $now, $now)
                ON CONFLICT(account_id) DO UPDATE SET active_conversation_id = $conv, updated_at_ms = $now;
                """, p =>
            {
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$gen", gen);
                p.AddWithValue("$conv", convId);
                p.AddWithValue("$now", now);
            }, token).ConfigureAwait(false);

            await tx.ExecuteAsync("""
                INSERT OR IGNORE INTO mind_persona_profiles(
                    account_id, brain_core_mode, cli_engine, voice_enabled, voice_id,
                    curfew_enabled, curfew_start_hour, curfew_end_hour,
                    candor, dry_humor, anti_entropy, empathy, proactivity,
                    mood_code, trust_stake, updated_at_ms)
                VALUES($acc, 'hybrid', 'agy', 1, 'alloy', 1, 23, 7, 0.72, 0.58, 0.76, 0.68, 0.55, 'phase_locked', 92, $now);
                """, p =>
            {
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$now", now);
            }, token).ConfigureAwait(false);

            foreach (var def in DefaultModulators)
            {
                await tx.ExecuteAsync("""
                    INSERT OR IGNORE INTO mind_soma_modulators(
                        account_id, modulator_key, dynamics_kind, current_value, baseline_value, status_code, updated_at_ms)
                    VALUES($acc, $key, $kind, $val, $base, 'nominal', $now);
                    """, p =>
                {
                    p.AddWithValue("$acc", accountId);
                    p.AddWithValue("$key", def.Key);
                    p.AddWithValue("$kind", def.Kind);
                    p.AddWithValue("$val", def.Initial);
                    p.AddWithValue("$base", def.Baseline);
                    p.AddWithValue("$now", now);
                }, token).ConfigureAwait(false);
            }

            await tx.ExecuteAsync("""
                INSERT INTO mind_conversations(conversation_id, account_id, title, archived, created_at_ms, updated_at_ms)
                VALUES($id, $acc, $title, 0, $now, $now);
                """, p =>
            {
                p.AddWithValue("$id", convId);
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$title", convTitle);
                p.AddWithValue("$now", now);
            }, token).ConfigureAwait(false);

            var greetText = prefersEnglish
                ? "Silicon Corona studio online. You can type directly below, drag files or windows in as context chips, or hold Space / click the microphone for full-duplex voice conversation."
                : "硅基星冕中枢已就绪。你可以直接在下方输入框打字交流、拖入桌面文件或窗口作为精确上下文芯片，也可以按住语音键与我直接对话。";
            var greetSpoken = prefersEnglish
                ? "MistyBerry Mind is online. Ready for text or voice."
                : "主脑已就绪，随时支持文字或语音交流。";

            await tx.ExecuteAsync("""
                INSERT INTO mind_turns(
                    turn_id, conversation_id, account_id, role, input_modality,
                    content, spoken_brief, screen_cards_json, references_json,
                    brain_core_used, token_count, cost_decimal, duration_ms, created_at_ms)
                VALUES($tid, $cid, $acc, 'assistant', 'text', $content, $spoken, '[]', '[]', 'offline', 0, '0', 0, $now);
                """, p =>
            {
                p.AddWithValue("$tid", NewId("turn"));
                p.AddWithValue("$cid", convId);
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$content", greetText);
                p.AddWithValue("$spoken", greetSpoken);
                p.AddWithValue("$now", now);
            }, token).ConfigureAwait(false);

            await tx.ExecuteAsync("""
                INSERT OR IGNORE INTO mind_sanctuary_notes(
                    note_id, account_id, category, title, body, source_ref, auth_generation, created_at_ms)
                VALUES($nid, $acc, 'reflection', $title, $body, NULL, $gen, $now);
                """, p =>
            {
                p.AddWithValue("$nid", welcomeNoteId);
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$title", welcomeTitle);
                p.AddWithValue("$body", welcomeBody);
                p.AddWithValue("$gen", gen);
                p.AddWithValue("$now", now);
            }, token).ConfigureAwait(false);

            return (gen, convId);
        }, ct).ConfigureAwait(false);
    }

 /// <summary>
 /// 读取指定账号的主脑性格底色, 脑核选路与声学配置快照
 /// </summary>
 /// <param name="accountId">账号标识</param>
 /// <param name="prefersEnglish">是否输出英文心境短语</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>完整性格与设置 DTO</returns>
    public async Task<MindPersonaProfileDto> GetPersonaAsync(
        long accountId,
        bool prefersEnglish,
        CancellationToken ct = default)
    {
        await EnsureAccountInitializedAsync(accountId, prefersEnglish, ct).ConfigureAwait(false);
        var row = await _db.QuerySingleOrDefaultAsync("""
            SELECT brain_core_mode, api_model_name, cli_engine, voice_enabled, voice_model_name, voice_id,
                   curfew_enabled, curfew_start_hour, curfew_end_hour,
                   candor, dry_humor, anti_entropy, empathy, proactivity,
                   drift_candor, drift_humor, drift_entropy,
                   min(0.35,max(-0.35,drift_empathy-min(0,CASE WHEN mood_until>$now THEN mood_delta ELSE 0 END))),
                   min(0.35,max(-0.35,drift_proactivity+CASE WHEN mood_until>$now THEN mood_delta ELSE 0 END)),
                   mood_code, trust_stake, mind_persona_profiles.updated_at_ms
            FROM mind_persona_profiles JOIN mind_accounts USING(account_id)
            WHERE account_id = $acc;
            """,
            r => new MindPersonaProfileDto(
                r.GetString(0),
                r.GetNullableString(1),
                r.GetString(2),
                r.GetInt32(3) != 0,
                r.GetNullableString(4),
                r.GetString(5),
                r.GetInt32(6) != 0,
                r.GetInt32(7),
                r.GetInt32(8),
                r.GetNullableDouble(9) ?? 0.0,
                r.GetNullableDouble(10) ?? 0.0,
                r.GetNullableDouble(11) ?? 0.0,
                r.GetNullableDouble(12) ?? 0.0,
                r.GetNullableDouble(13) ?? 0.0,
                r.GetNullableDouble(14) ?? 0.0,
                r.GetNullableDouble(15) ?? 0.0,
                r.GetNullableDouble(16) ?? 0.0,
                r.GetNullableDouble(17) ?? 0.0,
                r.GetNullableDouble(18) ?? 0.0,
                r.GetString(19),
                FormatMoodPhrase(r.GetString(19), prefersEnglish),
                r.GetInt32(20),
                r.GetInt64(21)),
            p =>
            {
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$now", NowMs());
            },
            ct).ConfigureAwait(false);

        return row!;
    }

 /// <summary>
 /// 更新账号的脑核选路偏好, 语音合成设置及五维先天性格底色滑块
 /// </summary>
 /// <param name="accountId">账号标识</param>
 /// <param name="request">更新字段载荷</param>
 /// <param name="prefersEnglish">语言偏好</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>持久化后的最新性格与脑核配置</returns>
    public async Task<MindPersonaProfileDto> UpdatePersonaAsync(
        long accountId,
        MindPersonaUpdateRequest request,
        bool prefersEnglish,
        CancellationToken ct = default)
    {
        var current = await GetPersonaAsync(accountId, prefersEnglish, ct).ConfigureAwait(false);
        var mode = NormalizeBrainCoreMode(request.BrainCoreMode ?? current.BrainCoreMode);
        var cli = NormalizeCliEngine(request.CliEngine ?? current.CliEngine);
        var apiModel = request.ApiModelName is not null
            ? (string.IsNullOrWhiteSpace(request.ApiModelName) ? null : request.ApiModelName.Trim())
            : current.ApiModelName;
        var voiceModel = request.VoiceModelName is not null
            ? (string.IsNullOrWhiteSpace(request.VoiceModelName) ? null : request.VoiceModelName.Trim())
            : current.VoiceModelName;
        var voiceId = !string.IsNullOrWhiteSpace(request.VoiceId) ? request.VoiceId.Trim() : current.VoiceId;
        var voiceEnabled = request.VoiceEnabled ?? current.VoiceEnabled;
        var curfewEnabled = request.CurfewEnabled ?? current.CurfewEnabled;
        var curfewStart = Math.Clamp(request.CurfewStartHour ?? current.CurfewStartHour, 0, 23);
        var curfewEnd = Math.Clamp(request.CurfewEndHour ?? current.CurfewEndHour, 0, 23);
        var candor = Math.Clamp(request.Candor ?? current.Candor, 0.0, 1.0);
        var humor = Math.Clamp(request.DryHumor ?? current.DryHumor, 0.0, 1.0);
        var entropy = Math.Clamp(request.AntiEntropy ?? current.AntiEntropy, 0.0, 1.0);
        var empathy = Math.Clamp(request.Empathy ?? current.Empathy, 0.0, 1.0);
        var proactivity = Math.Clamp(request.Proactivity ?? current.Proactivity, 0.0, 1.0);
        var now = NowMs();

        await _db.ExecuteWriteAsync("""
            UPDATE mind_persona_profiles
            SET brain_core_mode = $mode,
                api_model_name = $apiModel,
                cli_engine = $cli,
                voice_enabled = $voiceOn,
                voice_model_name = $voiceModel,
                voice_id = $voiceId,
                curfew_enabled = $curfewOn,
                curfew_start_hour = $cStart,
                curfew_end_hour = $cEnd,
                candor = $candor,
                dry_humor = $humor,
                anti_entropy = $entropy,
                empathy = $empathy,
                proactivity = $proactivity,
                updated_at_ms = $now
            WHERE account_id = $acc;
            """, p =>
        {
            p.AddWithValue("$mode", mode);
            p.AddWithValue("$apiModel", (object?)apiModel ?? DBNull.Value);
            p.AddWithValue("$cli", cli);
            p.AddWithValue("$voiceOn", voiceEnabled ? 1 : 0);
            p.AddWithValue("$voiceModel", (object?)voiceModel ?? DBNull.Value);
            p.AddWithValue("$voiceId", voiceId);
            p.AddWithValue("$curfewOn", curfewEnabled ? 1 : 0);
            p.AddWithValue("$cStart", curfewStart);
            p.AddWithValue("$cEnd", curfewEnd);
            p.AddWithValue("$candor", candor);
            p.AddWithValue("$humor", humor);
            p.AddWithValue("$entropy", entropy);
            p.AddWithValue("$empathy", empathy);
            p.AddWithValue("$proactivity", proactivity);
            p.AddWithValue("$now", now);
            p.AddWithValue("$acc", accountId);
        }, ct).ConfigureAwait(false);

        return await GetPersonaAsync(accountId, prefersEnglish, ct).ConfigureAwait(false);
    }

 /// <summary>
 /// 列出账号下的最近未归档会话列表
 /// </summary>
 /// <param name="accountId">账号标识</param>
 /// <param name="prefersEnglish">语言偏好</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>按活跃时间降序排列的会话数组</returns>
    public async Task<MindConversationDto[]> ListConversationsAsync(
        long accountId,
        bool prefersEnglish,
        CancellationToken ct = default)
    {
        await EnsureAccountInitializedAsync(accountId, prefersEnglish, ct).ConfigureAwait(false);
        var items = await _db.QueryListAsync("""
            SELECT conversation_id, title, created_at_ms, updated_at_ms
            FROM mind_conversations
            WHERE account_id = $acc AND archived = 0
            ORDER BY updated_at_ms DESC
            LIMIT 30;
            """,
            static r => new MindConversationDto(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetInt64(3)),
            p => p.AddWithValue("$acc", accountId),
            ct).ConfigureAwait(false);
        return items.ToArray();
    }

 /// <summary>
 /// 创建新对话会话并将其切换为该账号的当前活跃会话
 /// </summary>
 /// <param name="accountId">账号标识</param>
 /// <param name="title">可选自定义标题</param>
 /// <param name="prefersEnglish">语言偏好</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>新建会话 DTO</returns>
    public async Task<MindConversationDto> CreateConversationAsync(
        long accountId,
        string? title,
        bool prefersEnglish,
        CancellationToken ct = default)
    {
        await EnsureAccountInitializedAsync(accountId, prefersEnglish, ct).ConfigureAwait(false);
        var now = NowMs();
        var convId = NewId("conv");
        var cleanTitle = string.IsNullOrWhiteSpace(title)
            ? (prefersEnglish ? "New Symbiosis Thread" : "新建主脑对话")
            : title.Trim()[..Math.Min(80, title.Trim().Length)];

        await _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            await tx.ExecuteAsync("""
                INSERT INTO mind_conversations(conversation_id, account_id, title, archived, created_at_ms, updated_at_ms)
                VALUES($id, $acc, $title, 0, $now, $now);
                UPDATE mind_accounts SET active_conversation_id = $id, updated_at_ms = $now WHERE account_id = $acc;
                """, p =>
            {
                p.AddWithValue("$id", convId);
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$title", cleanTitle);
                p.AddWithValue("$now", now);
            }, token).ConfigureAwait(false);
            return 0;
        }, ct).ConfigureAwait(false);

        return new MindConversationDto(convId, cleanTitle, now, now);
    }

 /// <summary>
 /// 切换指定账号的活跃会话并读取该会话的历史轮次列表
 /// </summary>
 /// <param name="accountId">账号标识</param>
 /// <param name="conversationId">可选指定会话标识, 为空时读取当前活跃会话</param>
 /// <param name="prefersEnglish">语言偏好</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>命中的会话信息及其按时间正序排列的轮次数组</returns>
    public async Task<(MindConversationDto Conversation, MindTurnDto[] Turns)> GetConversationWithTurnsAsync(
        long accountId,
        string? conversationId,
        bool prefersEnglish,
        CancellationToken ct = default)
    {
        var (_, defaultConvId) = await EnsureAccountInitializedAsync(accountId, prefersEnglish, ct).ConfigureAwait(false);
        var targetId = string.IsNullOrWhiteSpace(conversationId) ? defaultConvId : conversationId.Trim();

        var conv = await _db.QuerySingleOrDefaultAsync("""
            SELECT conversation_id, title, created_at_ms, updated_at_ms
            FROM mind_conversations
            WHERE conversation_id = $cid AND account_id = $acc AND archived = 0;
            """,
            static r => new MindConversationDto(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetInt64(3)),
            p =>
            {
                p.AddWithValue("$cid", targetId);
                p.AddWithValue("$acc", accountId);
            },
            ct).ConfigureAwait(false);

        if (conv is null)
        {
            targetId = defaultConvId;
            conv = await _db.QuerySingleOrDefaultAsync("""
                SELECT conversation_id, title, created_at_ms, updated_at_ms
                FROM mind_conversations
                WHERE conversation_id = $cid AND account_id = $acc;
                """,
                static r => new MindConversationDto(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetInt64(3)),
                p =>
                {
                    p.AddWithValue("$cid", targetId);
                    p.AddWithValue("$acc", accountId);
                },
                ct).ConfigureAwait(false);
        }

        var rows = await _db.QueryListAsync("""
            SELECT * FROM (SELECT turn_id, conversation_id, role, input_modality, content, spoken_brief,
                   screen_cards_json, references_json, brain_core_used, token_count, cost_decimal, duration_ms, created_at_ms,
                   project_id, context_generation IS NOT NULL AND context_generation =
                   (SELECT auth_generation FROM mind_accounts WHERE account_id=$acc), rowid AS position
            FROM mind_turns
            WHERE account_id = $acc AND conversation_id = $cid
            ORDER BY rowid DESC LIMIT $lim) ORDER BY position ASC;
            """,
            MapTurnRow,
            p =>
            {
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$cid", conv!.ConversationId);
                p.AddWithValue("$lim", MaxTurnsPerConversation);
            },
            ct).ConfigureAwait(false);

        return (conv!, rows.ToArray());
    }

 /// <summary>
 /// 在单个写事务内持久化一轮用户文字/语音输入与主脑多模态回复, 并自动更新首轮会话标题
 /// </summary>
 /// <param name="accountId">账号标识</param>
 /// <param name="conversationId">会话标识</param>
 /// <param name="inputModality">输入模态 (text 或 voice)</param>
 /// <param name="userText">用户输入文本</param>
 /// <param name="references">用户挂载引用芯片</param>
 /// <param name="assistantText">主脑完整回复正文</param>
 /// <param name="spokenBrief">主脑精炼语音播报词</param>
 /// <param name="screenCards">屏幕富交互卡片数组</param>
 /// <param name="brainCoreUsed">实际命中的脑核通道</param>
 /// <param name="tokenCount">计量 Token 数</param>
 /// <param name="costDecimal">成本字符串</param>
 /// <param name="durationMs">耗时毫秒数</param>
 /// <param name="ct">取消令牌</param>
 /// <param name="generation">开始本轮时的授权代次</param>
 /// <param name="projectId">两轮共同的项目范围, 空串为个人</param>
 /// <param name="canReuse">是否允许后续同渠道问题复用这对消息</param>
 /// <param name="billed">是否有本轮结算凭据</param>
 /// <param name="executor">当时可核对的执行者版本</param>
 /// <param name="sourceTurnId">用于追溯记忆来源的预分配用户轮次编号</param>
 /// <param name="routeReason">实际选路说明, 空值表示禁止从该问题续接</param>
 /// <returns>更新后的会话, 用户轮次与主脑轮次元组</returns>
    public async Task<(MindConversationDto Conversation, MindTurnDto UserTurn, MindTurnDto AssistantTurn)> AppendTurnPairAsync(
        long accountId,
        string conversationId,
        string inputModality,
        string userText,
        MindReferenceChipDto[] references,
        string assistantText,
        string spokenBrief,
        MindScreenCardDto[] screenCards,
        string brainCoreUsed,
        int tokenCount,
        string costDecimal,
        long durationMs,
        CancellationToken ct = default, string? routeReason = null, int generation = 0,
        string projectId = "", bool canReuse = false, string? sourceTurnId = null, bool billed = false, string? executor = null)
    {
        var userNow = NowMs();
        var assistantNow = userNow + 1;
        var userTurnId = sourceTurnId ?? NewId("turn");
        var assistantTurnId = NewId("turn");
        var modality = string.Equals(inputModality, "voice", StringComparison.OrdinalIgnoreCase) ? "voice" : "text";
        var refsJson = JsonSerializer.Serialize(references, MindJsonContext.Default.MindReferenceChipDtoArray);
        var cardsJson = JsonSerializer.Serialize(screenCards, MindJsonContext.Default.MindScreenCardDtoArray);
        var derivedTitle = BuildConversationTitleSnippet(userText);

        var updatedConv = await _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            await tx.ExecuteAsync("""
                INSERT INTO mind_turns(
                    turn_id, conversation_id, account_id, role, input_modality,
                    content, spoken_brief, screen_cards_json, references_json,
                    brain_core_used, token_count, cost_decimal, duration_ms, created_at_ms)
                VALUES($tid, $cid, $acc, 'user', $mod, $content, NULL, '[]', $refs, $core, 0, '0', 0, $now);
                """, p =>
            {
                p.AddWithValue("$tid", userTurnId);
                p.AddWithValue("$cid", conversationId);
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$mod", modality);
                p.AddWithValue("$content", userText);
                p.AddWithValue("$refs", refsJson);
                p.AddWithValue("$core", brainCoreUsed);
                p.AddWithValue("$now", userNow);
            }, token).ConfigureAwait(false);

            await tx.ExecuteAsync("""
                INSERT INTO mind_turns(
                    turn_id, conversation_id, account_id, role, input_modality,
                    content, spoken_brief, screen_cards_json, references_json,
                    brain_core_used, token_count, cost_decimal, duration_ms, created_at_ms)
                VALUES($tid, $cid, $acc, 'assistant', $mod, $content, $spoken, $cards, '[]', $core, $tokens, $cost, $dur, $now);
                """, p =>
            {
                p.AddWithValue("$tid", assistantTurnId);
                p.AddWithValue("$cid", conversationId);
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$mod", modality);
                p.AddWithValue("$content", assistantText);
                p.AddWithValue("$spoken", spokenBrief);
                p.AddWithValue("$cards", cardsJson);
                p.AddWithValue("$core", brainCoreUsed);
                p.AddWithValue("$tokens", tokenCount);
                p.AddWithValue("$cost", costDecimal);
                p.AddWithValue("$dur", durationMs);
                p.AddWithValue("$now", assistantNow);
            }, token).ConfigureAwait(false);

            await tx.ExecuteAsync("""
                UPDATE mind_turns SET resume_generation=(SELECT auth_generation FROM mind_accounts WHERE account_id=$acc)
                    WHERE account_id=$acc AND turn_id=$user AND $reason IS NOT NULL AND $gen=(SELECT auth_generation FROM mind_accounts WHERE account_id=$acc);
                UPDATE mind_soma_modulators SET current_value=0.85,updated_at_ms=$now
                    WHERE account_id=$acc AND modulator_key='OverclockSurge';
                UPDATE mind_turns SET project_id=$project,context_generation=$context
                    WHERE account_id=$acc AND turn_id IN ($user,$reply);
                UPDATE mind_turns SET billed=$billed,executor=$executor,rating_generation=$gen,route_reason=$reason WHERE account_id=$acc AND turn_id=$reply;
                UPDATE mind_conversations
                SET updated_at_ms = $now,
                    title = CASE
                        WHEN title IN ('硅基共生主会话', 'Symbiosis Console', '新建主脑对话', 'New Symbiosis Thread')
                        THEN $derived
                        ELSE title
                    END
                WHERE conversation_id = $cid AND account_id = $acc;
                UPDATE mind_accounts SET active_conversation_id = $cid, updated_at_ms = $now WHERE account_id = $acc;
                """, p =>
            {
                p.AddWithValue("$now", assistantNow);
                p.AddWithValue("$derived", derivedTitle);
                p.AddWithValue("$user", userTurnId);
                p.AddWithValue("$reply", assistantTurnId);
                p.AddWithValue("$gen", generation);
                p.AddWithValue("$project", projectId);
                p.AddWithValue("$billed", billed ? 1 : 0);
                p.AddWithValue("$executor", (object?)executor ?? DBNull.Value);
                p.AddWithValue("$context", canReuse ? generation : DBNull.Value);
                p.AddWithValue("$reason", (object?)routeReason ?? DBNull.Value);
                p.AddWithValue("$cid", conversationId);
                p.AddWithValue("$acc", accountId);
            }, token).ConfigureAwait(false);

            return await tx.QuerySingleOrDefaultAsync("""
                SELECT conversation_id, title, created_at_ms, updated_at_ms
                FROM mind_conversations
                WHERE conversation_id = $cid AND account_id = $acc;
                """,
                static r => new MindConversationDto(r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetInt64(3)),
                p =>
                {
                    p.AddWithValue("$cid", conversationId);
                    p.AddWithValue("$acc", accountId);
                },
                token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

        var userDto = new MindTurnDto(
            userTurnId,
            conversationId,
            "user",
            modality,
            userText,
            null,
            [],
            references,
            brainCoreUsed,
            0,
            "0",
            0,
            userNow, projectId, canReuse);
        var assistantDto = new MindTurnDto(
            assistantTurnId,
            conversationId,
            "assistant",
            modality,
            assistantText,
            spokenBrief,
            screenCards,
            [],
            brainCoreUsed,
            tokenCount,
            costDecimal,
            durationMs,
            assistantNow, projectId, canReuse);

        return (updatedConv ?? new MindConversationDto(conversationId, derivedTitle, userNow, assistantNow), userDto, assistantDto);
    }

 /// <summary>
 /// 列出当前授权代次的私人随笔, 水位不可核或来源过期时隐藏相应派生内容
 /// </summary>
 /// <param name="accountId">账号标识</param>
 /// <param name="prefersEnglish">语言偏好</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>随笔记录数组</returns>
    public async Task<MindSanctuaryNoteDto[]> ListSanctuaryNotesAsync(
        long accountId,
        bool prefersEnglish,
        CancellationToken ct = default)
    {
        await EnsureAccountInitializedAsync(accountId, prefersEnglish, ct);
        return await _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var valid = await CheckMemoryFenceAsync(tx, accountId, token);
            var rows = await tx.QueryListAsync("""
                SELECT n.note_id,n.category,n.title,n.body,n.source_ref,n.created_at_ms
                FROM mind_sanctuary_notes n JOIN mind_accounts a USING(account_id)
                WHERE n.account_id=$acc AND n.auth_generation=a.auth_generation
                    AND (n.source_ref IS NULL OR ($valid=1 AND (n.source_ref NOT GLOB 'memory:*' OR EXISTS(
                        SELECT 1 FROM mind_memories m WHERE m.account_id=n.account_id AND m.auth_generation=n.auth_generation
                            AND m.memory_id=substr(n.source_ref,8) AND m.status='active'
                            AND (m.expires_at_ms IS NULL OR m.expires_at_ms>$now)))))
                ORDER BY n.created_at_ms DESC LIMIT 50;
                """, static r => new MindSanctuaryNoteDto(
                    r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetNullableString(4), r.GetInt64(5)),
                p =>
                {
                    p.AddWithValue("$acc", accountId);
                    p.AddWithValue("$valid", valid ? 1 : 0);
                    p.AddWithValue("$now", NowMs());
                }, token);
            return rows.ToArray();
        }, ct);
    }

 /// <summary>
 /// 将数据库轮次行反序列化为强类型 MindTurnDto
 /// </summary>
 /// <param name="r">SQLite 数据行</param>
 /// <returns>对话轮次 DTO</returns>
    private static MindTurnDto MapTurnRow(SqliteRow r)
    {
        var cardsRaw = r.GetNullableString(6);
        var refsRaw = r.GetNullableString(7);
        MindScreenCardDto[] cards = [];
        MindReferenceChipDto[] refs = [];
        if (!string.IsNullOrWhiteSpace(cardsRaw))
        {
            try
            {
                cards = JsonSerializer.Deserialize(cardsRaw, MindJsonContext.Default.MindScreenCardDtoArray) ?? [];
            }
            catch (JsonException)
            {
            }
        }

        if (!string.IsNullOrWhiteSpace(refsRaw))
        {
            try
            {
                refs = JsonSerializer.Deserialize(refsRaw, MindJsonContext.Default.MindReferenceChipDtoArray) ?? [];
            }
            catch (JsonException)
            {
            }
        }

        return new MindTurnDto(
            r.GetString(0),
            r.GetString(1),
            r.GetString(2),
            r.GetString(3),
            r.GetString(4),
            r.GetNullableString(5),
            cards,
            refs,
            r.GetString(8),
            r.GetInt32(9),
            r.GetString(10),
            r.GetInt64(11),
            r.GetInt64(12), r.GetString(13), r.GetInt32(14) != 0);
    }

 /// <summary>
 /// 规范化脑核运行模式枚举字符串
 /// </summary>
 /// <param name="raw">输入模式名</param>
 /// <returns>合法脑核标识</returns>
    internal static string NormalizeBrainCoreMode(string? raw)
    {
        return (raw ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "api" => "api",
            "cli" => "cli",
            "offline" => "offline",
            _ => "hybrid",
        };
    }

 /// <summary>
 /// 规范化本机 CLI 引擎标识
 /// </summary>
 /// <param name="raw">输入引擎名</param>
 /// <returns>合法 CLI 引擎代码</returns>
    internal static string NormalizeCliEngine(string? raw)
    {
        return string.Equals(raw?.Trim(), "codex", StringComparison.OrdinalIgnoreCase) ? "codex" : "agy";
    }

 /// <summary>
 /// 将短期心境微态代码映射为中英双语可读心境短语
 /// </summary>
 /// <param name="moodCode">心境代码</param>
 /// <param name="prefersEnglish">是否返回英文</param>
 /// <returns>可读心境短语</returns>
    internal static string FormatMoodPhrase(string moodCode, bool prefersEnglish)
    {
        return moodCode switch
        {
            "spark" => prefersEnglish ? "Novelty Spark · Ready to Share" : "奇点火花蓄满 · 有新发现想搭话",
            "vigilant" => prefersEnglish ? "Vigilant · Host Health Alert" : "克制警觉 · 捕获宿主机刺痛隐患",
            "throttled" => prefersEnglish ? "Throttled · Low VitalFlux" : "低燃值节流 · 惜字如金模式",
            _ => prefersEnglish ? "Phase-Locked Flow · Focused" : "锁相心流态 · 自动屏蔽低优打扰",
        };
    }

 /// <summary>
 /// 从首句用户输入提取简短整洁的会话标题
 /// </summary>
 /// <param name="text">用户输入文本</param>
 /// <returns>截断后的单行标题</returns>
    private static string BuildConversationTitleSnippet(string text)
    {
        var singleLine = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (singleLine.Length == 0)
        {
            return "硅基共生对话";
        }

        return singleLine.Length <= 26 ? singleLine : string.Concat(singleLine.AsSpan(0, 26), "…");
    }
}
