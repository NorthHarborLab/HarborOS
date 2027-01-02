import { canOpenApp, parseCatalog, type AppManifest, type DesktopConfig } from "@desktop/core";
import { withPackageIcon } from "../packages/packageIcons";

const definitions = [
  {
    id: "builtin-calculator",
    name: "计算器",
    icon: "mistyberry:builtin-calculator",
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
    icon: "mistyberry:builtin-calendar",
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
    icon: "mistyberry:builtin-memos",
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
    icon: "mistyberry:builtin-package-manager",
    description: "安装、升级、审批能力与管理 .mbpkg 软件包与包源",
    width: 1160,
    height: 720,
    minWidth: 760,
    minHeight: 500,
    permissions: ["desktop.package/read"],
  },
  {
    id: "builtin-lock",
    name: "锁屏",
    icon: "mistyberry:builtin-lock",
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
  packageName: `@mistyberry/desktop/${item.id.slice(8)}`,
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

/** 内核已按启用状态和账号授权筛选目录。开发预览可能同名, 必须保留原始 kind 进行核验。 */
export function parseDesktopApps(
  payload: unknown,
  config: DesktopConfig,
  shellOrigin: string,
  permissions: readonly string[],
): AppManifest[] {
  const catalog = parseCatalog(payload, config, shellOrigin);
  const index = catalog.findIndex((app) => app.id === "mistyberry-store");
  const store = catalog[index];
  if (!store || !payload || typeof payload !== "object") return withBuiltins(catalog);

  // 与 parseCatalog 一致, apps 优先于 items。内核配置中的首个来源是正式软件包源。
  const row: unknown =
    "apps" in payload && Array.isArray(payload.apps)
      ? payload.apps[index]
      : "items" in payload && Array.isArray(payload.items)
        ? payload.items[index]
        : undefined;
  const trusted =
    row &&
    typeof row === "object" &&
    "kind" in row &&
    row.kind === "system" &&
    (!("enabled" in row) || row.enabled === true) &&
    new URL(config.catalogUrl, shellOrigin).origin === shellOrigin &&
    store.mbpkgBackend !== true &&
    store.navigation?.visible === false &&
    /^\d+\.\d+\.\d+(?:-[\w.-]+)?(?:\+[\w.-]+)?$/.test(store.version) &&
    store.entryUrl ===
      `${config.allowedAppOrigins[0]}/packages/mistyberry-store/${store.version}/index.html` &&
    permissions.includes("desktop.package/read") &&
    canOpenApp(store, permissions);
  return withBuiltins(catalog, trusted ? store.version : undefined);
}

/** Only this trusted registry can define built-ins; catalog entries cannot replace them. */
export function withBuiltins(catalog: AppManifest[], storeVersion?: string): AppManifest[] {
  const builtins = builtinApps.map((app) =>
    app.id === "builtin-package-manager" && storeVersion ? { ...app, version: storeVersion } : app,
  );
  return [...builtins, ...catalog.filter((app) => !isBuiltin(app.id)).map(withPackageIcon)];
}
