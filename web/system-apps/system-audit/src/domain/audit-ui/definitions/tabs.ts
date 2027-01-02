import type { DesktopAuditKind } from "@mistyberry/desktop-sdk";

export type AuditRailTabId = DesktopAuditKind | "analytics";
export type AuditCenterTabId = AuditRailTabId | "settings";

export interface AuditCenterTab {
  readonly id: AuditRailTabId;
  readonly label: string;
  readonly description: string;
}

export interface AuditPermissionGrants {
  personRead: boolean;
  personExport: boolean;
  systemRead: boolean;
  systemExport: boolean;
  settingsRead: boolean;
  settingsEdit: boolean;
  settingsCleanup: boolean;
}

export const AUDIT_CENTER_TABS: readonly AuditCenterTab[] = [
  {
    id: "analytics",
    label: "统计图表",
    description: "按时间趋势、结果分类、来源服务与高频操作可视化分析审计态势",
  },
  { id: "person", label: "人员审计", description: "检索人员登录、授权与业务操作审计记录" },
  {
    id: "system",
    label: "系统操作审计",
    description: "检索服务间调用、后台任务与系统自动操作审计记录",
  },
];

export const AUDIT_SETTINGS_STAGE = {
  id: "settings",
  label: "审计配置",
  description: "管理审计保留期限、导出行数上限、自动清理与日分区调度计划",
} as const;

export function auditKindResource(kind: DesktopAuditKind): "audit.event" | "audit.system" {
  return kind === "person" ? "audit.event" : "audit.system";
}

export function auditKindTitle(kind: DesktopAuditKind): string {
  return kind === "person" ? "人员审计" : "系统操作审计";
}

export function emptyAuditPermissionGrants(): AuditPermissionGrants {
  return {
    personRead: false,
    personExport: false,
    systemRead: false,
    systemExport: false,
    settingsRead: false,
    settingsEdit: false,
    settingsCleanup: false,
  };
}

export function canAccessAuditSettings(grants: AuditPermissionGrants): boolean {
  return grants.settingsRead || grants.settingsEdit;
}

export function resolveVisibleAuditTabs(grants: AuditPermissionGrants): AuditCenterTab[] {
  return AUDIT_CENTER_TABS.filter((tab) => {
    if (tab.id === "person") return grants.personRead;
    if (tab.id === "system") return grants.systemRead;
    return grants.personRead || grants.systemRead;
  });
}

export function resolveActiveAuditTab(
  current: AuditCenterTabId | undefined,
  visible: readonly AuditCenterTab[],
  settingsAllowed: boolean,
  lastRailTab: AuditRailTabId = "analytics",
): AuditCenterTabId | undefined {
  if (current === "settings" && settingsAllowed) return "settings";
  const target = current === "settings" ? lastRailTab : current;
  if (visible.some((tab) => tab.id === target)) return target;
  return visible[0]?.id ?? (settingsAllowed ? "settings" : undefined);
}

export function validateRetentionDays(value: number): string | null {
  if (!Number.isFinite(value) || !Number.isInteger(value)) return "保留天数必须为整数";
  if (value < 1 || value > 3650) return "保留天数需在 1 到 3650 天之间";
  return null;
}
