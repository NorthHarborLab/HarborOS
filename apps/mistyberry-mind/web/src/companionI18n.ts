import { createTranslator } from "@mistyberry/desktop-sdk";

const msg = (zh: string, en: string) => ({ "zh-CN": zh, "en-US": en });
export const c = createTranslator({
  heading: msg("历史重演", "History replay"),
  help: msg(
    "将笔记、提交和故障记录关联起来，模拟调整并发上限后的批次表现。",
    "Link a note, a commit and an incident to compare two concurrency limits.",
  ),
  assumption: msg(
    "模拟假设所有任务同时到达，按输入顺序执行，单项耗时不变。结果仅供离线比较，无法证明故障原因。",
    "This simulation assumes simultaneous arrival, input order and fixed task durations. It cannot establish the cause of an incident.",
  ),
  replay: msg("新建重演", "New replay"),
  run: msg("授权并重演", "Allow and replay"),
  edit: msg("纠错", "Correct"),
  correct: msg("纠错并重演", "Correct and replay"),
  caution: msg(
    "纠错会删除本条预测和选择，不再补猜。",
    "Correcting this record removes its prediction and choice. No new prediction is made.",
  ),
  remove: msg("删除记录", "Delete record"),
  removePrompt: msg(
    "删除这条关联和预测？原笔记会保留。",
    "Delete this link and its prediction? The original note stays.",
  ),
  clear: msg("退出并清空历史", "Exit and clear history"),
  clearPrompt: msg(
    "清空当前项目的重演、预测和选择并退出学习？原笔记会保留。",
    "Erase this project's replays, predictions and choices and leave prediction mode? Original notes stay.",
  ),
  empty: msg("尚无重演记录", "No replays yet"),
  noNotes: msg(
    "请先在本项目的记忆中添加一条普通敏感级别、用途为「仅随笔」的笔记。",
    "First add a normal-sensitivity note marked “Journal only” to this project's memory.",
  ),
  memory: msg("前往记忆", "Open memory"),
  source: msg("允许关联的笔记", "Note to link"),
  select: msg("选择当前项目的笔记", "Select a note in this project"),
  privacy: msg(
    "仅在本机保存手工录入的引用与耗时。不会读取仓库、运行代码或修改配置。",
    "Only references and durations you enter are stored locally. No repository access, code execution or settings changes.",
  ),
  commit: msg("提交哈希（7–64 位）", "Commit hash (7–64 digits)"),
  committed: msg("提交日期", "Commit date"),
  incident: msg("故障工单编号", "Incident ID"),
  occurred: msg("故障日期", "Incident date"),
  samples: msg("实测耗时（毫秒）", "Measured durations (ms)"),
  sampleHint: msg(
    "按执行顺序填写 2–64 个正整数，用逗号分隔。每项最多 3,600,000 毫秒。",
    "Enter 2–64 positive integers in execution order, separated by commas. Maximum 3,600,000 ms per task.",
  ),
  original: msg("原并发数", "Original limit"),
  alternative: msg("替代并发数", "Alternative limit"),
  deadline: msg("截止时间（毫秒）", "Deadline (ms)"),
  bounds: msg(
    "并发数须不同，范围为 1–64。故障日期不得早于提交。",
    "Use different limits between 1 and 64. The incident must be on or after the commit date.",
  ),
  parameters: msg("输入与来源", "Inputs and sources"),
  note: msg("笔记", "Note"),
  ref: msg("提交", "Commit"),
  issue: msg("故障", "Incident"),
  scenarioA: msg("原方案", "Original"),
  scenarioB: msg("替代方案", "Alternative"),
  concurrency: msg("并发数", "Limit"),
  duration: msg("完成耗时", "Total time"),
  wait: msg("最长排队", "Longest wait"),
  late: msg("超时任务", "Late tasks"),
  shadow: msg("选择复盘", "Choice review"),
  explain: msg(
    "可选开启。每次新重演先加密记录预测，等你选择后再揭示。同类取舍中，猜错的样本会得到更高权重。",
    "Optional. Each prediction is encrypted before a new replay appears and revealed only after your choice. Misses carry more weight in similar choices.",
  ),
  enable: msg("开启预测", "Enable predictions"),
  enablePrompt: msg(
    "仅为本项目后续新重演记录预测和选择？记录在本机加密保存，不授权任何实际操作。",
    "Save predictions and choices for new replays in this project only? Encrypted local records grant no authority to act.",
  ),
  disable: msg("退出预测", "Opt out"),
  disablePrompt: msg(
    "停止预测并丢弃未完成的预测？已完成的复盘会保留。",
    "Stop predicting and discard pending predictions? Completed reviews will stay.",
  ),
  clearPredictions: msg("清空预测与选择", "Clear predictions and choices"),
  clearPredictionsPrompt: msg(
    "关闭预测并删除本项目所有预测和选择？重演记录会保留。",
    "Turn off predictions and delete this project's predictions and choices? Replays will stay.",
  ),
  locked: msg(
    "预测记录无法核验。请恢复原密钥或清空预测与选择。",
    "Predictions could not be verified. Restore the key or clear predictions and choices.",
  ),
  accuracy: msg("命中 {hits} / {count}", "{hits} of {count} correct"),
  decide: msg(
    "预测已密封。你更倾向哪种方案？仅记录偏好。",
    "Prediction sealed. Which option would you prefer? Only your preference is recorded.",
  ),
  chooseA: msg("保留原方案", "Keep original"),
  chooseB: msg("选择替代方案", "Choose alternative"),
  predicted: msg("事前预测", "Predicted"),
  chosen: msg("实际选择", "Chosen"),
  hit: msg("命中", "Correct"),
  miss: msg("未命中", "Miss"),
  failure: msg(
    "操作未完成，请刷新后核对来源、版本与重复记录。",
    "Action not completed. Refresh to check sources, versions and duplicate records.",
  ),
});
