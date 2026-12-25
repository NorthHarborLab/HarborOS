import { describe, expect, it } from "vitest";
import { getShellLabels } from "./i18n";
import {
  aggregateKernelStatus,
  formatUptime,
  resolveBackendTimeZoneId,
  validateSystemSettings,
  type KernelSystemStatusResponse,
  type SystemSettingsModel,
} from "./types";

const healthyRaw: KernelSystemStatusResponse = {
  coreDb: true,
  secretsDb: true,
  opsDb: true,
  aiDb: true,
  auditStore: true,
  hostAgent: true,
  packageSupervisor: true,
  cronScheduler: true,
  osDescription: "Ubuntu 26.04.1 LTS",
  kernelVersion: "0.1.0",
  uptimeSeconds: 90061,
  architecture: "X64",
};

const validSettings: SystemSettingsModel = {
  maxSessions: 10,
  sessionDurationHours: 168,
  sudoElevationTtlMinutes: 15,
  requireMfaForSudo: false,
  loginFailureLimit: 5,
  loginLockMinutes: 15,
  passwordMinLength: 8,
  auditRetentionDays: 180,
  packageIdleTimeoutSeconds: 300,
  defaultLocale: "zh-CN",
  defaultTimeZoneId: "Asia/Shanghai",
};

describe("settings helpers", () => {
  it("aggregates all 8 microkernel subsystems", () => {
    const ok = aggregateKernelStatus(healthyRaw, "zh-CN");
    expect(ok.ready).toBe(true);
    expect(ok.readyCount).toBe(8);
    expect(ok.total).toBe(8);
    expect(ok.degradedCount).toBe(0);

    const degraded = aggregateKernelStatus({ ...healthyRaw, hostAgent: false }, "en-US");
    expect(degraded.ready).toBe(false);
    expect(degraded.readyCount).toBe(7);
    expect(degraded.degradedCount).toBe(1);
    expect(degraded.subsystems.find((s) => s.id === "hostAgent")?.name).toBe(
      "Host Privilege Agent",
    );
  });

  it("resolves system time zone to a concrete IANA identifier", () => {
    expect(resolveBackendTimeZoneId("America/New_York")).toBe("America/New_York");
    const resolved = resolveBackendTimeZoneId("system");
    expect(resolved.length).toBeGreaterThan(0);
    expect(resolved).not.toBe("system");
  });

  it("validates system settings bounds matching kernel rules", () => {
    expect(validateSystemSettings(validSettings, "zh-CN")).toBe("");
    expect(validateSystemSettings({ ...validSettings, maxSessions: 0 }, "zh-CN")).toBeTruthy();
    expect(
      validateSystemSettings({ ...validSettings, sessionDurationHours: 9000 }, "en-US"),
    ).toBeTruthy();
    expect(
      validateSystemSettings({ ...validSettings, sudoElevationTtlMinutes: 121 }, "zh-CN"),
    ).toBeTruthy();
    expect(validateSystemSettings({ ...validSettings, passwordMinLength: 6 }, "en-US")).toBeTruthy();
    expect(
      validateSystemSettings({ ...validSettings, defaultTimeZoneId: "Invalid/Zone" }, "zh-CN"),
    ).toBeTruthy();
  });

  it("provides zh-CN and en-US labels and uptime formatting", () => {
    expect(getShellLabels("zh-CN").settings).toBe("设置");
    expect(getShellLabels("zh-CN").lock).toBe("锁屏");
    expect(getShellLabels("en-US").settings).toBe("Settings");
    expect(getShellLabels("en-US").lock).toBe("Lock");
    expect(formatUptime(90061, "zh-CN")).toBe("1 天 1 小时 1 分钟");
    expect(formatUptime(90061, "en-US")).toBe("1d 1h 1m");
  });
});
