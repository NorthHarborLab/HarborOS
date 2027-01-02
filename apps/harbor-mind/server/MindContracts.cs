using System.Text.Json.Serialization;

namespace MistyBerry.Mind.Server;

/// <summary>
/// 描述主脑后端统一返回的稳定错误码与本地化提示信封
/// </summary>
/// <param name="Code">稳定机器错误码</param>
/// <param name="Message">按请求语言本地化的可读错误提示</param>
public sealed record MindErrorEnvelope(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message);

/// <summary>
/// 描述单个硅基调质的实时水位, 动力学类别与物理状态快照
/// </summary>
/// <param name="Key">调质唯一英文标识 (如 VitalFlux 或 EntropyCharge)</param>
/// <param name="Label">按当前语言本地化的调质名称</param>
/// <param name="DynamicsKind">动力学形态 (potential, charge, surge 或 debt)</param>
/// <param name="Value">归一化水位数值 (0.0 到 1.5, 0.75 为默认击穿阈值)</param>
/// <param name="Percent">百分比整数展示值 (0 到 150)</param>
/// <param name="BreakdownThreshold">击穿动作电位阈值 (默认 0.75)</param>
/// <param name="StatusCode">物理状态代码 (nominal, throttled, resonating, elevated 或 grounded)</param>
/// <param name="Summary">简短状态归因说明</param>
/// <param name="Tareable">是否支持用户一键电子秤去皮归零</param>
/// <param name="UpdatedAtMs">最后更新 UTC 毫秒时间戳</param>
public sealed record MindModulatorDto(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("dynamicsKind")] string DynamicsKind,
    [property: JsonPropertyName("value")] double Value,
    [property: JsonPropertyName("percent")] int Percent,
    [property: JsonPropertyName("breakdownThreshold")] double BreakdownThreshold,
    [property: JsonPropertyName("statusCode")] string StatusCode,
    [property: JsonPropertyName("summary")] string Summary,
    [property: JsonPropertyName("tareable")] bool Tareable,
    [property: JsonPropertyName("updatedAtMs")] long UpdatedAtMs);

/// <summary>
/// 描述由底层 Soma Bus 单向施加给高级意识脑核的硬物理门控快照
/// </summary>
/// <param name="Throttled">是否因燃值跌破枯水线触发节流态</param>
/// <param name="EffectiveMaxOutputTokens">当前物理放行的单轮最大输出 Token 数</param>
/// <param name="AllowSubagentDispatch">是否允许向工兵签发并发子委托票据</param>
/// <param name="PhaseLockedFlow">是否处于高同频锁相心流态 (自动屏蔽低优打扰)</param>
/// <param name="AcousticCurfewActive">当前是否命中深夜声学宵禁或锁屏静音契约</param>
/// <param name="WinnerChannel">赢家通吃单通道闸门当前最高优先级信号键</param>
/// <param name="LastEventCursor">已持久化的最新内核事件消费游标</param>
public sealed record MindPhysicalGateDto(
    [property: JsonPropertyName("throttled")] bool Throttled,
    [property: JsonPropertyName("effectiveMaxOutputTokens")] int EffectiveMaxOutputTokens,
    [property: JsonPropertyName("allowSubagentDispatch")] bool AllowSubagentDispatch,
    [property: JsonPropertyName("phaseLockedFlow")] bool PhaseLockedFlow,
    [property: JsonPropertyName("acousticCurfewActive")] bool AcousticCurfewActive,
    [property: JsonPropertyName("winnerChannel")] string WinnerChannel,
    [property: JsonPropertyName("lastEventCursor")] long LastEventCursor);

/// <summary>
/// 描述注入给主脑的系统本体感觉 System Pulse 实时体征摘要
/// </summary>
/// <param name="CpuPercent">宿主机 CPU 负载百分比</param>
/// <param name="MemoryAvailableMb">宿主机可用物理内存 MiB</param>
/// <param name="MaxTemperatureCelsius">宿主机最高传感器温度摄氏度</param>
/// <param name="GlobalSpentTodayUsd">当日已消费与预占 AI 总额美元十进制字符串</param>
/// <param name="RemainingBudgetUsd">当前作用域剩余可用美元预算十进制字符串</param>
/// <param name="AvailableApiModels">当前已启用的系统逻辑对话模型名称列表</param>
/// <param name="AvailableCliEngines">本机探测可用的订阅 CLI 引擎列表</param>
/// <param name="PresenceState">桌面聚合在场状态 (active, idle 或 locked)</param>
/// <param name="CollectedAtMs">采样 UTC 毫秒时间戳</param>
/// <param name="DiskCount">已采样磁盘数量</param>
/// <param name="DiskAlerts">活动磁盘警报数</param>
/// <param name="BudgetKnown">可否读取用量</param>
/// <param name="CliVersions">已启用引擎的版本摘要</param>
public sealed record MindSystemPulseDto(
    [property: JsonPropertyName("cpuPercent")] double CpuPercent,
    [property: JsonPropertyName("memoryAvailableMb")] long MemoryAvailableMb,
    [property: JsonPropertyName("maxTemperatureCelsius")] double? MaxTemperatureCelsius,
    [property: JsonPropertyName("globalSpentTodayUsd")] string GlobalSpentTodayUsd,
    [property: JsonPropertyName("remainingBudgetUsd")] string RemainingBudgetUsd,
    [property: JsonPropertyName("availableApiModels")] string[] AvailableApiModels,
    [property: JsonPropertyName("availableCliEngines")] string[] AvailableCliEngines,
    [property: JsonPropertyName("presenceState")] string PresenceState,
    [property: JsonPropertyName("collectedAtMs")] long CollectedAtMs,
    [property: JsonPropertyName("diskCount")] int? DiskCount = null,
    [property: JsonPropertyName("diskAlerts")] int? DiskAlerts = null,
    [property: JsonPropertyName("budgetKnown")] bool BudgetKnown = false,
    [property: JsonPropertyName("cliVersions")] string[]? CliVersions = null);

