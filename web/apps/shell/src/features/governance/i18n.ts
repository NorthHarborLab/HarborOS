export interface GovernanceLabels {
  title: string;
  subtitle: string;
  refresh: string;
  close: string;
  loading: string;
  emptyPending: string;
  emptyUnresolved: string;
  emptyDelegations: string;
  emptyTimeLocks: string;
  emptyAi: string;
  navPending: string;
  navUnresolved: string;
  navDelegations: string;
  navTimeLocks: string;
  navForge: string;
  taskbarButton: string;
  commandTitle: string;
  commandDetail: string;
  approve: string;
  reject: string;
  cancel: string;
  reasonPlaceholder: string;
  proofPlaceholder: string;
  reconcileExecuted: string;
  reconcileNotExecuted: string;
  takeoverManual: string;
  markExecuted: string;
  markFailed: string;
  rollbackExport: string;
  reversible: string;
  irreversible: string;
  targetLabel: string;
  digestLabel: string;
  journalTitle: string;
  aiLedgerTitle: string;
  aiSettleHint: string;
  aiSettleBtn: string;
  aiSettleCostPlaceholder: string;
  aiSettleCostInvalid: string;
  delegationGrantTitle: string;
  delegationAppPlaceholder: string;
  delegationScopesPlaceholder: string;
  delegationDaysLabel: string;
  delegationSave: string;
  delegationPause: string;
  delegationResume: string;
  delegationRevoke: string;
  delegationPaused: string;
  delegationActive: string;
  timeLockTitle: string;
  auditVerifyTitle: string;
  auditVerifyBtn: string;
  auditValid: string;
  auditInvalid: string;
  dissentTitle: string;
  dissentEmpty: string;
  dissentTargetPlaceholder: string;
  dissentSummaryPlaceholder: string;
  dissentDetailPlaceholder: string;
  dissentSubmit: string;
  breakGlassOpen: string;
  breakGlassClose: string;
  breakGlassTitle: string;
  breakGlassCountdown: string;
  breakGlassReady: string;
  breakGlassTokenPlaceholder: string;
  breakGlassCodePlaceholder: string;
  breakGlassReasonPlaceholder: string;
  breakGlassReasonHint: string;
  breakGlassSubmit: string;
  forgeTitle: string;
  forgeSourcePlaceholder: string;
  forgeVerifyBtn: string;
  forgeEmpty: string;
  forgeSignInstallBtn: string;
  forgeRollbackBtn: string;
  forgeTicketLabel: string;
  forgeShaLabel: string;
  overlayPendingShortcut: string;
  proposalAccept: string;
  proposalArrange: string;
  proposalReject: string;
  proposalGround: string;
  richPhotosTitle: string;
  richDiffTitle: string;
  richDiffVerified: string;
  richDiffUnverified: string;
  dropZoneLabel: string;
  dropZoneActive: string;
  dropZoneRemove: string;
  mindHudTitle: string;
  mindHudPlaceholder: string;
  mindHudSend: string;
  mindHudTalk: string;
  mindHudStopTalk: string;
  mindHudInterrupt: string;
  mindHudReplay: string;
  mindHudOpenStudio: string;
  mindHudOpenDock: string;
  mindHudCollapse: string;
  mindHudExpand: string;
  mindHudArrange: string;
  mindHudVoiceOn: string;
  mindHudVoiceMuted: string;
  mindHudListening: string;
  mindHudThinking: string;
  mindHudSpeaking: string;
  mindHudVoiceFallback: string;
  mindOverlaySectionTitle: string;
  mindOverlayEmptyHint: string;
  mindOverlayInputPlaceholder: string;
  mindRoleUser: string;
  mindRoleAssistant: string;
  statusMap: Record<string, string>;
  actionDone: string;
  actionError: string;
}

