import type { DesktopHostServiceItem, DesktopSudoStatus } from "@mistyberry/desktop-sdk";
import { describe, expect, it, vi } from "vitest";
import { hostServiceColumns } from "./host-services/columns";
import {
  AUTO_REFRESH_OPTIONS,
  moreControlActions,
  clampCpuBarRatio,
  classifyCpuLoadTone,
  classifyLogPriority,
  classifyServiceRuntimeTone,
  classifyUnitFileTone,
  computeInactiveCount,
  computeSudoRemainingSeconds,
  executeWithSudoAutoElevation,
  formatBytes,
  formatCountdownMmSs,
  formatCpuPercent,
  formatCpuTimeMs,
  formatServiceRuntimeLabel,
  formatUnitFileLabel,
  isCriticalSystemService,
  isSudoElevationRequiredError,
  isUserCancelledError,
  mapColumnToServiceSortField,
  requiresServiceActionConfirm,
  resolveServiceMemoryBytes,
  resolveServiceSortQuery,
  resolveTotalActiveMemoryBytes,
  sortServiceItems,
} from "./host-services/helpers";

function createSudoStatus(overrides: Partial<DesktopSudoStatus> = {}): DesktopSudoStatus {
  return {
    allowSudo: true,
    isSuperAdmin: true,
    elevated: true,
    elevatedUntil: new Date(Date.now() + 900_000).toISOString(),
    remainingSeconds: 900,
    requireMfa: false,
    hostAgentConnected: true,
    ...overrides,
  };
}

function createServiceItem(
  overrides: Partial<DesktopHostServiceItem> = {},
): DesktopHostServiceItem {
  return {
    unitName: "nginx.service",
    displayName: "nginx",
    description: "A high performance web server",
    loadState: "loaded",
    activeState: "active",
    subState: "running",
    unitFileState: "enabled",
    mainPid: 2048,
    memoryCurrentBytes: 34_603_008,
    cpuUsageNanoseconds: 1_250_000_000,
    cpuUsagePercent: 4.5,
    activeSince: "2026-12-19T00:00:00Z",
    favorite: false,
    canControl: true,
    ...overrides,
  };
}

describe("host-services runtime & unit-file state helpers", () => {
  it("classifies systemd runtime states and renders readable Chinese labels", () => {
    expect(classifyServiceRuntimeTone("active", "running")).toBe("success");
    expect(formatServiceRuntimeLabel("active", "running")).toBe("运行中 (running)");
    expect(formatServiceRuntimeLabel("active", "exited")).toBe("活跃 (已退出)");

    expect(classifyServiceRuntimeTone("failed", "failed")).toBe("danger");
    expect(formatServiceRuntimeLabel("failed", "failed")).toBe("失败 (failed)");

    expect(classifyServiceRuntimeTone("activating", "start-pre")).toBe("warning");
    expect(classifyServiceRuntimeTone("reloading", "reload")).toBe("warning");

    expect(classifyServiceRuntimeTone("inactive", "dead")).toBe("neutral");
    expect(formatServiceRuntimeLabel("inactive", "dead")).toBe("未运行 (dead)");
  });

  it("classifies unitFileState autostart pills and computes inactive summary count", () => {
    expect(classifyUnitFileTone("enabled")).toBe("success");
    expect(formatUnitFileLabel("enabled")).toBe("已启用 (enabled)");
    expect(classifyUnitFileTone("disabled")).toBe("neutral");
    expect(formatUnitFileLabel("disabled")).toBe("已禁用 (disabled)");
    expect(classifyUnitFileTone("static")).toBe("info");
    expect(classifyUnitFileTone("masked")).toBe("danger");

    expect(
      computeInactiveCount({ total: 120, running: 48, failed: 2, enabled: 55, favorites: 4 }),
    ).toBe(70);
  });

  it("computes contextual extra actions and confirmation guard for critical services", () => {
    const activeEnabled = createServiceItem({ activeState: "active", unitFileState: "enabled" });
    expect(moreControlActions(activeEnabled)).toEqual(["stop", "reload", "disable"]);

    const stoppedDisabled = createServiceItem({
      activeState: "inactive",
      unitFileState: "disabled",
    });
    expect(moreControlActions(stoppedDisabled)).toEqual(["start", "enable"]);

    expect(requiresServiceActionConfirm("stop")).toBe(true);
    expect(requiresServiceActionConfirm("restart")).toBe(true);
    expect(requiresServiceActionConfirm("disable")).toBe(true);
    expect(requiresServiceActionConfirm("start")).toBe(false);
    expect(requiresServiceActionConfirm("reload")).toBe(false);
    expect(requiresServiceActionConfirm("enable")).toBe(false);

    expect(isCriticalSystemService("ssh.service")).toBe(true);
    expect(isCriticalSystemService("sshd.service")).toBe(true);
    expect(isCriticalSystemService("mistyberry-host-agent.service")).toBe(true);
    expect(isCriticalSystemService("redis-server.service")).toBe(false);
  });
});

