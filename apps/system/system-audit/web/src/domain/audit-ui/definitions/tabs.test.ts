import { setDesktopLocale } from "@mistyberry/desktop-sdk";
import { afterEach, describe, expect, it } from "vitest";
import { emptyAuditFilters, toAuditFilters } from "./filters";
import { auditSettingsPatch, settingsDraft, validateAuditSettings } from "./settings";
import {
  AUDIT_SETTINGS_STAGE,
  auditKindResource,
  auditKindTitle,
  canAccessAuditSettings,
  emptyAuditPermissionGrants,
  resolveActiveAuditTab,
  resolveVisibleAuditTabs,
  validateRetentionDays,
} from "./tabs";

afterEach(() => {
  setDesktopLocale("zh-CN");
});

describe("system audit navigation and settings", () => {
  it("puts analytics first and keeps settings outside the rail with semantic lucide icons", () => {
    const grants = emptyAuditPermissionGrants();
    const actions = { ...grants, personExport: true, systemExport: true, settingsCleanup: true };
    expect(resolveVisibleAuditTabs(actions)).toEqual([]);
    expect(canAccessAuditSettings(actions)).toBe(false);
    expect(resolveVisibleAuditTabs({ ...grants, personRead: true }).map((tab) => tab.id)).toEqual([
      "analytics",
      "person",
    ]);
    expect(
      resolveVisibleAuditTabs({ ...grants, systemRead: true, settingsRead: true }).map(
        (tab) => tab.id,
      ),
    ).toEqual(["analytics", "system"]);
    const visible = resolveVisibleAuditTabs({
      ...grants,
      personRead: true,
      systemRead: true,
      settingsEdit: true,
      settingsRead: true,
    });
    expect(visible.map((tab) => tab.label)).toEqual(["统计图表", "人员审计", "系统操作审计"]);
    expect(visible.map((tab) => tab.icon)).toEqual([
      "lucide:bar-chart-3",
      "lucide:user-round-search",
      "lucide:server-cog",
    ]);
    expect(resolveActiveAuditTab(undefined, visible, true)).toBe("analytics");
  });

  it("switches rail tab and settings labels reactively between zh-CN and en-US", () => {
    setDesktopLocale("en-US");
    const visible = resolveVisibleAuditTabs({
      ...emptyAuditPermissionGrants(),
      personRead: true,
      systemRead: true,
    });
    expect(visible.map((tab) => tab.label)).toEqual(["Analytics", "User Audit", "System Audit"]);
    expect(AUDIT_SETTINGS_STAGE.label).toBe("Audit Settings");
    expect(auditKindTitle("person")).toBe("User Audit");
    expect(auditKindTitle("system")).toBe("System Audit");
  });

  it.each(["settingsRead", "settingsEdit"] as const)(
    "shows settings alone with %s",
    (permission) => {
      const grants = { ...emptyAuditPermissionGrants(), [permission]: true };
      const visible = resolveVisibleAuditTabs(grants);
      expect(visible).toEqual([]);
      const allowed = canAccessAuditSettings(grants);
      expect(resolveActiveAuditTab(undefined, visible, allowed)).toBe("settings");
      expect(resolveActiveAuditTab("system", visible, allowed)).toBe("settings");
    },
  );

  it("restores a visible rail tab after settings access is revoked", () => {
    const visible = resolveVisibleAuditTabs({ ...emptyAuditPermissionGrants(), systemRead: true });
    expect(resolveActiveAuditTab("settings", visible, true, "system")).toBe("settings");
    expect(resolveActiveAuditTab("settings", visible, false, "system")).toBe("system");
    expect(resolveActiveAuditTab("settings", visible, false, "person")).toBe("analytics");
    expect(resolveActiveAuditTab("person", visible, true)).toBe("analytics");
    expect(resolveActiveAuditTab("system", visible, true)).toBe("system");
    expect(resolveActiveAuditTab("settings", [], false)).toBeUndefined();
  });

  it("validates only editable numbers and active schedules", () => {
    const draft = settingsDraft({});
    const retention = ["retentionDays"];
    for (const value of [0, 3651, 1.5, Number.NaN]) {
      expect(
        validateAuditSettings({ ...draft, deliveryHistoryRetentionDays: value }, retention),
      ).toContain("投递历史");
    }
    for (const value of [0, 10001, 1.5, Number.NaN]) {
      expect(
        validateAuditSettings({ ...draft, exportMaxRows: value }, ["exportMaxRows"]),
      ).toContain("导出最大行数");
    }
    expect(validateAuditSettings({ ...draft, exportMaxRows: 0 }, retention)).toBeNull();
    expect(
      validateAuditSettings({ ...draft, retentionDays: 0, exportMaxRows: 1 }, ["exportMaxRows"]),
    ).toBeNull();
    expect(validateAuditSettings(draft, [...retention, "exportMaxRows"])).toBeNull();
    expect(
      validateAuditSettings(
        { ...draft, cleanupScheduleKind: "interval", cleanupIntervalSeconds: 59 },
        retention,
      ),
    ).toContain("清理间隔");
    expect(
      validateAuditSettings(
        { ...draft, partitionScheduleKind: "interval", partitionIntervalSeconds: 60.5 },
        retention,
      ),
    ).toContain("分区间隔");
    expect(
      validateAuditSettings(
        { ...draft, partitionScheduleKind: "interval", partitionIntervalSeconds: 60 },
        retention,
      ),
    ).toBeNull();
  });

  it("omits unauthorized settings and inactive schedule fields from writes", () => {
    const draft = settingsDraft({ exportMaxRows: 300, cleanupScheduleKind: "interval" });
    expect(auditSettingsPatch(draft, [])).toBeNull();
    expect(auditSettingsPatch(draft, ["exportMaxRows"])).toEqual({ exportMaxRows: 300 });
    const patch = auditSettingsPatch(draft, ["retentionDays"]);
    expect(patch).not.toHaveProperty("exportMaxRows");
    expect(patch).not.toHaveProperty("cleanupCronExpression");
    expect(patch).not.toHaveProperty("partitionIntervalSeconds");
    expect(auditSettingsPatch(draft, ["retentionDays", "exportMaxRows"])).toMatchObject({
      retentionDays: 90,
      exportMaxRows: 300,
      cleanupIntervalSeconds: 86400,
    });
  });

  it("maps audit kind resources and titles accurately", () => {
    expect(auditKindResource("person")).toBe("audit.event");
    expect(auditKindResource("system")).toBe("audit.system");
    expect(auditKindTitle("person")).toBe("人员审计");
    expect(auditKindTitle("system")).toBe("系统操作审计");
  });

  it("validates retention days boundaries from 1 to 3650 integers", () => {
    expect(validateRetentionDays(1)).toBeNull();
    expect(validateRetentionDays(90)).toBeNull();
    expect(validateRetentionDays(3650)).toBeNull();
    expect(validateRetentionDays(0)).toContain("1 到 3650");
    expect(validateRetentionDays(3651)).toContain("1 到 3650");
    expect(validateRetentionDays(30.5)).toContain("整数");
    expect(validateRetentionDays(Number.NaN)).toContain("整数");
  });

  it("converts Shanghai local filter timestamps and rejects inverted time ranges", () => {
    const filters = toAuditFilters({
      ...emptyAuditFilters(),
      from: "2026-10-06T08:00",
      to: "2026-10-06T09:00",
      operation: " identity.person.view ",
    });
    expect(filters).toEqual({
      from: "2026-10-06T00:00:00.000Z",
      to: "2026-10-06T01:00:00.000Z",
      operation: "identity.person.view",
    });
    expect(() =>
      toAuditFilters({
        ...emptyAuditFilters(),
        from: "2026-10-06T10:00",
        to: "2026-10-06T09:00",
      }),
    ).toThrow("结束时间必须晚于开始时间");
  });
});
