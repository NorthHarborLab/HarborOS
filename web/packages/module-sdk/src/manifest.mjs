const semver =
  /^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$/;
const identifier = /^[a-z][a-z0-9-]{0,63}$/;
const iconIdentifier = /^(?:(?:lucide|mistyberry):)?[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*$/;
const permission = /^[a-z][a-z0-9.-]{1,99}\/[a-z][a-z0-9-]{1,99}$/;

export function isPackageIconAsset(value) {
  if (typeof value !== "string" || !value.trim() || value.length > 100) return false;
  if (iconIdentifier.test(value)) return false;
  if (value.startsWith("/") || value.startsWith("\\") || value.includes("\\")) return false;
  if (/[?#%:]/.test(value)) return false;
  for (let index = 0; index < value.length; index += 1) {
    const code = value.charCodeAt(index);
    if (code < 0x20 || code === 0x7f) return false;
  }
  if (value === "desktop-package.json") return false;
  const segments = value.split("/");
  if (segments.some((segment) => segment === "" || segment === "." || segment === ".."))
    return false;
  return /\.(?:svg|png|webp)$/i.test(value);
}

function fail(message) {
  throw new Error(message);
}

function permissions(value) {
  return (
    Array.isArray(value) &&
    value.length <= 100 &&
    value.every((item) => typeof item === "string" && permission.test(item))
  );
}

function size(value) {
  return (
    value &&
    typeof value === "object" &&
    Number.isInteger(value.width) &&
    value.width >= 240 &&
    value.width <= 7_680 &&
    Number.isInteger(value.height) &&
    value.height >= 180 &&
    value.height <= 4_320
  );
}

function strictVersion(value) {
  const match = semver.exec(value);
  if (!match) return false;
  return !(match[4] ?? "")
    .split(".")
    .some((part) => part.length > 1 && part.startsWith("0") && /^[0-9]+$/.test(part));
}

export function validateManifest(value) {
  if (!value || typeof value !== "object" || Array.isArray(value)) fail("应用包清单必须是对象");
  const requiredText = ["id", "packageName", "name", "description", "icon", "version", "entry"];
  for (const field of requiredText)
    if (typeof value[field] !== "string" || !value[field].trim()) fail(`应用包清单缺少 ${field}`);
  if (!identifier.test(value.id) || value.id.startsWith("builtin-")) fail("应用 id 格式无效");
  if (
    [
      "identity-security",
      "permission-catalog",
      "system-status",
      "session-management",
      "storage-buckets",
      "storage-files",
      "storage-providers",
      "trusted-devices",
    ].includes(value.id)
  )
    fail("该旧版内置应用包已下线合并");
  if (!strictVersion(value.version)) fail("应用版本必须是严格 SemVer");
  if (value.name.length > 100 || value.description.length > 500 || value.icon.length > 100)
    fail("应用名称、说明或图标超过长度限制");
  if (!iconIdentifier.test(value.icon) && !isPackageIconAsset(value.icon))
    fail("应用图标必须是受支持的图标标识或包内 .svg/.png/.webp 相对路径");
  if (value.packageName.length > 150) fail("packageName 超过长度限制");
  if (value.entry !== "index.html") fail("首期应用包入口必须是 index.html");
  if ("entryUrl" in value) fail("应用包不能包含由安装环境决定的 entryUrl");
  if (value.protocolVersion !== 1) fail("只支持桌面协议版本 1");
  if (value.permissionMode !== undefined && !["all", "any"].includes(value.permissionMode))
    fail("permissionMode 无效");
  if (value.permissionMode === "any") {
    const allowed =
      value.auditManagement === "person"
        ? ["audit.event/read", "audit.system/read", "audit.settings/read"]
        : value.notificationManagement === "channels"
          ? ["notification.channel/read"]
          : value.storageManagement === "object-storage"
            ? ["storage.bucket/read", "storage.provider/read"]
            : value.permissionManagement === true && value.foundationManagement === "permissions"
              ? ["identity.role/read", "identity.permission/read"]
              : [];
    if (
      !Array.isArray(value.permissions) ||
      !value.permissions.length ||
      value.permissions.some((permission) => !allowed.includes(permission))
    )
      fail("组合入口只能声明对应业务允许的入口权限");
  }
  if (!permissions(value.permissions)) fail("permissions 包含无效权限代码");
  if (!permissions(value.optionalPermissions === undefined ? [] : value.optionalPermissions))
    fail("optionalPermissions 包含无效权限代码");
  if (
    value.notificationScope !== undefined &&
    !["module", "inbox"].includes(value.notificationScope)
  )
    fail("notificationScope 无效");
  if (value.selfService !== undefined && typeof value.selfService !== "boolean")
    fail("selfService 无效");
  if (value.systemStatus !== undefined && typeof value.systemStatus !== "boolean")
    fail("systemStatus 无效");
  if (value.personalProfile !== undefined && !["read", "edit"].includes(value.personalProfile))
    fail("personalProfile 无效");
  if (
    value.menuId !== undefined &&
    (typeof value.menuId !== "string" || !value.menuId.trim() || value.menuId.length > 150)
  )
    fail("menuId 无效");
  if (value.userManagement !== undefined && typeof value.userManagement !== "boolean")
    fail("userManagement 无效");
  if (value.userManagement === true && !value.permissions.includes("identity.person/read"))
    fail("用户管理应用必须声明 identity.person/read 权限");
  if (value.permissionManagement !== undefined && typeof value.permissionManagement !== "boolean")
    fail("permissionManagement 无效");
  if (value.permissionManagement === true && !value.permissions.includes("identity.role/read"))
    fail("权限管理应用必须声明 identity.role/read 权限");
  if (
    value.scheduledTaskManagement !== undefined &&
    typeof value.scheduledTaskManagement !== "boolean"
  )
    fail("scheduledTaskManagement 无效");
  if (value.scheduledTaskManagement === true && !value.permissions.includes("task.schedule/read"))
    fail("任务管理应用必须声明 task.schedule/read 权限");
  if (value.secretManagement !== undefined && typeof value.secretManagement !== "boolean")
    fail("secretManagement 无效");
  if (value.secretManagement === true && !value.permissions.includes("secret.vault/read"))
    fail("密钥管理应用必须声明 secret.vault/read 权限");
  if (value.hostServices !== undefined && typeof value.hostServices !== "boolean")
    fail("hostServices 无效");
  if (value.hostServices === true && !value.permissions.includes("host.service/read"))
    fail("服务管理应用必须声明 host.service/read 权限");
  if (value.hostPackages !== undefined && typeof value.hostPackages !== "boolean")
    fail("hostPackages 无效");
  if (value.hostPackages === true && !value.permissions.includes("host.package/read"))
    fail("软件包管理应用必须声明 host.package/read 权限");
  if (value.hostFirewall !== undefined && typeof value.hostFirewall !== "boolean")
    fail("hostFirewall 无效");
  if (value.hostFirewall === true && !value.permissions.includes("host.firewall/read"))
    fail("防火墙管理应用必须声明 host.firewall/read 权限");
  if (value.hostLadder !== undefined && typeof value.hostLadder !== "boolean")
    fail("hostLadder 无效");
  if (value.hostLadder === true && !value.permissions.includes("host.ladder/read"))
    fail("Ladder 分流应用必须声明 host.ladder/read 权限");
  if (value.hostTerminal !== undefined && typeof value.hostTerminal !== "boolean")
    fail("hostTerminal 无效");
  if (value.hostTerminal === true && !value.permissions.includes("host.terminal/read"))
    fail("终端管理应用必须声明 host.terminal/read 权限");
  if (value.hostDocker !== undefined && typeof value.hostDocker !== "boolean")
    fail("hostDocker 无效");
  if (value.hostDocker === true && !value.permissions.includes("host.docker/read"))
    fail("容器管理应用必须声明 host.docker/read 权限");
  if (value.hostMonitor !== undefined && typeof value.hostMonitor !== "boolean")
    fail("hostMonitor 无效");
  if (value.hostMonitor === true && !value.permissions.includes("host.monitor/read"))
    fail("MistyBerry Resources 应用必须声明 host.monitor/read 权限");
  if (value.hostPorts !== undefined && typeof value.hostPorts !== "boolean") fail("hostPorts 无效");
  if (value.hostGateway !== undefined && typeof value.hostGateway !== "boolean")
    fail("hostGateway 无效");
  if (value.hostLogs !== undefined && typeof value.hostLogs !== "boolean") fail("hostLogs 无效");
  if (value.hostBackup !== undefined && typeof value.hostBackup !== "boolean")
    fail("hostBackup 无效");
  if (value.hostDisks !== undefined && typeof value.hostDisks !== "boolean") fail("hostDisks 无效");
  if (value.hostPorts === true && !value.permissions.includes("host.ports/read"))
    fail("端口与本地预览应用必须声明 host.ports/read 权限");
  if (value.hostGateway === true && !value.permissions.includes("host.gateway/read"))
    fail("代理网关应用必须声明 host.gateway/read 权限");
  if (value.hostLogs === true && !value.permissions.includes("host.logs/read"))
    fail("系统日志应用必须声明 host.logs/read 权限");
  if (value.hostBackup === true && !value.permissions.includes("host.backup/read"))
    fail("备份应用必须声明 host.backup/read 权限");
  if (value.hostDisks === true && !value.permissions.includes("host.disk/read"))
    fail("磁盘与阵列管理应用必须声明 host.disk/read 权限");
  if (value.devWorkbench !== undefined && typeof value.devWorkbench !== "boolean")
    fail("devWorkbench 无效");
  if (value.devWorkbench === true && !value.permissions.includes("dev.project/read"))
    fail("研发工作台应用必须声明 dev.project/read 权限");
  if (value.devEditor !== undefined && typeof value.devEditor !== "boolean") fail("devEditor 无效");
  if (
    value.devEditor === true &&
    !value.permissions.includes("dev.editor/read") &&
    !(
      value.id === "dev-workbench" &&
      value.devWorkbench === true &&
      value.optionalPermissions?.includes("dev.editor/read")
    )
  )
    fail("代码编辑器应用必须声明 dev.editor/read 权限");
  if (value.devDatabase !== undefined && typeof value.devDatabase !== "boolean")
    fail("devDatabase 无效");
  if (value.devDatabase === true && !value.permissions.includes("dev.database/read"))
    fail("数据库工作台应用必须声明 dev.database/read 权限");
  if (value.devApiClient !== undefined && typeof value.devApiClient !== "boolean")
    fail("devApiClient 无效");
  if (value.devApiClient === true && !value.permissions.includes("dev.api/read"))
    fail("接口调试台应用必须声明 dev.api/read 权限");
  // hostSftp may be combined with storageManagement: "local-files" or host-terminal (with optional host.sftp/read).
  if (value.hostSftp !== undefined && typeof value.hostSftp !== "boolean") fail("hostSftp 无效");
  if (
    value.hostSftp === true &&
    !value.permissions.includes("host.sftp/read") &&
    !(
      value.id === "host-terminal" &&
      value.hostTerminal === true &&
      value.optionalPermissions?.includes("host.sftp/read")
    )
  )
    fail("远程文件应用必须声明 host.sftp/read 权限");
  if (value.auditManagement !== undefined) {
    if (value.auditManagement !== "person") fail("auditManagement 无效");
    if (value.permissionMode !== "any" && !value.permissions.includes("audit.event/read"))
      fail("审计管理应用必须声明 audit.event/read 权限");
  }
  if (value.identityAdministration !== undefined) {
    if (value.identityAdministration !== "security") fail("identityAdministration 无效");
    const readPermission = "identity.security/read";
    const optionalCombinedSecurity =
      value.id === "mistyberry-info" &&
      value.systemStatus === true &&
      value.identityAdministration === "security" &&
      Array.isArray(value.optionalPermissions) &&
      value.optionalPermissions.includes(readPermission);
    if (!value.permissions.includes(readPermission) && !optionalCombinedSecurity)
      fail(`身份治理应用必须声明 ${readPermission} 权限`);
  }
  if (value.notificationManagement !== undefined) {
    if (value.notificationManagement !== "channels") fail("notificationManagement 无效");
    if (value.permissionMode !== "any" && !value.permissions.includes("notification.channel/read"))
      fail("通知管理应用必须声明 notification.channel/read 权限");
  }
  if (value.storageManagement !== undefined) {
    if (!["local-files", "object-storage"].includes(value.storageManagement))
      fail("storageManagement 无效");
    if (
      value.storageManagement === "local-files" &&
      !value.permissions.includes("storage.local-file/read")
    )
      fail("存储管理应用必须声明 storage.local-file/read 权限");
    if (
      value.storageManagement === "object-storage" &&
      value.permissionMode !== "any" &&
      !value.permissions.includes("storage.bucket/read")
    )
      fail("对象存储管理应用必须声明 storage.bucket/read 权限");
  }
  if (value.bucketStorage !== undefined) {
    if (!["app-dir", "full"].includes(value.bucketStorage)) fail("bucketStorage 无效");
    const hasFileRead =
      value.permissions.includes("storage.file/read") ||
      (Array.isArray(value.optionalPermissions) &&
        value.optionalPermissions.includes("storage.file/read"));
    if (!hasFileRead) fail("逻辑桶存储能力必须声明 storage.file/read 权限或可选权限");
  }
  if (value.foundationManagement !== undefined) {
    if (value.foundationManagement !== "permissions") fail("foundationManagement 无效");
    if (!value.permissions.includes("identity.permission/read"))
      fail("foundationManagement 缺少入口读取权限");
  }
  if (value.aiManagement !== undefined) {
    const resources = {
      settings: "ai.settings",
      playground: "ai.model",
      invocations: "ai.invocation",
      jobs: "ai.job",
    };
    if (typeof value.aiManagement !== "string" || !Object.hasOwn(resources, value.aiManagement))
      fail("aiManagement 无效");
    if (!value.permissions.includes(`${resources[value.aiManagement]}/read`))
      fail("aiManagement 缺少入口读取权限");
  }
  if (value.widgets !== undefined) {
    const ids = new Set();
    if (!Array.isArray(value.widgets) || value.widgets.length > 16) fail("小组件声明无效");
    for (const w of value.widgets) {
      if (
        !w ||
        typeof w.id !== "string" ||
        !identifier.test(w.id) ||
        ids.has(w.id) ||
        [w.name, w.icon].some((v) => typeof v !== "string" || !v.trim() || v.length > 80)
      )
        fail("小组件标识、名称或图标无效");
      ids.add(w.id);
      for (const key of ["contentOnly", "snapToGrid"]) {
        if (w[key] !== undefined && typeof w[key] !== "boolean") fail(`小组件 ${key} 必须是布尔值`);
      }
      for (const key of ["columns", "rows"]) {
        const [min, initial, max] = [w.minSize, w.defaultSize, w.maxSize].map((v) => v?.[key]);
        if (
          ![min, initial, max].every(Number.isSafeInteger) ||
          min < 1 ||
          max > 12 ||
          min > initial ||
          initial > max
        )
          fail("小组件尺寸无效");
      }
      if (
        w.popover !== undefined &&
        (!size(w.popover) || w.popover.width > 960 || w.popover.height > 960)
      )
        fail("小组件浮层尺寸无效");
    }
  }
  if (!size(value.defaultSize) || !size(value.minSize)) fail("窗口尺寸无效");
  if (
    value.minSize.width > value.defaultSize.width ||
    value.minSize.height > value.defaultSize.height
  )
    fail("最小窗口尺寸不能大于默认尺寸");
  if (value.notificationScope === "inbox" && !value.permissions.includes("notification.inbox/read"))
    fail("收件箱应用必须声明 notification.inbox/read 权限");
  return value;
}
