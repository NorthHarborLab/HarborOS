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
  overlayPendingShortcut: string;
  proposalAccept: string;
  proposalArrange: string;
  proposalReject: string;
  proposalGround: string;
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
  aiSettleHint: "已派发的调用不会自动退款，请结合上游账单人工确认。",
  delegationGrantTitle: "授予或更新后台只读委托",
  delegationAppPlaceholder: "应用 ID（例如 harbor-mind）",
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
  overlayPendingShortcut: "待处理治理项",
  proposalAccept: "采纳",
  proposalArrange: "编排桌面",
  proposalReject: "忽略",
  proposalGround: "不再提示",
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
    consumed: "已核销",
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
  aiSettleHint: "Dispatched provider charges are never automatically refunded; reconcile manually.",
  delegationGrantTitle: "Grant or Update Background Read-Only Delegation",
  delegationAppPlaceholder: "App ID (e.g. harbor-mind)",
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
  overlayPendingShortcut: "Pending governance items",
  proposalAccept: "Accept",
  proposalArrange: "Arrange Desktop",
  proposalReject: "Dismiss",
  proposalGround: "Don't suggest again",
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
    consumed: "Consumed",
  },
  actionDone: "Operation recorded and audited.",
  actionError: "Operation failed. Check permissions or refresh.",
};

export function getGovernanceLabels(locale?: string): GovernanceLabels {
  return locale?.startsWith("en") ? enUS : zhCN;
}
