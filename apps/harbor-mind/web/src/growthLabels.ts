import { createTranslator } from "@mistyberry/desktop-sdk";
const labels = {
  image: {
    "zh-CN":
      "可选 PNG 或 JPEG（最大 4 MiB）。先在浏览器转成灰度缩略图，确认后交给本机离线识别。请对照图片核实识别结果。",
    "en-US":
      "Optional PNG or JPEG up to 4 MiB. Confirm to send a grayscale thumbnail to local OCR. Check results against the image.",
  },
  recognize: {
    "zh-CN": "允许主脑用本机识别器读取这张图片的缩略图？图片不会写入档案。",
    "en-US": "Read this thumbnail with local OCR? The image will not be saved.",
  },
  ocrError: {
    "zh-CN": "无法识别，请检查图片、隔离环境和本机 OCR 语言包",
    "en-US": "Check the image, isolation and local OCR language packs",
  },
  stats: { "zh-CN": "状态与战绩", "en-US": "Signals & scores" },
  library: { "zh-CN": "个人档案", "en-US": "Library" },
  history: { "zh-CN": "收藏与归档", "en-US": "Bookmarks & archive" },
  idle: { "zh-CN": "闲时整理", "en-US": "Idle work" },
  approval: { "zh-CN": "提醒审批", "en-US": "Reminder review" },
  project: { "zh-CN": "切换项目", "en-US": "Switch project" },
  personal: { "zh-CN": "个人", "en-US": "Personal" },
  refresh: { "zh-CN": "刷新", "en-US": "Refresh" },
  loadError: {
    "zh-CN": "执行失败，请刷新后核对权限和版本",
    "en-US": "Could not apply. Refresh and check permission and version",
  },
  confirm: { "zh-CN": "只对当前选择执行此操作？", "en-US": "Apply this change to the selection?" },
  scope: {
    "zh-CN": "性格、趋势和提醒适用于当前账号。资料、战绩和闲时额度按项目隔离。",
    "en-US":
      "Personality, trends and reminders are account-wide. Library, scores and idle limits are project-specific.",
  },
  pulse: { "zh-CN": "本轮可用能力", "en-US": "Current capabilities" },
  disk: { "zh-CN": "磁盘数量及告警", "en-US": "Disks and alerts" },
  budget: {
    "zh-CN": "今日已用及策略余额（美元）",
    "en-US": "Spent today and remaining limit (USD)",
  },
  daily: { "zh-CN": "七日均值 · UTC", "en-US": "Seven-day averages · UTC" },
  drift: { "zh-CN": "性格漂移 · 最近 30 次", "en-US": "Personality changes · Last 30" },
  axes: {
    "zh-CN": "直言 / 幽默 / 秩序 / 共情 / 主动",
    "en-US": "Candor / Humor / Order / Empathy / Initiative",
  },
  mood: { "zh-CN": "短期主动度调整，截止", "en-US": "Temporary initiative adjustment until" },
  reset: { "zh-CN": "清除漂移和历史", "en-US": "Clear changes and history" },
  rank: { "zh-CN": "执行者战绩", "en-US": "Executor ranking" },
  rankHint: {
    "zh-CN":
      "按任务分组，优先列出当前可选渠道，再按平滑采纳率、耗时和已知费用排序。实际调用前重新核权，空缺费用以系统用量为准。",
    "en-US":
      "Grouped by task. Available engines first, then smoothed acceptance, latency and reported fees. Dispatch checks access again. See system usage for missing fees.",
  },
  adopt: { "zh-CN": "采纳", "en-US": "Accepted" },
  issues: { "zh-CN": "返工或未通过", "en-US": "Rework or failed" },
  cost: { "zh-CN": "总费用（美元）", "en-US": "Total USD" },
  eligible: { "zh-CN": "可选", "en-US": "Available" },
  disabled: { "zh-CN": "仅历史", "en-US": "History only" },
  recent: { "zh-CN": "逐条反馈", "en-US": "Rate an outcome" },
  useful: { "zh-CN": "已采纳", "en-US": "Helpful" },
  saved: { "zh-CN": "节约了资源", "en-US": "Saved resources" },
  redo: { "zh-CN": "需要返工", "en-US": "Needs rework" },
  interrupt: { "zh-CN": "打扰了我", "en-US": "Interrupted me" },
  file: { "zh-CN": "文件摘录", "en-US": "File excerpt" },
  note: { "zh-CN": "私人随笔", "en-US": "Private note" },
  clip: { "zh-CN": "收藏", "en-US": "Bookmark" },
  digest: { "zh-CN": "整理建议", "en-US": "Suggestion" },
  title: { "zh-CN": "标题", "en-US": "Title" },
  day: { "zh-CN": "日期", "en-US": "Date" },
  body: { "zh-CN": "校正内容或随笔正文", "en-US": "Corrected text or note" },
  original: { "zh-CN": "原文", "en-US": "Original" },
  save: { "zh-CN": "保存", "en-US": "Save" },
  cancel: { "zh-CN": "取消编辑", "en-US": "Cancel edit" },
  star: { "zh-CN": "切换置顶", "en-US": "Toggle pin" },
  edit: { "zh-CN": "编辑", "en-US": "Edit" },
  delete: { "zh-CN": "删除", "en-US": "Delete" },
  hint: {
    "zh-CN":
      "仅在本机预览 UTF-8 文本，支持 TXT、MD 和 CSV，最大 64 KiB。选一行核对后只保存该行和校正值。全账号最多 128 条，内容不会自动送给模型。",
    "en-US":
      "Preview UTF-8 TXT, MD or CSV locally up to 64 KiB. Only the selected line and correction are saved. Limit 128 per account. No automatic model access.",
  },
  invalid: {
    "zh-CN": "未找到可用文本行，请检查格式和大小",
    "en-US": "No usable lines. Check the file type and size",
  },
  pick: { "zh-CN": "选择一行", "en-US": "Select one line" },
  aging: {
    "zh-CN": "超过 30 天的偏好，建议核对",
    "en-US": "Preference older than 30 days. Review it",
  },
  question: { "zh-CN": "未解问题", "en-US": "Open question" },
  incident: { "zh-CN": "故障记录", "en-US": "Incident" },
  fragment: { "zh-CN": "记忆片段", "en-US": "Fragment" },
  memory: { "zh-CN": "管理记忆", "en-US": "Manage memories" },
  archive: { "zh-CN": "归档", "en-US": "Archive" },
  archiveHint: {
    "zh-CN": "归档会停止召回并清除关联收藏和复盘。7 天内可恢复原文，已清除的关联不会恢复。",
    "en-US":
      "Archiving stops recall and removes dependent bookmarks and replays. The text alone can be restored for 7 days.",
  },
  restore: { "zh-CN": "恢复原文", "en-US": "Restore text" },
  purge: { "zh-CN": "永久删除", "en-US": "Delete permanently" },
  until: { "zh-CN": "可恢复至", "en-US": "Recoverable until" },
  none: { "zh-CN": "暂无记录", "en-US": "No records" },
  allowance: { "zh-CN": "设置每日上限", "en-US": "Set daily cap" },
  quota: { "zh-CN": "每日批次", "en-US": "Daily batches" },
  reward: { "zh-CN": "反馈积分", "en-US": "Feedback credits" },
  idleHint: {
    "zh-CN":
      "默认关闭。仅在委托有效、空闲超过两分钟且资源充足时运行。每批处理一条普通长期记忆或一次断网演练，不调用付费模型。设为 0 会取消排队。",
    "en-US":
      "Off by default. Requires authorization, two minutes idle and spare resources. Each batch handles one ordinary long-term memory or one offline drill. No paid calls. Setting zero clears the queue.",
  },
  missing: { "zh-CN": "尚无有效后台委托", "en-US": "Background delegation unavailable" },
  gym: { "zh-CN": "排队演练", "en-US": "Queue drill" },
  caseHint: {
    "zh-CN": "先在历史与复盘中登记获准的故障样本。演练只使用数值和固定程序。",
    "en-US":
      "Register approved incidents in History & review first. Drills use numbers and fixed code only.",
  },
  timeout: { "zh-CN": "超时", "en-US": "Timeout" },
  budgetTest: { "zh-CN": "预算耗尽", "en-US": "Budget exhausted" },
  lock: { "zh-CN": "数据库争锁", "en-US": "Database lock" },
  passed: { "zh-CN": "回滚通过", "en-US": "Rollback verified" },
  failed: { "zh-CN": "验证失败", "en-US": "Verification failed" },
  notReproduced: { "zh-CN": "未复现", "en-US": "Not reproduced" },
  unavailable: { "zh-CN": "隔离不可用", "en-US": "Isolation unavailable" },
  queued: { "zh-CN": "等待空闲", "en-US": "Queued" },
  running: { "zh-CN": "执行中", "en-US": "Running" },
  focus: { "zh-CN": "设置专注期", "en-US": "Set focus" },
  focusHint: {
    "zh-CN": "普通提醒延长间隔，影响每 12 小时减半。授权的空闲时段暂缓推送。",
    "en-US":
      "Space out normal reminders. The effect halves every 12 hours. Authorized idle periods defer delivery.",
  },
  off: { "zh-CN": "关闭", "en-US": "Off" },
  hours: { "zh-CN": "小时", "en-US": "hours" },
  propose: { "zh-CN": "提议暂停普通提醒 24 小时", "en-US": "Propose a 24-hour pause" },
  reason: { "zh-CN": "提议理由", "en-US": "Reason" },
  objection: {
    "zh-CN":
      "主脑异议 · 暂停可能错过有时限的普通提醒。紧急告警仍会送达。等待 3 分钟后才能批准，24 小时内有效。",
    "en-US":
      "Mind objects that time-sensitive reminders may expire. Emergency alerts remain active. Approval opens after 3 minutes and expires after 24 hours.",
  },
  waiting: { "zh-CN": "等待决定", "en-US": "Awaiting decision" },
  applied: { "zh-CN": "已批准", "en-US": "Approved" },
  expired: { "zh-CN": "已过期", "en-US": "Expired" },
  undone: { "zh-CN": "已撤回", "en-US": "Undone" },
  rejected: { "zh-CN": "已拒绝", "en-US": "Rejected" },
  reject: { "zh-CN": "拒绝", "en-US": "Reject" },
  approve: { "zh-CN": "批准暂停", "en-US": "Approve pause" },
  undo: { "zh-CN": "撤回暂停", "en-US": "Undo pause" },
  reflect: { "zh-CN": "记录复盘", "en-US": "Record review" },
  verdict: { "zh-CN": "事后复盘", "en-US": "Review notes" },
  evidence: { "zh-CN": "提议时排队的普通提醒", "en-US": "Normal reminders queued at proposal" },
  ready: { "zh-CN": "可批准时间", "en-US": "Approval opens" },
  quiet: { "zh-CN": "普通提醒暂停至", "en-US": "Normal reminders paused until" },
  deleteConfirm: {
    "zh-CN": "永久删除这条资料？此操作无法撤销。",
    "en-US": "Permanently delete this item? This cannot be undone.",
  },
  last: { "zh-CN": "最近检查", "en-US": "Last check" },
  used: { "zh-CN": "今日已用 / 当前可用批次", "en-US": "Used today / current allowance" },
  chat: { "zh-CN": "对话", "en-US": "Chat" },
  analysis: { "zh-CN": "只读分析", "en-US": "Read-only analysis" },
  base: { "zh-CN": "基础值", "en-US": "Base values" },
  score: { "zh-CN": "平滑采纳率", "en-US": "Smoothed acceptance" },
  clear: { "zh-CN": "清除输入", "en-US": "Clear draft" },
  approveConfirm: {
    "zh-CN": "确认暂停普通提醒 24 小时？期间部分提醒可能过期。",
    "en-US": "Pause normal reminders for 24 hours? Some may expire.",
  },
  resetConfirm: {
    "zh-CN": "清除账号的性格漂移历史和短期调整？",
    "en-US": "Clear personality history and temporary adjustments for this account?",
  },
} as const;
export const g = createTranslator(labels);
export function label(s: string) {
  return Object.hasOwn(labels, s) ? g(s as keyof typeof labels) : s;
}
