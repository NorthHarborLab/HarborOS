const managementPermissions = {
  foundationManagement: {
    permissions: "identity.permission/read",
  },
  aiManagement: {
    settings: "ai.settings/read",
    playground: "ai.model/read",
    invocations: "ai.invocation/read",
    jobs: "ai.job/read",
  },
} as const;
import type { AppManifest, AppNavigation, DesktopConfig } from "./types";
function record(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}
function stripNulls(value: unknown, preserveKeys: ReadonlySet<string> = new Set()): unknown {
  if (Array.isArray(value)) return value.map((item) => stripNulls(item));
  if (!record(value)) return value;
  const out: Record<string, unknown> = {};
  for (const [k, v] of Object.entries(value)) {
    if (v === null && !preserveKeys.has(k)) continue;
    out[k] = v === null ? null : stripNulls(v);
  }
  return out;
}
function strings(value: unknown): value is string[] {
  return Array.isArray(value) && value.every((v: unknown) => typeof v === "string");
}
function size(value: unknown): value is { width: number; height: number } {
  return (
    record(value) &&
    typeof value.width === "number" &&
    Number.isFinite(value.width) &&
    value.width >= 200 &&
    typeof value.height === "number" &&
    Number.isFinite(value.height) &&
    value.height >= 100
  );
}
function nonempty(value: unknown): value is string {
  return typeof value === "string" && value.trim().length > 0;
}
function navigation(value: unknown): value is AppNavigation {
  return (
    record(value) &&
    typeof value.visible === "boolean" &&
    (value.menuKey === undefined || nonempty(value.menuKey)) &&
    (value.name === undefined || nonempty(value.name)) &&
    (value.icon === undefined || typeof value.icon === "string") &&
    (value.iconBackground === undefined || /^#[0-9a-f]{6}$/i.test(String(value.iconBackground))) &&
    Number.isSafeInteger(value.sort) &&
    Array.isArray(value.categories) &&
    value.categories.length <= 2 &&
    value.categories.every(
      (category: unknown) =>
        record(category) &&
        nonempty(category.key) &&
        nonempty(category.name) &&
        (category.icon === undefined || typeof category.icon === "string") &&
        (category.iconBackground === undefined ||
          /^#[0-9a-f]{6}$/i.test(String(category.iconBackground))) &&
        Number.isSafeInteger(category.sort),
    ) &&
    new Set(value.categories.map((category: { key: string }) => category.key)).size ===
      value.categories.length
  );
}
function widgets(value: unknown): value is NonNullable<AppManifest["widgets"]> {
  const ids = new Set<string>();
  return (
    Array.isArray(value) &&
    value.length <= 16 &&
    value.every((w: unknown) => {
      if (
        !record(w) ||
        !nonempty(w.id) ||
        !/^[a-z][a-z0-9-]{0,63}$/.test(w.id) ||
        ids.has(w.id) ||
        (w.snapToGrid !== undefined && typeof w.snapToGrid !== "boolean") ||
        (w.contentOnly !== undefined && typeof w.contentOnly !== "boolean") ||
        !nonempty(w.name) ||
        w.name.length > 80 ||
        !nonempty(w.icon) ||
        w.icon.length > 80
      )
        return false;
      ids.add(w.id);
      const pop = w.popover;
      if (
        pop !== undefined &&
        (!size(pop) ||
          !Number.isInteger(pop.width) ||
          !Number.isInteger(pop.height) ||
          pop.width < 240 ||
          pop.height < 180 ||
          pop.width > 960 ||
          pop.height > 960)
      )
        return false;
      return ["columns", "rows"].every((key) => {
        const [min = NaN, initial = NaN, max = NaN] = [w.minSize, w.defaultSize, w.maxSize].map(
          (item) => (record(item) && typeof item[key] === "number" ? item[key] : NaN),
        );
        return (
          [min, initial, max].every(Number.isInteger) &&
          min >= 1 &&
          min <= initial &&
          initial <= max &&
          max <= 12
        );
      });
    })
  );
}
function fileHandlers(value: unknown): value is NonNullable<AppManifest["fileHandlers"]> {
  const ids = new Set<string>();
  return (
    Array.isArray(value) &&
    value.length <= 32 &&
    value.every((entry: unknown) => {
      if (
        !record(entry) ||
        !nonempty(entry.id) ||
        !/^[a-z][a-z0-9-]{0,63}$/.test(entry.id) ||
        ids.has(entry.id) ||
        !nonempty(entry.name) ||
        entry.name.length > 80 ||
        (entry.icon !== undefined && entry.icon !== null && typeof entry.icon !== "string") ||
        (entry.supportsDirectories !== undefined &&
          typeof entry.supportsDirectories !== "boolean") ||
        (entry.extensions !== undefined && entry.extensions !== null && !strings(entry.extensions))
      )
        return false;
      ids.add(entry.id);
      return true;
    })
  );
}
function intents(value: unknown): value is NonNullable<AppManifest["intents"]> {
  const ids = new Set<string>();
  return (
    Array.isArray(value) &&
    value.length <= 32 &&
    value.every((entry: unknown) => {
      if (
        !record(entry) ||
        !nonempty(entry.id) ||
        !/^[a-z][a-z0-9-]{0,63}$/.test(entry.id) ||
        ids.has(entry.id) ||
        !nonempty(entry.name) ||
        entry.name.length > 80 ||
        (entry.description !== undefined &&
          entry.description !== null &&
          typeof entry.description !== "string")
      )
        return false;
      ids.add(entry.id);
      return true;
    })
  );
}
function commands(value: unknown): value is NonNullable<AppManifest["commands"]> {
  const ids = new Set<string>();
  return (
    Array.isArray(value) &&
    value.length <= 64 &&
    value.every((entry: unknown) => {
      if (
        !record(entry) ||
        !nonempty(entry.id) ||
        !/^[a-z][a-z0-9-]{0,63}$/.test(entry.id) ||
        ids.has(entry.id) ||
        !nonempty(entry.title) ||
        entry.title.length > 100 ||
        (entry.keywords !== undefined && entry.keywords !== null && !strings(entry.keywords))
      )
        return false;
      ids.add(entry.id);
      return true;
    })
  );
}
export function parseConfig(value: unknown, base: string): DesktopConfig {
  if (!record(value)) throw new Error("桌面运行配置无效");
  if (
    typeof value.osName === "string" &&
    typeof value.packageOrigin === "string" &&
    typeof value.devPreviewOrigin === "string"
  ) {
    const origins = [value.packageOrigin, value.devPreviewOrigin].map(
      (origin) => new URL(origin).origin,
    );
    return {
      environment:
        typeof value.environment === "string" && value.environment
          ? value.environment
          : "mistyberry-os",
      catalogUrl: new URL(
        typeof value.catalogUrl === "string" && value.catalogUrl
          ? value.catalogUrl
          : "/api/desktop/catalog",
        base,
      ).href,
      allowedAppOrigins: [...new Set(origins)],
    };
  }
  if (
    typeof value.environment !== "string" ||
    !value.environment ||
    typeof value.catalogUrl !== "string" ||
    !strings(value.allowedAppOrigins)
  )
    throw new Error("桌面运行配置无效");
  const url = new URL(value.catalogUrl, base);
  if (url.origin !== new URL(base).origin) throw new Error("应用目录必须来自桌面本站");
  return {
    environment: value.environment,
    catalogUrl: url.href,
    allowedAppOrigins: value.allowedAppOrigins.map((origin) => new URL(origin).origin),
  };
}
export function parseCatalog(
  value: unknown,
  config: DesktopConfig,
  shellOrigin: string,
): AppManifest[] {
  const list = record(value)
    ? Array.isArray(value.apps)
      ? value.apps
      : Array.isArray(value.items)
        ? value.items
        : null
    : null;
  if (!list) throw new Error("应用目录无效");
  const ids = new Set<string>();
  const preservedNullKeys = new Set(["navigation"]);
  return list.map((rawEntry: unknown) => {
    const entry = stripNulls(rawEntry, preservedNullKeys);
    if (
      !record(entry) ||
      (entry.widgets !== undefined && !widgets(entry.widgets)) ||
      (entry.fileHandlers !== undefined && !fileHandlers(entry.fileHandlers)) ||
      (entry.intents !== undefined && !intents(entry.intents)) ||
      (entry.commands !== undefined && !commands(entry.commands)) ||
      (entry.mbpkgBackend !== undefined &&
        entry.mbpkgBackend !== null &&
        typeof entry.mbpkgBackend !== "boolean") ||
      typeof entry.id !== "string" ||
      !/^[a-z][a-z0-9-]{0,63}$/.test(entry.id) ||
      ids.has(entry.id) ||
      typeof entry.name !== "string" ||
      (entry.packageName !== undefined &&
        (typeof entry.packageName !== "string" || !entry.packageName.trim())) ||
      (entry.menuId !== undefined && (typeof entry.menuId !== "string" || !entry.menuId.trim())) ||
      (entry.navigation !== undefined && !navigation(entry.navigation)) ||
      typeof entry.version !== "string" ||
      typeof entry.entryUrl !== "string" ||
      typeof entry.description !== "string" ||
      typeof entry.icon !== "string" ||
      entry.protocolVersion !== 1 ||
      !strings(entry.permissions) ||
      (entry.permissionMode !== undefined &&
        entry.permissionMode !== "all" &&
        entry.permissionMode !== "any") ||
      (entry.optionalPermissions !== undefined && !strings(entry.optionalPermissions)) ||
      (entry.selfService !== undefined && typeof entry.selfService !== "boolean") ||
      (entry.systemStatus !== undefined && typeof entry.systemStatus !== "boolean") ||
      (entry.hostServices !== undefined && typeof entry.hostServices !== "boolean") ||
      (entry.hostPackages !== undefined && typeof entry.hostPackages !== "boolean") ||
      (entry.hostFirewall !== undefined && typeof entry.hostFirewall !== "boolean") ||
      (entry.hostLadder !== undefined && typeof entry.hostLadder !== "boolean") ||
      (entry.hostTerminal !== undefined && typeof entry.hostTerminal !== "boolean") ||
      (entry.hostDocker !== undefined && typeof entry.hostDocker !== "boolean") ||
      (entry.hostMonitor !== undefined && typeof entry.hostMonitor !== "boolean") ||
      (entry.hostPorts !== undefined && typeof entry.hostPorts !== "boolean") ||
      (entry.hostGateway !== undefined && typeof entry.hostGateway !== "boolean") ||
      (entry.hostLogs !== undefined && typeof entry.hostLogs !== "boolean") ||
      (entry.hostBackup !== undefined && typeof entry.hostBackup !== "boolean") ||
      (entry.hostDisks !== undefined && typeof entry.hostDisks !== "boolean") ||
      (entry.devWorkbench !== undefined && typeof entry.devWorkbench !== "boolean") ||
      (entry.devEditor !== undefined && typeof entry.devEditor !== "boolean") ||
      (entry.devDatabase !== undefined && typeof entry.devDatabase !== "boolean") ||
      (entry.devApiClient !== undefined && typeof entry.devApiClient !== "boolean") ||
      (entry.hostSftp !== undefined && typeof entry.hostSftp !== "boolean") ||
      (entry.personalProfile !== undefined &&
        entry.personalProfile !== "read" &&
        entry.personalProfile !== "edit") ||
      (entry.notificationScope !== undefined &&
        entry.notificationScope !== "module" &&
        entry.notificationScope !== "inbox") ||
      (entry.secretManagement !== undefined && typeof entry.secretManagement !== "boolean") ||
      (entry.scheduledTaskManagement !== undefined &&
        typeof entry.scheduledTaskManagement !== "boolean") ||
      (entry.auditManagement !== undefined && entry.auditManagement !== "person") ||
      (entry.identityAdministration !== undefined && entry.identityAdministration !== "security") ||
      (entry.notificationManagement !== undefined && entry.notificationManagement !== "channels") ||
      (entry.storageManagement !== undefined &&
        entry.storageManagement !== "local-files" &&
        entry.storageManagement !== "object-storage") ||
      (entry.bucketStorage !== undefined &&
        entry.bucketStorage !== "app-dir" &&
        entry.bucketStorage !== "full") ||
      (entry.permissionManagement !== undefined &&
        typeof entry.permissionManagement !== "boolean") ||
      (entry.userManagement !== undefined && typeof entry.userManagement !== "boolean") ||
      !size(entry.defaultSize) ||
      !size(entry.minSize)
    )
      throw new Error("应用清单不完整或桌面协议不兼容");
    if (
      entry.notificationScope === "inbox" &&
      !entry.permissions.includes("notification.inbox/read")
    )
      throw new Error("收件箱应用必须声明通知读取权限");
    if (entry.userManagement === true && !entry.permissions.includes("identity.person/read"))
      throw new Error("用户管理应用必须声明人员读取权限");
    if (entry.permissionManagement === true && !entry.permissions.includes("identity.role/read"))
      throw new Error("权限管理应用必须声明角色读取权限");
    if (entry.scheduledTaskManagement === true && !entry.permissions.includes("task.schedule/read"))
      throw new Error("任务管理应用必须声明任务读取权限");
    if (entry.secretManagement === true && !entry.permissions.includes("secret.vault/read"))
      throw new Error("密钥管理应用必须声明密钥读取权限");
    if (entry.hostServices === true && !entry.permissions.includes("host.service/read"))
      throw new Error("服务管理应用必须声明服务读取权限");
    if (entry.hostPackages === true && !entry.permissions.includes("host.package/read"))
      throw new Error("软件包管理应用必须声明软件包读取权限");
    if (entry.hostFirewall === true && !entry.permissions.includes("host.firewall/read"))
      throw new Error("防火墙管理应用必须声明防火墙读取权限");
    if (entry.hostLadder === true && !entry.permissions.includes("host.ladder/read"))
      throw new Error("Ladder 分流应用必须声明Ladder 读取权限");
    if (entry.hostTerminal === true && !entry.permissions.includes("host.terminal/read"))
      throw new Error("终端管理应用必须声明终端读取权限");
    if (entry.hostDocker === true && !entry.permissions.includes("host.docker/read"))
      throw new Error("容器管理应用必须声明容器读取权限");
    if (entry.hostMonitor === true && !entry.permissions.includes("host.monitor/read"))
      throw new Error("MistyBerry Resources 应用必须声明监控读取权限");
    if (entry.hostPorts === true && !entry.permissions.includes("host.ports/read"))
      throw new Error("端口与本地预览应用必须声明端口读取权限");
    if (entry.hostGateway === true && !entry.permissions.includes("host.gateway/read"))
      throw new Error("代理网关应用必须声明对应读取权限");
    if (entry.hostLogs === true && !entry.permissions.includes("host.logs/read"))
      throw new Error("系统日志应用必须声明对应读取权限");
    if (entry.hostBackup === true && !entry.permissions.includes("host.backup/read"))
      throw new Error("备份应用必须声明对应读取权限");
    if (entry.hostDisks === true && !entry.permissions.includes("host.disk/read"))
      throw new Error("磁盘与阵列应用必须声明对应读取权限");
    if (entry.devWorkbench === true && !entry.permissions.includes("dev.project/read"))
      throw new Error("研发工作台应用必须声明项目读取权限");
    if (
      entry.devEditor === true &&
      !entry.permissions.includes("dev.editor/read") &&
      !(
        entry.id === "dev-workbench" &&
        entry.devWorkbench === true &&
        entry.optionalPermissions?.includes("dev.editor/read")
      )
    )
      throw new Error("代码编辑器应用必须声明编辑器读取权限");
    if (entry.devDatabase === true && !entry.permissions.includes("dev.database/read"))
      throw new Error("数据库工作台应用必须声明数据库读取权限");
    if (entry.devApiClient === true && !entry.permissions.includes("dev.api/read"))
      throw new Error("接口调试台应用必须声明接口调试读取权限");
    if (
      entry.hostSftp === true &&
      !entry.permissions.includes("host.sftp/read") &&
      !(
        entry.id === "host-terminal" &&
        entry.hostTerminal === true &&
        entry.optionalPermissions?.includes("host.sftp/read")
      )
    )
      throw new Error("远程文件应用必须声明远程文件读取权限");
    if (
      entry.auditManagement !== undefined &&
      entry.permissionMode !== "any" &&
      !entry.permissions.includes("audit.event/read")
    )
      throw new Error("审计管理应用必须声明对应资源读取权限");
    if (entry.identityAdministration !== undefined) {
      const readPermission = "identity.security/read";
      const optionalCombinedSecurity =
        entry.id === "mistyberry-info" &&
        entry.systemStatus === true &&
        entry.identityAdministration === "security" &&
        entry.optionalPermissions?.includes(readPermission);
      if (!entry.permissions.includes(readPermission) && !optionalCombinedSecurity)
        throw new Error("身份治理应用必须声明对应资源读取权限");
    }
    if (
      entry.notificationManagement !== undefined &&
      entry.permissionMode !== "any" &&
      !entry.permissions.includes("notification.channel/read")
    )
      throw new Error("通知管理应用必须声明对应资源读取权限");
    if (
      entry.storageManagement === "local-files" &&
      !entry.permissions.includes("storage.local-file/read")
    )
      throw new Error("存储管理应用必须声明对应资源读取权限");
    if (
      entry.storageManagement === "object-storage" &&
      entry.permissionMode !== "any" &&
      !entry.permissions.includes("storage.bucket/read")
    )
      throw new Error("对象存储管理应用必须声明对应资源读取权限");
    if (
      entry.bucketStorage !== undefined &&
      !entry.permissions.includes("storage.file/read") &&
      !entry.optionalPermissions?.includes("storage.file/read")
    )
      throw new Error("逻辑桶存储能力必须声明 storage.file/read 权限或可选权限");
    for (const capability of Object.keys(
      managementPermissions,
    ) as (keyof typeof managementPermissions)[]) {
      const kind = entry[capability];
      if (kind === undefined) continue;
      const permissions: Readonly<Record<string, string>> = managementPermissions[capability];
      if (
        typeof kind !== "string" ||
        !Object.hasOwn(permissions, kind) ||
        !entry.permissions.includes(permissions[kind]!)
      )
        throw new Error(`${capability} 能力类型无效或缺少入口读取权限`);
    }
    if (entry.permissionMode === "any") {
      const allowed =
        entry.auditManagement === "person"
          ? ["audit.event/read", "audit.system/read", "audit.settings/read"]
          : entry.notificationManagement === "channels"
            ? ["notification.channel/read"]
            : entry.storageManagement === "object-storage"
              ? ["storage.bucket/read", "storage.provider/read"]
              : entry.permissionManagement === true && entry.foundationManagement === "permissions"
                ? ["identity.role/read", "identity.permission/read"]
                : [];
      if (
        !entry.permissions.length ||
        entry.permissions.some((permission) => !allowed.includes(permission))
      )
        throw new Error("组合入口只能声明对应业务允许的入口权限");
    }
    const url = new URL(entry.entryUrl);
    if (
      !["http:", "https:"].includes(url.protocol) ||
      url.username ||
      url.password ||
      url.origin === shellOrigin ||
      !config.allowedAppOrigins.includes(url.origin)
    )
      throw new Error("应用来源未获允许");
    let iconUrl: string | undefined;
    if (entry.iconUrl !== undefined) {
      if (typeof entry.iconUrl !== "string" || !entry.iconUrl.trim())
        throw new Error("应用图标来源未获允许");
      const parsedIconUrl = new URL(entry.iconUrl);
      const expectedPrefix = `/packages/${encodeURIComponent(entry.id)}/`;
      if (
        !["http:", "https:"].includes(parsedIconUrl.protocol) ||
        parsedIconUrl.username ||
        parsedIconUrl.password ||
        parsedIconUrl.origin === shellOrigin ||
        !config.allowedAppOrigins.includes(parsedIconUrl.origin) ||
        !parsedIconUrl.pathname.startsWith(expectedPrefix) ||
        !/\.(?:svg|png|webp)$/i.test(parsedIconUrl.pathname)
      )
        throw new Error("应用图标来源未获允许");
      iconUrl = parsedIconUrl.href;
    }
    const nav = entry.navigation as AppNavigation | undefined;
    const navIcon = nav?.icon;
    const keepIconUrl =
      iconUrl !== undefined &&
      (!navIcon || navIcon === entry.icon || navIcon === `mistyberry:${entry.id}`);
    ids.add(entry.id);
    return {
      id: entry.id,
      ...(entry.packageName === undefined ? {} : { packageName: entry.packageName }),
      ...(entry.menuId === undefined ? {} : { menuId: entry.menuId }),
      ...(entry.navigation === undefined ? {} : { navigation: entry.navigation as AppNavigation }),
      name: nav?.name ?? entry.name,
      description: entry.description,
      version: entry.version,
      entryUrl: url.href,
      icon: navIcon ?? entry.icon,
      packageIcon: entry.icon,
      ...(keepIconUrl ? { iconUrl } : {}),
      iconBackground: nav?.iconBackground,
      protocolVersion: 1,
      permissions: entry.permissions,
      permissionMode: entry.permissionMode as AppManifest["permissionMode"],
      optionalPermissions: entry.optionalPermissions as string[] | undefined,
      notificationScope: entry.notificationScope as "module" | "inbox" | undefined,
      selfService: entry.selfService as boolean | undefined,
      systemStatus: entry.systemStatus as boolean | undefined,
      hostServices: entry.hostServices as boolean | undefined,
      hostPackages: entry.hostPackages as boolean | undefined,
      hostFirewall: entry.hostFirewall as boolean | undefined,
      hostLadder: entry.hostLadder as boolean | undefined,
      hostTerminal: entry.hostTerminal as boolean | undefined,
      hostDocker: entry.hostDocker as boolean | undefined,
      widgets: entry.widgets,
      ...(entry.fileHandlers === undefined
        ? {}
        : { fileHandlers: entry.fileHandlers as AppManifest["fileHandlers"] }),
      ...(entry.intents === undefined
        ? {}
        : { intents: entry.intents as AppManifest["intents"] }),
      ...(entry.commands === undefined
        ? {}
        : { commands: entry.commands as AppManifest["commands"] }),
      ...(typeof entry.mbpkgBackend === "boolean" ? { mbpkgBackend: entry.mbpkgBackend } : {}),
      hostMonitor: entry.hostMonitor as boolean | undefined,
      hostPorts: entry.hostPorts as boolean | undefined,
      hostGateway: entry.hostGateway as boolean | undefined,
      hostLogs: entry.hostLogs as boolean | undefined,
      hostBackup: entry.hostBackup as boolean | undefined,
      hostDisks: entry.hostDisks as boolean | undefined,
      devWorkbench: entry.devWorkbench as boolean | undefined,
      devEditor: entry.devEditor as boolean | undefined,
      devDatabase: entry.devDatabase as boolean | undefined,
      devApiClient: entry.devApiClient as boolean | undefined,
      hostSftp: entry.hostSftp as boolean | undefined,
      personalProfile: entry.personalProfile as "read" | "edit" | undefined,
      userManagement: entry.userManagement as boolean | undefined,
      permissionManagement: entry.permissionManagement as boolean | undefined,
      secretManagement: entry.secretManagement as boolean | undefined,
      scheduledTaskManagement: entry.scheduledTaskManagement as boolean | undefined,
      auditManagement: entry.auditManagement as AppManifest["auditManagement"],
      identityAdministration: entry.identityAdministration as AppManifest["identityAdministration"],
      notificationManagement: entry.notificationManagement as AppManifest["notificationManagement"],
      foundationManagement: entry.foundationManagement as AppManifest["foundationManagement"],
      aiManagement: entry.aiManagement as AppManifest["aiManagement"],
      storageManagement: entry.storageManagement as AppManifest["storageManagement"],
      ...(entry.bucketStorage === undefined
        ? {}
        : { bucketStorage: entry.bucketStorage as AppManifest["bucketStorage"] }),
      defaultSize: entry.defaultSize,
      minSize: entry.minSize,
    };
  });
}
export function canOpenApp(app: AppManifest, permissions: readonly string[]): boolean {
  return app.permissionMode === "any"
    ? app.permissions.some((permission) => permissions.includes(permission))
    : app.permissions.every((permission) => permissions.includes(permission));
}
