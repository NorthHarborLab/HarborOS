import {
  createTranslator,
  desktopLocale,
  getDesktopTimeZoneShortLabel,
  resolveDesktopTimeZone,
  useDesktopTimeZone,
} from "@mistyberry/desktop-sdk";
import { computed } from "vue";

export const t = createTranslator({
  navRouting: { "zh-CN": "路由记录", "en-US": "Routing records" },
  routingUnavailable: { "zh-CN": "当前桌面无法打开路由功能。", "en-US": "Routing is unavailable on this desktop." },
  navLimits: { "zh-CN": "设置限额", "en-US": "Set limits" },
  limitsUnavailable: {
    "zh-CN": "无法打开限额设置，请检查管理员权限。",
    "en-US": "Cannot open limits. Check administrator access.",
  },
  // App & lifecycle
  "app.name": { "zh-CN": "调用与用量", "en-US": "AI Usage" },
  "app.connectingHost": { "zh-CN": "正在连接工作台…", "en-US": "Connecting to desktop host…" },
  "app.connectHostFailed": {
    "zh-CN": "连接桌面宿主失败",
    "en-US": "Failed to connect to desktop host",
  },
  "app.connectHostFailedDesc": {
    "zh-CN": "请刷新窗口或重新打开应用后重试",
    "en-US": "Please reload the window or reopen the application.",
  },
  "app.loadingData": { "zh-CN": "正在加载调用数据…", "en-US": "Loading invocation data…" },

  // Common
  "common.syncing": { "zh-CN": "正在同步…", "en-US": "Syncing…" },
  "common.timeZoneAndAccount": {
    "zh-CN": "{zone} · 当前账号",
    "en-US": "{zone} · Current account",
  },
  "common.noPermission": { "zh-CN": "无权限", "en-US": "No access" },
  "common.noViewPermission": { "zh-CN": "无查看权限", "en-US": "No view permission" },
  "common.unknown": { "zh-CN": "未知", "en-US": "Unknown" },
  "common.reset": { "zh-CN": "重置", "en-US": "Reset" },
  "common.close": { "zh-CN": "关闭", "en-US": "Close" },
  "common.configure": { "zh-CN": "配置", "en-US": "Configure" },
  "common.speech": { "zh-CN": "配音", "en-US": "Speech" },

  // Navigation
  "nav.ariaLabel": { "zh-CN": "调用与用量导航", "en-US": "AI usage navigation" },
  "nav.usage": { "zh-CN": "用量统计", "en-US": "Usage Analytics" },
  "nav.usageDesc": {
    "zh-CN": "查看 API 调用量、分币种固化账单、时段分布与多维成本排行",
    "en-US": "Inspect API traffic, currency-isolated billing, distribution, and cost rankings",
  },
  "nav.cli": { "zh-CN": "用量指南", "en-US": "CLI Quota Guide" },
  "nav.cliDesc": {
    "zh-CN": "查看本机 Antigravity CLI 与 Codex CLI 的用量节奏和重置时间，管理桌面小部件",
    "en-US": "Monitor local Antigravity CLI and Codex CLI quota pace, reset timers, and widget",
  },
  "nav.records": { "zh-CN": "调用记录", "en-US": "Invocation Records" },
  "nav.recordsDesc": {
    "zh-CN": "按时间区间、模型与状态检索逐笔调用流水与计价明细",
    "en-US": "Query per-request invocation logs and pricing breakdowns by date, model, and status",
  },

  // Host feedback & errors
  "feedback.widgetAdded": {
    "zh-CN": "已添加到桌面小部件",
    "en-US": "Added to desktop widgets",
  },
  "feedback.widgetRemoved": {
    "zh-CN": "已移出桌面小部件",
    "en-US": "Removed from desktop widgets",
  },
  "errors.operationFailed": {
    "zh-CN": "操作未完成，请稍后重试",
    "en-US": "Operation could not be completed. Please try again later.",
  },
  "errors.draftRetained": {
    "zh-CN": "{message}（当前草稿已保留）",
    "en-US": "{message} (Current draft preserved)",
  },
  "errors.totalOutOfRange": {
    "zh-CN": "记录总数超出浏览器安全分页范围",
    "en-US": "Total record count exceeds safe pagination range",
  },
  "errors.initFailed": { "zh-CN": "模块初始化失败", "en-US": "Failed to initialize module" },
  "errors.invalidFilters": { "zh-CN": "筛选条件无效", "en-US": "Invalid filter criteria" },
  "errors.loadUsageFailed": {
    "zh-CN": "加载用量统计失败",
    "en-US": "Failed to load usage analytics",
  },
  "errors.loadOverviewFailed": {
    "zh-CN": "加载账单概览失败",
    "en-US": "Failed to load billing overview",
  },
  "errors.loadCliQuotasFailed": {
    "zh-CN": "加载 CLI 订阅余量失败",
    "en-US": "Failed to load CLI subscription quotas",
  },
  "errors.loadRecordsFailed": {
    "zh-CN": "查询调用记录失败",
    "en-US": "Failed to query invocation records",
  },
  "errors.addWidgetFailed": {
    "zh-CN": "添加桌面小部件失败",
    "en-US": "Failed to add desktop widget",
  },
  "errors.removeWidgetFailed": {
    "zh-CN": "移除桌面小部件失败",
    "en-US": "Failed to remove desktop widget",
  },
  "errors.openSettingsFailed": {
    "zh-CN": "打开 CLI 配置失败",
    "en-US": "Failed to open CLI settings",
  },
  "errors.syncWidgetFailed": {
    "zh-CN": "同步余量与账单失败",
    "en-US": "Failed to sync quotas and billing",
  },
  "errors.openAppFailed": {
    "zh-CN": "打开调用与用量窗口失败",
    "en-US": "Failed to open AI Usage window",
  },

  // Date range & filters
  "dateRange.invalidSelect": {
    "zh-CN": "请选择有效的开始日期和结束日期",
    "en-US": "Please select valid start and end dates",
  },
  "dateRange.startAfterEnd": {
    "zh-CN": "开始日期不能晚于结束日期",
    "en-US": "Start date cannot be later than end date",
  },
  "dateRange.exceedMaxDays": {
    "zh-CN": "查询范围不能超过 366 天",
    "en-US": "Query range cannot exceed 366 days",
  },
  "dateRange.invalidFormat": { "zh-CN": "日期格式无效", "en-US": "Invalid date format" },
  "dateRange.fromTo": { "zh-CN": "{start} 至 {end}", "en-US": "{start} to {end}" },
  "filters.ariaLabel": { "zh-CN": "调用筛选", "en-US": "Invocation filters" },
  "filters.dateRangeAria": { "zh-CN": "调用日期范围", "en-US": "Invocation date range" },
  "filters.today": { "zh-CN": "今天", "en-US": "Today" },
  "filters.yesterday": { "zh-CN": "昨天", "en-US": "Yesterday" },
  "filters.last7Days": { "zh-CN": "近 7 天", "en-US": "Last 7 days" },
  "filters.last30Days": { "zh-CN": "近 30 天", "en-US": "Last 30 days" },
  "filters.model": { "zh-CN": "模型", "en-US": "Model" },
  "filters.allModels": { "zh-CN": "全部模型", "en-US": "All models" },
  "filters.status": { "zh-CN": "状态", "en-US": "Status" },
  "filters.allStatuses": { "zh-CN": "全部状态", "en-US": "All statuses" },

  // Execution status
  "status.cancelled": { "zh-CN": "已取消", "en-US": "Cancelled" },
  "status.failed": { "zh-CN": "失败", "en-US": "Failed" },
  "status.pending": { "zh-CN": "排队中", "en-US": "Queued" },
  "status.processing": { "zh-CN": "执行中", "en-US": "Running" },
  "status.succeeded": { "zh-CN": "已完成", "en-US": "Completed" },
  "status.unknown": { "zh-CN": "未知", "en-US": "Unknown" },

  // Columns
  "columns.identity": { "zh-CN": "标识", "en-US": "Identity" },
  "columns.config": { "zh-CN": "配置", "en-US": "Configuration" },
  "columns.status": { "zh-CN": "状态", "en-US": "Status" },
  "columns.actions": { "zh-CN": "操作", "en-US": "Actions" },
  "columns.time": { "zh-CN": "时间", "en-US": "Time" },
  "columns.business": { "zh-CN": "业务", "en-US": "Scene" },
  "columns.model": { "zh-CN": "模型", "en-US": "Model" },
  "columns.usage": { "zh-CN": "用量", "en-US": "Usage" },
  "columns.invocationCost": { "zh-CN": "调用成本", "en-US": "Cost" },
  "columns.requestCount": { "zh-CN": "调用次数", "en-US": "Requests" },
  "columns.resultSplit": { "zh-CN": "成功 / 失败", "en-US": "Succeeded / Failed" },
  "columns.knownCost": { "zh-CN": "已知成本", "en-US": "Known Cost" },
  "columns.unknownCost": { "zh-CN": "成本未知", "en-US": "Cost Unknown" },
  "columns.tokenType": { "zh-CN": "类型", "en-US": "Category" },
  "columns.tokens": { "zh-CN": "Tokens", "en-US": "Tokens" },
  "columns.unitRate": { "zh-CN": "单价 / 1M", "en-US": "Rate / 1M" },
  "columns.cost": { "zh-CN": "成本", "en-US": "Cost" },

  // Cost & presentation definitions
  "cost.metricRequests": { "zh-CN": "请求数", "en-US": "Requests" },
  "cost.metricSucceeded": { "zh-CN": "成功请求", "en-US": "Succeeded" },
  "cost.metricFailed": { "zh-CN": "失败请求", "en-US": "Failed" },
  "cost.metricTotalTokens": { "zh-CN": "总 Token", "en-US": "Total Tokens" },
  "cost.unknownResultCount": {
    "zh-CN": "{count} 笔结果未知",
    "en-US": "{count} unknown results",
  },
  "cost.reason.attemptIncomplete": {
    "zh-CN": "调用尚未完成",
    "en-US": "Invocation has not completed",
  },
  "cost.reason.cacheBreakdownMissing": {
    "zh-CN": "未提供缓存拆分，且命中价与未命中价不同",
    "en-US": "Cache split unavailable while hit and miss rates differ",
  },
  "cost.reason.costOverflow": {
    "zh-CN": "成本数值超出计算范围",
    "en-US": "Cost value exceeded calculation range",
  },
  "cost.reason.speechCostUnknown": {
    "zh-CN": "配音服务未返回可计算的费用",
    "en-US": "Speech service did not return a calculable cost",
  },
  "cost.reason.embeddingCostUnknown": {
    "zh-CN": "未提供可计算的向量费用",
    "en-US": "Calculable embedding cost unavailable",
  },
  "cost.reason.pricingCalendarUnavailable": {
    "zh-CN": "计价日历不可用，无法判定高峰或空闲时段",
    "en-US": "Pricing calendar unavailable to determine peak or off-peak period",
  },
  "cost.reason.pricingMissing": {
    "zh-CN": "未配置适用的价格",
    "en-US": "No applicable pricing configured",
  },
  "cost.reason.pricingTierUnmatched": {
    "zh-CN": "实际输入 Token 超出已配置的价格档位",
    "en-US": "Input tokens exceeded configured pricing tiers",
  },
  "cost.reason.usageBreakdownMissing": {
    "zh-CN": "上游未拆分文字与图片 Token，无法分别计价",
    "en-US": "Upstream did not split text and image tokens for separate pricing",
  },
  "cost.reason.usageBreakdownInvalid": {
    "zh-CN": "上游文字与图片 Token 拆分不一致",
    "en-US": "Upstream text and image token breakdown is inconsistent",
  },
  "cost.reason.usageInvalid": {
    "zh-CN": "上游返回的用量无效",
    "en-US": "Upstream returned invalid usage",
  },
  "cost.reason.usageMissing": {
    "zh-CN": "上游未返回用量",
    "en-US": "Upstream did not return usage",
  },
  "cost.reason.fallback": {
    "zh-CN": "成本未知：{reason}",
    "en-US": "Cost unknown: {reason}",
  },
  "cost.videoEstimatedLine": {
    "zh-CN": "视频预估 {amount} {currency}",
    "en-US": "Video Est. {amount} {currency}",
  },
  "cost.videoConfirmedLine": {
    "zh-CN": "视频确认 {amount} {currency}",
    "en-US": "Video Confirmed {amount} {currency}",
  },
  "cost.inputCacheMiss": {
    "zh-CN": "输入（缓存未命中）",
    "en-US": "Input (Cache Miss)",
  },
  "cost.inputCacheHit": {
    "zh-CN": "输入（缓存命中）",
    "en-US": "Input (Cache Hit)",
  },
  "cost.output": { "zh-CN": "输出", "en-US": "Output" },
  "cost.total": { "zh-CN": "总计", "en-US": "Total" },
  "cost.unitImages": { "zh-CN": "张图片", "en-US": "images" },
  "cost.unitCharacters": { "zh-CN": "个计费字符", "en-US": "billed chars" },
  "cost.unitSeconds": { "zh-CN": "秒", "en-US": "s" },
  "cost.usageUnknown": { "zh-CN": "用量未知", "en-US": "Usage unknown" },
  "cost.costUnknown": { "zh-CN": "成本未知", "en-US": "Cost unknown" },
  "cost.inputTokens": { "zh-CN": "输入 Token", "en-US": "Input Tokens" },
  "cost.outputTokens": { "zh-CN": "输出 Token", "en-US": "Output Tokens" },
  "cost.totalTokens": { "zh-CN": "总 Token", "en-US": "Total Tokens" },
  "cost.videoDurationSec": { "zh-CN": "视频时长（秒）", "en-US": "Video Duration (s)" },
  "cost.generatedImages": { "zh-CN": "生成图片（张）", "en-US": "Generated Images" },
  "cost.speechCharacters": { "zh-CN": "配音计费字符", "en-US": "Speech Billed Chars" },
  "cost.detailInput": { "zh-CN": "输入 {value}", "en-US": "Input {value}" },
  "cost.detailOutput": { "zh-CN": "输出 {value}", "en-US": "Output {value}" },
  "cost.detailCacheHitTokens": {
    "zh-CN": "缓存命中 {value} Tokens",
    "en-US": "Cache hit {value} Tokens",
  },
  "cost.detailCacheMissTokens": {
    "zh-CN": "未命中 {value} Tokens",
    "en-US": "Cache miss {value} Tokens",
  },
  "cost.detailNoCacheSplit": {
    "zh-CN": "未提供缓存拆分",
    "en-US": "Cache breakdown unavailable",
  },
  "cost.detailCacheHitCost": {
    "zh-CN": "缓存命中成本 {value}",
    "en-US": "Cache hit cost {value}",
  },
  "cost.detailCacheMissCost": {
    "zh-CN": "未命中成本 {value}",
    "en-US": "Cache miss cost {value}",
  },
  "cost.pricingPeriodItem": {
    "zh-CN": "计价时段 {value}",
    "en-US": "Pricing period {value}",
  },
  "cost.pricingEvaluatedItem": {
    "zh-CN": "计价时刻 {value}",
    "en-US": "Evaluated at {value}",
  },
  "cost.pricingCalendarItem": {
    "zh-CN": "日历版本 {value}",
    "en-US": "Calendar version {value}",
  },
  "cost.period.scheduled": { "zh-CN": "已匹配时段", "en-US": "Matched schedule" },
  "cost.period.default": { "zh-CN": "默认价格", "en-US": "Default rate" },
  "cost.period.standard": { "zh-CN": "固定价格", "en-US": "Fixed rate" },
  "cost.period.peak": { "zh-CN": "高峰", "en-US": "Peak" },
  "cost.period.offPeak": { "zh-CN": "空闲", "en-US": "Off-peak" },
  "cost.period.unknown": { "zh-CN": "无法判定", "en-US": "Undetermined" },

  // CLI Compass & Gauge
  "cli.countdownCompactDays": {
    "zh-CN": "{days}天 {hours}小时",
    "en-US": "{days}d {hours}h",
  },
  "cli.countdownCompactHours": {
    "zh-CN": "{hours}小时 {minutes}分",
    "en-US": "{hours}h {minutes}m",
  },
  "cli.countdownCompactMinutes": {
    "zh-CN": "{minutes}分 {seconds}秒",
    "en-US": "{minutes}m {seconds}s",
  },
  "cli.unitDay": { "zh-CN": "天", "en-US": "d" },
  "cli.unitHour": { "zh-CN": "小时", "en-US": "h" },
  "cli.unitMinute": { "zh-CN": "分", "en-US": "m" },
  "cli.unitSecond": { "zh-CN": "秒", "en-US": "s" },
  "cli.pace.cyan": { "zh-CN": "可以多探索", "en-US": "Plenty of headroom" },
  "cli.pace.green": { "zh-CN": "节奏合适", "en-US": "On track" },
  "cli.pace.blue": { "zh-CN": "接近预算", "en-US": "Near target pace" },
  "cli.pace.yellow": { "zh-CN": "精打细算", "en-US": "Use mindfully" },
  "cli.pace.orange": { "zh-CN": "放慢节奏", "en-US": "Slow down" },
  "cli.pace.red": { "zh-CN": "留给重要任务", "en-US": "Save for priority tasks" },
  "cli.pace.neutral": { "zh-CN": "等待额度重置", "en-US": "Waiting for quota reset" },
  "cli.untilReset": { "zh-CN": "距重置 {time}", "en-US": "Resets in {time}" },
  "cli.waitingReset": { "zh-CN": "等待重置", "en-US": "Awaiting reset" },
  "cli.status.disabled": { "zh-CN": "已停用", "en-US": "Disabled" },
  "cli.status.disabledShort": { "zh-CN": "停用", "en-US": "Off" },
  "cli.status.notReady": { "zh-CN": "未就绪", "en-US": "Not ready" },
  "cli.status.fetchFailed": { "zh-CN": "获取失败", "en-US": "Fetch failed" },
  "cli.status.loginRequired": { "zh-CN": "需登录", "en-US": "Sign-in needed" },
  "cli.status.ready": { "zh-CN": "已就绪", "en-US": "Ready" },
  "cli.status.readyShort": { "zh-CN": "就绪", "en-US": "Ready" },
  "cli.defaultWindow": { "zh-CN": "默认窗口", "en-US": "Default window" },
  "cli.defaultShort": { "zh-CN": "默认", "en-US": "Default" },
  "cli.weeklyQuota": { "zh-CN": "周额度", "en-US": "Weekly quota" },
  "cli.dailyQuota": { "zh-CN": "日额度", "en-US": "Daily quota" },
  "cli.fiveHourQuota": { "zh-CN": "5h 额度", "en-US": "5h quota" },
  "cli.disabledInSettings": { "zh-CN": "已在配置中停用", "en-US": "Disabled in settings" },
  "cli.notInstalled": { "zh-CN": "本机未安装", "en-US": "Not installed on host" },
  "cli.notDetected": { "zh-CN": "未检测到 CLI", "en-US": "CLI not detected" },
  "cli.pleaseLogin": { "zh-CN": "请登录 CLI 账号", "en-US": "Please sign in to CLI" },
  "cli.pleaseLoginFirst": { "zh-CN": "请先登录账号", "en-US": "Sign in required" },
  "cli.planConnected": { "zh-CN": "{plan} 已连接", "en-US": "{plan} connected" },
  "cli.noWindowReported": { "zh-CN": "未上报限额窗口", "en-US": "No quota window reported" },
  "cli.tooltipReserve": { "zh-CN": "按时间应留 {value}", "en-US": "Target reserve {value}" },
  "cli.tooltipCoverage": { "zh-CN": "预算覆盖率 {value}", "en-US": "Pace coverage {value}" },
  "cli.tooltipResetAt": { "zh-CN": "重置时刻 {value}", "en-US": "Resets at {value}" },
  "cli.actualRemaining": { "zh-CN": "实际剩余", "en-US": "Remaining" },
  "cli.dialAriaLabel": { "zh-CN": "CLI 余量圆环", "en-US": "CLI quota gauge" },
  "cli.pageNoPermissionTitle": {
    "zh-CN": "无查看用量指南与账单的权限",
    "en-US": "No permission to view CLI quota guide and billing",
  },
  "cli.pageNoPermissionDesc": {
    "zh-CN": "请联系管理员授予 ai.usage 读取权限",
    "en-US": "Please ask an administrator to grant ai.usage read access.",
  },
  "cli.stripAriaFull": {
    "zh-CN": "API 账单与 CLI 订阅用量指南",
    "en-US": "API billing and CLI subscription quota guide",
  },
  "cli.stripAriaBilling": { "zh-CN": "API 账单", "en-US": "API billing" },
  "cli.guideTitle": { "zh-CN": "CLI 订阅用量指南", "en-US": "CLI Subscription Quota Guide" },
  "cli.guideSubtitle": {
    "zh-CN": "选择额度池，查看剩余配额与重置前的建议用量节奏。默认使用当日缓存，可手动刷新。",
    "en-US":
      "Select a quota pool to check remaining allowance and recommended pace before reset. Uses today's cache by default.",
  },
  "cli.addToWidget": { "zh-CN": "添加到桌面小部件", "en-US": "Add desktop widget" },
  "cli.removeFromWidget": { "zh-CN": "移出桌面小部件", "en-US": "Remove desktop widget" },
  "cli.manageSettings": { "zh-CN": "管理 CLI 配置", "en-US": "Manage CLI settings" },
  "cli.refreshQuotas": { "zh-CN": "刷新余量", "en-US": "Refresh quotas" },
  "cli.noPermission": {
    "zh-CN": "当前账号无权查看 CLI 订阅用量指南",
    "en-US": "Current account does not have permission to view CLI quota guide",
  },
  "cli.loadingQuotas": {
    "zh-CN": "正在读取本机 CLI 订阅配额…",
    "en-US": "Loading local CLI subscription quotas…",
  },
  "cli.noQuotaData": {
    "zh-CN": "暂无可用 CLI 订阅配额数据",
    "en-US": "No CLI subscription quota data available",
  },
  "cli.fromCache": { "zh-CN": "当日缓存", "en-US": "Cached today" },
  "cli.liveRefresh": { "zh-CN": "实时刷新", "en-US": "Live" },
  "cli.resetAtLabel": { "zh-CN": "重置 {time}", "en-US": "Reset {time}" },
  "cli.reserveShort": { "zh-CN": "应留 {value}", "en-US": "Target {value}" },
  "cli.coverageShort": { "zh-CN": "覆盖率 {value}", "en-US": "Coverage {value}" },
  "cli.noteDisabled": {
    "zh-CN": "已在 AI 配置中停用该 CLI 引擎",
    "en-US": "This CLI engine is disabled in AI Settings",
  },
  "cli.noteUnavailable": {
    "zh-CN": "本机未检测到可用 CLI 可执行文件",
    "en-US": "No executable CLI binary detected on host",
  },
  "cli.noteLoginRequired": {
    "zh-CN": "当前宿主机账号尚未完成 CLI 登录",
    "en-US": "Host account has not signed in to this CLI",
  },
  "cli.noteNoWindows": {
    "zh-CN": "该引擎当前未返回细分额度窗口",
    "en-US": "No detailed quota windows returned by this engine",
  },

  // Billing strip
  "billing.todayTitle": { "zh-CN": "今日 API 账单", "en-US": "Today's API Billing" },
  "billing.refreshAria": {
    "zh-CN": "刷新今日与累计账单",
    "en-US": "Refresh today and all-time billing",
  },
  "billing.loadingToday": { "zh-CN": "正在汇总今日金额…", "en-US": "Summarizing today's billing…" },
  "billing.noCostPermission": {
    "zh-CN": "无查看成本字段权限",
    "en-US": "No access to cost fields",
  },
  "billing.todayRequests": {
    "zh-CN": "今日调用 {count} 笔",
    "en-US": "{count} requests today",
  },
  "billing.pendingCostCount": {
    "zh-CN": "· {count} 笔待计价",
    "en-US": "· {count} pending pricing",
  },
  "billing.allTimeTitle": { "zh-CN": "历史累计 API 总额", "en-US": "All-Time API Total" },
  "billing.loadingAllTime": {
    "zh-CN": "正在汇总历史总额…",
    "en-US": "Summarizing all-time total…",
  },
  "billing.allTimeRequests": {
    "zh-CN": "累计调用 {count} 笔",
    "en-US": "{count} total requests",
  },
  "billing.unknownCostCount": {
    "zh-CN": "· {count} 笔成本未知",
    "en-US": "· {count} cost unknown",
  },

  // Usage analytics & overview
  "analytics.uncategorized": { "zh-CN": "未分类", "en-US": "Uncategorized" },
  "analytics.source.3d": { "zh-CN": "3D 生成", "en-US": "3D Generation" },
  "analytics.source.ai": { "zh-CN": "对话推理", "en-US": "Chat & Reasoning" },
  "analytics.source.embedding": { "zh-CN": "向量检索", "en-US": "Embeddings" },
  "analytics.source.image": { "zh-CN": "图片生成", "en-US": "Image Generation" },
  "analytics.source.speech": { "zh-CN": "配音合成", "en-US": "Speech Synthesis" },
  "analytics.source.video": { "zh-CN": "视频生成", "en-US": "Video Generation" },
  "analytics.dailyAvg": { "zh-CN": "日均 {avg} 笔", "en-US": "Avg {avg}/day" },
  "analytics.activeDays": {
    "zh-CN": "{active}/{total} 天活跃",
    "en-US": "{active}/{total} active days",
  },
  "analytics.unknownBadge": { "zh-CN": "{count} 笔未知", "en-US": "{count} unknown" },
  "analytics.daysRangeBadge": { "zh-CN": "{days} 天区间", "en-US": "{days}-day span" },
  "analytics.totalRequestsLabel": { "zh-CN": "总调用请求", "en-US": "Total Requests" },
  "analytics.succeededPart": { "zh-CN": "成功 {count}", "en-US": "Succeeded {count}" },
  "analytics.failedPart": { "zh-CN": "失败 {count}", "en-US": "Failed {count}" },
  "analytics.unknownPart": { "zh-CN": "未知 {count}", "en-US": "Unknown {count}" },
  "analytics.failureRateBadge": { "zh-CN": "失败率 {rate}", "en-US": "Failure {rate}" },
  "analytics.successRateLabel": { "zh-CN": "调用成功率", "en-US": "Success Rate" },
  "analytics.resultStatsLabel": { "zh-CN": "执行结果统计", "en-US": "Execution Results" },
  "analytics.inputPart": { "zh-CN": "输入 {count}", "en-US": "In {count}" },
  "analytics.outputPart": { "zh-CN": "输出 {count}", "en-US": "Out {count}" },
  "analytics.avgPerReqBadge": { "zh-CN": "均 {avg} / 笔", "en-US": "Avg {avg}/req" },
  "analytics.noTokenMeasure": {
    "zh-CN": "当前筛选范围暂无 Token 计量",
    "en-US": "No token measurements in current range",
  },
  "analytics.totalTokensLabel": { "zh-CN": "总 Token 消耗", "en-US": "Total Token Usage" },
  "analytics.cacheHitPart": { "zh-CN": "命中 {count}", "en-US": "Hit {count}" },
  "analytics.cacheMissPart": { "zh-CN": "未命中 {count}", "en-US": "Miss {count}" },
  "analytics.noCacheSplitBadge": { "zh-CN": "无缓存拆分", "en-US": "No cache split" },
  "analytics.noCacheSplitCaption": {
    "zh-CN": "上游未返回输入缓存拆分",
    "en-US": "Upstream did not report input cache split",
  },
  "analytics.cacheHitRateLabel": { "zh-CN": "输入缓存命中率", "en-US": "Prompt Cache Hit Rate" },
  "analytics.costUnknownPart": {
    "zh-CN": "成本未知 {count} 笔",
    "en-US": "Cost unknown {count}",
  },
  "analytics.usageUnknownPart": {
    "zh-CN": "用量未知 {count} 笔",
    "en-US": "Usage unknown {count}",
  },
  "analytics.billingCoverageBadge": {
    "zh-CN": "计费覆盖 {rate}",
    "en-US": "Priced {rate}",
  },
  "analytics.knownTotalCostLabel": {
    "zh-CN": "已知总成本（分币种）",
    "en-US": "Known Cost (By Currency)",
  },
  "analytics.billingCompletenessLabel": {
    "zh-CN": "计费与计量完整度",
    "en-US": "Billing Completeness",
  },
  "analytics.mediaImages": { "zh-CN": "图片 {count} 张", "en-US": "Images {count}" },
  "analytics.mediaVideo": { "zh-CN": "视频 {count} 秒", "en-US": "Video {count}s" },
  "analytics.mediaSpeech": { "zh-CN": "配音 {count} 字符", "en-US": "Speech {count} chars" },
  "analytics.covProviders": { "zh-CN": "供应商 {count}", "en-US": "Providers {count}" },
  "analytics.covModels": { "zh-CN": "模型 {count}", "en-US": "Models {count}" },
  "analytics.covScenes": { "zh-CN": "业务 {count}", "en-US": "Scenes {count}" },
  "analytics.covSources": { "zh-CN": "来源 {count}", "en-US": "Sources {count}" },
  "analytics.multimodalBadge": { "zh-CN": "多模态计量", "en-US": "Multimodal" },
  "analytics.activeDimsBadge": { "zh-CN": "活跃维度", "en-US": "Active Scope" },
  "analytics.multimodalCaption": {
    "zh-CN": "按实际返回计量汇总",
    "en-US": "Aggregated from reported media usage",
  },
  "analytics.activeDimsCaption": {
    "zh-CN": "当前筛选范围内实际命中的维度数",
    "en-US": "Active dimensions matched in current filter range",
  },
  "analytics.multimodalLabel": { "zh-CN": "多模态与媒体产出", "en-US": "Multimodal Output" },
  "analytics.coverageScopeLabel": { "zh-CN": "调用覆盖范围", "en-US": "Invocation Coverage" },
  "analytics.dist.sourceReqLabel": { "zh-CN": "来源请求占比", "en-US": "Requests by Source" },
  "analytics.dist.unitReq": { "zh-CN": "笔", "en-US": "reqs" },
  "analytics.dist.sourceReqEmpty": {
    "zh-CN": "当前筛选范围暂无按来源请求数据",
    "en-US": "No source request data in current filter range",
  },
  "analytics.dist.sourceTokLabel": { "zh-CN": "来源 Token 占比", "en-US": "Tokens by Source" },
  "analytics.dist.sourceTokEmpty": {
    "zh-CN": "当前筛选范围暂无按来源 Token 数据",
    "en-US": "No source token data in current filter range",
  },
  "analytics.dist.statusLabel": { "zh-CN": "执行状态分布", "en-US": "Execution Status" },
  "analytics.dist.statusEmpty": {
    "zh-CN": "当前筛选范围暂无执行状态记录",
    "en-US": "No execution status records in current filter range",
  },
  "analytics.dist.unknownResult": { "zh-CN": "结果未知", "en-US": "Unknown Result" },
  "analytics.dist.inputUncategorized": {
    "zh-CN": "输入（未拆分缓存）",
    "en-US": "Input (Uncategorized)",
  },
  "analytics.dist.tokenStructLabel": {
    "zh-CN": "Token 结构构成",
    "en-US": "Token Structure",
  },
  "analytics.dist.tokenStructShort": { "zh-CN": "Token 构成", "en-US": "Token Mix" },
  "analytics.dist.tokenStructEmpty": {
    "zh-CN": "当前筛选范围暂无 Token 消耗",
    "en-US": "No token consumption in current filter range",
  },
  "analytics.rank.unavailable": { "zh-CN": "统计数据暂不可用", "en-US": "Analytics unavailable" },
  "analytics.rank.noPermModel": {
    "zh-CN": "无查看按模型排行的权限",
    "en-US": "No permission to view rankings by model",
  },
  "analytics.rank.noPermProvider": {
    "zh-CN": "无查看按供应商排行的权限",
    "en-US": "No permission to view rankings by provider",
  },
  "analytics.rank.noPermScene": {
    "zh-CN": "无查看按业务场景排行的权限",
    "en-US": "No permission to view rankings by scene",
  },
  "analytics.rank.unselectedModel": { "zh-CN": "未选择模型", "en-US": "Unselected model" },
  "analytics.rank.unlabeledProvider": { "zh-CN": "未标记供应商", "en-US": "Unlabeled provider" },
  "analytics.rank.unlabeledScene": { "zh-CN": "未标记业务", "en-US": "Unlabeled scene" },
  "analytics.rank.noKnownCost": {
    "zh-CN": "当前筛选范围暂无已知成本排行",
    "en-US": "No known cost rankings in current filter range",
  },
  "analytics.rank.noKnownTokens": {
    "zh-CN": "当前筛选范围暂无已知 Token 排行",
    "en-US": "No known token rankings in current filter range",
  },
  "analytics.rank.noRecords": {
    "zh-CN": "当前筛选范围暂无调用记录",
    "en-US": "No invocation records in current filter range",
  },
  "analytics.slice.cacheHit": { "zh-CN": "缓存命中输入", "en-US": "Cache Hit Input" },
  "analytics.slice.cacheMiss": { "zh-CN": "缓存未命中输入", "en-US": "Cache Miss Input" },

  // UsageOverview component
  "usage.noPermissionTitle": {
    "zh-CN": "无查看用量统计的权限",
    "en-US": "No permission to view usage analytics",
  },
  "usage.noPermissionDesc": {
    "zh-CN": "您仍可在“调用记录”中查看获准访问的字段",
    "en-US": "You can still inspect permitted fields in Invocation Records.",
  },
  "usage.loading": { "zh-CN": "正在汇总用量统计…", "en-US": "Loading usage analytics…" },
  "usage.kpiAria": { "zh-CN": "调用与用量核心指标", "en-US": "Core AI usage metrics" },
  "usage.noKpiPermission": {
    "zh-CN": "无查看汇总指标的权限",
    "en-US": "No permission to view summary metrics",
  },
  "usage.costTitle": { "zh-CN": "成本估算", "en-US": "Cost Estimation" },
  "usage.costSubtitle": {
    "zh-CN": "包含工作流实际模型调用，复用不重复计费；各币种与费用类型严格隔离汇总",
    "en-US":
      "Includes actual model calls without double-counting reused runs; strictly isolated by currency and category",
  },
  "usage.unknownCostSuffix": { "zh-CN": "笔成本未知", "en-US": "unknown cost" },
  "usage.noCostBreakdownPerm": {
    "zh-CN": "无查看成本分类汇总的权限",
    "en-US": "No permission to view cost category breakdowns",
  },
  "usage.noKnownCost": {
    "zh-CN": "当前筛选范围暂无已知成本",
    "en-US": "No known costs in current filter range",
  },
  "usage.currencyKnownTotal": {
    "zh-CN": "已知合计 {amount} {currency}",
    "en-US": "Known total {amount} {currency}",
  },
  "usage.aiEstimated": { "zh-CN": "AI 估算", "en-US": "AI Estimated" },
  "usage.videoEstimated": { "zh-CN": "视频预估", "en-US": "Video Estimated" },
  "usage.videoConfirmed": { "zh-CN": "视频确认", "en-US": "Video Confirmed" },
  "usage.countRecords": { "zh-CN": "{count} 笔", "en-US": "{count} reqs" },
  "usage.dailyChartsAria": {
    "zh-CN": "每日运行与 Token 趋势",
    "en-US": "Daily traffic and token trends",
  },
  "usage.multiChartsAria": {
    "zh-CN": "多维分布与排行图表",
    "en-US": "Multi-dimensional distribution and ranking charts",
  },
  "usage.unavailableTitle": { "zh-CN": "统计数据暂不可用", "en-US": "Usage analytics unavailable" },
  "usage.unavailableDesc": {
    "zh-CN": "请检查筛选条件后重新查询",
    "en-US": "Please check your filter criteria and try again.",
  },

  // Charts
  "charts.trafficTitle": {
    "zh-CN": "每日调用量与成功率趋势",
    "en-US": "Daily Requests & Success Rate",
  },
  "charts.trafficSubtitle": {
    "zh-CN": "按 {zone} 自然日统计请求分布与单日调用成功率",
    "en-US": "Daily request distribution and success rate ({zone})",
  },
  "charts.trafficPeak": {
    "zh-CN": "峰值 {date} · {count} 笔",
    "en-US": "Peak {date} · {count} reqs",
  },
  "charts.trafficNoPerm": {
    "zh-CN": "无查看每日请求趋势的权限",
    "en-US": "No permission to view daily request trends",
  },
  "charts.trafficEmpty": {
    "zh-CN": "当前筛选范围暂无调用请求趋势",
    "en-US": "No request trend data in current filter range",
  },
  "charts.trafficAria": {
    "zh-CN": "每日调用量与成功率趋势图",
    "en-US": "Daily requests and success rate chart",
  },
  "charts.seriesSucceeded": { "zh-CN": "成功", "en-US": "Succeeded" },
  "charts.seriesFailed": { "zh-CN": "失败", "en-US": "Failed" },
  "charts.seriesUnknown": { "zh-CN": "结果未知", "en-US": "Unknown" },
  "charts.seriesSuccessRate": { "zh-CN": "成功率", "en-US": "Success Rate" },
  "charts.seriesTotalRequests": { "zh-CN": "总请求", "en-US": "Total Requests" },
  "charts.tipTotalReq": { "zh-CN": "总请求：{count} 笔", "en-US": "Total: {count} reqs" },
  "charts.tipSucceededReq": { "zh-CN": "成功：{count} 笔", "en-US": "Succeeded: {count} reqs" },
  "charts.tipFailedReq": { "zh-CN": "失败：{count} 笔", "en-US": "Failed: {count} reqs" },
  "charts.tipUnknownReq": { "zh-CN": "结果未知：{count} 笔", "en-US": "Unknown: {count} reqs" },
  "charts.tipSuccessRate": { "zh-CN": "成功率：{rate}", "en-US": "Success rate: {rate}" },

  "charts.tokenTitle": { "zh-CN": "每日 Token 消耗趋势", "en-US": "Daily Token Consumption" },
  "charts.tokenSubtitle": {
    "zh-CN": "对比每日输入、输出及缓存命中 Token 消耗节奏",
    "en-US": "Compare daily input, output, and cache-hit token consumption",
  },
  "charts.tokenPeak": { "zh-CN": "单日最高 {count}", "en-US": "Daily peak {count}" },
  "charts.tokenSplitAria": { "zh-CN": "Token 拆分维度", "en-US": "Token breakdown mode" },
  "charts.tokenModeIo": { "zh-CN": "读写拆分", "en-US": "I/O Split" },
  "charts.tokenModeCache": { "zh-CN": "缓存拆分", "en-US": "Cache Split" },
  "charts.tokenNoPerm": {
    "zh-CN": "无查看每日 Token 趋势的权限",
    "en-US": "No permission to view daily token trends",
  },
  "charts.tokenEmpty": {
    "zh-CN": "当前筛选范围暂无 Token 计量趋势",
    "en-US": "No token measurement trends in current filter range",
  },
  "charts.tokenAria": {
    "zh-CN": "每日 Token 消耗趋势图",
    "en-US": "Daily token consumption chart",
  },
  "charts.tipKeyValue": { "zh-CN": "{label}：{value}", "en-US": "{label}: {value}" },

  "charts.costTitle": { "zh-CN": "每日成本趋势", "en-US": "Daily Cost Trend" },
  "charts.costSubtitle": {
    "zh-CN": "金额按币种和费用类型分别展示，日期空档仅在图表中补零",
    "en-US": "Isolated by currency and fee category; idle dates filled with zero on axis",
  },
  "charts.costPeriodTotal": { "zh-CN": "区间合计 {total}", "en-US": "Period total {total}" },
  "charts.costTypeAria": { "zh-CN": "成本图表类型", "en-US": "Cost chart mode" },
  "charts.costModeLine": { "zh-CN": "折线", "en-US": "Line" },
  "charts.costModeBar": { "zh-CN": "堆叠柱状", "en-US": "Stacked Bar" },
  "charts.costCurrencyAria": { "zh-CN": "趋势币种", "en-US": "Trend currency" },
  "charts.costNoPerm": {
    "zh-CN": "无查看每日成本趋势的权限",
    "en-US": "No permission to view daily cost trends",
  },
  "charts.costEmpty": {
    "zh-CN": "当前筛选范围暂无已知成本趋势",
    "en-US": "No known cost trends in current filter range",
  },
  "charts.costAria": {
    "zh-CN": "{currency} 每日成本趋势",
    "en-US": "{currency} daily cost trend",
  },
  "charts.costDayTotal": {
    "zh-CN": "当日已知合计：{amount} {currency}",
    "en-US": "Known daily total: {amount} {currency}",
  },
  "charts.costDayUnknown": {
    "zh-CN": "当日成本未知：{count} 笔",
    "en-US": "Cost unknown: {count} reqs",
  },

  "charts.distTitle": { "zh-CN": "多维构成与状态占比", "en-US": "Composition & Status Share" },
  "charts.distSubtitle": {
    "zh-CN": "切换查看能力来源分布、调用状态健康度与 Token 读写缓存构成",
    "en-US": "Switch between capability sources, execution health, and token cache structure",
  },
  "charts.distModeAria": { "zh-CN": "占比分析维度", "en-US": "Distribution dimension" },
  "charts.distNoPerm": {
    "zh-CN": "无查看占比分布的权限",
    "en-US": "No permission to view distribution share",
  },
  "charts.distEmpty": {
    "zh-CN": "当前筛选范围暂无分布数据",
    "en-US": "No distribution data in current filter range",
  },
  "charts.distDonutAria": { "zh-CN": "{label}环形图", "en-US": "{label} donut chart" },
  "charts.distLegendAria": { "zh-CN": "{label}明细", "en-US": "{label} breakdown" },

  "charts.rankTitle": { "zh-CN": "多维 Top 排行对比", "en-US": "Top Rankings by Dimension" },
  "charts.rankSubtitle": {
    "zh-CN": "按模型与供应商对比核心消耗排行",
    "en-US": "Compare top usage rankings across models and providers",
  },
  "charts.rankClickHint": {
    "zh-CN": "，点击柱条可筛选调用记录",
    "en-US": "; click a bar to filter records",
  },
  "charts.rankDimAria": { "zh-CN": "排行统计维度", "en-US": "Ranking dimension" },
  "charts.rankMetricAria": { "zh-CN": "排行统计指标", "en-US": "Ranking metric" },
  "charts.rankCurrencyAria": { "zh-CN": "排行币种", "en-US": "Ranking currency" },
  "charts.rankByModel": { "zh-CN": "按模型", "en-US": "By Model" },
  "charts.rankByProvider": { "zh-CN": "按供应商", "en-US": "By Provider" },
  "charts.rankAiBilling": { "zh-CN": "AI 计费", "en-US": "AI Billing" },
  "charts.rankTipTotal": {
    "zh-CN": "合计：{amount} {unit}",
    "en-US": "Total: {amount} {unit}",
  },
  "charts.rankTipReqSplit": {
    "zh-CN": "成功：{ok} 笔 · 失败：{fail} 笔",
    "en-US": "Succeeded: {ok} · Failed: {fail}",
  },
  "charts.rankTipTokSplit": {
    "zh-CN": "输入：{input} · 输出：{output}",
    "en-US": "Input: {input} · Output: {output}",
  },
  "charts.rankTipClick": {
    "zh-CN": "点击柱条查看对应调用记录",
    "en-US": "Click bar to view matching invocation records",
  },
  "charts.rankNoPerm": {
    "zh-CN": "无查看多维排行统计的权限",
    "en-US": "No permission to view multi-dimensional rankings",
  },
  "charts.rankAria": {
    "zh-CN": "{dimension} {metric}排行图",
    "en-US": "{dimension} {metric} ranking chart",
  },

  // Model summary grid
  "modelSummary.title": { "zh-CN": "按模型汇总", "en-US": "Summary by Model" },
  "modelSummary.subtitle": {
    "zh-CN": "汇总各模型请求次数、执行成功率、Token 明细与已知计费成本",
    "en-US": "Aggregate requests, success rate, token breakdown, and known billing per model",
  },
  "modelSummary.countPill": {
    "zh-CN": "共 {count} 个模型",
    "en-US": "{count} models",
  },
  "modelSummary.noPerm": {
    "zh-CN": "无查看模型汇总的权限",
    "en-US": "No permission to view model summary",
  },
  "modelSummary.empty": {
    "zh-CN": "当前筛选范围暂无模型用量",
    "en-US": "No model usage in current filter range",
  },
  "modelSummary.unitTimes": { "zh-CN": "次", "en-US": "calls" },
  "modelSummary.successRate": { "zh-CN": "成功率 {rate}", "en-US": "Success {rate}" },
  "modelSummary.cacheHitRate": { "zh-CN": "缓存命中 {rate}", "en-US": "Cache hit {rate}" },
  "modelSummary.ioSplit": {
    "zh-CN": "输入 {input} · 输出 {output}",
    "en-US": "In {input} · Out {output}",
  },
  "modelSummary.noKnownCost": { "zh-CN": "暂无已知成本", "en-US": "No known cost" },
  "modelSummary.viewRecords": { "zh-CN": "查看调用记录", "en-US": "View records" },
  "modelSummary.cannotFilter": { "zh-CN": "无法筛选", "en-US": "Not filterable" },

  // Records grid
  "records.tableTitle": { "zh-CN": "调用记录", "en-US": "Invocation Records" },
  "records.estimatedAtCall": {
    "zh-CN": "按调用时价格估算",
    "en-US": "Estimated at call-time pricing",
  },
  "records.tokenUsage": { "zh-CN": "Token 用量", "en-US": "Token Usage" },
  "records.cacheHit": { "zh-CN": "缓存命中 {count}", "en-US": "Cache hit {count}" },
  "records.cacheMiss": { "zh-CN": "缓存未命中 {count}", "en-US": "Cache miss {count}" },
  "records.imageCountNote": {
    "zh-CN": "图片按张计价，未返回的生成数量保留未知",
    "en-US": "Images are billed per count; unreported counts remain unknown",
  },
  "records.pricingSummary": { "zh-CN": "计价摘要", "en-US": "Pricing Summary" },
  "records.videoUsage": { "zh-CN": "视频用量", "en-US": "Video Usage" },
  "records.viewDetail": { "zh-CN": "查看详情", "en-US": "View details" },

  // Detail drawer
  "drawer.title": { "zh-CN": "调用详情", "en-US": "Invocation Details" },
  "drawer.closeAria": { "zh-CN": "关闭调用详情", "en-US": "Close invocation details" },
  "drawer.costNote": {
    "zh-CN": "按调用时价格估算，实际账单以供应商为准",
    "en-US": "Estimated at call time; actual billing is subject to the provider",
  },
  "drawer.sectionInfo": { "zh-CN": "调用信息", "en-US": "Invocation Info" },
  "drawer.source": { "zh-CN": "来源", "en-US": "Source" },
  "drawer.caller": { "zh-CN": "调用方", "en-US": "Caller" },
  "drawer.createdAt": { "zh-CN": "创建时间", "en-US": "Created At" },
  "drawer.completedAt": { "zh-CN": "完成时间", "en-US": "Completed At" },
  "drawer.duration": { "zh-CN": "响应耗时", "en-US": "Latency" },
  "drawer.costReason": { "zh-CN": "未计价原因", "en-US": "Unpriced Reason" },
  "drawer.sectionTokenCost": { "zh-CN": "Token 与费用明细", "en-US": "Token & Cost Breakdown" },
  "drawer.currencyUnit": { "zh-CN": "单位：{currency}", "en-US": "Currency: {currency}" },
  "drawer.donutAria": {
    "zh-CN": "单次调用 Token 构成图",
    "en-US": "Single invocation token composition chart",
  },
  "drawer.noTokenCostPerm": {
    "zh-CN": "无查看 Token 费用明细的权限",
    "en-US": "No permission to view token cost breakdown",
  },
  "drawer.sectionUsageCost": { "zh-CN": "用量与费用", "en-US": "Usage & Cost" },
  "drawer.noUpstreamUsage": {
    "zh-CN": "上游未提供可展示的用量",
    "en-US": "Upstream did not report displayable usage",
  },
  "drawer.sectionTechnical": { "zh-CN": "技术信息", "en-US": "Technical Details" },
  "drawer.invocationId": { "zh-CN": "调用 ID", "en-US": "Invocation ID" },
  "drawer.policyVersion": { "zh-CN": "策略版本", "en-US": "Policy Version" },
  "drawer.attemptCount": { "zh-CN": "尝试次数", "en-US": "Attempts" },
  "drawer.errorCode": { "zh-CN": "错误码", "en-US": "Error Code" },

  // Widget
  "widget.cached": { "zh-CN": "缓存", "en-US": "Cached" },
  "widget.loadingEngine": { "zh-CN": "正在读取 {engine}…", "en-US": "Loading {engine}…" },
  "widget.missingEngine": {
    "zh-CN": "{engine} 余量暂不可用",
    "en-US": "{engine} quota unavailable",
  },
  "widget.syncing": { "zh-CN": "正在同步余量与账单…", "en-US": "Syncing quotas & billing…" },
  "widget.noPermission": { "zh-CN": "无用量查看权限", "en-US": "No usage view permission" },
  "widget.unavailable": { "zh-CN": "余量与账单暂不可用", "en-US": "Usage snapshot unavailable" },
  "widget.cyclePoolDesc": {
    "zh-CN": "切换 {engine} 余量池（{current}/{total}）",
    "en-US": "Switch {engine} quota pool ({current}/{total})",
  },
  "widget.viewEngineQuotaAria": {
    "zh-CN": "查看 {engine} {caption} 余量",
    "en-US": "View {engine} {caption} quota",
  },
  "widget.poolSwitchGroupAria": {
    "zh-CN": "{engine} 余量切换",
    "en-US": "{engine} quota switcher",
  },
  "widget.prevPoolAria": { "zh-CN": "上一个余量池", "en-US": "Previous quota pool" },
  "widget.nextPoolAria": { "zh-CN": "下一个余量池", "en-US": "Next quota pool" },
  "widget.clickNextPoolDesc": {
    "zh-CN": "{caption}（点击切换下一个）",
    "en-US": "{caption} (click for next pool)",
  },
  "widget.billingBarAria": { "zh-CN": "API 账单金额", "en-US": "API billing totals" },
  "widget.viewBillingDesc": {
    "zh-CN": "查看 API 调用与费用明细",
    "en-US": "View API invocations and billing details",
  },
  "widget.todayApi": { "zh-CN": "今日 API", "en-US": "Today API" },
  "widget.totalApi": { "zh-CN": "累计 API", "en-US": "Total API" },
  "widget.refreshAria": {
    "zh-CN": "实时刷新 CLI 余量与 API 金额",
    "en-US": "Refresh live CLI quotas and API billing",
  },
  "widget.openAppAria": { "zh-CN": "打开调用与用量", "en-US": "Open AI Usage" },
  "widget.resetAtTime": { "zh-CN": "{time} 重置", "en-US": "Resets {time}" },
  "widget.footerSummary": {
    "zh-CN": "{datePrefix}今日 {today} 笔 · 累计 {total} 笔",
    "en-US": "{datePrefix}Today {today} · Total {total}",
  },
});

export { desktopLocale };

export function formatCurrentTimeZoneLabel(timeZone?: string): string {
  const resolved = resolveDesktopTimeZone(timeZone);
  if (desktopLocale.value === "en-US") {
    return resolved;
  }
  return getDesktopTimeZoneShortLabel(new Date(), resolved);
}

export function useScopeStatusText() {
  const { resolvedTimeZone } = useDesktopTimeZone();
  const zoneLabel = computed(() => formatCurrentTimeZoneLabel(resolvedTimeZone.value));
  const scopeText = computed(() => t("common.timeZoneAndAccount", { zone: zoneLabel.value }));
  return {
    resolvedTimeZone,
    zoneLabel,
    scopeText,
  };
}
