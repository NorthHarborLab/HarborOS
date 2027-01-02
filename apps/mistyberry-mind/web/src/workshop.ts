import { createTranslator } from "@mistyberry/desktop-sdk";
import type { MindMemoryItemDto } from "./types";
const messages = {
  review: { "zh-CN": "独立审议", "en-US": "Review" },
  candidate: { "zh-CN": "微应用", "en-US": "Micro apps" },
  selection: { "zh-CN": "恢复与传承", "en-US": "Recovery & legacy" },
  reviewTitle: { "zh-CN": "对比方案、风险与成本", "en-US": "Compare plans, risks and costs" },
  policy: {
    "zh-CN":
      "只提交本页问题和依据。最多选 3 个模型，依次各调用一次，每次最多输出 384 个令牌。受系统限额约束。",
    "en-US":
      "Only this question and its evidence are sent. Select up to 3 models for one call each, in sequence, capped at 384 output tokens per call. System limits apply.",
  },
  question: { "zh-CN": "需要决定什么？", "en-US": "What needs a decision?" },
  evidence: {
    "zh-CN": "可核查的依据，每行一条，最多 6 条",
    "en-US": "Evidence, one item per line, up to 6",
  },
  manual: { "zh-CN": "人工核对", "en-US": "Manual review" },
  single: { "zh-CN": "单渠道审阅", "en-US": "Single model" },
  quorum: { "zh-CN": "独立审议结果", "en-US": "Independent opinions" },
  reviewConfirm: {
    "zh-CN": "把本次问题和列出的依据发给所选模型？调用会计入用量。",
    "en-US": "Send this question and evidence to the selected models? Usage will be charged.",
  },
  run: { "zh-CN": "开始审议", "en-US": "Review now" },
  manualHint: {
    "zh-CN": "未选模型时，可按以下步骤自行核对。",
    "en-US": "With no models selected, use the checklist below.",
  },
  plan: {
    "zh-CN": "核对方案能否实现预期目标，逐条核实依据。",
    "en-US": "Check the plan against the goal and verify each source.",
  },
  riskCheck: {
    "zh-CN": "记录主要风险、拒绝条件与回退路径。",
    "en-US": "List risks, rejection criteria and a rollback plan.",
  },
  costCheck: {
    "zh-CN": "估算投入与持续费用，再决定是否采用。",
    "en-US": "Estimate upfront and ongoing costs before deciding.",
  },
  disagree: {
    "zh-CN": "意见有分歧，先核实各方引用。",
    "en-US": "Opinions differ. Check each cited source.",
  },
  stopped: {
    "zh-CN": "权限、限额或模型目录不可用，审议已停止。",
    "en-US": "Review stopped. Check permissions, budget or model availability.",
  },
  support: { "zh-CN": "支持", "en-US": "Support" },
  risk: { "zh-CN": "有风险", "en-US": "Risk" },
  uncertain: { "zh-CN": "不确定", "en-US": "Uncertain" },
  unavailable: { "zh-CN": "未获得有效答复", "en-US": "No valid reply" },
  uncited: { "zh-CN": "没有匹配的依据", "en-US": "No matching evidence" },
  usage: { "zh-CN": "令牌 / 美元", "en-US": "Tokens / USD" },
  candidateTitle: { "zh-CN": "生成一次性桌面工具", "en-US": "Build a session tool" },
  request: {
    "zh-CN": "第一行输入标题，再逐行列出 1–20 个字段，每行最多 72 字。",
    "en-US": "Enter a title, then 1–20 fields on separate lines, up to 72 characters each.",
  },
  checklist: { "zh-CN": "核对清单", "en-US": "Checklist" },
  sum: { "zh-CN": "快速合计", "en-US": "Quick sum" },
  version: { "zh-CN": "修订号", "en-US": "Patch" },
  candidateHint: {
    "zh-CN": "仅本地表单，无后台、网络或新增权限。关闭微应用会清空填写结果。",
    "en-US":
      "Local form only. No backend, network or added permissions. Closing the app clears the fields.",
  },
  candidateConfirm: {
    "zh-CN": "按所列字段生成未签名的离线前端？内容会写入候选源码。",
    "en-US": "Generate unsigned offline files? These fields will be included in the source.",
  },
  generate: { "zh-CN": "生成并审阅", "en-US": "Generate and review" },
  candidateSave: { "zh-CN": "下载未签名候选", "en-US": "Download unsigned candidate" },
  candidateNext: {
    "zh-CN":
      "请在可信主机运行 mind-candidate.py 核验差异，确认摘要后再单独签名。通过软件中心安装，保留原签名包以便回退。",
    "en-US":
      "Run mind-candidate.py on a trusted host. Check the diff and digest before signing separately. Install through Software Center and keep the previous signed package for rollback.",
  },
  scope: { "zh-CN": "本次清单", "en-US": "Selected records" },
  scopeHint: {
    "zh-CN":
      "只列出当前范围内的普通、长期、未锁定对话记忆。最多 32 条。演练仅在本机执行，导出需要另行确认。",
    "en-US":
      "Up to 32 unlocked, non-sensitive, permanent chat memories in scope. Drills stay local. Export requires separate consent.",
  },
  personal: { "zh-CN": "个人记忆", "en-US": "Personal" },
  go: { "zh-CN": "前往记忆", "en-US": "Open memories" },
  drill: { "zh-CN": "恢复演练", "en-US": "Recovery drill" },
  archive: { "zh-CN": "离线迁机", "en-US": "Offline migration" },
  amber: { "zh-CN": "年度快照", "en-US": "Annual snapshot" },
  heirloom: { "zh-CN": "指定传承", "en-US": "Legacy copy" },
  closing: { "zh-CN": "年度共生结语", "en-US": "Year-end reflection" },
  recipient: {
    "zh-CN": "接收人标识，限英文、数字、点、横线或下划线",
    "en-US": "Recipient ID, letters A–Z, digits, dots, dashes or underscores",
  },
  inherit: {
    "zh-CN": "我明确允许将本次勾选的资料交给此人",
    "en-US": "I authorize this recipient to receive these specific records",
  },
  drillInfo: {
    "zh-CN":
      "先在治理中心授权主脑后台摘要。仅备份选中的条目，保留至多一天。桌面空闲 2 分钟且负载较低时，在临时目录恢复一次，校验摘要和查询后清除副本。",
    "en-US":
      "Authorize background digests in Governance first. Only selected records are backed up, for up to one day. After 2 minutes idle at low load, restore once in a temporary folder, check the digest and query, then remove the copy.",
  },
  exportInfo: {
    "zh-CN":
      "下载的是明文清单。请在 15 分钟内用 mistyberry-ark seal 封存并分别保管三份分片，随后清理明文。导出的副本无法远程撤销。",
    "en-US":
      "This download is plaintext. Seal with mistyberry-ark seal within 15 minutes, keep the three shares apart and remove plaintext. Exported copies cannot be revoked remotely.",
  },
  export: { "zh-CN": "下载明文清单", "en-US": "Download plaintext selection" },
  exportConfirm: {
    "zh-CN": "确认导出已选资料？下载内容未加密，后续撤权不会删除副本。",
    "en-US": "Export selected records in plaintext? Revocation cannot remove downloaded copies.",
  },
  drillConfirm: {
    "zh-CN": "为所选资料创建本机临时备份并授权一次闲时恢复演练？",
    "en-US": "Create a temporary local backup of this selection and allow one idle recovery drill?",
  },
  queue: { "zh-CN": "安排闲时演练", "en-US": "Schedule idle drill" },
  clear: { "zh-CN": "撤销或清除记录", "en-US": "Cancel or clear" },
  clearConfirm: {
    "zh-CN": "取消当前等待中的演练并清除本账号的演练记录？",
    "en-US": "Cancel any pending drill and clear this account’s drill record?",
  },
  refresh: { "zh-CN": "刷新结果", "en-US": "Refresh" },
  none: { "zh-CN": "尚无记录", "en-US": "No drill recorded" },
  waiting: { "zh-CN": "等待空闲", "en-US": "Waiting for idle" },
  passed: { "zh-CN": "恢复、摘要及查询均通过", "en-US": "Restore, digest and query passed" },
  digest: { "zh-CN": "备份摘要不符", "en-US": "Backup digest mismatch" },
  integrity: { "zh-CN": "数据库完整性检查失败", "en-US": "Database integrity check failed" },
  query: { "zh-CN": "查询结果不符", "en-US": "Query mismatch" },
  storage: { "zh-CN": "存储或读取失败", "en-US": "Storage or read error" },
  verify: {
    "zh-CN": "缺少可信副本或水位，需人工核对",
    "en-US": "Missing trusted copy or checkpoint. Verify manually.",
  },
  expired: { "zh-CN": "授权已过期", "en-US": "Authorization expired" },
  error: {
    "zh-CN": "操作未完成，请复核版本、范围和授权。",
    "en-US": "Action failed. Check versions, scope and permissions.",
  },
  preview: {
    "zh-CN": "仅供预览，未产生真实文件。",
    "en-US": "Preview only. No real files created.",
  },
};
export const w = createTranslator(messages);
export type Label = keyof typeof messages;

export function selectable(m: MindMemoryItemDto, project: string) {
  return (
    m.projectId === project &&
    m.status === "active" &&
    m.sensitivity === "normal" &&
    m.purpose === "chat" &&
    !m.locked &&
    m.kind !== "ephemeral" &&
    m.expiresAtMs == null &&
    (m.sourceRef === "manual-crystal" ||
      m.sourceRef === "explicit-chat" ||
      m.sourceRef?.startsWith("explicit-chat:"))
  );
}
export function downloadSelection(name: string, value: unknown) {
  const link = document.createElement("a");
  link.download = name + ".json";
  link.href = URL.createObjectURL(new Blob([JSON.stringify(value)], { type: "application/json" }));
  link.click();
  setTimeout(() => URL.revokeObjectURL(link.href), 30000);
}
