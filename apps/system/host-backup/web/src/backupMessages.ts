import { createTranslator, desktopLocale, setDesktopLocale } from "@mistyberry/desktop-sdk";

export const backupLocale = desktopLocale;

export function setBackupLocale(locale?: string): void {
  setDesktopLocale(locale);
}

export const t = createTranslator({
  hostKey: {
    "zh-CN": "主机密钥",
    "en-US": "Host key",
  },
  download: {
    "zh-CN": "下载",
    "en-US": "Download",
  },
  verifyTitle: {
    "zh-CN": "输入口令核验备份包",
    "en-US": "Enter the backup password",
  },
  verifyDescription: {
    "zh-CN": "服务端将在内存中解密并核对内层 ZIP 结构，不会保存您的密码。",
    "en-US": "The server decrypts and verifies the ZIP in memory without saving your password.",
  },
  verify: {
    "zh-CN": "开始核验",
    "en-US": "Verify",
  },
  schedule: {
    "zh-CN": "服务运行时按计划执行。服务休眠期间错过的任务会在下次唤醒时补跑一次。",
    "en-US":
      "Schedules run while the service is active. Missed runs are combined into one backup on wake.",
  },
  workspace: {
    "zh-CN": "填写 / 可备份工作区。",
    "en-US": "Enter / to back up the workspace.",
  },
  connectingWorkspace: {
    "zh-CN": "正在连接工作台…",
    "en-US": "Connecting to workspace…",
  },
  loadingWorkspace: {
    "zh-CN": "正在加载备份工作台…",
    "en-US": "Loading backup workspace…",
  },
  noReadPermission: {
    "zh-CN": "当前账号没有查看系统快照的权限",
    "en-US": "Your account does not have permission to view system backups",
  },
  readPermissionFailed: {
    "zh-CN": "无法读取快照权限",
    "en-US": "Failed to verify backup permissions",
  },
  connectWorkspaceFailed: {
    "zh-CN": "无法连接桌面工作台",
    "en-US": "Failed to connect to desktop workspace",
  },
  sidebarAriaLabel: {
    "zh-CN": "MistyBerry Backup 功能导航",
    "en-US": "MistyBerry Backup navigation",
  },
  navPackages: {
    "zh-CN": "备份包仓库",
    "en-US": "Backup Archives",
  },
  navPlans: {
    "zh-CN": "定时与条件方案",
    "en-US": "Scheduled & Conditional Plans",
  },
  navTargets: {
    "zh-CN": "存储目标与设备",
    "en-US": "Storage Targets & Devices",
  },
  tpmReady: {
    "zh-CN": "TPM 2.0 就绪",
    "en-US": "TPM 2.0 Ready",
  },
  tpmUnavailable: {
    "zh-CN": "TPM 2.0 不可用",
    "en-US": "TPM 2.0 Unavailable",
  },
  hardwareReady: {
    "zh-CN": "硬件就绪",
    "en-US": "Hardware Ready",
  },
  unavailable: {
    "zh-CN": "不可用",
    "en-US": "Unavailable",
  },
  searchPackagesPlaceholder: {
    "zh-CN": "搜索名称 / 目标 / ID",
    "en-US": "Search name / target / ID",
  },
  searchPlansPlaceholder: {
    "zh-CN": "搜索方案 / 设备 / 桶",
    "en-US": "Search plan / device / bucket",
  },
  searchPackagesAria: {
    "zh-CN": "搜索备份包",
    "en-US": "Search backup archives",
  },
  searchPlansAria: {
    "zh-CN": "搜索自动备份方案",
    "en-US": "Search automatic backup plans",
  },
  targetsContext: {
    "zh-CN": "物理块设备、对象存储逻辑桶与 SFTP 远端目标",
    "en-US": "Block devices, object storage buckets, and SFTP remote targets",
  },
  backupNow: {
    "zh-CN": "立即备份",
    "en-US": "Back Up Now",
  },
  createPlan: {
    "zh-CN": "新建方案",
    "en-US": "New Plan",
  },
  refresh: {
    "zh-CN": "刷新",
    "en-US": "Refresh",
  },
  metricTotalPackages: {
    "zh-CN": "备份包总数",
    "en-US": "Total Archives",
  },
  metricTotalSize: {
    "zh-CN": "总占用空间",
    "en-US": "Total Size",
  },
  metricPlansRatio: {
    "zh-CN": "启用方案 / 总数",
    "en-US": "Enabled / Total Plans",
  },
  metricTpmHardware: {
    "zh-CN": "TPM 2.0 硬件",
    "en-US": "TPM 2.0 Hardware",
  },
  metricLocalRoot: {
    "zh-CN": "本地仓库路径",
    "en-US": "Local Repository Path",
  },
  packagesListAria: {
    "zh-CN": "备份包列表",
    "en-US": "Backup archives list",
  },
  plansListAria: {
    "zh-CN": "自动与条件备份方案",
    "en-US": "Automatic and conditional backup plans",
  },
  colBackupName: {
    "zh-CN": "备份名称",
    "en-US": "Archive Name",
  },
  colDestination: {
    "zh-CN": "目标介质",
    "en-US": "Destination",
  },
  colEncryption: {
    "zh-CN": "加密",
    "en-US": "Encryption",
  },
  colTrigger: {
    "zh-CN": "来源",
    "en-US": "Trigger",
  },
  colSources: {
    "zh-CN": "DB / 路径",
    "en-US": "DB / Paths",
  },
  colSize: {
    "zh-CN": "大小",
    "en-US": "Size",
  },
  colSha256: {
    "zh-CN": "SHA-256",
    "en-US": "SHA-256",
  },
  colCreatedAt: {
    "zh-CN": "创建时间",
    "en-US": "Created At",
  },
  colActions: {
    "zh-CN": "操作",
    "en-US": "Actions",
  },
  colPlanName: {
    "zh-CN": "方案名称",
    "en-US": "Plan Name",
  },
  colPlanStatus: {
    "zh-CN": "状态",
    "en-US": "Status",
  },
  colTargetAndEncryption: {
    "zh-CN": "目标与加密",
    "en-US": "Target & Encryption",
  },
  colTriggerStrategy: {
    "zh-CN": "触发策略",
    "en-US": "Trigger Policy",
  },
  colLastResult: {
    "zh-CN": "最近结果",
    "en-US": "Last Result",
  },
  colNextRun: {
    "zh-CN": "下次运行",
    "en-US": "Next Run",
  },
  destSpecialPath: {
    "zh-CN": "U盘/特殊路径",
    "en-US": "USB / Special Path",
  },
  destOss: {
    "zh-CN": "OSS 逻辑桶",
    "en-US": "OSS Bucket",
  },
  destSftp: {
    "zh-CN": "SFTP 远端",
    "en-US": "SFTP Remote",
  },
  destLocal: {
    "zh-CN": "本地仓库",
    "en-US": "Local Repository",
  },
  encPassword: {
    "zh-CN": "口令加密",
    "en-US": "Password",
  },
  encTpm2: {
    "zh-CN": "TPM 2.0",
    "en-US": "TPM 2.0",
  },
  trigScheduled: {
    "zh-CN": "定时触发",
    "en-US": "Scheduled",
  },
  trigDeviceAttached: {
    "zh-CN": "设备插入",
    "en-US": "Device Attached",
  },
  trigPathChanged: {
    "zh-CN": "路径变更",
    "en-US": "Path Changed",
  },
  trigManual: {
    "zh-CN": "手动备份",
    "en-US": "Manual",
  },
  statusSucceeded: {
    "zh-CN": "成功",
    "en-US": "Succeeded",
  },
  statusFailed: {
    "zh-CN": "失败",
    "en-US": "Failed",
  },
  statusRunning: {
    "zh-CN": "执行中",
    "en-US": "Running",
  },
  statusSkipped: {
    "zh-CN": "已跳过",
    "en-US": "Skipped",
  },
  statusIdle: {
    "zh-CN": "待机",
    "en-US": "Idle",
  },
  verifying: {
    "zh-CN": "校验中…",
    "en-US": "Verifying…",
  },
  verifyAction: {
    "zh-CN": "核验",
    "en-US": "Verify",
  },
  details: {
    "zh-CN": "详情",
    "en-US": "Details",
  },
  deleteAction: {
    "zh-CN": "删除",
    "en-US": "Delete",
  },
  enabled: {
    "zh-CN": "启用",
    "en-US": "Enabled",
  },
  disabled: {
    "zh-CN": "停用",
    "en-US": "Disabled",
  },
  enableAction: {
    "zh-CN": "启用",
    "en-US": "Enable",
  },
  disableAction: {
    "zh-CN": "停用",
    "en-US": "Disable",
  },
  everyMinutes: {
    "zh-CN": "每 {minutes} 分钟",
    "en-US": "Every {minutes} min",
  },
  runNow: {
    "zh-CN": "立即执行",
    "en-US": "Run Now",
  },
  editAction: {
    "zh-CN": "编辑",
    "en-US": "Edit",
  },
  blockDevicesTitle: {
    "zh-CN": "宿主机块设备与可移动 U 盘（{count}）",
    "en-US": "Host Block Devices & Removable USB ({count})",
  },
  noBlockDevices: {
    "zh-CN": "暂未检测到物理块设备或 U 盘",
    "en-US": "No physical block devices or USB drives detected",
  },
  removableUsb: {
    "zh-CN": "可移动 / USB",
    "en-US": "Removable / USB",
  },
  devicePathAndCapacity: {
    "zh-CN": "路径：{path} · 容量：{size}",
    "en-US": "Path: {path} · Capacity: {size}",
  },
  deviceMount: {
    "zh-CN": "挂载：{mount}",
    "en-US": "Mount: {mount}",
  },
  unmounted: {
    "zh-CN": "未挂载",
    "en-US": "Unmounted",
  },
  usbIdLabel: {
    "zh-CN": "USB ID：{id}",
    "en-US": "USB ID: {id}",
  },
  uuidLabel: {
    "zh-CN": "UUID：{id}",
    "en-US": "UUID: {id}",
  },
  byIdLabel: {
    "zh-CN": "by-id：{id}",
    "en-US": "by-id: {id}",
  },
  copyId: {
    "zh-CN": "复制 ID",
    "en-US": "Copy ID",
  },
  deviceIdentifierLabel: {
    "zh-CN": "设备标识",
    "en-US": "device identifier",
  },
  ossBucketsTitle: {
    "zh-CN": "对象存储逻辑桶（{count}）",
    "en-US": "Object Storage Buckets ({count})",
  },
  openObjectStorage: {
    "zh-CN": "前往逻辑桶管理",
    "en-US": "Manage Buckets",
  },
  noOssBuckets: {
    "zh-CN": "当前未启用可用于备份的逻辑桶",
    "en-US": "No object storage buckets enabled for backup",
  },
  bucketKeyMeta: {
    "zh-CN": "代码：{key}",
    "en-US": "Key: {key}",
  },
  bucketProviderMeta: {
    "zh-CN": "供应商：{name}",
    "en-US": "Provider: {name}",
  },
  bucketMaxSizeMeta: {
    "zh-CN": "单包上限：{size}",
    "en-US": "Max archive size: {size}",
  },
  sftpHostsTitle: {
    "zh-CN": "SFTP 远程主机（{count}）",
    "en-US": "SFTP Remote Hosts ({count})",
  },
  openTerminal: {
    "zh-CN": "打开 MistyBerry Terminal",
    "en-US": "Open MistyBerry Terminal",
  },
  noSftpHosts: {
    "zh-CN": "尚未配置远程 Linux 主机档案",
    "en-US": "No remote Linux host profiles configured",
  },
  fingerprintPinned: {
    "zh-CN": "指纹已钉扎",
    "en-US": "Fingerprint Pinned",
  },
  fingerprintUnpinned: {
    "zh-CN": "未钉扎指纹",
    "en-US": "Unpinned Fingerprint",
  },
  defaultRemoteDir: {
    "zh-CN": "默认目录：{path}",
    "en-US": "Default directory: {path}",
  },
  loadBackupsFailed: {
    "zh-CN": "无法加载备份仓库",
    "en-US": "Failed to load backup repository",
  },
  loadPlansFailed: {
    "zh-CN": "无法加载自动备份方案",
    "en-US": "Failed to load automatic backup plans",
  },
  loadTargetsFailed: {
    "zh-CN": "无法读取存储目标与设备状态",
    "en-US": "Failed to load storage targets and device status",
  },
  openAppFailed: {
    "zh-CN": "无法打开应用 {appId}",
    "en-US": "Failed to open application {appId}",
  },
  backupCreatedSuccess: {
    "zh-CN": "备份包已创建并通过完整性自检",
    "en-US": "Backup archive created and passed integrity check",
  },
  createBackupFailed: {
    "zh-CN": "创建备份包失败",
    "en-US": "Failed to create backup archive",
  },
  backupItemNamed: {
    "zh-CN": "备份包“{name}”",
    "en-US": 'backup archive "{name}"',
  },
  backupItemSelected: {
    "zh-CN": "所选备份包",
    "en-US": "the selected backup archive",
  },
  deleteBackupTitle: {
    "zh-CN": "删除备份包",
    "en-US": "Delete Backup Archive",
  },
  deleteBackupConfirm: {
    "zh-CN": "确定删除{label}及其底层对象吗？删除后无法恢复。",
    "en-US": "Delete {label} and its underlying archive file? This action cannot be undone.",
  },
  deletePlanTitle: {
    "zh-CN": "删除备份方案",
    "en-US": "Delete Backup Plan",
  },
  deletePlanConfirm: {
    "zh-CN": "确定删除方案“{name}”吗？已产出的备份包不会被删除。",
    "en-US": 'Delete plan "{name}"? Existing backup archives will be kept.',
  },
  cancel: {
    "zh-CN": "取消",
    "en-US": "Cancel",
  },
  confirmDelete: {
    "zh-CN": "确认删除",
    "en-US": "Delete",
  },
  backupDeleted: {
    "zh-CN": "已删除备份包",
    "en-US": "Backup archive deleted",
  },
  deleteBackupFailed: {
    "zh-CN": "删除备份包失败",
    "en-US": "Failed to delete backup archive",
  },
  verifyPassed: {
    "zh-CN": "完整性校验通过（{count} 条目）",
    "en-US": "Integrity check passed ({count} entries)",
  },
  verifyFailedMsg: {
    "zh-CN": "备份包完整性校验未通过",
    "en-US": "Backup archive failed integrity verification",
  },
  verifyBackupFailed: {
    "zh-CN": "校验备份包失败",
    "en-US": "Failed to verify backup archive",
  },
  downloadStarted: {
    "zh-CN": "已发起备份包下载",
    "en-US": "Backup archive download started",
  },
  downloadBackupFailed: {
    "zh-CN": "下载备份包失败",
    "en-US": "Failed to download backup archive",
  },
  planUpdated: {
    "zh-CN": "备份方案已更新",
    "en-US": "Backup plan updated",
  },
  planCreated: {
    "zh-CN": "已创建自动备份方案",
    "en-US": "Automatic backup plan created",
  },
  savePlanFailed: {
    "zh-CN": "保存备份方案失败",
    "en-US": "Failed to save backup plan",
  },
  planPaused: {
    "zh-CN": "已暂停该备份方案",
    "en-US": "Backup plan paused",
  },
  planResumed: {
    "zh-CN": "已启用该备份方案",
    "en-US": "Backup plan enabled",
  },
  togglePlanFailed: {
    "zh-CN": "更新方案状态失败",
    "en-US": "Failed to update backup plan status",
  },
  planRunSucceeded: {
    "zh-CN": "方案执行成功：{fileName}",
    "en-US": "Plan executed: {fileName}",
  },
  runPlanFailed: {
    "zh-CN": "立即执行备份方案失败",
    "en-US": "Failed to run backup plan",
  },
  planDeleted: {
    "zh-CN": "已删除备份方案",
    "en-US": "Backup plan deleted",
  },
  deletePlanFailed: {
    "zh-CN": "删除备份方案失败",
    "en-US": "Failed to delete backup plan",
  },
  copiedLabel: {
    "zh-CN": "已复制{label}",
    "en-US": "Copied {label}",
  },
  clipboardDenied: {
    "zh-CN": "浏览器未允许访问剪贴板",
    "en-US": "Clipboard access was denied",
  },
  secretPasswordLabel: {
    "zh-CN": "备份包加密口令",
    "en-US": "Archive Encryption Password",
  },
  secretPasswordPlaceholder: {
    "zh-CN": "输入创建时设置的加密密码",
    "en-US": "Enter the password set during creation",
  },
  createModalTitle: {
    "zh-CN": "立即创建 MistyBerry Backup 备份包",
    "en-US": "Create MistyBerry Backup Archive",
  },
  createModalConfirm: {
    "zh-CN": "创建备份包",
    "en-US": "Create Archive",
  },
  createModalBusy: {
    "zh-CN": "正在备份…",
    "en-US": "Backing up…",
  },
  fieldBackupName: {
    "zh-CN": "备份名称",
    "en-US": "Archive Name",
  },
  fieldBackupNamePlaceholder: {
    "zh-CN": "留空时使用自动生成的标识",
    "en-US": "Leave blank to auto-generate",
  },
  fieldSymlinkPolicy: {
    "zh-CN": "符号链接策略",
    "en-US": "Symlink Policy",
  },
  symlinkSkip: {
    "zh-CN": "跳过目录内的符号链接",
    "en-US": "Skip symlinks inside directories",
  },
  symlinkReject: {
    "zh-CN": "遇到符号链接立即拒绝",
    "en-US": "Reject immediately on symlinks",
  },
  includeSqliteSnapshot: {
    "zh-CN": "在线无锁备份 SQLite 数据库（检测到 {count} 个，不勾选具体库则备份全部）",
    "en-US": "Online lock-free SQLite backup ({count} detected; leave unchecked to include all)",
  },
  customSourcePaths: {
    "zh-CN": "自定义备份源路径（每行一个绝对路径）",
    "en-US": "Custom Source Paths (one absolute path per line)",
  },
  browse: {
    "zh-CN": "浏览",
    "en-US": "Browse",
  },
  customPathsHint: {
    "zh-CN": "{workspace}合计上限 {maxMiB} MiB，自动拒绝系统伪文件系统与敏感私钥目录。",
    "en-US":
      "{workspace} Total limit {maxMiB} MiB; pseudo filesystems and private key folders are rejected.",
  },
  excludeRulesOptional: {
    "zh-CN": "排除规则（可选，每行一条）",
    "en-US": "Exclude Patterns (optional, one per line)",
  },
  excludeRulesHint: {
    "zh-CN": "支持 *、? 通配符及目录片段名匹配。",
    "en-US": "Supports *, ? wildcards and directory segment names.",
  },
  storageTarget: {
    "zh-CN": "存储目标",
    "en-US": "Storage Destination",
  },
  localControlledRepo: {
    "zh-CN": "本地受控备份仓库",
    "en-US": "Local Managed Backup Repository",
  },
  encryptionMethod: {
    "zh-CN": "加密方式",
    "en-US": "Encryption Mode",
  },
  hostKeyAesOption: {
    "zh-CN": "{hostKey}（.hbk · AES-256-GCM）",
    "en-US": "{hostKey} (.hbk · AES-256-GCM)",
  },
  manualPasswordAesOption: {
    "zh-CN": "手动密码加密（.hbk · AES-256-GCM）",
    "en-US": "Manual Password (.hbk · AES-256-GCM)",
  },
  manualPasswordLabel: {
    "zh-CN": "手动加密密码（至少 8 个字符，服务端不保存明文）",
    "en-US": "Encryption Password (at least 8 characters, never stored on server)",
  },
  manualPasswordPlaceholder: {
    "zh-CN": "请妥善保存，遗失无法恢复",
    "en-US": "Keep safe; lost passwords cannot be recovered",
  },
  keepLatestManualLabel: {
    "zh-CN": "自动保留最近 N 份手动备份（可选）",
    "en-US": "Keep Latest N Manual Backups (optional)",
  },
  keepAllPlaceholder: {
    "zh-CN": "留空保留全部",
    "en-US": "Leave blank to keep all",
  },
  keepLatestWarning: {
    "zh-CN": "创建成功后将自动清理超出保留份数的同目标手动旧备份，删除后无法恢复。",
    "en-US":
      "Older manual backups exceeding this count will be permanently removed after creation.",
  },
  selectSourcePathTitle: {
    "zh-CN": "选择备份源路径",
    "en-US": "Select Backup Source Path",
  },
  editPlanModalTitle: {
    "zh-CN": "编辑自动备份方案",
    "en-US": "Edit Automatic Backup Plan",
  },
  newPlanModalTitle: {
    "zh-CN": "新建自动与条件备份方案",
    "en-US": "New Scheduled & Conditional Backup Plan",
  },
  savePlanConfirm: {
    "zh-CN": "保存方案",
    "en-US": "Save Plan",
  },
  savePlanBusy: {
    "zh-CN": "正在保存…",
    "en-US": "Saving…",
  },
  planNamePlaceholder: {
    "zh-CN": "例如：每日库与配置异地备份",
    "en-US": "e.g. Daily database & config backup",
  },
  enablePlanOption: {
    "zh-CN": "启用该自动方案",
    "en-US": "Enable this automatic plan",
  },
  includePlanDatabases: {
    "zh-CN": "包含 SQLite 数据库在线快照（{count} 个）",
    "en-US": "Include online SQLite database snapshots ({count})",
  },
  planCustomPathsLabel: {
    "zh-CN": "自定义源路径（每行一条）",
    "en-US": "Custom Source Paths (one per line)",
  },
  planExcludeRulesLabel: {
    "zh-CN": "排除规则（每行一条）",
    "en-US": "Exclude Patterns (one per line)",
  },
  passwordSecretOption: {
    "zh-CN": "口令加密（引用密钥库）",
    "en-US": "Password (Vault Secret Reference)",
  },
  passwordSecretRefLabel: {
    "zh-CN": "加密口令密钥引用（密钥库，禁止填明文密码）",
    "en-US": "Password Secret Reference (from Secrets Vault, never enter plaintext)",
  },
  enableScheduleOption: {
    "zh-CN": "启用定时触发",
    "en-US": "Enable scheduled trigger",
  },
  scheduleKindLabel: {
    "zh-CN": "定时策略类型",
    "en-US": "Schedule Type",
  },
  scheduleKindCron: {
    "zh-CN": "Cron 表达式（5/6 段）",
    "en-US": "Cron Expression (5/6 fields)",
  },
  scheduleKindInterval: {
    "zh-CN": "固定间隔（分钟）",
    "en-US": "Fixed Interval (minutes)",
  },
  cronExpressionLabel: {
    "zh-CN": "Cron 表达式",
    "en-US": "Cron Expression",
  },
  intervalMinutesLabel: {
    "zh-CN": "间隔分钟数",
    "en-US": "Interval (minutes)",
  },
  timeZoneLabel: {
    "zh-CN": "时区标识",
    "en-US": "Time Zone",
  },
  timeZonePlaceholder: {
    "zh-CN": "UTC 或 Asia/Shanghai",
    "en-US": "UTC or Asia/Shanghai",
  },
  cooldownSecondsLabel: {
    "zh-CN": "自动触发冷却期（秒）",
    "en-US": "Trigger Cooldown (seconds)",
  },
  autoRetentionLabel: {
    "zh-CN": "自动保留最新份数",
    "en-US": "Keep Latest Count",
  },
  minFreeSpaceLabel: {
    "zh-CN": "最小可用空间守卫（可选，MiB）",
    "en-US": "Minimum Free Space Guard (optional, MiB)",
  },
  noLimitPlaceholder: {
    "zh-CN": "留空不限制",
    "en-US": "Leave blank for no limit",
  },
  detailModalTitle: {
    "zh-CN": "备份包详情",
    "en-US": "Backup Archive Details",
  },
  closeAction: {
    "zh-CN": "关闭",
    "en-US": "Close",
  },
  detailId: {
    "zh-CN": "备份包标识",
    "en-US": "Archive ID",
  },
  detailFileName: {
    "zh-CN": "文件名",
    "en-US": "File Name",
  },
  detailSize: {
    "zh-CN": "外层大小 / 内部归档",
    "en-US": "Archive Size / Inner Payload",
  },
  detailDestinationKind: {
    "zh-CN": "目标介质",
    "en-US": "Destination Kind",
  },
  detailDestinationTarget: {
    "zh-CN": "目标位置",
    "en-US": "Target Location",
  },
  detailEncryption: {
    "zh-CN": "加密方式",
    "en-US": "Encryption Mode",
  },
  detailTriggerPlan: {
    "zh-CN": "触发来源 / 方案 ID",
    "en-US": "Trigger / Plan ID",
  },
  detailSha256: {
    "zh-CN": "SHA-256 摘要",
    "en-US": "SHA-256 Digest",
  },
  detailCreatedBy: {
    "zh-CN": "操作人",
    "en-US": "Created By",
  },
  detailCreatedAt: {
    "zh-CN": "创建时间",
    "en-US": "Created At",
  },
  detailDatabases: {
    "zh-CN": "包含数据库 ({count})",
    "en-US": "Included Databases ({count})",
  },
  detailPaths: {
    "zh-CN": "自定义源路径 ({count})",
    "en-US": "Custom Source Paths ({count})",
  },
  detailExcludes: {
    "zh-CN": "排除规则 ({count})",
    "en-US": "Exclude Patterns ({count})",
  },
  browserDefaultTitle: {
    "zh-CN": "选择宿主机路径",
    "en-US": "Select Host Path",
  },
  browserConfirmCurrent: {
    "zh-CN": "选用当前目录",
    "en-US": "Use Current Folder",
  },
  browserParentDir: {
    "zh-CN": "上级目录",
    "en-US": "Parent",
  },
  browserGo: {
    "zh-CN": "跳转",
    "en-US": "Go",
  },
  browserPathAria: {
    "zh-CN": "当前目录路径",
    "en-US": "Current directory path",
  },
  browserLoading: {
    "zh-CN": "正在读取目录…",
    "en-US": "Reading directory…",
  },
  browserEmpty: {
    "zh-CN": "当前目录为空",
    "en-US": "Directory is empty",
  },
  browserSymlink: {
    "zh-CN": "软链接",
    "en-US": "Symlink",
  },
  browserEnter: {
    "zh-CN": "进入",
    "en-US": "Open",
  },
  browserSelect: {
    "zh-CN": "选择",
    "en-US": "Select",
  },
  browseDirFailed: {
    "zh-CN": "无法浏览指定目录",
    "en-US": "Failed to browse directory",
  },
  errBackupNameLength: {
    "zh-CN": "备份名称最多 128 个字符",
    "en-US": "Archive name must be at most 128 characters",
  },
  errNoBackupSources: {
    "zh-CN": "请选择可用的 SQLite 数据库或填写自定义路径",
    "en-US": "Select an available SQLite database or enter custom paths",
  },
  errTooManyPaths: {
    "zh-CN": "自定义路径最多 128 个",
    "en-US": "At most 128 custom paths are allowed",
  },
  errAbsolutePaths: {
    "zh-CN": "请为每个源路径填写宿主机绝对路径",
    "en-US": "Every source path must be an absolute host path",
  },
  errSpecialTargetRequired: {
    "zh-CN": "特殊路径目标须选择在线设备或填写绝对目录路径",
    "en-US": "Special path destination requires a device or absolute directory",
  },
  errSpecialTargetAbsolute: {
    "zh-CN": "特殊目标目录必须为宿主机绝对路径",
    "en-US": "Special destination path must be an absolute host path",
  },
  errOssBucketRequired: {
    "zh-CN": "请选择对象存储逻辑桶",
    "en-US": "Select an object storage bucket",
  },
  errSftpHostRequired: {
    "zh-CN": "请选择 SFTP 远程主机",
    "en-US": "Select an SFTP remote host",
  },
  errSftpPathAbsolute: {
    "zh-CN": "SFTP 远端目录必须为绝对路径",
    "en-US": "SFTP remote directory must be an absolute path",
  },
  errPasswordTooShort: {
    "zh-CN": "手动加密密码长度至少为 8 个字符",
    "en-US": "Encryption password must be at least 8 characters",
  },
  errRetentionRange: {
    "zh-CN": "保留份数应为 1 至 2147483647 之间的整数",
    "en-US": "Retention count must be an integer between 1 and 2147483647",
  },
  errPlanNameRequired: {
    "zh-CN": "请填写方案名称",
    "en-US": "Enter a plan name",
  },
  errPlanNameLength: {
    "zh-CN": "方案名称最多 128 个字符",
    "en-US": "Plan name must be at most 128 characters",
  },
  errPlanNoSources: {
    "zh-CN": "请至少启用 SQLite 数据库备份或填写一个自定义源路径",
    "en-US": "Enable SQLite database backup or enter at least one custom source path",
  },
  errPlanAbsolutePaths: {
    "zh-CN": "自定义源路径必须为宿主机绝对路径",
    "en-US": "Custom source paths must be absolute host paths",
  },
  errPlanSpecialTarget: {
    "zh-CN": "特殊路径目标须指定设备选择器或绝对目录",
    "en-US": "Special path destination requires a device selector or absolute directory",
  },
  errPlanOssBucket: {
    "zh-CN": "请选择目标对象存储逻辑桶",
    "en-US": "Select a target object storage bucket",
  },
  errPlanSftpHost: {
    "zh-CN": "请选择目标 SFTP 远程主机",
    "en-US": "Select a target SFTP remote host",
  },
  errPlanSecretRef: {
    "zh-CN": "自动方案使用口令加密时必须选择密钥引用",
    "en-US": "Password encryption in plans requires a vault secret reference",
  },
  errPlanCronInvalid: {
    "zh-CN": "请填写 5 段或 6 段 Cron 表达式",
    "en-US": "Enter a valid 5-field or 6-field Cron expression",
  },
  errPlanTimeZoneInvalid: {
    "zh-CN": "请选择或填写有效的 IANA 时区标识",
    "en-US": "Select or enter a valid IANA time zone",
  },
  errPlanIntervalInvalid: {
    "zh-CN": "间隔分钟数须为大于等于 1 的整数",
    "en-US": "Interval minutes must be an integer >= 1",
  },
  errPlanDeviceIdRequired: {
    "zh-CN": "启用设备插入触发时须填写目标设备 ID 选择器",
    "en-US": "Device trigger requires a target device ID selector",
  },
  errPlanPathChangePaths: {
    "zh-CN": "启用路径变更触发时须填写至少一个自定义源路径",
    "en-US": "Path-change trigger requires at least one custom source path",
  },
  errPlanRetentionPositive: {
    "zh-CN": "保留份数须为正整数",
    "en-US": "Retention count must be a positive integer",
  },
});
