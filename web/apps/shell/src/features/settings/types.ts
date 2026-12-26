import { DEFAULT_DESKTOP_TIME_ZONE, isValidDesktopTimeZone } from "@desktop/ui/dateTime";
import type { StorageStatus } from "@desktop/contracts";

export type SettingsTab =
  | "profile"
  | "personalization"
  | "locale"
  | "storage"
  | "status"
  | "security"
  | "about";

export type SupportedLocale = "zh-CN" | "en-US";

export interface StorageRow {
  id: string;
  name: string;
  status: StorageStatus;
}

export interface KernelSystemStatusResponse {
  coreDb: boolean;
  secretsDb: boolean;
  opsDb: boolean;
  aiDb: boolean;
  auditStore: boolean;
  hostAgent: boolean;
  packageSupervisor: boolean;
  cronScheduler: boolean;
  osDescription: string;
  kernelVersion: string;
  uptimeSeconds: number;
  architecture: string;
}

export interface SubsystemItem {
  id:
    | "coreDb"
    | "secretsDb"
    | "opsDb"
    | "aiDb"
    | "auditStore"
    | "hostAgent"
    | "packageSupervisor"
    | "cronScheduler";
  name: string;
  summary: string;
  recoveryHint: string;
  ready: boolean;
}

export interface AggregatedKernelStatus {
  ready: boolean;
  readyCount: number;
  total: number;
  degradedCount: number;
  subsystems: SubsystemItem[];
  osDescription: string;
  kernelVersion: string;
  uptimeSeconds: number;
  architecture: string;
}

export interface SystemSettingsModel {
  maxSessions: number;
  sessionDurationHours: number;
  sudoElevationTtlMinutes: number;
  requireMfaForSudo: boolean;
  loginFailureLimit: number;
  loginLockMinutes: number;
  passwordMinLength: number;
  auditRetentionDays: number;
  packageIdleTimeoutSeconds: number;
  defaultLocale: SupportedLocale;
  defaultTimeZoneId: string;
}

const SUBSYSTEM_DEFINITIONS: ReadonlyArray<{
  id: SubsystemItem["id"];
  zhName: string;
  enName: string;
  zhSummary: string;
  enSummary: string;
  zhHint: string;
  enHint: string;
}> = [
  {
    id: "coreDb",
    zhName: "核心数据库 (Core DB)",
    enName: "Core Database",
    zhSummary: "账号、会话、软件授权与桌面设置 SQLite 存储",
    enSummary: "Accounts, sessions, app grants and desktop SQLite store",
    zhHint: "请检查 os_core.db 文件权限与磁盘空间",
    enHint: "Check os_core.db file permissions and disk space",
  },
  {
    id: "secretsDb",
    zhName: "密钥库 (Secrets DB)",
    enName: "Secrets Vault DB",
    zhSummary: "应用凭据与系统主密钥加密保管库",
    enSummary: "Encrypted vault for app credentials and API secrets",
    zhHint: "请检查 os_secrets.db 完整性与主密钥文件",
    enHint: "Verify os_secrets.db integrity and master key file",
  },
  {
    id: "opsDb",
    zhName: "运维库 (Ops DB)",
    enName: "Operations DB",
    zhSummary: "定时任务、通知渠道与运维状态存储",
    enSummary: "Scheduled jobs, notification channels and ops state",
    zhHint: "请检查 os_ops.db 状态与写锁",
    enHint: "Inspect os_ops.db status and write locks",
  },
  {
    id: "aiDb",
    zhName: "模型库 (AI DB)",
    enName: "AI Registry DB",
    zhSummary: "AI 供应商配置、模型路由与调用账本",
    enSummary: "AI providers, model routing and invocation ledger",
    zhHint: "请检查 os_ai.db 状态与可用空间",
    enHint: "Check os_ai.db health and free disk space",
  },
  {
    id: "auditStore",
    zhName: "滚动审计存储 (Audit Store)",
    enName: "Rolling Audit Store",
    zhSummary: "按月归档的系统与操作审计日志引擎",
    enSummary: "Monthly rolling audit log database engine",
    zhHint: "请检查审计目录读写权限与磁盘容量",
    enHint: "Verify audit directory permissions and disk quota",
  },
  {
    id: "hostAgent",
    zhName: "宿主特权代理 (HostAgent)",
    enName: "Host Privilege Agent",
    zhSummary: "Unix Socket 特权守护与 Linux 资源/PTY 桥接",
    enSummary: "Unix socket privileged daemon for Linux resources and PTY",
    zhHint: "请确认 harbor-host-agent 进程正在运行且套接字可达",
    enHint: "Ensure harbor-host-agent is running and socket is reachable",
  },
  {
    id: "packageSupervisor",
    zhName: "软件包监管器 (Supervisor)",
    enName: "Package Supervisor",
    zhSummary: "全栈 .hpkg 后端实例按需唤醒与守护监管",
    enSummary: "Lifecycle supervisor for full-stack .hpkg backends",
    zhHint: "请检查微内核监管服务状态与日志",
    enHint: "Inspect kernel supervisor service status and logs",
  },
  {
    id: "cronScheduler",
    zhName: "定时调度器 (Cron Scheduler)",
    enName: "Cron Scheduler",
    zhSummary: "系统级与 SDK 周期任务后台调度引擎",
    enSummary: "Background scheduler for system and SDK cron jobs",
    zhHint: "请重启微内核以恢复后台调度循环",
    enHint: "Restart kernel to restore background cron loop",
  },
];