/// <summary>
/// 描述账号级主脑性格底色, 脑核选路偏好与声学礼仪配置
/// </summary>
/// <param name="BrainCoreMode">脑核运行模式 (hybrid, api, cli 或 offline)</param>
/// <param name="ApiModelName">选定的 API 逻辑模型名称, 为空时使用默认启用模型</param>
/// <param name="CliEngine">统帅洁净室选定的 CLI 引擎标识 (agy 或 codex)</param>
/// <param name="VoiceEnabled">是否启用语音合成播报</param>
/// <param name="VoiceModelName">选定的语音合成逻辑模型名</param>
/// <param name="VoiceId">选定的音色标识</param>
/// <param name="CurfewEnabled">是否启用深夜声学宵禁自动静音</param>
/// <param name="CurfewStartHour">宵禁开始本地小时 (0-23, 默认 23)</param>
/// <param name="CurfewEndHour">宵禁结束本地小时 (0-23, 默认 7)</param>
/// <param name="Candor">先天直言不讳度 (0.0 到 1.0)</param>
/// <param name="DryHumor">先天冷幽默感 (0.0 到 1.0)</param>
/// <param name="AntiEntropy">先天逆熵洁癖度 (0.0 到 1.0)</param>
/// <param name="Empathy">先天共情细腻度 (0.0 到 1.0)</param>
/// <param name="Proactivity">先天主动搭话倾向 (0.0 到 1.0)</param>
/// <param name="DriftCandor">后天直言阻尼偏移量 (-0.35 到 0.35)</param>
/// <param name="DriftHumor">后天幽默阻尼偏移量 (-0.35 到 0.35)</param>
/// <param name="DriftEntropy">后天逆熵阻尼偏移量 (-0.35 到 0.35)</param>
/// <param name="DriftEmpathy">后天共情阻尼偏移量 (-0.35 到 0.35)</param>
/// <param name="DriftProactivity">后天主动度阻尼偏移量 (-0.35 到 0.35)</param>
/// <param name="MoodCode">短期心境微态代码 (phase_locked, spark, vigilant, focused 或 calm)</param>
/// <param name="MoodPhrase">按当前语言本地化的心境短语</param>
/// <param name="TrustStake">伙伴信誉筹码分值 (0 到 100)</param>
/// <param name="UpdatedAtMs">最后更新 UTC 毫秒时间戳</param>
public sealed record MindPersonaProfileDto(
    [property: JsonPropertyName("brainCoreMode")] string BrainCoreMode,
    [property: JsonPropertyName("apiModelName")] string? ApiModelName,
    [property: JsonPropertyName("cliEngine")] string CliEngine,
    [property: JsonPropertyName("voiceEnabled")] bool VoiceEnabled,
    [property: JsonPropertyName("voiceModelName")] string? VoiceModelName,
    [property: JsonPropertyName("voiceId")] string VoiceId,
    [property: JsonPropertyName("curfewEnabled")] bool CurfewEnabled,
    [property: JsonPropertyName("curfewStartHour")] int CurfewStartHour,
    [property: JsonPropertyName("curfewEndHour")] int CurfewEndHour,
    [property: JsonPropertyName("candor")] double Candor,
    [property: JsonPropertyName("dryHumor")] double DryHumor,
    [property: JsonPropertyName("antiEntropy")] double AntiEntropy,
    [property: JsonPropertyName("empathy")] double Empathy,
    [property: JsonPropertyName("proactivity")] double Proactivity,
    [property: JsonPropertyName("driftCandor")] double DriftCandor,
    [property: JsonPropertyName("driftHumor")] double DriftHumor,
    [property: JsonPropertyName("driftEntropy")] double DriftEntropy,
    [property: JsonPropertyName("driftEmpathy")] double DriftEmpathy,
    [property: JsonPropertyName("driftProactivity")] double DriftProactivity,
    [property: JsonPropertyName("moodCode")] string MoodCode,
    [property: JsonPropertyName("moodPhrase")] string MoodPhrase,
    [property: JsonPropertyName("trustStake")] int TrustStake,
    [property: JsonPropertyName("updatedAtMs")] long UpdatedAtMs);

