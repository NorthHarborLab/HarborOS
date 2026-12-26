import { normalizeLocale, type SettingsTab, type SupportedLocale } from "./types";

export interface ShellLabels {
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
    profile: "个人中心",
    personalization: "个性化",
    locale: "语言与时区",
    storage: "应用数据",
    status: "服务状态",
    security: "安全策略",
    about: "关于桌面",
  },
};

const EN: ShellLabels = {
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
    profile: "Personal Center",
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
