import {
  formatUtcToDatetimeLocal,
  formatUtcToDesktopDateTime,
} from "@mistyberry/desktop-sdk/ui/dateTime";
import type {
  ConfiguredTaskExecutorKind,
  ScheduledTaskRecord,
  ScheduledTaskState,
} from "@mistyberry/desktop-sdk";

const stateLabels: Record<ScheduledTaskState, string> = {
  queued: "排队中",
  running: "执行中",
  retrying: "等待重试",
  succeeded: "成功",
  failed: "失败",
  cancelled: "已取消",
};

const appLabels: Record<string, string> = {
  "host-backup": "MistyBerry Backup",
  "host-gateway": "MistyBerry Gateway",
  "host-logs": "系统日志",
  "host-ladder": "Ladder 分流",
  "local-files": "MistyBerry File",
  "object-storage": "对象存储",
  "system-audit": "系统审计",
  "system-parameters": "系统参数",
  "permission-catalog": "角色权限",
  "permission-management": "角色权限",
  "dev-workbench": "AI 研发工作台",
  "builtin-memos": "桌面备忘录",
};

const executorKindLabels: Record<ConfiguredTaskExecutorKind, string> = {
  "http-webhook": "HTTP / Webhook",
  "host-command": "宿主机受控命令",
  "notification-message": "消息通知",
};

export function stateLabel(state?: ScheduledTaskState | null): string {
  return state ? stateLabels[state] : "尚未执行";
}

export function executorKindLabel(kind: ConfiguredTaskExecutorKind): string {
  return executorKindLabels[kind];
}

export function ownerAppLabel(row: ScheduledTaskRecord): string {
  if (row.ownerAppId && appLabels[row.ownerAppId]) return appLabels[row.ownerAppId]!;
  if (row.ownerAppId) return row.ownerAppId;
  if (row.ownerService) return row.ownerService;
  return "手动任务";
}

export function sourceLabel(row: ScheduledTaskRecord): string {
  if (row.ownerAppId === "builtin-memos") return "备忘提醒";
  return row.managementMode === "app" ? "应用托管" : "手动任务";
}

export function time(value?: string | null): string {
  return formatUtcToDesktopDateTime(value);
}

export function toDatetimeLocalInput(value?: string | null, timeZone?: string | null): string {
  return formatUtcToDatetimeLocal(value, timeZone ?? undefined);
}

export function schedule(row: ScheduledTaskRecord): string {
  if (row.scheduleKind === "once") return `单次 · ${time(row.runAt)}`;
  if (row.scheduleKind === "cron") return row.cronExpression ?? "—";
  if (row.intervalSeconds === undefined) return "—";
  const seconds = row.intervalSeconds;
  return seconds % 86400 === 0
    ? `每 ${seconds / 86400} 天`
    : seconds % 3600 === 0
      ? `每 ${seconds / 3600} 小时`
      : seconds % 60 === 0
        ? `每 ${seconds / 60} 分钟`
        : `每 ${seconds} 秒`;
}