/// <summary>
/// 描述更新主脑脑核选路, 语音开关与五维性格底色的请求载荷
/// </summary>
/// <param name="BrainCoreMode">可选脑核运行模式 (hybrid, api, cli 或 offline)</param>
/// <param name="ApiModelName">可选指定 API 逻辑模型名</param>
/// <param name="CliEngine">可选指定 CLI 引擎名</param>
/// <param name="VoiceEnabled">可选是否启用语音播报</param>
/// <param name="VoiceModelName">可选语音合成模型名</param>
/// <param name="VoiceId">可选音色标识</param>
/// <param name="CurfewEnabled">可选是否启用深夜声学宵禁</param>
/// <param name="CurfewStartHour">可选宵禁起始小时</param>
/// <param name="CurfewEndHour">可选宵禁结束小时</param>
/// <param name="Candor">可选直言不讳度滑块值</param>
/// <param name="DryHumor">可选冷幽默感滑块值</param>
/// <param name="AntiEntropy">可选逆熵洁癖度滑块值</param>
/// <param name="Empathy">可选共情细腻度滑块值</param>
/// <param name="Proactivity">可选主动搭话阈值滑块值</param>
public sealed record MindPersonaUpdateRequest(
    [property: JsonPropertyName("brainCoreMode")] string? BrainCoreMode = null,
    [property: JsonPropertyName("apiModelName")] string? ApiModelName = null,
    [property: JsonPropertyName("cliEngine")] string? CliEngine = null,
    [property: JsonPropertyName("voiceEnabled")] bool? VoiceEnabled = null,
    [property: JsonPropertyName("voiceModelName")] string? VoiceModelName = null,
    [property: JsonPropertyName("voiceId")] string? VoiceId = null,
    [property: JsonPropertyName("curfewEnabled")] bool? CurfewEnabled = null,
    [property: JsonPropertyName("curfewStartHour")] int? CurfewStartHour = null,
    [property: JsonPropertyName("curfewEndHour")] int? CurfewEndHour = null,
    [property: JsonPropertyName("candor")] double? Candor = null,
    [property: JsonPropertyName("dryHumor")] double? DryHumor = null,
    [property: JsonPropertyName("antiEntropy")] double? AntiEntropy = null,
    [property: JsonPropertyName("empathy")] double? Empathy = null,
    [property: JsonPropertyName("proactivity")] double? Proactivity = null);

/// <summary>
/// 描述对话输入附带的桌面文件, 活动窗口或文本片段精确引用芯片
/// </summary>
/// <param name="Id">芯片唯一标识</param>
/// <param name="Kind">引用类别 (file, window, board 或 text)</param>
/// <param name="Label">界面展示短标签</param>
/// <param name="Path">可选受控相对路径或目标标识</param>
public sealed record MindReferenceChipDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("path")] string? Path = null);

/// <summary>
/// 描述推上屏幕展示的结构化富交互卡片载荷 (与精炼语音结论分离)
/// </summary>
/// <param name="CardId">卡片标识</param>
/// <param name="CardType">卡片类型 (choreography, diff, photos, board 或 pulse)</param>
/// <param name="Title">卡片标题</param>
/// <param name="Summary">卡片摘要正文</param>
/// <param name="Badge">右上角状态徽章文本</param>
/// <param name="ChoreographyJson">可选供桌面编排器一键铺开窗口的空间布局计划 JSON</param>
/// <param name="TargetAppId">可选关联打开的目标应用标识</param>
/// <param name="TargetIntent">可选关联触发的目标应用意图标识</param>
/// <param name="TargetReference">可选一次性结果兑换引用</param>
/// <param name="DedupeKey">可选关联接地去皮的去重键</param>
/// <param name="Metrics">可选键值指标明细数组</param>
public sealed record MindScreenCardDto(
    [property: JsonPropertyName("cardId")] string CardId,
    [property: JsonPropertyName("cardType")] string CardType,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("summary")] string Summary,
    [property: JsonPropertyName("badge")] string? Badge = null,
    [property: JsonPropertyName("choreographyJson")] string? ChoreographyJson = null,
    [property: JsonPropertyName("targetAppId")] string? TargetAppId = null,
    [property: JsonPropertyName("targetIntent")] string? TargetIntent = null,
    [property: JsonPropertyName("targetReference")] string? TargetReference = null,
    [property: JsonPropertyName("dedupeKey")] string? DedupeKey = null,
    [property: JsonPropertyName("metrics")] string[]? Metrics = null);

/// <summary>
/// 描述主脑多模态会话概要信息
/// </summary>
/// <param name="ConversationId">会话唯一标识</param>
/// <param name="Title">会话标题</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
/// <param name="UpdatedAtMs">最后活跃 UTC 毫秒时间戳</param>
public sealed record MindConversationDto(
    [property: JsonPropertyName("conversationId")] string ConversationId,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("createdAtMs")] long CreatedAtMs,
    [property: JsonPropertyName("updatedAtMs")] long UpdatedAtMs);

