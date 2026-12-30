using System.Security.Cryptography;
using System.Text.Json;
using Harbor.Sqlite;

namespace Harbor.Mind.Server;

/// <summary>
/// 通过 Harbor.Sqlite 写门控管理主脑私有 mind.db 的按账号与授权代次隔离持久化访问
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
 /// <param name="db">Harbor.Sqlite 数据库访问门控</param>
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
                ? "Harbor Mind is online. Ready for text or voice."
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
                   drift_candor, drift_humor, drift_entropy, drift_empathy, drift_proactivity,
                   mood_code, trust_stake, updated_at_ms
            FROM mind_persona_profiles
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
            p => p.AddWithValue("$acc", accountId),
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
            SELECT turn_id, conversation_id, role, input_modality, content, spoken_brief,
                   screen_cards_json, references_json, brain_core_used, token_count, cost_decimal, duration_ms, created_at_ms
            FROM mind_turns
            WHERE account_id = $acc AND conversation_id = $cid
            ORDER BY created_at_ms ASC, turn_id ASC
            LIMIT $lim;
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
        CancellationToken ct = default)
    {
        var userNow = NowMs();
        var assistantNow = userNow + 1;
        var userTurnId = NewId("turn");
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
            userNow);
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
            assistantNow);

        return (updatedConv ?? new MindConversationDto(conversationId, derivedTitle, userNow, assistantNow), userDto, assistantDto);
    }

 /// <summary>
 /// 列出指定账号在当前有效授权代次下的全部未过期记忆条目
 /// </summary>
 /// <param name="accountId">账号标识</param>
 /// <param name="prefersEnglish">语言偏好</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>按更新时间降序排列的记忆条目数组</returns>
    public async Task<MindMemoryItemDto[]> ListMemoriesAsync(
        long accountId,
        bool prefersEnglish,
        CancellationToken ct = default)
    {
        var (gen, _) = await EnsureAccountInitializedAsync(accountId, prefersEnglish, ct).ConfigureAwait(false);
        var now = NowMs();
        var items = await _db.QueryListAsync("""
            SELECT memory_id, kind, title, content, source_ref, sensitivity, locked, version, expires_at_ms, updated_at_ms
            FROM mind_memories
            WHERE account_id = $acc
              AND auth_generation = $gen
              AND (expires_at_ms IS NULL OR expires_at_ms > $now)
            ORDER BY locked DESC, updated_at_ms DESC
            LIMIT 200;
            """,
            static r => new MindMemoryItemDto(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetNullableString(4),
                r.GetString(5),
                r.GetInt32(6) != 0,
                r.GetInt32(7),
                r.GetNullableInt64(8),
                r.GetInt64(9)),
            p =>
            {
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$gen", gen);
                p.AddWithValue("$now", now);
            },
            ct).ConfigureAwait(false);
        return items.ToArray();
    }

 /// <summary>
 /// 新增或按标题更新账号记忆条目, 同时将待归并债微幅递增以反映新记忆写入
 /// </summary>
 /// <param name="accountId">账号标识</param>
 /// <param name="input">记忆内容请求</param>
 /// <param name="sourceRef">可选来源标识</param>
 /// <param name="prefersEnglish">语言偏好</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>持久化后的记忆条目</returns>
    public async Task<MindMemoryItemDto> UpsertMemoryAsync(
        long accountId,
        MindUpsertMemoryRequest input,
        string? sourceRef,
        bool prefersEnglish,
        CancellationToken ct = default)
    {
        var title = (input.Title ?? string.Empty).Trim();
        var content = (input.Content ?? string.Empty).Trim();
        if (title.Length is 0 or > 120 || content.Length is 0 or > 2000)
        {
            throw new MindApiException(400, "invalid_request", "记忆标题与内容不能为空且不可超出长度上限", "Memory title and content must be non-empty and within length limits");
        }

        var kind = input.Kind?.Trim().ToLowerInvariant() switch
        {
            "preference" => "preference",
            "fact" => "fact",
            "episodic" => "episodic",
            "ephemeral" => "ephemeral",
            _ => "fact",
        };
        var sensitivity = string.Equals(input.Sensitivity, "local_only", StringComparison.OrdinalIgnoreCase)
            ? "local_only"
            : "normal";
        await EnsureAccountInitializedAsync(accountId, prefersEnglish, ct).ConfigureAwait(false);
        var now = NowMs();
        long? expiresAt = input.TtlHours is > 0
            ? now + Math.Clamp(input.TtlHours.Value, 1, 24 * 365) * 3600_000L
            : (kind == "ephemeral" ? now + 48 * 3600_000L : null);

        return await _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var gen = checked((int)await tx.QueryScalarInt64Async(
                "SELECT auth_generation FROM mind_accounts WHERE account_id=$acc;",
                p => p.AddWithValue("$acc", accountId), token));
            var existing = await tx.QuerySingleOrDefaultAsync("""
                SELECT memory_id, locked, version
                FROM mind_memories
                WHERE account_id = $acc AND auth_generation = $gen AND title = $title;
                """,
                static r => (Id: r.GetNullableString(0), Locked: r.GetInt32(1) != 0, Version: r.GetInt32(2)),
                p =>
                {
                    p.AddWithValue("$acc", accountId);
                    p.AddWithValue("$gen", gen);
                    p.AddWithValue("$title", title);
                },
                token).ConfigureAwait(false);

            string memoryId;
            int version;
            if (!string.IsNullOrEmpty(existing.Id))
            {
                memoryId = existing.Id!;
                version = existing.Version + 1;
                await tx.ExecuteAsync("""
                    UPDATE mind_memories
                    SET kind = $kind,
                        content = $content,
                        source_ref = $src,
                        sensitivity = $sens,
                        locked = $locked,
                        expires_at_ms = $exp,
                        version = $ver,
                        updated_at_ms = $now
                    WHERE memory_id = $id AND account_id = $acc;
                    """, p =>
                {
                    p.AddWithValue("$kind", kind);
                    p.AddWithValue("$content", content);
                    p.AddWithValue("$src", (object?)sourceRef ?? DBNull.Value);
                    p.AddWithValue("$sens", sensitivity);
                    p.AddWithValue("$locked", input.Locked ? 1 : 0);
                    p.AddWithValue("$exp", (object?)expiresAt ?? DBNull.Value);
                    p.AddWithValue("$ver", version);
                    p.AddWithValue("$now", now);
                    p.AddWithValue("$id", memoryId);
                    p.AddWithValue("$acc", accountId);
                }, token).ConfigureAwait(false);
            }
            else
            {
                var count = await tx.QueryScalarInt64Async(
                    "SELECT count(*) FROM mind_memories WHERE account_id = $acc;",
                    p => p.AddWithValue("$acc", accountId),
                    token).ConfigureAwait(false);
                if (count >= MaxMemoriesPerAccount)
                {
                    throw new MindApiException(429, "memory_limit_reached", "记忆条目数量已达上限", "Memory capacity limit reached");
                }

                memoryId = NewId("mem");
                version = 1;
                await tx.ExecuteAsync("""
                    INSERT INTO mind_memories(
                        memory_id, account_id, kind, title, content, source_ref, sensitivity,
                        locked, auth_generation, expires_at_ms, version, created_at_ms, updated_at_ms)
                    VALUES($id, $acc, $kind, $title, $content, $src, $sens, $locked, $gen, $exp, 1, $now, $now);
                    """, p =>
                {
                    p.AddWithValue("$id", memoryId);
                    p.AddWithValue("$acc", accountId);
                    p.AddWithValue("$kind", kind);
                    p.AddWithValue("$title", title);
                    p.AddWithValue("$content", content);
                    p.AddWithValue("$src", (object?)sourceRef ?? DBNull.Value);
                    p.AddWithValue("$sens", sensitivity);
                    p.AddWithValue("$locked", input.Locked ? 1 : 0);
                    p.AddWithValue("$gen", gen);
                    p.AddWithValue("$exp", (object?)expiresAt ?? DBNull.Value);
                    p.AddWithValue("$now", now);
                }, token).ConfigureAwait(false);
            }

            return new MindMemoryItemDto(
                memoryId,
                kind,
                title,
                content,
                sourceRef,
                sensitivity,
                input.Locked,
                version,
                expiresAt,
                now);
        }, ct).ConfigureAwait(false);
    }

 /// <summary>
 /// 立即物理遗忘并删除指定记忆条目及私人随笔中的关联引用, 确保已删除内容绝不复活
 /// </summary>
 /// <param name="accountId">账号标识</param>
 /// <param name="memoryId">待遗忘的记忆标识</param>
 /// <param name="ct">取消令牌</param>
 /// <returns>存在并成功删除时返回真</returns>
    public Task<bool> ForgetMemoryAsync(long accountId, string memoryId, CancellationToken ct = default)
    {
        return _db.ExecuteInWriteTransactionAsync(async (tx, token) =>
        {
            var deleted = await tx.ExecuteAsync(
                "DELETE FROM mind_memories WHERE memory_id = $id AND account_id = $acc;",
                p =>
                {
                    p.AddWithValue("$id", memoryId);
                    p.AddWithValue("$acc", accountId);
                },
                token).ConfigureAwait(false);
            await tx.ExecuteAsync(
                "DELETE FROM mind_sanctuary_notes WHERE account_id = $acc AND source_ref = $src;",
                p =>
                {
                    p.AddWithValue("$acc", accountId);
                    p.AddWithValue("$src", $"memory:{memoryId}");
                },
                token).ConfigureAwait(false);
            return deleted > 0;
        }, ct);
    }

 /// <summary>
 /// 列出账号当前授权代次下的私人自留地观察随笔列表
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
        var (gen, _) = await EnsureAccountInitializedAsync(accountId, prefersEnglish, ct).ConfigureAwait(false);
        var rows = await _db.QueryListAsync("""
            SELECT note_id, category, title, body, source_ref, created_at_ms
            FROM mind_sanctuary_notes
            WHERE account_id = $acc AND auth_generation = $gen
            ORDER BY created_at_ms DESC
            LIMIT 50;
            """,
            static r => new MindSanctuaryNoteDto(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetNullableString(4),
                r.GetInt64(5)),
            p =>
            {
                p.AddWithValue("$acc", accountId);
                p.AddWithValue("$gen", gen);
            },
            ct).ConfigureAwait(false);
        return rows.ToArray();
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
            r.GetInt64(12));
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