describe("host-services PID, CPU load bar, MiB/GiB memory & auto-refresh helpers", () => {
  it("exposes sortable columns for favorite, unitName, activeState, unitFileState, cpuUsagePercent and memoryCurrentBytes", () => {
    const cols = hostServiceColumns();
    const fields = cols.map((c) => ({ field: c.field, sortable: Boolean(c.sortable) }));
    expect(fields).toEqual([
      { field: "favorite", sortable: true },
      { field: "unitName", sortable: true },
      { field: "activeState", sortable: true },
      { field: "unitFileState", sortable: true },
      { field: "mainPid", sortable: false },
      { field: "cpuUsagePercent", sortable: true },
      { field: "memoryCurrentBytes", sortable: true },
      { field: "actions", sortable: false },
    ]);
    expect(AUTO_REFRESH_OPTIONS.map((o) => o.value)).toEqual([0, 3, 5]);
  });

  it("formats memory bytes in binary KiB/MiB/GiB, CPU percentages, load tones, and Sudo countdown", () => {
    expect(formatBytes(null)).toBe("—");
    expect(formatBytes(0)).toBe("0 B");
    expect(formatBytes(512)).toBe("512 B");
    expect(formatBytes(1024 * 12)).toBe("12.0 KiB");
    expect(formatBytes(1024 * 1024 * 32.5)).toBe("32.5 MiB");
    expect(formatBytes(1024 * 1024 * 1024 * 1.5)).toBe("1.50 GiB");

    expect(formatCpuPercent(null)).toBe("—");
    expect(formatCpuPercent(undefined)).toBe("—");
    expect(formatCpuPercent(-1)).toBe("—");
    expect(formatCpuPercent(0)).toBe("0.0%");
    expect(formatCpuPercent(7.45)).toBe("7.5%");
    expect(formatCpuPercent(132.4)).toBe("132%");

    expect(clampCpuBarRatio(null)).toBe(0);
    expect(clampCpuBarRatio(0)).toBe(0);
    expect(clampCpuBarRatio(0.4)).toBe(0.03);
    expect(clampCpuBarRatio(45)).toBe(0.45);
    expect(clampCpuBarRatio(180)).toBe(1);

    expect(classifyCpuLoadTone(null)).toBe("neutral");
    expect(classifyCpuLoadTone(0)).toBe("neutral");
    expect(classifyCpuLoadTone(12.5)).toBe("info");
    expect(classifyCpuLoadTone(55)).toBe("warning");
    expect(classifyCpuLoadTone(88)).toBe("danger");

    expect(formatCpuTimeMs(null)).toBe("—");
    expect(formatCpuTimeMs(420)).toBe("420 ms");
    expect(formatCpuTimeMs(12_340)).toBe("12.34 s");
    expect(formatCpuTimeMs(125_000)).toBe("2m 5.0s");

    const now = Date.parse("2026-12-19T06:00:00Z");
    const status = createSudoStatus({
      elevated: true,
      elevatedUntil: "2026-12-19T06:14:05Z",
      remainingSeconds: 845,
    });
    expect(computeSudoRemainingSeconds(status, now)).toBe(845);
    expect(formatCountdownMmSs(845)).toBe("14:05");
    expect(formatCountdownMmSs(0)).toBe("00:00");
  });

  it("resolves active service memory summary using memoryCurrentBytes", () => {
    const itemA = createServiceItem({ memoryCurrentBytes: 100_000_000 });
    const itemB = createServiceItem({ memoryCurrentBytes: 50_000_000 });
    expect(resolveServiceMemoryBytes(itemA)).toBe(100_000_000);
    expect(resolveServiceMemoryBytes(itemB)).toBe(50_000_000);

    expect(
      resolveTotalActiveMemoryBytes(
        {
          total: 10,
          running: 2,
          failed: 0,
          enabled: 5,
          favorites: 1,
          totalMemoryBytes: 512_000_000,
        },
        [itemA, itemB],
      ),
    ).toBe(512_000_000);

    expect(
      resolveTotalActiveMemoryBytes(
        { total: 10, running: 2, failed: 0, enabled: 5, favorites: 1 },
        [itemA, itemB],
      ),
    ).toBe(150_000_000);
  });

  it("sorts startup status in both directions and keeps a stable order for matching states", () => {
    const items = [
      createServiceItem({ unitName: "b.service", unitFileState: "enabled" }),
      createServiceItem({ unitName: "a.service", unitFileState: "enabled" }),
      createServiceItem({ unitName: "c.service", unitFileState: "static" }),
      createServiceItem({ unitName: "d.service", unitFileState: "enabled-runtime" }),
    ];
    for (const order of ["desc", "asc"] as const) {
      const query = resolveServiceSortQuery({ sort: { field: "unitFileState", order } });
      expect(query).toEqual({ sortBy: "unitFileState", sortOrder: order });
      expect(sortServiceItems(items, query.sortBy, query.sortOrder).map((s) => s.unitName)).toEqual(
        order === "desc"
          ? ["a.service", "b.service", "d.service", "c.service"]
          : ["c.service", "a.service", "b.service", "d.service"],
      );
    }
  });

  it("maps VxeGrid column sort events to backend sortBy/sortOrder and supports bidirectional local sorting", () => {
    expect(mapColumnToServiceSortField("memoryCurrentBytes")).toBe("memory");
    expect(mapColumnToServiceSortField("cpuUsagePercent")).toBe("cpu");
    expect(mapColumnToServiceSortField("unitName")).toBe("unitName");
    expect(mapColumnToServiceSortField("activeState")).toBe("activeState");
    expect(mapColumnToServiceSortField("favorite")).toBe("favorite");
    expect(mapColumnToServiceSortField("mainPid")).toBeUndefined();

    expect(resolveServiceSortQuery({})).toEqual({ sortBy: "favorite", sortOrder: "desc" });
    expect(
      resolveServiceSortQuery({ sort: { field: "memoryCurrentBytes", order: "desc" } }),
    ).toEqual({ sortBy: "memory", sortOrder: "desc" });
    expect(
      resolveServiceSortQuery({ sorts: [{ field: "cpuUsagePercent", order: "asc" }] }),
    ).toEqual({ sortBy: "cpu", sortOrder: "asc" });
    expect(resolveServiceSortQuery({ sort: { field: "cpuUsagePercent", order: null } })).toEqual({
      sortBy: "favorite",
      sortOrder: "desc",
    });

    const services = [
      createServiceItem({
        unitName: "b-low.service",
        cpuUsagePercent: 1.2,
        memoryCurrentBytes: 20_000_000,
      }),
      createServiceItem({
        unitName: "a-high.service",
        cpuUsagePercent: 64.8,
        memoryCurrentBytes: 512_000_000,
      }),
      createServiceItem({
        unitName: "c-dead.service",
        cpuUsagePercent: null,
        memoryCurrentBytes: null,
      }),
    ];

    expect(sortServiceItems(services, "cpu", "desc").map((s) => s.unitName)).toEqual([
      "a-high.service",
      "b-low.service",
      "c-dead.service",
    ]);
    expect(sortServiceItems(services, "cpu", "asc").map((s) => s.unitName)).toEqual([
      "b-low.service",
      "a-high.service",
      "c-dead.service",
    ]);
    expect(sortServiceItems(services, "memory", "desc").map((s) => s.unitName)).toEqual([
      "a-high.service",
      "b-low.service",
      "c-dead.service",
    ]);
    expect(sortServiceItems(services, "memory", "asc").map((s) => s.unitName)).toEqual([
      "b-low.service",
      "a-high.service",
      "c-dead.service",
    ]);
  });

  it("maps journalctl syslog priorities to semantic badges", () => {
    expect(classifyLogPriority("3")).toEqual({ tone: "danger", label: "ERR" });
    expect(classifyLogPriority("err")).toEqual({ tone: "danger", label: "ERR" });
    expect(classifyLogPriority("4")).toEqual({ tone: "warning", label: "WARN" });
    expect(classifyLogPriority("warning")).toEqual({ tone: "warning", label: "WARN" });
    expect(classifyLogPriority("5")).toEqual({ tone: "info", label: "NOTICE" });
    expect(classifyLogPriority("6")).toEqual({ tone: "neutral", label: "INFO" });
  });
});

