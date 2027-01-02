import type { DesktopAuditKind } from "@mistyberry/desktop-sdk";
import { t } from "../i18n";

export type AuditRailTabId = DesktopAuditKind | "analytics";
export type AuditCenterTabId = AuditRailTabId | "settings";

export interface AuditCenterTab {
  readonly id: AuditRailTabId;
  readonly label: string;
  readonly description: string;
  readonly icon: string;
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

export function getAuditCenterTabs(): readonly AuditCenterTab[] {
  return [
    {
      id: "analytics",
      label: t("tabs.analyticsLabel"),
      description: t("tabs.analyticsDesc"),
      icon: "lucide:bar-chart-3",
    },
    {
      id: "person",
      label: t("tabs.personLabel"),
      description: t("tabs.personDesc"),
      icon: "lucide:user-round-search",
    },
    {
      id: "system",
      label: t("tabs.systemLabel"),
      description: t("tabs.systemDesc"),
      icon: "lucide:server-cog",
    },
  ];
}

export const AUDIT_SETTINGS_STAGE = {
  id: "settings" as const,
  get label() {
    return t("tabs.settingsLabel");
  },
  get description() {
    return t("tabs.settingsDesc");
  },
};

export function auditKindResource(kind: DesktopAuditKind): "audit.event" | "audit.system" {
  return kind === "person" ? "audit.event" : "audit.system";
}

export function auditKindTitle(kind: DesktopAuditKind): string {
  return kind === "person" ? t("tabs.personLabel") : t("tabs.systemLabel");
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
  return getAuditCenterTabs().filter((tab) => {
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
  if (!Number.isFinite(value) || !Number.isInteger(value)) return t("val.daysInteger");
  if (value < 1 || value > 3650) return t("val.daysRange");
  return null;
}