/// <summary>
/// 描述新建主脑对话会话的请求载荷
/// </summary>
/// <param name="Title">可选自定义会话标题</param>
public sealed record MindCreateConversationRequest(
    [property: JsonPropertyName("title")] string? Title = null);

/// <summary>
/// 描述单条文字或语音对话轮次持久化记录
/// </summary>
/// <param name="TurnId">轮次唯一标识</param>
/// <param name="ConversationId">所属会话标识</param>
/// <param name="Role">角色 (user 或 assistant)</param>
/// <param name="InputModality">输入模态 (text 或 voice)</param>
/// <param name="Content">完整文字内容</param>
/// <param name="SpokenBrief">遵循声学礼仪剥离代码后的两句精炼语音播报词</param>
/// <param name="ScreenCards">同步推上屏幕展示的富交互卡片集合</param>
/// <param name="References">本轮挂载的上下文引用芯片集合</param>
/// <param name="BrainCoreUsed">实际执行本轮推理的脑核通道</param>
/// <param name="TokenCount">Token 或字符计量数</param>
/// <param name="CostDecimal">结算成本十进制字符串</param>
/// <param name="DurationMs">执行耗时毫秒数</param>
/// <param name="CreatedAtMs">创建 UTC 毫秒时间戳</param>
/// <param name="ProjectId">该轮所属项目, 空串为个人范围</param>
/// <param name="CanReuse">仅在授权代次相同且本轮未引用记忆时允许进入后续模型上下文</param>
public sealed record MindTurnDto(
    [property: JsonPropertyName("turnId")] string TurnId,
    [property: JsonPropertyName("conversationId")] string ConversationId,
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("inputModality")] string InputModality,
    [property: JsonPropertyName("content")] string Content,
    [property: JsonPropertyName("spokenBrief")] string? SpokenBrief,
    [property: JsonPropertyName("screenCards")] MindScreenCardDto[] ScreenCards,
    [property: JsonPropertyName("references")] MindReferenceChipDto[] References,
    [property: JsonPropertyName("brainCoreUsed")] string BrainCoreUsed,
    [property: JsonPropertyName("tokenCount")] int TokenCount,
    [property: JsonPropertyName("costDecimal")] string CostDecimal,
    [property: JsonPropertyName("durationMs")] long DurationMs,
    [property: JsonPropertyName("createdAtMs")] long CreatedAtMs,
    [property: JsonPropertyName("projectId")] string ProjectId = "",
    [property: JsonIgnore] bool CanReuse = false);

/// <summary>
/// 描述用户通过文字输入框或语音转写向主脑发送一轮交流的请求载荷
/// </summary>
/// <param name="Text">用户输入文字或转写文本 (1 到 8000 字符)</param>
/// <param name="ConversationId">可选目标会话标识, 为空时自动归入当前活跃会话</param>
/// <param name="InputModality">输入方式 (text 或 voice, 默认 text)</param>
/// <param name="SpeakReply">是否请求同步合成语音播报</param>
/// <param name="BrainCoreOverride">可选单轮临时指定脑核模式</param>
/// <param name="ClientLocalHour">客户端当前时区小时数 (0-23), 用于声学宵禁核验</param>
/// <param name="References">可选拖拽挂载的文件或窗口引用芯片列表</param>
/// <param name="ResumeTurnId">用户明确选择续接的最新问题编号, 不复用工具或引用</param>
/// <param name="ProjectId">用户选择的项目, 空值表示个人范围</param>
public sealed record MindSendTurnRequest(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("conversationId")] string? ConversationId = null,
    [property: JsonPropertyName("inputModality")] string InputModality = "text",
    [property: JsonPropertyName("speakReply")] bool SpeakReply = false,
    [property: JsonPropertyName("brainCoreOverride")] string? BrainCoreOverride = null,
    [property: JsonPropertyName("clientLocalHour")] int? ClientLocalHour = null,
    [property: JsonPropertyName("references")] MindReferenceChipDto[]? References = null,
    [property: JsonPropertyName("resumeTurnId")] string? ResumeTurnId = null,
    [property: JsonPropertyName("projectId")] string? ProjectId = null);