const zhCN: GovernanceLabels = {
  title: "治理与恢复中心",
  subtitle: "统一审批待办、未决操作对账、补偿边界、后台委托与时间锁审计",
  refresh: "刷新",
  close: "关闭",
  loading: "正在加载治理状态...",
  emptyPending: "当前没有待审批的受控操作。",
  emptyUnresolved: "当前没有结果未知或待人工核对的操作。",
  emptyDelegations: "尚未为任何应用授予后台只读委托。",
  emptyTimeLocks: "当前没有活跃的时间锁冷静期挑战。",
  emptyAi: "没有未核销的 AI 费用预占。",
  navPending: "待审批操作",
  navUnresolved: "未决与恢复",
  navDelegations: "后台只读委托",
  navTimeLocks: "时间锁与审计",
  navForge: "应用工厂",
  taskbarButton: "治理与审批中心",
  commandTitle: "治理与审批中心",
  commandDetail: "查看待批操作、核对未知结果与管理后台委托",
  approve: "批准",
  reject: "拒绝",
  cancel: "撤销",
  reasonPlaceholder: "填写审批或人工接管说明",
  proofPlaceholder: "输入 64 位 SHA-256 外部回执摘要",
  reconcileExecuted: "凭证核实已执行",
  reconcileNotExecuted: "凭证核实未执行",
  takeoverManual: "登记人工接管",
  markExecuted: "核销为已执行",
  markFailed: "核销为已失败",
  rollbackExport: "撤回导出文件",
  reversible: "可恢复",
  irreversible: "不可自动撤回",
  targetLabel: "目标版本",
  digestLabel: "输入摘要",
  journalTitle: "状态日志",
  aiLedgerTitle: "未核销 AI 调用账单",
  aiSettleHint: "已派发的调用不会自动退款，请结合上游账单人工确认（填 0 表示未扣费）。",
  aiSettleBtn: "结算",
  aiSettleCostPlaceholder: "实际金额",
  aiSettleCostInvalid: "请输入大于或等于 0 的金额。",
  delegationGrantTitle: "授予或更新后台只读委托",
  delegationAppPlaceholder: "应用 ID（例如 mistyberry-mind）",
  delegationScopesPlaceholder: "范围（逗号分隔，例如 read.host,read.tasks）",
  delegationDaysLabel: "有效天数",
  delegationSave: "保存委托",
  delegationPause: "暂停",
  delegationResume: "恢复",
  delegationRevoke: "立即撤销",
  delegationPaused: "已暂停",
  delegationActive: "生效中",
  timeLockTitle: "冷静期挑战",
  auditVerifyTitle: "审计链完整性校验",
  auditVerifyBtn: "校验本月哈希链",
  auditValid: "审计哈希链完整无篡改",
  auditInvalid: "检测到审计链异常",
  dissentTitle: "不可变异议意见",
  dissentEmpty: "当前暂无异议意见记录。",
  dissentTargetPlaceholder: "目标标识（例如 pkg:demo）",
  dissentSummaryPlaceholder: "异议摘要",
  dissentDetailPlaceholder: "详细依据与风险说明",
  dissentSubmit: "记录异议",
  breakGlassOpen: "应急旁路",
  breakGlassClose: "收起",
  breakGlassTitle: "Ulysses 应急旁路仪式（需 180 秒冷静期与管理员 Sudo）",
  breakGlassCountdown: "冷静期倒计时：{s} 秒",
  breakGlassReady: "倒计时已结束，确认无误后可提交旁路核销。",
  breakGlassTokenPlaceholder: "输入一次性挑战令牌",
  breakGlassCodePlaceholder: "输入确认码：{code}",
  breakGlassReasonPlaceholder: "填写应急理由与回滚方案（至少 40 个字符，含 10 个以上不同字符）",
  breakGlassReasonHint: "当前有效字符 {n}/40，去重非空白字符 {d}/10",
  breakGlassSubmit: "确认应急旁路核销",
  forgeTitle: "微应用工厂（无网沙箱验证与沙箱外签名）",
  forgeSourcePlaceholder: "输入待验证源码目录绝对路径",
  forgeVerifyBtn: "无网验证构建",
  forgeEmpty: "当前没有微应用工厂构建记录。",
  forgeSignInstallBtn: "沙箱外签名并安装",
  forgeRollbackBtn: "回滚版本",
  forgeTicketLabel: "审批票据",
  forgeShaLabel: "安装包摘要",
  overlayPendingShortcut: "待处理治理项",
  proposalAccept: "采纳",
  proposalArrange: "编排桌面",
  proposalReject: "忽略",
  proposalGround: "不再提示",
  richPhotosTitle: "照片预览",
  richDiffTitle: "代码变更回执",
  richDiffVerified: "沙箱已校验",
  richDiffUnverified: "待沙箱校验",
  dropZoneLabel: "拖拽桌面文件或窗口至此作为引用",
  dropZoneActive: "松开以添加引用",
  dropZoneRemove: "移除引用",
  mindHudTitle: "MistyBerry Mind",
  mindHudPlaceholder: "输入文字与主脑交流（Enter 发送），或点击麦克风语音对话…",
  mindHudSend: "发送",
  mindHudTalk: "语音对话",
  mindHudStopTalk: "完成说完了",
  mindHudInterrupt: "打断播报",
  mindHudReplay: "播报结论",
  mindHudOpenStudio: "打开星冕工作台",
  mindHudOpenDock: "展开伴随栏",
  mindHudCollapse: "收起为微胶囊",
  mindHudExpand: "展开语音文字舱",
  mindHudArrange: "铺开空间布局",
  mindHudVoiceOn: "语音回复开",
  mindHudVoiceMuted: "静音纯文字",
  mindHudListening: "正在倾听语音…",
  mindHudThinking: "硅基脑核研判中…",
  mindHudSpeaking: "播报结论中…",
  mindHudVoiceFallback: "当前浏览器环境未启用实时拾音，请直接输入文字或打开星冕工作台导入音频",
  mindOverlaySectionTitle: "硅基主脑双向对话（文字 + 语音）",
  mindOverlayEmptyHint: "在此直接输入文字或点击语音键与 MistyBerry Mind 交流，亦可拖拽上方文件/窗口引用。",
  mindOverlayInputPlaceholder: "输入文字（Enter 发送，Shift+Enter 换行）或按麦克风说话…",
  mindRoleUser: "伙伴",
  mindRoleAssistant: "主脑",
  statusMap: {
    pending: "待审批",
    approved: "已批准",
    executing: "执行中",
    executed: "已执行",
    rejected: "已拒绝",
    cancelled: "已撤销",
    expired: "已过期",
    unknown: "结果未知",
    compensation_failed: "补偿失败",
    manual: "人工接管",
    failed: "已失败",
    active: "冷静期中",
    cooling_off: "冷静期中",
    consumed: "已核销",
    verified_pending_approval: "待审批安装",
    verify_failed: "验证失败",
    installed: "已安装",
    rolled_back: "已回滚",
  },
  actionDone: "操作已提交并记录审计。",
  actionError: "操作失败，请检查权限或刷新重试。",
};

