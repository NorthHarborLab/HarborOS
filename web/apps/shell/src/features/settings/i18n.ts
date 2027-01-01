import type { DesktopCompanionStatus, DesktopPresenceActivity } from "@desktop/contracts";
import { normalizeLocale, type SettingsTab, type SupportedLocale } from "./types";

export interface ShellLabels {
  aiLimits: string;
  aiLimitsDetail: string;
  frameError: string;
  moveToolbar: string;
  showToolbar: string;
  pinToolbar: string;
  unpinToolbar: string;
  frameProtocol: string;
  frameCredentials: string;
  frameIsolation: string;
  frameOrigin: string;
  frameUrl: string;
  assistant: string;
  companion: Record<DesktopCompanionStatus, string>;
  presence: Record<DesktopPresenceActivity, string>;
  overlay: string;
  pin: string;
  unpin: string;
  closeOverlay: string;
  overlayHint: string;
  profile: string;
  settings: string;
  lock: string;
  applications: string;
  newBrowserTab: string;
  closeStartMenu: string;
  searchPlaceholder: string;
  searchLabel: string;
  clearSearch: string;
  allApps: string;
  moreCategories: string;
  emptySearch: string;
  emptyApps: string;
  adminRole: string;
  userRole: string;
  defaultUser: string;
  desktopSettings: string;
  settingsTitle: string;
  closeSettings: string;
  save: string;
  reset: string;
  refresh: string;
  editPolicy: string;
  cancel: string;
  saved: string;
  tabs: Record<SettingsTab, string>;
}

const ZH: ShellLabels = {
  moveToolbar: "拖动菜单栏，双击复位，按住 Shift 拖动窗口",
  showToolbar: "显示菜单栏",
  pinToolbar: "固定菜单栏",
  unpinToolbar: "取消固定，自动隐藏",
  aiLimits: "设置限额",
  aiLimitsDetail: "设置每日预算、单次输出 Token 和最大并发数",
  frameError: "应用来源未通过安全校验",
  frameProtocol: "仅允许 HTTP/HTTPS 应用来源",
  frameCredentials: "应用地址不得包含凭据信息",
  frameIsolation: "应用必须运行在独立的跨源沙箱中",
  frameOrigin: "应用来源不在允许列表中",
  frameUrl: "应用地址格式无效",
  assistant: "助手状态",
  companion: {
    idle: "待命",
    listening: "聆听中",
    thinking: "思考中",
    working: "执行中",
    attention: "需关注",
    quiet: "静音",
  },
  presence: { active: "在线活跃", idle: "暂离空闲", locked: "已锁定" },
  overlay: "快捷浮层",
  pin: "固定到右侧栏",
  unpin: "取消固定右侧栏",
  closeOverlay: "关闭浮层",
  overlayHint: "使用 Alt+Space 随时呼出或隐藏快捷浮层，也可固定为右侧停靠栏。",
  profile: "个人中心",
  settings: "设置",
  lock: "锁屏",
  applications: "应用",
  newBrowserTab: "新建浏览器标签页",
  closeStartMenu: "关闭开始菜单",
  searchPlaceholder: "搜索应用或分类",
  searchLabel: "搜索应用",
  clearSearch: "清除搜索",
  allApps: "全部功能",
  moreCategories: "更多",
  emptySearch: "没有匹配的应用或分类",
  emptyApps: "暂无可使用的应用",
  adminRole: "平台管理员",
  userRole: "工作账号",
  defaultUser: "当前用户",
  desktopSettings: "桌面设置",
  settingsTitle: "设置",
  closeSettings: "关闭设置",
  save: "保存",
  reset: "重置",
  refresh: "刷新",
  editPolicy: "编辑策略",
  cancel: "取消",
  saved: "已保存",
  tabs: {
    personalization: "个性化",
    locale: "语言与时区",
    storage: "应用数据",
    status: "服务状态",
    security: "安全策略",
    about: "关于桌面",
  },
};

const EN: ShellLabels = {
  moveToolbar: "Drag toolbar, double-click to reset. Shift-drag to move window",
  showToolbar: "Show toolbar",
  pinToolbar: "Pin toolbar",
  unpinToolbar: "Unpin and auto-hide",
  aiLimits: "Set limits",
  aiLimitsDetail: "Daily budget, output tokens and concurrent calls",
  frameError: "App origin check failed",
  frameProtocol: "Only HTTP and HTTPS are allowed.",
  frameCredentials: "The app URL cannot contain credentials.",
  frameIsolation: "The app must run in a separate cross-origin sandbox.",
  frameOrigin: "This origin is not allowed for the app.",
  frameUrl: "Invalid app URL.",
  assistant: "Assistant status",
  companion: {
    idle: "Idle",
    listening: "Listening",
    thinking: "Thinking",
    working: "Working",
    attention: "Needs attention",
    quiet: "Quiet",
  },
  presence: { active: "Active", idle: "Idle", locked: "Locked" },
  overlay: "Quick panel",
  pin: "Pin to right sidebar",
  unpin: "Unpin from right sidebar",
  closeOverlay: "Close panel",
  overlayHint: "Press Alt+Space to show or hide the panel, or pin it to the right sidebar.",
  profile: "Personal Center",
  settings: "Settings",
  lock: "Lock",
  applications: "Applications",
  newBrowserTab: "New Browser Tab",
  closeStartMenu: "Close Start Menu",
  searchPlaceholder: "Search apps or categories",
  searchLabel: "Search apps",
  clearSearch: "Clear search",
  allApps: "All Apps",
  moreCategories: "More",
  emptySearch: "No matching apps or categories",
  emptyApps: "No available apps",
  adminRole: "Administrator",
  userRole: "User Account",
  defaultUser: "Current User",
  desktopSettings: "Desktop Settings",
  settingsTitle: "Settings",
  closeSettings: "Close settings",
  save: "Save",
  reset: "Reset",
  refresh: "Refresh",
  editPolicy: "Edit Policy",
  cancel: "Cancel",
  saved: "Saved",
  tabs: {
    personalization: "Personalization",
    locale: "Language & Time Zone",
    storage: "App Data",
    status: "Service Status",
    security: "Security Policy",
    about: "About Desktop",
  },
};

export function getShellLabels(locale?: string | null): ShellLabels {
  return normalizeLocale(locale) === "en-US" ? EN : ZH;
}

export function isEnglish(locale?: string | null): boolean {
  return normalizeLocale(locale) === "en-US";
}

export function currentLocale(value?: string | null): SupportedLocale {
  return normalizeLocale(value);
}