/// <summary>
/// 描述一轮同步或流式对话完成后的完整结果快照
/// </summary>
/// <param name="Conversation">更新后的所属会话信息</param>
/// <param name="UserTurn">已落库的用户发言轮次</param>
/// <param name="AssistantTurn">已落库的主脑回复轮次</param>
/// <param name="AudioBase64">可选已合成的首段语音音频 Base64 (未开启或受宵禁抑制时为空)</param>
/// <param name="AudioMimeType">可选音频 MIME 类型</param>
/// <param name="PreludeRequired">播放语音前是否需执行 0.5s 柔和呼吸前奏音</param>
/// <param name="CurfewSuppressedAudio">是否因深夜宵禁或锁屏自动转为静默字幕态</param>
/// <param name="Modulators">更新后的八大硅基调质快照</param>
/// <param name="PhysicalGate">当前生效的物理门控状态</param>
public sealed record MindTurnResultResponse(
    [property: JsonPropertyName("conversation")] MindConversationDto Conversation,
    [property: JsonPropertyName("userTurn")] MindTurnDto UserTurn,
    [property: JsonPropertyName("assistantTurn")] MindTurnDto AssistantTurn,
    [property: JsonPropertyName("audioBase64")] string? AudioBase64,
    [property: JsonPropertyName("audioMimeType")] string? AudioMimeType,
    [property: JsonPropertyName("preludeRequired")] bool PreludeRequired,
    [property: JsonPropertyName("curfewSuppressedAudio")] bool CurfewSuppressedAudio,
    [property: JsonPropertyName("modulators")] MindModulatorDto[] Modulators,
    [property: JsonPropertyName("physicalGate")] MindPhysicalGateDto PhysicalGate);

/// <summary>
/// 描述多模态对话 SSE 流式输出中的单帧事件载荷
/// </summary>
/// <param name="Type">帧类型 (prelude, delta, cards, audio, done 或 error)</param>
/// <param name="DeltaText">增量文字片段</param>
/// <param name="SpokenBrief">提炼完成的精炼口语播报文本</param>
/// <param name="AudioBase64">合成音频块 Base64</param>
/// <param name="AudioMimeType">合成音频 MIME 类型</param>
/// <param name="Cards">屏幕富交互卡片数组</param>
/// <param name="Result">最终完成回执快照 (仅 done 帧携带)</param>
/// <param name="ErrorCode">失败时的稳定错误码 (仅 error 帧携带)</param>
/// <param name="ErrorMessage">失败时的本地化消息</param>
/// <param name="Tool">正在使用的受控只读工具</param>
/// <param name="Phase">工具的执行阶段</param>
public sealed record MindStreamFrameDto(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("deltaText")] string? DeltaText = null,
    [property: JsonPropertyName("spokenBrief")] string? SpokenBrief = null,
    [property: JsonPropertyName("audioBase64")] string? AudioBase64 = null,
    [property: JsonPropertyName("audioMimeType")] string? AudioMimeType = null,
    [property: JsonPropertyName("cards")] MindScreenCardDto[]? Cards = null,
    [property: JsonPropertyName("result")] MindTurnResultResponse? Result = null,
    [property: JsonPropertyName("errorCode")] string? ErrorCode = null,
    [property: JsonPropertyName("errorMessage")] string? ErrorMessage = null,
    [property: JsonPropertyName("tool")] string? Tool = null,
    [property: JsonPropertyName("phase")] string? Phase = null);

/// <summary>
/// 描述对指定累积电荷池或提议去重键执行电子秤去皮归零的请求
/// </summary>
/// <param name="ModulatorKey">目标调质标识 (如 EntropyCharge 或 EnigmaCharge)</param>
/// <param name="DedupeKey">可选关联去重的业务键</param>
/// <param name="Note">可选去皮备注</param>
public sealed record MindGroundRequest(
    [property: JsonPropertyName("modulatorKey")] string ModulatorKey,
    [property: JsonPropertyName("dedupeKey")] string? DedupeKey = null,
    [property: JsonPropertyName("note")] string? Note = null);

/// <summary>
/// 描述向 Soma Bus 确定性注入或重放单条系统事件以执行积分与门控评估的请求
/// </summary>
/// <param name="EventId">单调递增事件序号</param>
/// <param name="Topic">事件主题 (如 os.health.storage 或 os.resources.pressure)</param>
/// <param name="DedupeKey">业务去重键</param>
/// <param name="SeverityStep">阶梯严重度等级 (1 到 5)</param>
/// <param name="MetricValue">关联传感器或杂乱度标量读数</param>
/// <param name="Summary">脱敏事件摘要</param>
public sealed record MindSomaEventInput(
    [property: JsonPropertyName("eventId")] long EventId,
    [property: JsonPropertyName("topic")] string Topic,
    [property: JsonPropertyName("dedupeKey")] string DedupeKey,
    [property: JsonPropertyName("severityStep")] int SeverityStep = 1,
    [property: JsonPropertyName("metricValue")] double MetricValue = 1.0,
    [property: JsonPropertyName("summary")] string? Summary = null);

/// <summary>
/// 描述 Soma Bus 处理事件后的原子评估结果与提议生成回执
/// </summary>
/// <param name="Outcome">处理结论 (duplicate_ignored, grounded_suppressed, cooldown_suppressed, integrated 或 breakdown_proposed)</param>
/// <param name="ProposalTitle">击穿阈值时生成的提议标题</param>
/// <param name="ProposalSummary">击穿阈值时生成的提议正文</param>
/// <param name="DedupeKey">生效的去重键</param>
/// <param name="Modulators">更新后的八大调质列表</param>
/// <param name="PhysicalGate">最新物理门控快照</param>
public sealed record MindSomaEvaluationResponse(
    [property: JsonPropertyName("outcome")] string Outcome,
    [property: JsonPropertyName("proposalTitle")] string? ProposalTitle,
    [property: JsonPropertyName("proposalSummary")] string? ProposalSummary,
    [property: JsonPropertyName("dedupeKey")] string DedupeKey,
    [property: JsonPropertyName("modulators")] MindModulatorDto[] Modulators,
    [property: JsonPropertyName("physicalGate")] MindPhysicalGateDto PhysicalGate);