const enUS: GovernanceLabels = {
  title: "Governance & Recovery Center",
  subtitle: "Unified approvals, unresolved reconciliation, recovery boundaries, delegations and audit verification",
  refresh: "Refresh",
  close: "Close",
  loading: "Loading governance state...",
  emptyPending: "No pending operations require approval.",
  emptyUnresolved: "No unknown or compensation-failed operations.",
  emptyDelegations: "No background read-only delegations have been granted.",
  emptyTimeLocks: "No active cooling-off time-lock challenges.",
  emptyAi: "No unconfirmed AI billing reservations.",
  navPending: "Pending Approvals",
  navUnresolved: "Unresolved & Recovery",
  navDelegations: "Background Delegations",
  navTimeLocks: "Time Locks & Audit",
  navForge: "App Forge",
  taskbarButton: "Governance & Approvals",
  commandTitle: "Governance & Approvals",
  commandDetail: "Review pending approvals, reconcile unknown outcomes and manage delegations",
  approve: "Approve",
  reject: "Reject",
  cancel: "Cancel",
  reasonPlaceholder: "Enter decision or manual takeover note",
  proofPlaceholder: "Enter 64-char SHA-256 external receipt digest",
  reconcileExecuted: "Verify Executed",
  reconcileNotExecuted: "Verify Not Executed",
  takeoverManual: "Manual Takeover",
  markExecuted: "Settle Executed",
  markFailed: "Settle Failed",
  rollbackExport: "Quarantine Export",
  reversible: "Reversible",
  irreversible: "Manual only",
  targetLabel: "Target",
  digestLabel: "Digest",
  journalTitle: "Journal",
  aiLedgerTitle: "Unconfirmed AI Invocations",
  aiSettleHint: "Dispatched provider charges are never automatically refunded; reconcile manually (enter 0 if unbilled).",
  aiSettleBtn: "Settle",
  aiSettleCostPlaceholder: "Final cost",
  aiSettleCostInvalid: "Enter a non-negative amount.",
  delegationGrantTitle: "Grant or Update Background Read-Only Delegation",
  delegationAppPlaceholder: "App ID (e.g. mistyberry-mind)",
  delegationScopesPlaceholder: "Scopes (comma-separated, e.g. read.host,read.tasks)",
  delegationDaysLabel: "TTL (days)",
  delegationSave: "Save Delegation",
  delegationPause: "Pause",
  delegationResume: "Resume",
  delegationRevoke: "Revoke",
  delegationPaused: "Paused",
  delegationActive: "Active",
  timeLockTitle: "Cooling-off Challenges",
  auditVerifyTitle: "Audit Chain Integrity",
  auditVerifyBtn: "Verify Current Month",
  auditValid: "Audit hash chain verified",
  auditInvalid: "Audit chain anomaly detected",
  dissentTitle: "Immutable Dissenting Opinions",
  dissentEmpty: "No dissenting opinions recorded yet.",
  dissentTargetPlaceholder: "Target (e.g. pkg:demo)",
  dissentSummaryPlaceholder: "Summary",
  dissentDetailPlaceholder: "Detailed rationale and risk assessment",
  dissentSubmit: "Record Dissent",
  breakGlassOpen: "Break-Glass",
  breakGlassClose: "Collapse",
  breakGlassTitle: "Ulysses Break-Glass Ceremony (180s hold + Admin Sudo)",
  breakGlassCountdown: "Cooling-off hold: {s}s remaining",
  breakGlassReady: "Hold elapsed. Review carefully before submitting.",
  breakGlassTokenPlaceholder: "Enter one-time challenge token",
  breakGlassCodePlaceholder: "Enter confirmation code: {code}",
  breakGlassReasonPlaceholder: "State emergency rationale and rollback plan (>=40 chars, >=10 distinct)",
  breakGlassReasonHint: "Length {n}/40, distinct non-whitespace {d}/10",
  breakGlassSubmit: "Execute Break-Glass Override",
  forgeTitle: "App Forge (Offline Sandbox Verify & Out-of-Sandbox Sign)",
  forgeSourcePlaceholder: "Absolute source directory path",
  forgeVerifyBtn: "Verify Offline",
  forgeEmpty: "No app forge build records yet.",
  forgeSignInstallBtn: "Sign & Install",
  forgeRollbackBtn: "Rollback",
  forgeTicketLabel: "Consent ticket",
  forgeShaLabel: "Package SHA-256",
  overlayPendingShortcut: "Pending governance items",
  proposalAccept: "Accept",
  proposalArrange: "Arrange Desktop",
  proposalReject: "Dismiss",
  proposalGround: "Don't suggest again",
  richPhotosTitle: "Photo Preview",
  richDiffTitle: "Code Diff Receipt",
  richDiffVerified: "Sandbox Verified",
  richDiffUnverified: "Unverified",
  dropZoneLabel: "Drop desktop files or windows here to reference",
  dropZoneActive: "Release to attach reference",
  dropZoneRemove: "Remove reference",
  mindHudTitle: "MistyBerry Mind",
  mindHudPlaceholder: "Type a message to MistyBerry Mind (Enter to send), or click Mic to talk…",
  mindHudSend: "Send",
  mindHudTalk: "Voice Talk",
  mindHudStopTalk: "Done Speaking",
  mindHudInterrupt: "Interrupt",
  mindHudReplay: "Speak Brief",
  mindHudOpenStudio: "Open Corona Studio",
  mindHudOpenDock: "Open Dock Panel",
  mindHudCollapse: "Collapse to Pill",
  mindHudExpand: "Expand Voice & Text HUD",
  mindHudArrange: "Arrange Desktop",
  mindHudVoiceOn: "Voice On",
  mindHudVoiceMuted: "Muted",
  mindHudListening: "Listening…",
  mindHudThinking: "Synthesizing…",
  mindHudSpeaking: "Speaking brief…",
  mindHudVoiceFallback: "Live voice capture unavailable in this context; type text or open Corona Studio to upload audio",
  mindOverlaySectionTitle: "MistyBerry Mind Symbiosis (Text + Voice)",
  mindOverlayEmptyHint: "Type text or click the microphone to converse with MistyBerry Mind, or attach dropped references.",
  mindOverlayInputPlaceholder: "Type a message (Enter to send, Shift+Enter for newline) or click Mic…",
  mindRoleUser: "Partner",
  mindRoleAssistant: "Mind",
  statusMap: {
    pending: "Pending",
    approved: "Approved",
    executing: "Executing",
    executed: "Executed",
    rejected: "Rejected",
    cancelled: "Cancelled",
    expired: "Expired",
    unknown: "Unknown",
    compensation_failed: "Comp. Failed",
    manual: "Manual",
    failed: "Failed",
    active: "Cooling off",
    cooling_off: "Cooling off",
    consumed: "Consumed",
    verified_pending_approval: "Pending Approval",
    verify_failed: "Verify Failed",
    installed: "Installed",
    rolled_back: "Rolled Back",
  },
  actionDone: "Operation recorded and audited.",
  actionError: "Operation failed. Check permissions or refresh.",
};

export function getGovernanceLabels(locale?: string): GovernanceLabels {
  return locale?.startsWith("en") ? enUS : zhCN;
}
