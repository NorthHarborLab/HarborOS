import { createTranslator } from "@mistyberry/desktop-sdk";

const messages = {
  elevated: {
    "zh-CN": "已开启短时 Sudo 管理员提权",
    "en-US": "Temporary Sudo access granted",
  },
  dropped: {
    "zh-CN": "已退出 Sudo 提权状态",
    "en-US": "Sudo access ended",
  },
  service: {
    "zh-CN": "服务 {0} 已执行「{1}」",
    "en-US": "Action completed for service {0}: {1}",
  },
  reloaded: {
    "zh-CN": "systemd 守护进程配置已重载 (daemon-reload)",
    "en-US": "Reloaded the systemd configuration (daemon-reload)",
  },
  favorited: {
    "zh-CN": "已将 {0} 加入常用置顶",
    "en-US": "Pinned {0} to favorites",
  },
  unfavorited: {
    "zh-CN": "已取消 {0} 常用置顶",
    "en-US": "Removed {0} from favorites",
  },
  copiedUnitConfig: {
    "zh-CN": "已复制 Unit 配置文件内容",
    "en-US": "Copied Unit file configuration",
  },
  connecting: {
    "zh-CN": "正在连接工作台…",
    "en-US": "Connecting to desktop…",
  },
  connectFailed: {
    "zh-CN": "连接桌面宿主失败",
    "en-US": "Failed to connect to desktop host",
  },
  readDenied: {
    "zh-CN": "当前账号没有宿主机服务查看权限 (host.service/read)",
    "en-US": "This account does not have permission to view systemd services (host.service/read)",
  },
  listFailed: {
    "zh-CN": "加载宿主机 systemd 服务列表失败",
    "en-US": "Failed to load systemd services",
  },
  elevateManualReason: {
    "zh-CN": "管理宿主机 systemd 服务",
    "en-US": "Manage host systemd services",
  },
  elevateFailed: {
    "zh-CN": "Sudo 提权失败",
    "en-US": "Sudo elevation failed",
  },
  revokeFailed: {
    "zh-CN": "退出 Sudo 提权失败",
    "en-US": "Failed to revoke Sudo elevation",
  },
  favoriteFailed: {
    "zh-CN": "更新常用服务状态失败",
    "en-US": "Failed to update favorite service",
  },
  actionReason: {
    "zh-CN": "执行服务操作：{0} ({1}) {2}",
    "en-US": "Execute service action: {0} ({1}) {2}",
  },
  actionFailed: {
    "zh-CN": "服务「{0}」操作失败",
    "en-US": 'Service action "{0}" failed',
  },
  daemonReloadReason: {
    "zh-CN": "执行服务操作：daemon-reload 重载 systemd 守护进程",
    "en-US": "Reload systemd daemon configuration (daemon-reload)",
  },
  daemonReloadFailed: {
    "zh-CN": "重载 systemd 守护进程失败",
    "en-US": "Failed to reload systemd daemon",
  },
  detailFailed: {
    "zh-CN": "读取服务详情与 Unit 配置失败",
    "en-US": "Failed to load service details and Unit file",
  },
  logsFailed: {
    "zh-CN": "读取 journalctl 日志失败",
    "en-US": "Failed to load journalctl logs",
  },
  filterAll: {
    "zh-CN": "全部",
    "en-US": "All",
  },
  filterRunning: {
    "zh-CN": "运行中",
    "en-US": "Running",
  },
  filterFailed: {
    "zh-CN": "失败",
    "en-US": "Failed",
  },
  filterInactive: {
    "zh-CN": "未运行",
    "en-US": "Inactive",
  },
  filterEnabled: {
    "zh-CN": "开机自启",
    "en-US": "Enabled",
  },
  filterFavorites: {
    "zh-CN": "常用置顶",
    "en-US": "Favorites",
  },
  agentConnected: {
    "zh-CN": "HostAgent 已连接",
    "en-US": "HostAgent connected",
  },
  agentReadonly: {
    "zh-CN": "开发降级只读",
    "en-US": "Read-only fallback",
  },
  searchPlaceholder: {
    "zh-CN": "搜索服务…",
    "en-US": "Search services…",
  },
  searchAria: {
    "zh-CN": "搜索 systemd 服务",
    "en-US": "Search systemd services",
  },
  clearSearchAria: {
    "zh-CN": "清空搜索",
    "en-US": "Clear search",
  },
  activeMemoryLabel: {
    "zh-CN": "活跃内存",
    "en-US": "Active RAM",
  },
  sudoElevatedBadge: {
    "zh-CN": "Sudo 已提权",
    "en-US": "Sudo active",
  },
  revokeSudoBtn: {
    "zh-CN": "退出提权",
    "en-US": "Drop Sudo",
  },
  elevateSudoBtn: {
    "zh-CN": "Sudo 提权",
    "en-US": "Sudo elevate",
  },
  readonlyBadge: {
    "zh-CN": "只读模式",
    "en-US": "Read-only",
  },
  refreshTierAria: {
    "zh-CN": "自动采样刷新档位",
    "en-US": "Auto-refresh interval",
  },
  refreshBtn: {
    "zh-CN": "刷新",
    "en-US": "Refresh",
  },
  daemonReloadBtn: {
    "zh-CN": "重载守护进程",
    "en-US": "Daemon reload",
  },
  gridAria: {
    "zh-CN": "宿主机 systemd 服务列表",
    "en-US": "Host systemd services table",
  },
  pinUnitAria: {
    "zh-CN": "置顶 {0}",
    "en-US": "Pin {0}",
  },
  unpinUnitAria: {
    "zh-CN": "取消置顶 {0}",
    "en-US": "Unpin {0}",
  },
  restartAction: {
    "zh-CN": "重启",
    "en-US": "Restart",
  },
  logsAction: {
    "zh-CN": "日志",
    "en-US": "Logs",
  },
  moreAction: {
    "zh-CN": "更多",
    "en-US": "More",
  },
  moreMenuAria: {
    "zh-CN": "更多服务操作",
    "en-US": "More service actions",
  },
  configAction: {
    "zh-CN": "配置",
    "en-US": "Unit file",
  },
};
const translate = createTranslator(messages);

/** 切换语言后按当前桌面偏好取词, 用户提供的名称与路径只替换一次。 */
export function operationMessage(key: keyof typeof messages, ...values: unknown[]) {
  return translate(key).replace(/\{(\d+)\}/g, (_, index: string) =>
    String(values[Number(index)] ?? ""),
  );
}