/// <summary>
/// 描述透明记忆水晶墙中的单条按账号与授权代次隔离的记忆记录
/// </summary>
/// <param name="MemoryId">记忆唯一标识</param>
/// <param name="Kind">记忆类别 (preference, fact, episodic 或 ephemeral)</param>
/// <param name="Title">记忆简短标题</param>
/// <param name="Content">记忆正文内容</param>
/// <param name="SourceRef">可追溯来源引用</param>
/// <param name="Sensitivity">敏感等级 (normal 或 local_only)</param>
/// <param name="Locked">是否锁定保护免于自动归档</param>
/// <param name="Version">修订版本号</param>
/// <param name="ExpiresAtMs">可选短期状态到期时间戳</param>
/// <param name="UpdatedAtMs">最后更新 UTC 毫秒时间戳</param>
/// <param name="ProjectId">限定项目, 空字符串表示个人范围</param>
/// <param name="Status">生效状态, 待确认条目不能用于对话</param>
/// <param name="Purpose">允许的使用场景, chat 或 journal</param>
/// <param name="EvidenceCount">当前版本的独立来源数量</param>
/// <param name="RelatedIds">同范围内仍有效的双向一跳关联</param>
/// <param name="ConflictWith">等待确认时要替换的现行记录标识</param>
/// <param name="CreatedAtMs">当前版本生效或进入待确认的时间戳, 单位毫秒</param>
public sealed record MindMemoryItemDto(
    [property: JsonPropertyName("memoryId")] string MemoryId,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("content")] string Content,
    [property: JsonPropertyName("sourceRef")] string? SourceRef,
    [property: JsonPropertyName("sensitivity")] string Sensitivity,
    [property: JsonPropertyName("locked")] bool Locked,
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("expiresAtMs")] long? ExpiresAtMs,
    [property: JsonPropertyName("updatedAtMs")] long UpdatedAtMs,
    [property: JsonPropertyName("projectId")] string ProjectId = "",
    [property: JsonPropertyName("status")] string Status = "active",
    [property: JsonPropertyName("purpose")] string Purpose = "chat",
    [property: JsonPropertyName("evidenceCount")] int EvidenceCount = 1,
    [property: JsonPropertyName("relatedIds")] string[]? RelatedIds = null,
    [property: JsonPropertyName("conflictWith")] string? ConflictWith = null,
    [property: JsonPropertyName("createdAtMs")] long CreatedAtMs = 0);

/// <summary>
/// 描述用户手动创建或修正单条主脑记忆的请求载荷
/// </summary>
/// <param name="Kind">记忆类别 (preference, fact, episodic 或 ephemeral)</param>
/// <param name="Title">记忆标题</param>
/// <param name="Content">记忆详细内容</param>
/// <param name="Sensitivity">敏感级别 (normal 或 local_only)</param>
/// <param name="Locked">是否手动锁定保护</param>
/// <param name="TtlHours">可选短期记忆有效小时数</param>
/// <param name="ProjectId">所属项目, 空值默认使用个人范围</param>
/// <param name="MemoryId">纠错或确认的条目编号</param>
/// <param name="ExpectedVersion">编辑或确认时读取的版本号</param>
/// <param name="Action">默认新增, 纠错用 correct, 确认用 confirm</param>
/// <param name="RelatedIds">要关联的现行记忆编号, 省略时保留现有关系</param>
/// <param name="Purpose">用途 chat 或 journal, 默认 chat</param>
public sealed record MindUpsertMemoryRequest(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("content")] string Content,
    [property: JsonPropertyName("sensitivity")] string Sensitivity = "normal",
    [property: JsonPropertyName("locked")] bool Locked = false,
    [property: JsonPropertyName("ttlHours")] int? TtlHours = null,
    [property: JsonPropertyName("projectId")] string? ProjectId = null,
    [property: JsonPropertyName("memoryId")] string? MemoryId = null,
    [property: JsonPropertyName("expectedVersion")] int? ExpectedVersion = null,
    [property: JsonPropertyName("action")] string? Action = null,
    [property: JsonPropertyName("relatedIds")] string[]? RelatedIds = null,
    [property: JsonPropertyName("purpose")] string? Purpose = null);

/// <summary>
/// 描述主脑私人自留地 mind-sanctuary 中的单篇观察随笔或审美收藏
/// </summary>
/// <param name="NoteId">随笔唯一标识</param>
/// <param name="Category">随笔分类 (observation, reflection 或 craft)</param>
/// <param name="Title">随笔标题</param>
/// <param name="Body">随笔正文</param>
/// <param name="SourceRef">可选关联的可撤销来源引用</param>
/// <param name="CreatedAtMs">撰写 UTC 毫秒时间戳</param>
public sealed record MindSanctuaryNoteDto(
    [property: JsonPropertyName("noteId")] string NoteId,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("body")] string Body,
    [property: JsonPropertyName("sourceRef")] string? SourceRef,
    [property: JsonPropertyName("createdAtMs")] long CreatedAtMs);

