import type { AppManifest } from "@desktop/core";
import { withPackageIcon } from "../packages/packageIcons";

const definitions = [
  {
    id: "builtin-calculator",
    name: "计算器",
    icon: "harbor:builtin-calculator",
    description: "日常四则运算与百分比",
    width: 400,
    height: 560,
    minWidth: 320,
    minHeight: 420,
    permissions: [],
  },
  {
    id: "builtin-calendar",
    name: "日历",
    icon: "harbor:builtin-calendar",
    description: "查看日期、月份与今天",
    width: 660,
    height: 560,
    minWidth: 480,
    minHeight: 420,
    permissions: [],
  },
  {
    id: "builtin-memos",
    name: "备忘列表",
    icon: "harbor:builtin-memos",
    description: "保存在此浏览器的个人备忘",
    width: 720,
    height: 560,
    minWidth: 520,
    minHeight: 420,
    permissions: [],
  },
  {
    id: "builtin-package-manager",
    name: "软件中心",
    icon: "harbor:builtin-package-manager",
    description: "安装、升级、审批能力与管理 .hpkg 软件包与包源",
    width: 1160,
    height: 720,
    minWidth: 760,
    minHeight: 500,
    permissions: ["desktop.package/read"],
  },
  {
    id: "builtin-lock",
    name: "锁屏",
    icon: "harbor:builtin-lock",
    description: "锁定桌面并退出当前登录会话",
    width: 400,
    height: 480,
    minWidth: 320,
    minHeight: 420,
    permissions: [],
  },
] as const;
export type BuiltinId = (typeof definitions)[number]["id"];
export const builtinApps: AppManifest[] = definitions.map((item) => ({
  id: item.id,
  name: item.name,
  icon: item.icon,
  description: item.description,
  packageName: `@harbor/desktop/${item.id.slice(8)}`,
  version: "1.0.0",
  entryUrl: "about:blank",
  protocolVersion: 1,
  permissions: [...item.permissions],
  defaultSize: { width: item.width, height: item.height },
  minSize: { width: item.minWidth, height: item.minHeight },
}));

export function isBuiltin(id: string): id is BuiltinId {
  return definitions.some((item) => item.id === id);
}

/** Only this trusted registry can define built-ins; catalog entries cannot replace them. */
export function withBuiltins(catalog: AppManifest[]): AppManifest[] {
  return [...builtinApps, ...catalog.filter((app) => !isBuiltin(app.id)).map(withPackageIcon)];
}
