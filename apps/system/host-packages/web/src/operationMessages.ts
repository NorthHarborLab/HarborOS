import { createTranslator } from "@mistyberry/desktop-sdk";

const messages = {
  dictionaryFailed: {
    "zh-CN": "Debian 中英文词典加载失败，已保留软件源原文。可刷新重试。",
    "en-US":
      "Could not load the Debian translation dictionary. Showing repository text. Refresh to retry.",
  },
  elevated: {
    "zh-CN": "已开启短时 Sudo 管理员提权",
    "en-US": "Temporary Sudo access granted",
  },
  dropped: {
    "zh-CN": "已退出 Sudo 提权状态",
    "en-US": "Sudo access ended",
  },
  copiedJobLogs: {
    "zh-CN": "已复制终端作业输出日志",
    "en-US": "Copied package job terminal logs",
  },
  backendUnavailable: {
    "zh-CN": "当前宿主机未检测到受支持的包管理器后端（{0}），仅展示只读状态。",
    "en-US": "Unsupported package manager backend ({0}) on this host; read-only mode active.",
  },
  limitedRepoSearch: {
    "zh-CN": "中文匹配较多，仅查询最相关的候选包。可输入更具体的关键词或完整包名。",
    "en-US":
      "Showing top matching candidate packages. Enter a more specific keyword or package name.",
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
    "zh-CN": "当前账号没有宿主机软件包查看权限 (host.package/read)",
    "en-US": "This account does not have permission to view host packages (host.package/read)",
  },
  installedLoadFailed: {
    "zh-CN": "加载已安装软件包列表失败",
    "en-US": "Failed to load installed packages",
  },
  upgradableLoadFailed: {
    "zh-CN": "读取可更新软件包列表失败",
    "en-US": "Failed to load upgradable packages",
  },
  repoSearchFailed: {
    "zh-CN": "搜索软件源仓库失败",
    "en-US": "Failed to search package repositories",
  },
  overviewFailed: {
    "zh-CN": "读取软件包管理器概览失败",
    "en-US": "Failed to load package manager overview",
  },
  elevateManualReason: {
    "zh-CN": "管理宿主机 Linux 软件包",
    "en-US": "Manage host Linux packages",
  },
  elevateSourceReason: {
    "zh-CN": "修改 APT 软件源配置",
    "en-US": "Modify APT repository sources",
  },
  elevateFailed: {
    "zh-CN": "Sudo 提权失败",
    "en-US": "Sudo elevation failed",
  },
  revokeFailed: {
    "zh-CN": "退出 Sudo 提权失败",
    "en-US": "Failed to revoke Sudo elevation",
  },
  detailFailed: {
    "zh-CN": "读取软件包 {0} 详情失败",
    "en-US": "Failed to load package details for {0}",
  },
  jobSucceeded: {
    "zh-CN": "{0}已完成{1}",
    "en-US": "{0} completed{1}",
  },
  jobFailed: {
    "zh-CN": "{0}执行失败{1}",
    "en-US": "{0} failed{1}",
  },
  exitCodeSuffix: {
    "zh-CN": " (退出码 {0})",
    "en-US": " (exit code {0})",
  },
  jobPollFailed: {
    "zh-CN": "轮询软件包作业流式输出中断",
    "en-US": "Interrupted while polling streaming package job logs",
  },
  startJobReason: {
    "zh-CN": "执行软件包事务：{0}{1}",
    "en-US": "Execute package transaction: {0}{1}",
  },
  startJobFailed: {
    "zh-CN": "启动「{0}」失败",
    "en-US": 'Failed to start "{0}"',
  },
  tabInstalled: {
    "zh-CN": "已安装",
    "en-US": "Installed",
  },
  tabUpgradable: {
    "zh-CN": "可更新",
    "en-US": "Updates",
  },
  tabUpgradableSecTitle: {
    "zh-CN": "可更新（含安全 {0}）",
    "en-US": "Updates ({0} security)",
  },
  secUpdatesNote: {
    "zh-CN": "含安全更新 {0} 项",
    "en-US": "{0} security updates",
  },
  tabRepository: {
    "zh-CN": "软件源搜索",
    "en-US": "Repository Search",
  },
  tabSources: {
    "zh-CN": "源管理",
    "en-US": "APT Sources",
  },
  agentConnected: {
    "zh-CN": "HostAgent 已连接",
    "en-US": "HostAgent connected",
  },
  agentReadonly: {
    "zh-CN": "开发降级只读",
    "en-US": "Read-only fallback",
  },
  addSourceBtn: {
    "zh-CN": "添加软件源",
    "en-US": "Add source",
  },
  submitSearchAria: {
    "zh-CN": "提交搜索",
    "en-US": "Submit search",
  },
  searchAria: {
    "zh-CN": "搜索 Linux 软件包",
    "en-US": "Search Linux packages",
  },
  clearSearchAria: {
    "zh-CN": "清空搜索",
    "en-US": "Clear search",
  },
  searchInstalledPlaceholder: {
    "zh-CN": "搜索已安装软件包名或简介…",
    "en-US": "Search installed packages…",
  },
  searchUpgradablePlaceholder: {
    "zh-CN": "筛选可更新软件包…",
    "en-US": "Filter upgradable packages…",
  },
  searchRepoCatalogPlaceholder: {
    "zh-CN": "搜索包名或中文功能，按回车…",
    "en-US": "Search package name or feature, press Enter…",
  },
  searchRepoPlaceholder: {
    "zh-CN": "搜索软件源，按回车…",
    "en-US": "Search repository, press Enter…",
  },
  rebootRequiredBadge: {
    "zh-CN": "待重启生效",
    "en-US": "Reboot required",
  },
  sudoElevatedBadge: {
    "zh-CN": "Sudo 已提权 ({0})",
    "en-US": "Sudo ({0})",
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
  aptUpdateBtn: {
    "zh-CN": "刷新软件源",
    "en-US": "apt update",
  },
  upgradeAllBtn: {
    "zh-CN": "一键升级全部 ({0})",
    "en-US": "Upgrade all ({0})",
  },
  refreshBtn: {
    "zh-CN": "刷新",
    "en-US": "Refresh",
  },
  installedGridAria: {
    "zh-CN": "已安装软件包列表",
    "en-US": "Installed packages table",
  },
  upgradableGridAria: {
    "zh-CN": "可更新软件包列表",
    "en-US": "Upgradable packages table",
  },
  repoGridAria: {
    "zh-CN": "软件源仓库检索结果",
    "en-US": "Repository search results",
  },
  coreProtectedTag: {
    "zh-CN": "核心保护",
    "en-US": "Protected",
  },
  detailAction: {
    "zh-CN": "详情",
    "en-US": "Details",
  },
  protectedAction: {
    "zh-CN": "受保护",
    "en-US": "Protected",
  },
  removeAction: {
    "zh-CN": "卸载",
    "en-US": "Remove",
  },
  securityUpdateTag: {
    "zh-CN": "安全更新",
    "en-US": "Security",
  },
  regularUpdateTag: {
    "zh-CN": "常规更新",
    "en-US": "Update",
  },
  upgradeAction: {
    "zh-CN": "升级",
    "en-US": "Upgrade",
  },
  installAction: {
    "zh-CN": "安装",
    "en-US": "Install",
  },
  installedTag: {
    "zh-CN": "已安装",
    "en-US": "Installed",
  },
  notInstalledTag: {
    "zh-CN": "未安装",
    "en-US": "Available",
  },
  repoGuideHeading: {
    "zh-CN": "检索宿主机软件源索引缓存",
    "en-US": "Search host APT repository cache",
  },
  repoGuideDesc: {
    "zh-CN": "输入包名（如 nginx）或功能关键词，按回车从宿主机软件源检索候选包。",
    "en-US":
      "Enter a package name (e.g. nginx) or keyword and press Enter to search APT repositories.",
  },
  repoGuideUpdateBtn: {
    "zh-CN": "刷新软件源索引 (apt update)",
    "en-US": "Refresh repository cache (apt update)",
  },
};
const translate = createTranslator(messages);

/** 切换语言后按当前桌面偏好取词, 用户提供的名称与路径只替换一次。 */
export function operationMessage(key: keyof typeof messages, ...values: unknown[]) {
  return translate(key).replace(/\{(\d+)\}/g, (_, index: string) =>
    String(values[Number(index)] ?? ""),
  );
}