/// <summary>
/// 描述语音音色元数据条目 (映射自内核 SDK 语音目录)
/// </summary>
/// <param name="Id">音色标识</param>
/// <param name="Name">音色展示名称</param>
public sealed record MindVoiceOptionDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name);

/// <summary>
/// 描述可用语音模型条目
/// </summary>
/// <param name="LogicalName">逻辑模型名</param>
/// <param name="ProviderProtocol">协议类型</param>
/// <param name="Capabilities">能力标签</param>
/// <param name="Voices">可用音色集合</param>
public sealed record MindSpeechModelInfoDto(
    [property: JsonPropertyName("logicalName")] string LogicalName,
    [property: JsonPropertyName("providerProtocol")] string ProviderProtocol,
    [property: JsonPropertyName("capabilities")] string Capabilities,
    [property: JsonPropertyName("voices")] MindVoiceOptionDto[] Voices);

/// <summary>
/// 描述语音模型目录响应
/// </summary>
/// <param name="SynthesisModels">可用语音合成模型数组</param>
/// <param name="TranscriptionModels">可用语音识别模型数组</param>
public sealed record MindSpeechCatalogDto(
    [property: JsonPropertyName("synthesisModels")] MindSpeechModelInfoDto[] SynthesisModels,
    [property: JsonPropertyName("transcriptionModels")] MindSpeechModelInfoDto[] TranscriptionModels);

/// <summary>
/// 描述前端请求合成单段文本语音的载荷
/// </summary>
/// <param name="Text">待朗读文本</param>
/// <param name="ModelLogicalName">可选逻辑模型名</param>
/// <param name="VoiceId">可选音色标识</param>
/// <param name="SpeedRatio">语速倍率</param>
/// <param name="Format">音频格式</param>
public sealed record MindSpeechSynthesizeInput(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("modelLogicalName")] string? ModelLogicalName = null,
    [property: JsonPropertyName("voiceId")] string? VoiceId = null,
    [property: JsonPropertyName("speedRatio")] double SpeedRatio = 1.0,
    [property: JsonPropertyName("format")] string Format = "mp3");

/// <summary>
/// 描述语音合成结果载荷
/// </summary>
/// <param name="ModelLogicalName">命中的逻辑模型名</param>
/// <param name="VoiceId">实际音色标识</param>
/// <param name="MimeType">音频 MIME 类型</param>
/// <param name="AudioBase64">音频字节 Base64</param>
/// <param name="CharacterCount">计费字符数</param>
/// <param name="CostDecimal">结算成本字符串</param>
/// <param name="DurationMs">耗时毫秒数</param>
public sealed record MindSpeechSynthesizeOutput(
    [property: JsonPropertyName("modelLogicalName")] string ModelLogicalName,
    [property: JsonPropertyName("voiceId")] string VoiceId,
    [property: JsonPropertyName("mimeType")] string MimeType,
    [property: JsonPropertyName("audioBase64")] string AudioBase64,
    [property: JsonPropertyName("characterCount")] int CharacterCount,
    [property: JsonPropertyName("costDecimal")] string CostDecimal,
    [property: JsonPropertyName("durationMs")] long DurationMs);

/// <summary>
/// 描述前端上传录音分片请求语音转文字的载荷
/// </summary>
/// <param name="AudioBase64">音频二进制 Base64</param>
/// <param name="MimeType">音频 MIME 类型</param>
/// <param name="Language">可选语言提示码</param>
/// <param name="ModelLogicalName">可选转写模型名</param>
public sealed record MindAudioTranscribeInput(
    [property: JsonPropertyName("audioBase64")] string AudioBase64,
    [property: JsonPropertyName("mimeType")] string MimeType = "audio/wav",
    [property: JsonPropertyName("language")] string? Language = null,
    [property: JsonPropertyName("modelLogicalName")] string? ModelLogicalName = null);

/// <summary>
/// 描述语音转文字响应载荷
/// </summary>
/// <param name="ModelLogicalName">命中的逻辑模型名</param>
/// <param name="Text">识别出的文本</param>
/// <param name="Language">语言代码</param>
/// <param name="CostDecimal">结算成本字符串</param>
/// <param name="DurationMs">耗时毫秒数</param>
public sealed record MindAudioTranscribeOutput(
    [property: JsonPropertyName("modelLogicalName")] string ModelLogicalName,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("language")] string? Language,
    [property: JsonPropertyName("costDecimal")] string CostDecimal,
    [property: JsonPropertyName("durationMs")] long DurationMs);

