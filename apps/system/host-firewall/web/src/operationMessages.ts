import { createTranslator } from "@mistyberry/desktop-sdk";

const messages = {
  rollbackTimeout: {
    "zh-CN": "30 秒确认窗口已到期，守护进程正在自动回滚至变更前安全快照…",
    "en-US": "The 30-second confirmation window expired. Restoring the previous firewall rules…",
  },
  draftDiscarded: {
    "zh-CN": "已放弃未应用的本地防火墙规则草稿",
    "en-US": "Discarded the unapplied firewall draft",
  },
  ruleRemoved: {
    "zh-CN": "已从 {0} 草稿移除规则 #{1}（点击“预检并应用变更”后生效）",
    "en-US": "Removed rule #{1} from the {0} draft. Check and apply the changes to activate them.",
  },
  ruleDraftCreated: {
    "zh-CN": "已在 {0} 链生成规则草稿：{1}",
    "en-US": "Added rule draft to {0}: {1}",
  },
  ruleDraftUpdated: {
    "zh-CN": "已更新 {0} 链规则草稿：{1}",
    "en-US": "Updated rule draft in {0}: {1}",
  },
  manageDenied: {
    "zh-CN": "当前账号缺少防火墙管理权限 (host.firewall/manage)，无法新增放行规则",
    "en-US": "Adding allow rules requires host.firewall/manage",
  },
  readDenied: {
    "zh-CN": "当前账号没有宿主机防火墙查看权限 (host.firewall/read)",
    "en-US": "This account does not have permission to view firewall rules (host.firewall/read)",
  },
  connecting: {
    "zh-CN": "正在连接工作台…",
    "en-US": "Connecting to desktop…",
  },
  connectFailed: {
    "zh-CN": "连接桌面工作台失败",
    "en-US": "Failed to connect to desktop host",
  },
  loadStateFailed: {
    "zh-CN": "读取宿主机 iptables 防火墙状态失败",
    "en-US": "Failed to load host iptables firewall state",
  },
  previewFailed: {
    "zh-CN": "防火墙规则编译与防自锁死预检失败",
    "en-US": "Firewall rule compilation and anti-lockout preflight failed",
  },
  applyFailed: {
    "zh-CN": "应用防火墙规则失败",
    "en-US": "Failed to apply firewall rules",
  },
  confirmFailed: {
    "zh-CN": "确认保留新防火墙规则失败",
    "en-US": "Failed to confirm new firewall rules",
  },
  rollbackFailed: {
    "zh-CN": "立即回滚防火墙规则失败",
    "en-US": "Failed to roll back firewall rules",
  },
  elevateFailed: {
    "zh-CN": "Sudo 提权失败",
    "en-US": "Sudo elevation failed",
  },
  revokeSudoFailed: {
    "zh-CN": "退出 Sudo 提权失败",
    "en-US": "Failed to revoke Sudo elevation",
  },
  hostStateChanged: {
    "zh-CN": "宿主机状态已变化，请刷新后重新核对规则",
    "en-US": "Host firewall state changed. Refresh and review rules again.",
  },
  elevateApplyReason: {
    "zh-CN": "应用宿主机 iptables 防火墙规则并启动 30 秒防锁死保护",
    "en-US": "Apply host iptables rules with 30-second anti-lockout rollback protection",
  },
  elevateConfirmReason: {
    "zh-CN": "确认保留新生效的宿主机 iptables 防火墙规则",
    "en-US": "Confirm and keep newly applied host iptables rules",
  },
  elevateRollbackReason: {
    "zh-CN": "立即回滚宿主机 iptables 防火墙至上一份安全快照",
    "en-US": "Immediately roll back host iptables rules to previous safe snapshot",
  },
  elevateManualReason: {
    "zh-CN": "管理宿主机 iptables 防火墙规则",
    "en-US": "Manage host iptables firewall rules",
  },
  duplicate: {
    "zh-CN": "规则已存在，无需重复添加",
    "en-US": "This rule already exists",
  },
  rulesAdded: {
    "zh-CN": "已将 {0} 条规则加入草稿，预检并应用后生效",
    "en-US": "Added {0} rules to the draft. Check and apply to activate them.",
  },
  lockoutCheck: {
    "zh-CN": "当前变更未通过防自锁死预检，无法直接应用",
    "en-US": "The changes failed the lockout check and cannot be applied",
  },
  confirmed: {
    "zh-CN": "已确认保留新防火墙规则，30 秒自动回滚保护已解除",
    "en-US": "Firewall changes confirmed. The 30-second automatic rollback is no longer active.",
  },
  restored: {
    "zh-CN": "已立即回滚防火墙至变更前的安全规则快照",
    "en-US": "Restored the previous firewall rules",
  },
  elevated: {
    "zh-CN": "已开启短时 Sudo 管理员提权",
    "en-US": "Temporary Sudo access granted",
  },
  dropped: {
    "zh-CN": "已退出 Sudo 提权状态",
    "en-US": "Sudo access ended",
  },
  refreshFailed: {
    "zh-CN": "权限刷新失败，请重新打开 MistyBerry FW",
    "en-US": "Could not refresh permissions. Reopen MistyBerry FW.",
  },
  draftBadge: {
    "zh-CN": "草稿",
    "en-US": "Draft",
  },
  antiLockoutBadge: {
    "zh-CN": "管理连接保护",
    "en-US": "Anti-lockout guard",
  },
  filterAll: {
    "zh-CN": "全部",
    "en-US": "All",
  },
  filterAllow: {
    "zh-CN": "放行",
    "en-US": "Allow",
  },
  filterBlock: {
    "zh-CN": "禁行",
    "en-US": "Block",
  },
  filterOther: {
    "zh-CN": "其他",
    "en-US": "Other",
  },
  statusReadFailed: {
    "zh-CN": "状态读取失败",
    "en-US": "State read failed",
  },
  statusConfigChanged: {
    "zh-CN": "配置已变化",
    "en-US": "Config changed",
  },
  statusUnavailable: {
    "zh-CN": "iptables 未就绪",
    "en-US": "iptables unavailable",
  },
  statusReadonlyDegraded: {
    "zh-CN": "iptables 只读降级",
    "en-US": "Read-only fallback",
  },
  statusRunning: {
    "zh-CN": "防火墙运行中",
    "en-US": "Firewall active",
  },
  policyDisabled: {
    "zh-CN": "未启用",
    "en-US": "Disabled",
  },
  policyDefaultAllow: {
    "zh-CN": "默认放行",
    "en-US": "Default allow",
  },
  policyDefaultBlock: {
    "zh-CN": "默认禁行",
    "en-US": "Default drop",
  },
  defaultPolicyLabel: {
    "zh-CN": "默认策略",
    "en-US": "Default policy",
  },
  readonlySuffix: {
    "zh-CN": "只读",
    "en-US": "Read-only",
  },
  revokeSudoBtn: {
    "zh-CN": "退出提权 {0}",
    "en-US": "Drop Sudo {0}",
  },
  elevateSudoBtn: {
    "zh-CN": "Sudo 提权",
    "en-US": "Sudo elevate",
  },
  refreshBtn: {
    "zh-CN": "刷新",
    "en-US": "Refresh",
  },
  addRuleBtn: {
    "zh-CN": "新增规则",
    "en-US": "Add rule",
  },
  pendingChangesCount: {
    "zh-CN": "{0} 项变更待应用",
    "en-US": "{0} pending changes",
  },
  discardDraftBtn: {
    "zh-CN": "放弃草稿",
    "en-US": "Discard draft",
  },
  refreshAndDiscardTitle: {
    "zh-CN": "刷新并放弃草稿",
    "en-US": "Refresh & discard draft",
  },
  discardConfirmBody: {
    "zh-CN": "将丢弃 {0} 项未应用的变更。宿主机当前生效的规则不受影响。",
    "en-US": "Discard {0} unapplied changes. Active host firewall rules remain untouched.",
  },
  previewAndApplyBtn: {
    "zh-CN": "预检并应用变更",
    "en-US": "Preflight & apply",
  },
  filterByActionAria: {
    "zh-CN": "按动作筛选",
    "en-US": "Filter by action",
  },
  searchPlaceholder: {
    "zh-CN": "规则名称、IP 或端口",
    "en-US": "Rule name, IP or port",
  },
  searchAria: {
    "zh-CN": "搜索防火墙规则",
    "en-US": "Search firewall rules",
  },
  clearSearchAria: {
    "zh-CN": "清空搜索",
    "en-US": "Clear search",
  },
  rulesGridAria: {
    "zh-CN": "防火墙规则列表",
    "en-US": "Firewall rules table",
  },
  originAdded: {
    "zh-CN": "新增",
    "en-US": "New",
  },
  originEdited: {
    "zh-CN": "已改",
    "en-US": "Edited",
  },
  anyDestination: {
    "zh-CN": "任意目标",
    "en-US": "Any destination",
  },
  moveUpBtn: {
    "zh-CN": "上移",
    "en-US": "Up",
  },
  moveDownBtn: {
    "zh-CN": "下移",
    "en-US": "Down",
  },
  editBtn: {
    "zh-CN": "编辑",
    "en-US": "Edit",
  },
  deleteBtn: {
    "zh-CN": "删除",
    "en-US": "Delete",
  },
  rateTrendHint: {
    "zh-CN": "点击命中速率查看单条规则趋势",
    "en-US": "Click hit rate to inspect per-rule traffic trend",
  },
  removeRuleTitle: {
    "zh-CN": "移除防火墙规则草稿",
    "en-US": "Remove firewall rule draft",
  },
  confirmRemoveBtn: {
    "zh-CN": "确认移除",
    "en-US": "Confirm removal",
  },
  protectedDeleteNote: {
    "zh-CN":
      "该规则属于本机回环或已建立连接回包保护规则。若同时将默认策略设为丢弃（DROP），后续预检阶段会触发防自锁死保护提醒。",
    "en-US":
      "This rule protects loopback or established return traffic. Setting default policy to DROP will trigger anti-lockout protection during preflight.",
  },
};
const translate = createTranslator(messages);

/** 切换语言后按当前桌面偏好取词, 用户提供的名称与路径只替换一次。 */
export function operationMessage(key: keyof typeof messages, ...values: unknown[]) {
  return translate(key).replace(/\{(\d+)\}/g, (_, index: string) =>
    String(values[Number(index)] ?? ""),
  );
}