describe("host-services seamless Sudo auto-elevation flow", () => {
  it("requests Sudo elevation upfront when session is not yet elevated", async () => {
    const elevated = createSudoStatus({ elevated: true });
    const requestElevation = vi.fn().mockResolvedValue(elevated);
    const onElevated = vi.fn();
    const operation = vi.fn().mockResolvedValue({ reloaded: true });

    const result = await executeWithSudoAutoElevation({
      isCurrentlyElevated: () => false,
      requestElevation,
      onElevated,
      reason: "执行服务操作：restart nginx.service",
      operation,
    });

    expect(result).toEqual({ reloaded: true });
    expect(requestElevation).toHaveBeenCalledTimes(1);
    expect(requestElevation).toHaveBeenCalledWith("执行服务操作：restart nginx.service");
    expect(onElevated).toHaveBeenCalledWith(elevated);
    expect(operation).toHaveBeenCalledTimes(1);
  });

  it("automatically elevates and retries once if backend returns 403 sudo_elevation_required", async () => {
    const elevated = createSudoStatus({ elevated: true });
    const requestElevation = vi.fn().mockResolvedValue(elevated);
    const expiredError = Object.assign(new Error("需要 Sudo 提权"), {
      code: "sudo_elevation_required",
      status: 403,
    });
    expect(isSudoElevationRequiredError(expiredError)).toBe(true);

    const operation = vi
      .fn<() => Promise<DesktopHostServiceItem>>()
      .mockRejectedValueOnce(expiredError)
      .mockResolvedValueOnce(createServiceItem({ subState: "running" }));

    const result = await executeWithSudoAutoElevation({
      isCurrentlyElevated: () => true,
      requestElevation,
      reason: "执行服务操作：start nginx.service",
      operation,
    });

    expect(result.unitName).toBe("nginx.service");
    expect(requestElevation).toHaveBeenCalledTimes(1);
    expect(operation).toHaveBeenCalledTimes(2);
  });

  it("aborts cleanly without executing operation when user cancels Sudo dialog", async () => {
    const cancelError = Object.assign(new Error("已取消"), {
      code: "USER_CANCELLED",
      status: 400,
    });
    expect(isUserCancelledError(cancelError)).toBe(true);

    const requestElevation = vi.fn().mockRejectedValue(cancelError);
    const operation = vi.fn();

    await expect(
      executeWithSudoAutoElevation({
        isCurrentlyElevated: () => false,
        requestElevation,
        reason: "执行服务操作：stop ssh.service",
        operation,
      }),
    ).rejects.toMatchObject({ code: "USER_CANCELLED" });

    expect(operation).not.toHaveBeenCalled();
  });
});