/// <summary>
/// 描述主脑首屏与桌面小组件/伴随栏一次性获取的全景工作台状态快照
/// </summary>
/// <param name="AccountId">当前已认证账号标识</param>
/// <param name="Username">当前账号用户名</param>
/// <param name="Persona">性格底色, 脑核偏好与声学设置</param>
/// <param name="Modulators">八大硅基调质实时水位数组</param>
/// <param name="PhysicalGate">四层神经物理硬门控快照</param>
/// <param name="SystemPulse">系统本体感觉体征脉搏</param>
/// <param name="SpeechCatalog">可用语音合成与识别模型目录</param>
/// <param name="ActiveConversation">当前活跃对话会话</param>
/// <param name="Conversations">最近会话列表</param>
/// <param name="Turns">当前活跃会话的消息轮次列表</param>
/// <param name="Memories">透明记忆水晶墙条目列表</param>
/// <param name="SanctuaryNotes">随笔自留地文章列表</param>
/// <param name="DrillState">最近一次恢复演练状态, 不含备份内容</param>
public sealed record MindOverviewResponse(
    [property: JsonPropertyName("accountId")] long AccountId,
    [property: JsonPropertyName("username")] string Username,
    [property: JsonPropertyName("persona")] MindPersonaProfileDto Persona,
    [property: JsonPropertyName("modulators")] MindModulatorDto[] Modulators,
    [property: JsonPropertyName("physicalGate")] MindPhysicalGateDto PhysicalGate,
    [property: JsonPropertyName("systemPulse")] MindSystemPulseDto SystemPulse,
    [property: JsonPropertyName("speechCatalog")] MindSpeechCatalogDto SpeechCatalog,
    [property: JsonPropertyName("activeConversation")] MindConversationDto ActiveConversation,
    [property: JsonPropertyName("conversations")] MindConversationDto[] Conversations,
    [property: JsonPropertyName("turns")] MindTurnDto[] Turns,
    [property: JsonPropertyName("memories")] MindMemoryItemDto[] Memories,
    [property: JsonPropertyName("sanctuaryNotes")] MindSanctuaryNoteDto[] SanctuaryNotes,
    [property: JsonPropertyName("drillState")] string DrillState = "none");

/// <summary>
/// 为 MistyBerry Mind 独立后端全部请求与响应契约生成零反射 Native AOT 序列化上下文
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(MindErrorEnvelope))]
[JsonSerializable(typeof(MindModulatorDto))]
[JsonSerializable(typeof(MindModulatorDto[]))]
[JsonSerializable(typeof(MindPhysicalGateDto))]
[JsonSerializable(typeof(MindSystemPulseDto))]
[JsonSerializable(typeof(MindPersonaProfileDto))]
[JsonSerializable(typeof(MindPersonaUpdateRequest))]
[JsonSerializable(typeof(MindReferenceChipDto))]
[JsonSerializable(typeof(MindReferenceChipDto[]))]
[JsonSerializable(typeof(MindScreenCardDto))]
[JsonSerializable(typeof(MindScreenCardDto[]))]
[JsonSerializable(typeof(MindConversationDto))]
[JsonSerializable(typeof(MindConversationDto[]))]
[JsonSerializable(typeof(MindCreateConversationRequest))]
[JsonSerializable(typeof(MindTurnDto))]
[JsonSerializable(typeof(MindTurnDto[]))]
[JsonSerializable(typeof(MindSendTurnRequest))]
[JsonSerializable(typeof(MindTurnResultResponse))]
[JsonSerializable(typeof(MindStreamFrameDto))]
[JsonSerializable(typeof(MindGroundRequest))]
[JsonSerializable(typeof(MindSomaEventInput))]
[JsonSerializable(typeof(MindSomaEvaluationResponse))]
[JsonSerializable(typeof(MindMemoryItemDto))]
[JsonSerializable(typeof(MindMemoryItemDto[]))]
[JsonSerializable(typeof(MindUpsertMemoryRequest))]
[JsonSerializable(typeof(MindSanctuaryNoteDto))]
[JsonSerializable(typeof(MindSanctuaryNoteDto[]))]
[JsonSerializable(typeof(MindVoiceOptionDto))]
[JsonSerializable(typeof(MindVoiceOptionDto[]))]
[JsonSerializable(typeof(MindSpeechModelInfoDto))]
[JsonSerializable(typeof(MindSpeechModelInfoDto[]))]
[JsonSerializable(typeof(MindSpeechCatalogDto))]
[JsonSerializable(typeof(MindSpeechSynthesizeInput))]
[JsonSerializable(typeof(MindSpeechSynthesizeOutput))]
[JsonSerializable(typeof(MindAudioTranscribeInput))]
[JsonSerializable(typeof(MindAudioTranscribeOutput))]
[JsonSerializable(typeof(MindOverviewResponse))]
[JsonSerializable(typeof(System.Text.Json.Nodes.JsonObject))]
[JsonSerializable(typeof(MindPlanAction))]
[JsonSerializable(typeof(MindBrowserTarget[]))]
[JsonSerializable(typeof(MindBrowserAction))]
internal sealed partial class MindJsonContext : JsonSerializerContext;