export function aggregateKernelStatus(
  raw: KernelSystemStatusResponse,
  locale: SupportedLocale = "zh-CN",
): AggregatedKernelStatus {
  const en = locale === "en-US";
  const subsystems: SubsystemItem[] = SUBSYSTEM_DEFINITIONS.map((def) => ({
    id: def.id,
    name: en ? def.enName : def.zhName,
    summary: en ? def.enSummary : def.zhSummary,
    recoveryHint: en ? def.enHint : def.zhHint,
    ready: Boolean(raw[def.id]),
  }));
  const readyCount = subsystems.filter((item) => item.ready).length;
  return {
    ready: readyCount === subsystems.length,
    readyCount,
    total: subsystems.length,
    degradedCount: subsystems.length - readyCount,
    subsystems,
    osDescription: raw.osDescription || "",
    kernelVersion: raw.kernelVersion || "",
    uptimeSeconds: Number.isFinite(raw.uptimeSeconds) ? raw.uptimeSeconds : 0,
    architecture: raw.architecture || "",
  };
}

export function normalizeLocale(value?: string | null): SupportedLocale {
  return value === "en-US" ? "en-US" : "zh-CN";
}

export function resolveBackendTimeZoneId(timeZone?: string | null): string {
  const trimmed = timeZone?.trim() ?? "";
  if (trimmed && trimmed !== "system" && isValidDesktopTimeZone(trimmed)) {
    return trimmed;
  }
  try {
    const systemZone = Intl.DateTimeFormat().resolvedOptions().timeZone;
    if (systemZone && isValidDesktopTimeZone(systemZone)) {
      return systemZone;
    }
  } catch {
    // Fallback below when runtime cannot query host timezone.
  }
  return DEFAULT_DESKTOP_TIME_ZONE;
}

export function validateSystemSettings(model: SystemSettingsModel, locale: SupportedLocale): string {
  const en = locale === "en-US";
  if (!Number.isInteger(model.maxSessions) || model.maxSessions < 1) {
    return en ? "Max sessions must be an integer >= 1." : "最大并发会话数必须为不小于 1 的整数。";
  }
  if (
    !Number.isInteger(model.sessionDurationHours) ||
    model.sessionDurationHours < 1 ||
    model.sessionDurationHours > 8760
  ) {
    return en
      ? "Session duration must be between 1 and 8760 hours."
      : "会话有效期必须为 1 至 8760 小时。";
  }
  if (
    !Number.isInteger(model.sudoElevationTtlMinutes) ||
    model.sudoElevationTtlMinutes < 1 ||
    model.sudoElevationTtlMinutes > 120
  ) {
    return en
      ? "Sudo TTL must be between 1 and 120 minutes."
      : "Sudo 提权时长必须为 1 至 120 分钟。";
  }
  if (
    !Number.isInteger(model.loginFailureLimit) ||
    model.loginFailureLimit < 1 ||
    model.loginFailureLimit > 100
  ) {
    return en
      ? "Login failure limit must be between 1 and 100."
      : "登录失败锁定阈值必须为 1 至 100。";
  }
  if (
    !Number.isInteger(model.loginLockMinutes) ||
    model.loginLockMinutes < 1 ||
    model.loginLockMinutes > 1440
  ) {
    return en
      ? "Login lock duration must be between 1 and 1440 minutes."
      : "登录锁定时长必须为 1 至 1440 分钟。";
  }
  if (
    !Number.isInteger(model.passwordMinLength) ||
    model.passwordMinLength < 8 ||
    model.passwordMinLength > 128
  ) {
    return en
      ? "Minimum password length must be between 8 and 128."
      : "密码最小长度必须为 8 至 128。";
  }
  if (
    !Number.isInteger(model.auditRetentionDays) ||
    model.auditRetentionDays < 1 ||
    model.auditRetentionDays > 3650
  ) {
    return en
      ? "Audit retention must be between 1 and 3650 days."
      : "审计日志保留天数必须为 1 至 3650 天。";
  }
  if (
    !Number.isInteger(model.packageIdleTimeoutSeconds) ||
    model.packageIdleTimeoutSeconds < 10 ||
    model.packageIdleTimeoutSeconds > 86400
  ) {
    return en
      ? "Backend idle timeout must be between 10 and 86400 seconds."
      : "软件包后端空闲回收时长必须为 10 至 86400 秒。";
  }
  if (model.defaultLocale !== "zh-CN" && model.defaultLocale !== "en-US") {
    return en ? "Unsupported default locale." : "不支持的系统默认语言。";
  }
  if (!model.defaultTimeZoneId.trim() || !isValidDesktopTimeZone(model.defaultTimeZoneId)) {
    return en ? "Please select a valid default time zone." : "请选择有效的系统默认时区。";
  }
  return "";
}

export function formatUptime(seconds: number, locale: SupportedLocale): string {
  const total = Math.max(0, Math.floor(seconds));
  const days = Math.floor(total / 86400);
  const hours = Math.floor((total % 86400) / 3600);
  const minutes = Math.floor((total % 3600) / 60);
  if (locale === "en-US") {
    if (days > 0) return `${days}d ${hours}h ${minutes}m`;
    if (hours > 0) return `${hours}h ${minutes}m`;
    return `${minutes}m`;
  }
  if (days > 0) return `${days} 天 ${hours} 小时 ${minutes} 分钟`;
  if (hours > 0) return `${hours} 小时 ${minutes} 分钟`;
  return `${minutes} 分钟`;
}