describe("host-services SDK 1.2.0 layout, motion, loading & host feedback compliance", () => {
  it("uses AppSidebarLayout & useAppFeedback with zero FeedbackToast, window.alert, .banner/.alert-banner, <h1>, or hardcoded colors", async () => {
    const fs = await import("node:fs");
    const path = await import("node:path");
    const srcRoot = path.resolve(import.meta.dirname);
    const files: string[] = [];
    const walk = (dir: string) => {
      for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
        const full = path.join(dir, entry.name);
        if (entry.isDirectory()) walk(full);
        else if (/\.(vue|ts|css)$/.test(entry.name) && !entry.name.endsWith(".test.ts")) {
          files.push(full);
        }
      }
    };
    walk(srcRoot);

    const appSource = fs.readFileSync(
      path.join(srcRoot, "host-services/HostServicesApp.vue"),
      "utf8",
    );
    expect(appSource).toContain("AppSidebarLayout");
    expect(appSource).toContain("useMistyBerryDesktop");

    for (const filePath of files) {
      const content = fs.readFileSync(filePath, "utf8");
      expect(content, filePath).not.toMatch(/FeedbackToast|useToastFeedback/);
      expect(content, filePath).not.toMatch(/window\.(alert|confirm)\b/);
      expect(content, filePath).not.toMatch(/crypto\.randomUUID|navigator\.clipboard/);
      expect(content, filePath).not.toMatch(/hs-alert-banner/);
      if (filePath.endsWith(".vue") || filePath.endsWith(".css")) {
        expect(content, filePath).not.toMatch(/<h1[\s>]/i);
        expect(content, filePath).not.toMatch(/#[0-9a-fA-F]{3,8}\b/);
      }
    }
  });
});
