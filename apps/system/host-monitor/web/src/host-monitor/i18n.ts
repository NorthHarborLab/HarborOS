import { createTranslator } from "@mistyberry/desktop-sdk";

export const hostMonitorMessages = {
  connectFailed: {
    "zh-CN": "连接桌面宿主失败",
    "en-US": "Failed to connect to desktop host",
  },
  connectingWorkbench: {
    "zh-CN": "正在连接工作台…",
    "en-US": "Connecting to workbench…",
  },
  noReadPermission: {
    "zh-CN": "当前账号没有 MistyBerry Resources 查看权限 (host.monitor/read)",
    "en-US": "Current account lacks MistyBerry Resources view permission (host.monitor/read)",
  },
  connectingMonitor: {
    "zh-CN": "正在连接监控…",
    "en-US": "Connecting to monitor…",
  },
  streamPaused: {
    "zh-CN": "采样已暂停",
    "en-US": "Sampling paused",
  },
  streamDisconnected: {
    "zh-CN": "监控连接中断，正在重连",
    "en-US": "Monitor disconnected, reconnecting",
  },
  streamUnavailable: {
    "zh-CN": "资源监控暂不可用",
    "en-US": "Resource monitor temporarily unavailable",
  },
  streamForbidden: {
    "zh-CN": "没有监控访问权限",
    "en-US": "No monitor access permission",
  },
  streamSubscribeFailed: {
    "zh-CN": "监控订阅失败，请重新打开应用",
    "en-US": "Monitor subscription failed, please reopen the app",
  },
  refreshFailed: {
    "zh-CN": "手动刷新采样失败",
    "en-US": "Manual refresh failed",
  },
  addWidgetFailed: {
    "zh-CN": "添加小组件失败",
    "en-US": "Failed to add widget",
  },
  sudoReasonManage: {
    "zh-CN": "MistyBerry Resources：管理宿主机进程与开机自启服务",
    "en-US": "MistyBerry Resources: Manage host processes and startup services",
  },
  sudoFailed: {
    "zh-CN": "Sudo 提权失败",
    "en-US": "Sudo elevation failed",
  },
  sudoRevokeFailed: {
    "zh-CN": "退出 Sudo 提权失败",
    "en-US": "Failed to exit Sudo elevation",
  },
  processDetailFailed: {
    "zh-CN": "读取进程 PID {pid} 详情失败",
    "en-US": "Failed to read details for PID {pid}",
  },
  openPortsFailed: {
    "zh-CN": "唤起端口占用应用失败 (PID {pid})",
    "en-US": "Failed to open port inspector (PID {pid})",
  },
  openDirFailed: {
    "zh-CN": "在「本机文件」打开目录 {dir} 失败",
    "en-US": "Failed to open directory {dir} in Local Files",
  },
  readProcessPathFailed: {
    "zh-CN": "读取进程 PID {pid} 路径失败",
    "en-US": "Failed to read path for PID {pid}",
  },
  sudoReasonForceKill: {
    "zh-CN": "强制结束 (SIGKILL) 进程 {name} (PID {pid})",
    "en-US": "Force kill (SIGKILL) process {name} (PID {pid})",
  },
  sudoReasonTerminate: {
    "zh-CN": "结束任务 (SIGTERM) 进程 {name} (PID {pid})",
    "en-US": "Terminate (SIGTERM) process {name} (PID {pid})",
  },
  terminateFailed: {
    "zh-CN": "终止进程 {name} 失败",
    "en-US": "Failed to terminate process {name}",
  },
  sudoReasonPriority: {
    "zh-CN": "调整进程 {name} (PID {pid}) Nice 优先级至 {nice}",
    "en-US": "Change Nice priority of {name} (PID {pid}) to {nice}",
  },
  priorityFailed: {
    "zh-CN": "调整进程 {name} 优先级失败",
    "en-US": "Failed to adjust priority for {name}",
  },
  sudoReasonStartup: {
    "zh-CN": "MistyBerry Resources：{verb} systemd 服务 {unit}",
    "en-US": "MistyBerry Resources: {verb} systemd service {unit}",
  },
  startupToggleFailed: {
    "zh-CN": "{verb} {unit} 失败",
    "en-US": "Failed to {verb} {unit}",
  },
  hostAgentOnline: {
    "zh-CN": "HostAgent 在线",
    "en-US": "HostAgent Online",
  },
  localFallback: {
    "zh-CN": "本地回退采样",
    "en-US": "Local Fallback",
  },
  navAriaLabel: {
    "zh-CN": "MistyBerry Resources 主视图导航",
    "en-US": "MistyBerry Resources navigation",
  },
  navProcesses: {
    "zh-CN": "进程",
    "en-US": "Processes",
  },
  navProcessesDesc: {
    "zh-CN": "宿主机实时进程列表、资源热力、详情抽屉与信号/优先级控制",
    "en-US": "Live host processes, resource heatmap, detail drawer and signal/priority controls",
  },
  navPerformance: {
    "zh-CN": "性能",
    "en-US": "Performance",
  },
  navPerformanceDesc: {
    "zh-CN": "CPU、内存、GPU、温度、磁盘和网卡实时指标",
    "en-US": "Live CPU, memory, GPU, temperature, disk and network telemetry",
  },
  navUsers: {
    "zh-CN": "用户",
    "en-US": "Users",
  },
  navUsersDesc: {
    "zh-CN": "按 Linux 系统用户聚合活跃进程数、总线程数、CPU 与内存占比",
    "en-US": "Aggregate active processes, threads, CPU and memory by Linux user",
  },
  navStartup: {
    "zh-CN": "启动应用",
    "en-US": "Startup",
  },
  navStartupShort: {
    "zh-CN": "启动",
    "en-US": "Startup",
  },
  navStartupDesc: {
    "zh-CN": "宿主机 systemd 服务开机自启状态查看与启用/禁用切换",
    "en-US": "View and toggle systemd service autostart states",
  },
  // Toolbar
  searchUsersPlaceholder: {
    "zh-CN": "按宿主机用户名筛选…",
    "en-US": "Filter by host username…",
  },
  searchStartupPlaceholder: {
    "zh-CN": "搜索 systemd 自启单元或描述…",
    "en-US": "Search systemd units or descriptions…",
  },
  searchProcessesPlaceholder: {
    "zh-CN": "搜索进程名、PID、用户或命令行…",
    "en-US": "Search process name, PID, user or command…",
  },
  telemetrySummaryAria: {
    "zh-CN": "整机实时资源摘要",
    "en-US": "Host live resource summary",
  },
  cpuBadgeDesc: {
    "zh-CN": "点击查看 CPU 性能趋势与多核逻辑处理器波形",
    "en-US": "View CPU trends and logical core graphs",
  },
  memoryLabel: {
    "zh-CN": "内存",
    "en-US": "Memory",
  },
  memoryBadgeDesc: {
    "zh-CN": "点击查看内存趋势与组成比例条",
    "en-US": "View memory trends and composition breakdown",
  },
  netBadgeDesc: {
    "zh-CN": "整机活跃网卡实时上下行总速率（点击查看网络性能）",
    "en-US": "Total active network throughput (click to inspect)",
  },
  globalSearchAria: {
    "zh-CN": "全局关键字搜索",
    "en-US": "Global keyword search",
  },
  clearSearchAria: {
    "zh-CN": "清空关键字",
    "en-US": "Clear search",
  },
  addToDesktopAria: {
    "zh-CN": "添加到桌面",
    "en-US": "Add widget to desktop",
  },
  exitSudo: {
    "zh-CN": "退出",
    "en-US": "Exit",
  },
  elevateSudo: {
    "zh-CN": "Sudo 提权",
    "en-US": "Sudo",
  },
  elevateSudoDesc: {
    "zh-CN": "开启短时 Sudo 提权以管理跨用户进程或自启服务",
    "en-US": "Enable temporary Sudo elevation to manage cross-user processes or services",
  },
  normalPermission: {
    "zh-CN": "普通权限",
    "en-US": "Standard",
  },
  rateSwitcherAria: {
    "zh-CN": "刷新频率切换器",
    "en-US": "Refresh rate selector",
  },
  rateAutoRefreshDesc: {
    "zh-CN": "每 {sec} 秒自动刷新",
    "en-US": "Auto-refresh every {sec}s",
  },
  rateSeconds: {
    "zh-CN": "{sec}秒",
    "en-US": "{sec}s",
  },
  resumeRefreshDesc: {
    "zh-CN": "恢复上次刷新频率",
    "en-US": "Resume auto-refresh",
  },
  pauseRefreshDesc: {
    "zh-CN": "暂停自动刷新，按住 Ctrl 或 Pause 可临时冻结",
    "en-US": "Pause auto-refresh; hold Ctrl or Pause to freeze temporarily",
  },
  resume: {
    "zh-CN": "继续",
    "en-US": "Resume",
  },
  frozen: {
    "zh-CN": "冻结",
    "en-US": "Frozen",
  },
  pause: {
    "zh-CN": "暂停",
    "en-US": "Pause",
  },
  refreshNowDesc: {
    "zh-CN": "立即采样并刷新当前视图",
    "en-US": "Sample and refresh current view immediately",
  },
  refresh: {
    "zh-CN": "刷新",
    "en-US": "Refresh",
  },
  close: {
    "zh-CN": "关闭",
    "en-US": "Close",
  },
  // Processes workspace
  processesAria: {
    "zh-CN": "宿主机实时进程列表",
    "en-US": "Live host processes",
  },
  processStateFilterAria: {
    "zh-CN": "进程运行态筛选",
    "en-US": "Filter by process state",
  },
  filterAllProcesses: {
    "zh-CN": "全部进程",
    "en-US": "All",
  },
  filterRunning: {
    "zh-CN": "运行中",
    "en-US": "Running",
  },
  filterSleeping: {
    "zh-CN": "睡眠",
    "en-US": "Sleeping",
  },
  filterZombie: {
    "zh-CN": "僵尸",
    "en-US": "Zombie",
  },
  userFilterAria: {
    "zh-CN": "按 Linux 用户筛选进程",
    "en-US": "Filter processes by Linux user",
  },
  allUsers: {
    "zh-CN": "全部用户",
    "en-US": "All users",
  },
  clearUserFilterDesc: {
    "zh-CN": "清除用户筛选: {user}",
    "en-US": "Clear user filter: {user}",
  },
  showingProcessesStat: {
    "zh-CN": "显示 {shown} / 共 {total} 个进程",
    "en-US": "Showing {shown} of {total} processes",
  },
  protectedProcessAria: {
    "zh-CN": "系统保护进程",
    "en-US": "System protected process",
  },
  filterByUserCellDesc: {
    "zh-CN": "点击仅查看用户 {user} (UID {uid}) 的进程",
    "en-US": "Filter processes owned by {user} (UID {uid})",
  },
  details: {
    "zh-CN": "详情",
    "en-US": "Details",
  },
  endTask: {
    "zh-CN": "结束任务",
    "en-US": "End task",
  },
  protectedCannotTerminateDesc: {
    "zh-CN": "系统保护进程，禁止结束",
    "en-US": "Protected process cannot be terminated",
  },
  sendSigtermDesc: {
    "zh-CN": "发送 SIGTERM 结束进程",
    "en-US": "Send SIGTERM to process",
  },
  more: {
    "zh-CN": "更多",
    "en-US": "More",
  },
  moreProcessActionsAria: {
    "zh-CN": "更多进程操作",
    "en-US": "More process actions",
  },
  viewListeningPorts: {
    "zh-CN": "查看监听端口",
    "en-US": "Listening ports",
  },
  locatingDirectory: {
    "zh-CN": "定位中…",
    "en-US": "Locating…",
  },
  openContainingDir: {
    "zh-CN": "打开所在目录",
    "en-US": "Open directory",
  },
  priority: {
    "zh-CN": "优先级",
    "en-US": "Priority",
  },
  forceKill: {
    "zh-CN": "强制结束",
    "en-US": "Force kill",
  },
  sampleProcessSnapshotFailed: {
    "zh-CN": "采样宿主机进程快照失败",
    "en-US": "Failed to sample host process snapshot",
  },
  // Process detail drawer & modals
  processDetailAria: {
    "zh-CN": "进程详情 {name} (PID {pid})",
    "en-US": "Process details {name} (PID {pid})",
  },
  systemProtected: {
    "zh-CN": "系统保护",
    "en-US": "Protected",
  },
  userLabel: {
    "zh-CN": "用户",
    "en-US": "User",
  },
  closeDrawerAria: {
    "zh-CN": "关闭进程详情抽屉",
    "en-US": "Close process detail drawer",
  },
  locateInFilesDesc: {
    "zh-CN": "在「本机文件」中定位 {dir}",
    "en-US": "Reveal {dir} in Local Files",
  },
  noReadableDirDesc: {
    "zh-CN": "当前进程无可读工作目录或可执行文件所在目录",
    "en-US": "No readable working or executable directory for this process",
  },
  protectedProcessNote: {
    "zh-CN":
      "该进程属于 Linux 内核关键守护进程或 MistyBerry 核心基础设施进程，已启用防自杀保护，禁止终止或降级关键状态。",
    "en-US":
      "Critical Linux kernel daemon or MistyBerry core infrastructure process; termination and priority downgrade are blocked.",
  },
  fullCommandLine: {
    "zh-CN": "完整命令行 (cmdline)",
    "en-US": "Command line (cmdline)",
  },
  copied: {
    "zh-CN": "已复制",
    "en-US": "Copied",
  },
  copyCommandLine: {
    "zh-CN": "复制命令行",
    "en-US": "Copy command",
  },
  pathAndServiceSection: {
    "zh-CN": "路径与服务归属",
    "en-US": "Paths & Service Ownership",
  },
  executablePathLabel: {
    "zh-CN": "可执行文件 (/proc/exe)",
    "en-US": "Executable (/proc/exe)",
  },
  reading: {
    "zh-CN": "读取中…",
    "en-US": "Reading…",
  },
  noPermOrKernelThread: {
    "zh-CN": "无权限或内核线程",
    "en-US": "Unavailable or kernel thread",
  },
  cwdLabel: {
    "zh-CN": "工作目录 (cwd)",
    "en-US": "Working directory (cwd)",
  },
  noPermOrUnreadable: {
    "zh-CN": "无权限或不可读",
    "en-US": "Permission denied or unreadable",
  },
  systemdUnitLabel: {
    "zh-CN": "关联 systemd 单元",
    "en-US": "Systemd unit",
  },
  unboundSystemdUnit: {
    "zh-CN": "未绑定独立 systemd 服务单元",
    "en-US": "Not bound to a dedicated systemd unit",
  },
  openFdLabel: {
    "zh-CN": "打开文件句柄数 (FD)",
    "en-US": "Open file descriptors (FD)",
  },
  resourceBreakdownSection: {
    "zh-CN": "CPU、内存与磁盘 I/O 明细",
    "en-US": "CPU, Memory & Disk I/O Details",
  },
  liveCpuShare: {
    "zh-CN": "实时 CPU 占比",
    "en-US": "Live CPU share",
  },
  cumulativeTime: {
    "zh-CN": "累计时长 {time}",
    "en-US": "Cumulative {time}",
  },
  rssMemory: {
    "zh-CN": "常驻内存 (RSS)",
    "en-US": "Resident memory (RSS)",
  },
  hostSharePercent: {
    "zh-CN": "占整机 {pct}",
    "en-US": "{pct} of host",
  },
  virtualSharedMemory: {
    "zh-CN": "虚拟 / 共享内存",
    "en-US": "Virtual / Shared memory",
  },
  sharedBytes: {
    "zh-CN": "共享 {bytes}",
    "en-US": "Shared {bytes}",
  },
  threadsAndNice: {
    "zh-CN": "线程与调度优先级",
    "en-US": "Threads & scheduling",
  },
  threadsCount: {
    "zh-CN": "{count} 线程",
    "en-US": "{count} threads",
  },
  liveDiskRwRate: {
    "zh-CN": "实时磁盘读 / 写速率",
    "en-US": "Live disk read / write",
  },
  cumulativeRw: {
    "zh-CN": "累计 {read} / {write}",
    "en-US": "Total {read} / {write}",
  },
  processStartTime: {
    "zh-CN": "进程启动时间",
    "en-US": "Start time",
  },
  // Priority modal
  adjustPriorityTitleWithProc: {
    "zh-CN": "调整进程优先级 — {name} (PID {pid})",
    "en-US": "Adjust Process Priority — {name} (PID {pid})",
  },
  adjustPriorityTitle: {
    "zh-CN": "调整进程优先级",
    "en-US": "Adjust Process Priority",
  },
  applyPriority: {
    "zh-CN": "应用优先级",
    "en-US": "Apply priority",
  },
  currentNiceLabel: {
    "zh-CN": "当前 Nice 值",
    "en-US": "Current Nice",
  },
  targetNiceLabel: {
    "zh-CN": "目标 Nice 值",
    "en-US": "Target Nice",
  },
  presetTiersLabel: {
    "zh-CN": "预设调度档位",
    "en-US": "Scheduling presets",
  },
  presetTiersAria: {
    "zh-CN": "Linux Nice 预设档位",
    "en-US": "Linux Nice presets",
  },
  exactNiceSliderLabel: {
    "zh-CN": "精确 Nice 值滑块（-20 最高优先级 .. +19 最低优先级）",
    "en-US": "Exact Nice slider (-20 highest priority .. +19 lowest priority)",
  },
  exactNiceNumberAria: {
    "zh-CN": "精确 Nice 数值",
    "en-US": "Exact Nice value",
  },
  prioritySudoHint: {
    "zh-CN":
      "调高 Linux 进程调度权重（降低 Nice 值）或修改其他用户进程需要管理员权限；若当前未提权，提交时将自动唤起 Sudo 验证。",
    "en-US":
      "Raising scheduling priority (lowering Nice) or modifying another user's process requires Sudo; elevation will be requested automatically if needed.",
  },
  // Terminate modal
  confirmForceKillTitle: {
    "zh-CN": "确认强制结束进程 (SIGKILL)",
    "en-US": "Confirm Force Kill (SIGKILL)",
  },
  confirmTerminateTitle: {
    "zh-CN": "确认结束进程任务 (SIGTERM)",
    "en-US": "Confirm End Task (SIGTERM)",
  },
  confirmForceKillBtn: {
    "zh-CN": "强制结束 (SIGKILL)",
    "en-US": "Force kill (SIGKILL)",
  },
  confirmTerminateBtn: {
    "zh-CN": "结束任务 (SIGTERM)",
    "en-US": "End task (SIGTERM)",
  },
  terminateLeadPrefix: {
    "zh-CN": "即将向进程",
    "en-US": "About to send",
  },
  terminateOwnerLabel: {
    "zh-CN": "所属用户",
    "en-US": "user",
  },
  terminateSignalVerb: {
    "zh-CN": "发送",
    "en-US": "signal",
  },
  terminateSignalSuffix: {
    "zh-CN": "信号。",
    "en-US": "to process.",
  },
  terminateForceHint: {
    "zh-CN":
      "强制结束（SIGKILL）将由 Linux 内核立即回收该进程，不给进程任何刷盘或清理钩子机会，可能导致未保存的数据丢失。若属于跨用户进程，系统将自动请求 Sudo 提权。",
    "en-US":
      "Force kill (SIGKILL) terminates the process immediately via the Linux kernel without cleanup hooks, which may cause unsaved data loss. Cross-user processes will prompt for Sudo.",
  },
  terminateGracefulHint: {
    "zh-CN": "优雅结束（SIGTERM）将通知进程主动释放资源并安全退出。",
    "en-US":
      "Graceful termination (SIGTERM) asks the process to release resources and exit cleanly.",
  },
  // Users workspace
  usersWorkspaceAria: {
    "zh-CN": "宿主机活跃用户资源聚合",
    "en-US": "Active Linux user resource summary",
  },
  usersSubtoolbarTitle: {
    "zh-CN": "按 Linux 系统用户聚合当前运行与睡眠进程资源占用",
    "en-US": "Resource usage aggregated by Linux system user across active and sleeping processes",
  },
  usersSummaryStat: {
    "zh-CN": "活跃用户 {users} 名 · 合计进程 {procs} 个",
    "en-US": "{users} active users · {procs} total processes",
  },
  rootAccountBadge: {
    "zh-CN": "root 特权账户",
    "en-US": "root account",
  },
  viewProcesses: {
    "zh-CN": "查看进程",
    "en-US": "View processes",
  },
  loadUserMetricsFailed: {
    "zh-CN": "加载宿主机活跃用户资源统计失败",
    "en-US": "Failed to load user resource statistics",
  },
  // Startup workspace
  startupWorkspaceAria: {
    "zh-CN": "宿主机 systemd 开机自启应用",
    "en-US": "Systemd startup services",
  },
  startupFilterAria: {
    "zh-CN": "自启服务筛选",
    "en-US": "Filter startup services",
  },
  startupFilterAll: {
    "zh-CN": "全部自启项",
    "en-US": "All units",
  },
  startupFilterEnabled: {
    "zh-CN": "已启用",
    "en-US": "Enabled",
  },
  startupFilterDisabled: {
    "zh-CN": "已禁用",
    "en-US": "Disabled",
  },
  startupFilterRunning: {
    "zh-CN": "当前运行中",
    "en-US": "Running",
  },
  startupSummaryStat: {
    "zh-CN": "已启用 {enabled} · 已禁用 {disabled} · 共 {total} 项",
    "en-US": "{enabled} enabled · {disabled} disabled · {total} total",
  },
  startupNeedAllowSudoDesc: {
    "zh-CN": "切换 systemd 开机自启需要 AllowSudo 权限",
    "en-US": "Toggling systemd autostart requires AllowSudo permission",
  },
  disableUnitAutostartDesc: {
    "zh-CN": "禁用 {unit} 开机自启",
    "en-US": "Disable autostart for {unit}",
  },
  enableUnitAutostartDesc: {
    "zh-CN": "启用 {unit} 开机自启",
    "en-US": "Enable autostart for {unit}",
  },
  disableAutostartBtn: {
    "zh-CN": "禁用自启",
    "en-US": "Disable",
  },
  enableAutostartBtn: {
    "zh-CN": "启用自启",
    "en-US": "Enable",
  },
  systemManaged: {
    "zh-CN": "系统托管",
    "en-US": "System",
  },
  readOnly: {
    "zh-CN": "只读",
    "en-US": "Read-only",
  },
  loadStartupFailed: {
    "zh-CN": "加载宿主机 systemd 自启服务失败",
    "en-US": "Failed to load systemd startup services",
  },
  // Performance & Sensor & Chart & Widget
  perfWorkspaceAria: {
    "zh-CN": "宿主机硬件性能实时监控",
    "en-US": "Live hardware performance telemetry",
  },
  perfSidebarAria: {
    "zh-CN": "硬件性能分项",
    "en-US": "Hardware performance sections",
  },
  cpuSparklineAria: {
    "zh-CN": "CPU 缩略波形",
    "en-US": "CPU sparkline",
  },
  memorySparklineAria: {
    "zh-CN": "内存缩略波形",
    "en-US": "Memory sparkline",
  },
  gpuTrendAria: {
    "zh-CN": "GPU 趋势",
    "en-US": "GPU trend",
  },
  noData: {
    "zh-CN": "暂无数据",
    "en-US": "No data",
  },
  tempTrendAria: {
    "zh-CN": "温度趋势",
    "en-US": "Temperature trend",
  },
  temperature: {
    "zh-CN": "温度",
    "en-US": "Temperature",
  },
  hottestTemp: {
    "zh-CN": "最高 {temp}",
    "en-US": "Peak {temp}",
  },
  diskSparklineAria: {
    "zh-CN": "磁盘 {name} 活动时间缩略波形",
    "en-US": "Disk {name} active time sparkline",
  },
  diskIndexedTitle: {
    "zh-CN": "磁盘 {idx} ({name})",
    "en-US": "Disk {idx} ({name})",
  },
  showVirtualNics: {
    "zh-CN": "显示虚拟网卡",
    "en-US": "Show virtual NICs",
  },
  noVisibleNics: {
    "zh-CN": "未检测到可显示的网卡",
    "en-US": "No visible network adapters",
  },
  netSparklineAria: {
    "zh-CN": "网络 {name} 吞吐缩略波形",
    "en-US": "Network {name} throughput sparkline",
  },
  virtualSuffix: {
    "zh-CN": " · 虚拟",
    "en-US": " · Virtual",
  },
  cpuModeToggleAria: {
    "zh-CN": "CPU 视图模式切换",
    "en-US": "CPU chart mode",
  },
  overallUtilization: {
    "zh-CN": "总体利用率",
    "en-US": "Overall utilization",
  },
  logicalProcessorsCount: {
    "zh-CN": "逻辑处理器 ({count} 核)",
    "en-US": "Logical processors ({count})",
  },
  percentUtilization: {
    "zh-CN": "% 利用率",
    "en-US": "% Utilization",
  },
  cpuMainChartAria: {
    "zh-CN": "CPU 60 秒总体利用率面积折线图",
    "en-US": "CPU 60-second overall utilization chart",
  },
  logicalCoresGridAria: {
    "zh-CN": "逻辑处理器实时多核波形网格",
    "en-US": "Live per-core utilization grid",
  },
  logicalCoreChartAria: {
    "zh-CN": "逻辑核 CPU {idx} 利用率波形",
    "en-US": "Logical CPU {idx} utilization",
  },
  utilization: {
    "zh-CN": "利用率",
    "en-US": "Utilization",
  },
  currentSpeed: {
    "zh-CN": "当前速度",
    "en-US": "Current speed",
  },
  cpuTemperature: {
    "zh-CN": "CPU 温度",
    "en-US": "CPU temperature",
  },
  uptimeLabel: {
    "zh-CN": "正常运行时间 (天:时:分:秒)",
    "en-US": "Uptime (D:HH:MM:SS)",
  },
  loadAverageLabel: {
    "zh-CN": "负载均衡 (1m / 5m / 15m)",
    "en-US": "Load average (1m / 5m / 15m)",
  },
  processesRunningLabel: {
    "zh-CN": "进程数 / 运行中",
    "en-US": "Processes / Running",
  },
  totalThreadsLabel: {
    "zh-CN": "总线程数",
    "en-US": "Total threads",
  },
  ctxSwitchesPerSec: {
    "zh-CN": "上下文切换 / 秒",
    "en-US": "Context switches / s",
  },
  interruptsPerSec: {
    "zh-CN": "硬件中断 / 秒",
    "en-US": "Interrupts / s",
  },
  coresSummaryLabel: {
    "zh-CN": "物理内核 / 逻辑处理器",
    "en-US": "Physical cores / Logical",
  },
  coresSummaryValue: {
    "zh-CN": "{phys} 核 / {logical} 逻辑核",
    "en-US": "{phys} cores / {logical} logical",
  },
  totalCapacity: {
    "zh-CN": "总容量 {size}",
    "en-US": "Total {size}",
  },
  memoryUsageChartTop: {
    "zh-CN": "内存使用量",
    "en-US": "Memory usage",
  },
  memoryMainChartAria: {
    "zh-CN": "内存 60 秒使用率面积折线图",
    "en-US": "Memory 60-second utilization chart",
  },
  memoryCompositionAria: {
    "zh-CN": "内存组成比例条",
    "en-US": "Memory composition bar",
  },
  memoryCompositionHead: {
    "zh-CN": "内存组成",
    "en-US": "Memory composition",
  },
  memInUseLabel: {
    "zh-CN": "使用中 (Total - Available)",
    "en-US": "In use (Total - Available)",
  },
  memAvailableLabel: {
    "zh-CN": "可用 (Available)",
    "en-US": "Available",
  },
  memCachedLabel: {
    "zh-CN": "页缓存 (Cached + SReclaimable)",
    "en-US": "Page cache (Cached + SReclaimable)",
  },
  memBuffersLabel: {
    "zh-CN": "缓冲区 (Buffers)",
    "en-US": "Buffers",
  },
  memSharedLabel: {
    "zh-CN": "共享内存 (Shmem)",
    "en-US": "Shared (Shmem)",
  },
  memFreeLabel: {
    "zh-CN": "物理完全空闲 (MemFree)",
    "en-US": "Free (MemFree)",
  },
  memSwapLabel: {
    "zh-CN": "已提交交换区 (Swap)",
    "en-US": "Committed Swap",
  },
  swapDisabled: {
    "zh-CN": "未启用 (0 B)",
    "en-US": "Disabled (0 B)",
  },
  memSwapFreeLabel: {
    "zh-CN": "剩余 Swap",
    "en-US": "Free Swap",
  },
  hddFallbackModel: {
    "zh-CN": "HDD 机械存储设备",
    "en-US": "HDD Rotational Storage",
  },
  ssdFallbackModel: {
    "zh-CN": "SSD / NVMe 固态存储设备",
    "en-US": "SSD / NVMe Solid State Storage",
  },
  readRateLegend: {
    "zh-CN": "读取 {rate}",
    "en-US": "Read {rate}",
  },
  writeRateLegend: {
    "zh-CN": "写入 {rate}",
    "en-US": "Write {rate}",
  },
  diskTransferChartTop: {
    "zh-CN": "磁盘传输速率 (读取 / 写入)",
    "en-US": "Disk transfer rate (Read / Write)",
  },
  diskTransferChartAria: {
    "zh-CN": "磁盘 {name} 读写速率双曲线图",
    "en-US": "Disk {name} read/write rate chart",
  },
  activeTime: {
    "zh-CN": "活动时间",
    "en-US": "Active time",
  },
  diskActiveChartAria: {
    "zh-CN": "磁盘 {name} 活动时间百分比曲线",
    "en-US": "Disk {name} active time percentage chart",
  },
  readRateLabel: {
    "zh-CN": "读取速率",
    "en-US": "Read rate",
  },
  writeRateLabel: {
    "zh-CN": "写入速率",
    "en-US": "Write rate",
  },
  readIopsLabel: {
    "zh-CN": "读取 IOPS",
    "en-US": "Read IOPS",
  },
  writeIopsLabel: {
    "zh-CN": "写入 IOPS",
    "en-US": "Write IOPS",
  },
  capacityMediaLabel: {
    "zh-CN": "物理容量 / 介质",
    "en-US": "Capacity / Media",
  },
  mountsSectionAria: {
    "zh-CN": "挂载分区使用率列表",
    "en-US": "Mounted partitions usage",
  },
  mountsSectionTitle: {
    "zh-CN": "挂载分区容量与使用率",
    "en-US": "Mounted Partitions & Usage",
  },
  noVisibleNetworkHint: {
    "zh-CN": "当前没有可显示的网卡，可在左侧开启“显示虚拟网卡”。",
    "en-US": "No visible network adapters. Enable 'Show virtual NICs' in the sidebar.",
  },
  netConnectedUp: {
    "zh-CN": "已连接 (UP)",
    "en-US": "Connected (UP)",
  },
  netDown: {
    "zh-CN": "未激活 (DOWN)",
    "en-US": "Inactive (DOWN)",
  },
  loopbackPill: {
    "zh-CN": "本地环回",
    "en-US": "Loopback",
  },
  networkInterfaceFallback: {
    "zh-CN": "网络接口",
    "en-US": "Network interface",
  },
  rxRateLegend: {
    "zh-CN": "↓ 接收 {rate}",
    "en-US": "↓ Rx {rate}",
  },
  txRateLegend: {
    "zh-CN": "↑ 发送 {rate}",
    "en-US": "↑ Tx {rate}",
  },
  netThroughputTop: {
    "zh-CN": "网络实时吞吐量 (接收 ↓ Rx / 发送 ↑ Tx)",
    "en-US": "Live throughput (↓ Rx / ↑ Tx)",
  },
  netThroughputAria: {
    "zh-CN": "网卡 {name} 收发吞吐双曲线图",
    "en-US": "Adapter {name} Rx/Tx throughput chart",
  },
  txRateLabel: {
    "zh-CN": "发送速率 (↑ Tx)",
    "en-US": "Send rate (↑ Tx)",
  },
  rxRateLabel: {
    "zh-CN": "接收速率 (↓ Rx)",
    "en-US": "Receive rate (↓ Rx)",
  },
  linkSpeedMtuLabel: {
    "zh-CN": "链路速率 / MTU",
    "en-US": "Link speed / MTU",
  },
  ipv4Label: {
    "zh-CN": "IPv4 地址",
    "en-US": "IPv4 address",
  },
  ipv6Label: {
    "zh-CN": "IPv6 地址",
    "en-US": "IPv6 address",
  },
  macLabel: {
    "zh-CN": "MAC 地址",
    "en-US": "MAC address",
  },
  totalTxPacketsLabel: {
    "zh-CN": "累计发送流量 / 包数",
    "en-US": "Total sent / packets",
  },
  totalRxPacketsLabel: {
    "zh-CN": "累计接收流量 / 包数",
    "en-US": "Total received / packets",
  },
  packetsUnit: {
    "zh-CN": "{bytes} ({packets} 包)",
    "en-US": "{bytes} ({packets} pkts)",
  },
  samplingPerfMetrics: {
    "zh-CN": "正在采样宿主机硬件性能指标…",
    "en-US": "Sampling hardware performance telemetry…",
  },
  // SensorPanel & Chart
  liveSensorReadings: {
    "zh-CN": "各传感器实时读数",
    "en-US": "Live hardware sensor readings",
  },
  noTempSensors: {
    "zh-CN": "未检测到可读取的温度传感器",
    "en-US": "No readable temperature sensors detected",
  },
  sensorTempTrendAria: {
    "zh-CN": "{label} 温度趋势",
    "en-US": "{label} temperature trend",
  },
  gpuMissingMetricSubtitle: {
    "zh-CN": "驱动未提供的指标显示为 —",
    "en-US": "Metrics not reported by driver are shown as —",
  },
  noGpusDetected: {
    "zh-CN": "未检测到可读取的 GPU 设备",
    "en-US": "No readable GPU devices detected",
  },
  unknownDriver: {
    "zh-CN": "未知驱动",
    "en-US": "Unknown driver",
  },
  gpuTemperature: {
    "zh-CN": "GPU 温度",
    "en-US": "GPU temperature",
  },
  vramUsedTotal: {
    "zh-CN": "显存使用量 / 总量",
    "en-US": "VRAM used / total",
  },
  gpuUtilTop: {
    "zh-CN": "GPU 利用率",
    "en-US": "GPU utilization",
  },
  gpuUtilTrendAria: {
    "zh-CN": "GPU 利用率趋势",
    "en-US": "GPU utilization trend",
  },
  gpuTempTrendAria: {
    "zh-CN": "GPU 温度趋势",
    "en-US": "GPU temperature trend",
  },
  defaultChartAria: {
    "zh-CN": "实时性能趋势折线图",
    "en-US": "Live performance trend chart",
  },
  chartAxis60s: {
    "zh-CN": "60 秒",
    "en-US": "60s",
  },
  chartTimeNow: {
    "zh-CN": "现在",
    "en-US": "Now",
  },
  chartTimeSecondsAgo: {
    "zh-CN": "{sec} 秒前",
    "en-US": "{sec}s ago",
  },
  diskReadSeries: {
    "zh-CN": "读取",
    "en-US": "Read",
  },
  diskWriteSeries: {
    "zh-CN": "写入",
    "en-US": "Write",
  },
  netRxSeries: {
    "zh-CN": "接收",
    "en-US": "Rx",
  },
  netTxSeries: {
    "zh-CN": "发送",
    "en-US": "Tx",
  },
  // Widget
  widgetWaiting: {
    "zh-CN": "等待资源数据…",
    "en-US": "Waiting for telemetry…",
  },
  widgetPaused: {
    "zh-CN": "已暂停",
    "en-US": "Paused",
  },
  widgetDisconnected: {
    "zh-CN": "连接中断，正在重连",
    "en-US": "Disconnected, reconnecting",
  },
  widgetUnavailable: {
    "zh-CN": "监控暂不可用",
    "en-US": "Monitor unavailable",
  },
  widgetForbidden: {
    "zh-CN": "无访问权限",
    "en-US": "Access denied",
  },
  widgetSubscribeUnavailable: {
    "zh-CN": "监控订阅不可用",
    "en-US": "Monitor subscription unavailable",
  },
  widgetCpuExtra: {
    "zh-CN": "{freq} · {cores} 线程 · 负载 {load}",
    "en-US": "{freq} · {cores} threads · load {load}",
  },
  diskLabel: {
    "zh-CN": "磁盘",
    "en-US": "Disk",
  },
  widgetDiskExtra: {
    "zh-CN": "读取 {read} · 写入 {write}",
    "en-US": "Read {read} · Write {write}",
  },
  widgetNoPhysicalDisk: {
    "zh-CN": "未发现物理磁盘",
    "en-US": "No physical disk found",
  },
  widgetViewMetricAria: {
    "zh-CN": "查看{name}性能",
    "en-US": "View {name} performance",
  },
  widgetMetricTrendAria: {
    "zh-CN": "{name}趋势",
    "en-US": "{name} trend",
  },
  networkLabel: {
    "zh-CN": "网络",
    "en-US": "Network",
  },
  viewNetworkPerfAria: {
    "zh-CN": "查看网络性能",
    "en-US": "View network performance",
  },
  uploadAria: {
    "zh-CN": "上传",
    "en-US": "Upload",
  },
  downloadAria: {
    "zh-CN": "下载",
    "en-US": "Download",
  },
  noNic: {
    "zh-CN": "暂无网卡",
    "en-US": "No NIC",
  },
  widgetMemBreakdown: {
    "zh-CN": "可用内存 {avail} · 缓存 {cached}",
    "en-US": "Available {avail} · Cached {cached}",
  },
  enabledState: {
    "zh-CN": "已启用",
    "en-US": "Enabled",
  },
  inactiveState: {
    "zh-CN": "未激活",
    "en-US": "Inactive",
  },
  widgetNetUpDown: {
    "zh-CN": "上传 {tx} · 下载 {rx}",
    "en-US": "Up {tx} · Down {rx}",
  },
  widgetDiskActive: {
    "zh-CN": "活动 {pct}",
    "en-US": "Active {pct}",
  },
  widgetDiskRw: {
    "zh-CN": "读 {read} · 写 {write}",
    "en-US": "R {read} · W {write}",
  },
  // Columns
  colProcessName: {
    "zh-CN": "进程名称",
    "en-US": "Process",
  },
  colState: {
    "zh-CN": "状态",
    "en-US": "State",
  },
  colUser: {
    "zh-CN": "用户",
    "en-US": "User",
  },
  colMemoryRss: {
    "zh-CN": "内存 (RSS)",
    "en-US": "Memory (RSS)",
  },
  colDiskRw: {
    "zh-CN": "磁盘读写",
    "en-US": "Disk I/O",
  },
  colThreads: {
    "zh-CN": "线程",
    "en-US": "Threads",
  },
  colActions: {
    "zh-CN": "操作",
    "en-US": "Actions",
  },
  colHostUser: {
    "zh-CN": "宿主机用户",
    "en-US": "Host user",
  },
  colActiveProcesses: {
    "zh-CN": "活跃进程数",
    "en-US": "Processes",
  },
  colTotalThreads: {
    "zh-CN": "总线程数",
    "en-US": "Threads",
  },
  colTotalCpu: {
    "zh-CN": "合计 CPU",
    "en-US": "Total CPU",
  },
  colTotalMemory: {
    "zh-CN": "合计内存占用",
    "en-US": "Total memory",
  },
  colSystemdUnit: {
    "zh-CN": "systemd 服务单元",
    "en-US": "Systemd unit",
  },
  colAutostartState: {
    "zh-CN": "开机自启状态",
    "en-US": "Autostart",
  },
  colRuntimeState: {
    "zh-CN": "当前运行态",
    "en-US": "Runtime",
  },
  colMainPid: {
    "zh-CN": "主 PID",
    "en-US": "Main PID",
  },
  colMemoryUsage: {
    "zh-CN": "内存占用",
    "en-US": "Memory",
  },
  // Helpers & presets
  unnamedProcess: {
    "zh-CN": "未命名进程",
    "en-US": "Unnamed process",
  },
  secondsShort: {
    "zh-CN": "{sec} 秒",
    "en-US": "{sec} s",
  },
  stateRunning: {
    "zh-CN": "运行中",
    "en-US": "Running",
  },
  stateZombie: {
    "zh-CN": "僵尸",
    "en-US": "Zombie",
  },
  stateIoWait: {
    "zh-CN": "I/O 等待",
    "en-US": "I/O wait",
  },
  stateStopped: {
    "zh-CN": "已暂停",
    "en-US": "Stopped",
  },
  stateIdleKernel: {
    "zh-CN": "空闲内核",
    "en-US": "Idle kernel",
  },
  stateSleeping: {
    "zh-CN": "睡眠",
    "en-US": "Sleeping",
  },
  stateUnknown: {
    "zh-CN": "未知",
    "en-US": "Unknown",
  },
  niceHigh: {
    "zh-CN": "高 ({nice})",
    "en-US": "High ({nice})",
  },
  niceAboveNormal: {
    "zh-CN": "偏高 ({nice})",
    "en-US": "Above normal ({nice})",
  },
  niceNormal: {
    "zh-CN": "标准 (0)",
    "en-US": "Normal (0)",
  },
  niceBelowNormal: {
    "zh-CN": "偏低 (+{nice})",
    "en-US": "Below normal (+{nice})",
  },
  niceLow: {
    "zh-CN": "低 (+{nice})",
    "en-US": "Low (+{nice})",
  },
  presetAboveNormal: {
    "zh-CN": "高于标准 (-5)",
    "en-US": "Above normal (-5)",
  },
  presetBelowNormal: {
    "zh-CN": "低于标准 (5)",
    "en-US": "Below normal (5)",
  },
  presetLow: {
    "zh-CN": "低 (15)",
    "en-US": "Low (15)",
  },
  presetHighDesc: {
    "zh-CN": "高调度权重，适合关键实时服务（调高需 Sudo）",
    "en-US": "High scheduling weight for critical services (requires Sudo)",
  },
  presetAboveDesc: {
    "zh-CN": "略高于普通进程的时间片优先级（调高需 Sudo）",
    "en-US": "Slightly higher priority than normal processes (requires Sudo)",
  },
  presetNormalDesc: {
    "zh-CN": "Linux 默认 CFS 公平调度优先级",
    "en-US": "Default Linux CFS fair scheduling priority",
  },
  presetBelowDesc: {
    "zh-CN": "适度让出 CPU 周期，适合常规后台作业",
    "en-US": "Yields CPU cycles moderately for background jobs",
  },
  presetLowDesc: {
    "zh-CN": "低优先级批处理任务，避免抢占前台服务",
    "en-US": "Low-priority batch jobs avoiding foreground contention",
  },
  segUsed: {
    "zh-CN": "使用中",
    "en-US": "In use",
  },
  segBuffers: {
    "zh-CN": "缓冲区 (Buffers)",
    "en-US": "Buffers",
  },
  segCached: {
    "zh-CN": "页缓存 (Cached)",
    "en-US": "Cached",
  },
  segFree: {
    "zh-CN": "空闲 (Free)",
    "en-US": "Free",
  },
  unitEnabledRuntime: {
    "zh-CN": "临时启用",
    "en-US": "Runtime enabled",
  },
  unitStatic: {
    "zh-CN": "静态依赖",
    "en-US": "Static",
  },
  unitMasked: {
    "zh-CN": "已屏蔽",
    "en-US": "Masked",
  },
  unitIndirect: {
    "zh-CN": "间接关联",
    "en-US": "Indirect",
  },
  unitGenerated: {
    "zh-CN": "自动生成",
    "en-US": "Generated",
  },
  runtimeActiveExited: {
    "zh-CN": "活跃 (已退出)",
    "en-US": "Active (exited)",
  },
  runtimeRunningSub: {
    "zh-CN": "运行中 ({sub})",
    "en-US": "Running ({sub})",
  },
  runtimeFailed: {
    "zh-CN": "失败",
    "en-US": "Failed",
  },
  runtimeChanging: {
    "zh-CN": "变更中",
    "en-US": "Changing",
  },
  runtimeInactive: {
    "zh-CN": "未运行",
    "en-US": "Inactive",
  },
} as const;

export const t = createTranslator(hostMonitorMessages);
