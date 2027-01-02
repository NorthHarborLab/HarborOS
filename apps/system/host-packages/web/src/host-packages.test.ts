import type {
  DesktopHostInstalledPackageItem,
  DesktopHostPackageJob,
  DesktopHostUpgradablePackageItem,
  DesktopSudoStatus,
} from "@mistyberry/desktop-sdk";
import { describe, expect, it, vi } from "vitest";
import {
  installedPackageColumns,
  repositoryPackageColumns,
  upgradablePackageColumns,
} from "./host-packages/columns";
import {
  classifyInstalledStatus,
  classifyPackageJobStatus,
  computeSudoRemainingSeconds,
  executePackageMutationWithSudo,
  formatBackendLabel,
  formatBytes,
  formatCountdownMmSs,
  formatJobHeadline,
  formatPackageErrorMessage,
  getPackageJobActionMeta,
  isConflictError,
  isSudoElevationRequiredError,
  isTerminalPackageJobStatus,
  isUserCancelledError,
  mapColumnToPackageSortField,
  mergeStreamingJobLogs,
  resolveInstalledSortQuery,
  sortInstalledPackages,
  sortUpgradablePackages,
} from "./host-packages/helpers";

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

function createInstalledItem(
  overrides: Partial<DesktopHostInstalledPackageItem> = {},
): DesktopHostInstalledPackageItem {
  return {
    name: "curl",
    version: "8.5.0-2ubuntu10.6",
    installedSizeBytes: 540_672,
    status: "ii",
    architecture: "amd64",
    summary: "command line tool for transferring data with URL syntax",
    protected: false,
    ...overrides,
  };
}

function createPackageJob(overrides: Partial<DesktopHostPackageJob> = {}): DesktopHostPackageJob {
  return {
    jobId: "284192837192837120",
    action: "install",
    packages: ["htop"],
    status: "running",
    startedAt: "2026-12-20T00:00:00Z",
    completedAt: null,
    exitCode: null,
    errorMessage: null,
    nextSeq: 2,
    logs: [
      {
        seq: 1,
        timestamp: "2026-12-20T00:00:01Z",
        stream: "stdout",
        line: "Reading package lists...",
      },
      {
        seq: 2,
        timestamp: "2026-12-20T00:00:02Z",
        stream: "stdout",
        line: "Building dependency tree...",
      },
    ],
    ...overrides,
  };
}

describe("host-packages formatting, column definitions & status classification", () => {
  it("formats package sizes in binary KiB/MiB/GiB, backend labels, and dpkg status badges", () => {
    expect(formatBytes(null)).toBe("—");
    expect(formatBytes(0)).toBe("0 B");
    expect(formatBytes(768)).toBe("768 B");
    expect(formatBytes(1024 * 528)).toBe("528 KiB");
    expect(formatBytes(1024 * 1024 * 48.25)).toBe("48.3 MiB");
    expect(formatBytes(1024 * 1024 * 1024 * 2.4)).toBe("2.40 GiB");

    expect(formatBackendLabel("apt")).toBe("APT");
    expect(formatBackendLabel("dnf")).toBe("DNF");
    expect(formatBackendLabel("")).toBe("PKG");

    expect(classifyInstalledStatus("ii")).toEqual({ tone: "success", label: "已安装 (ii)" });
    expect(classifyInstalledStatus("rc")).toEqual({ tone: "warning", label: "残留配置 (rc)" });
    expect(classifyInstalledStatus("hi")).toEqual({ tone: "info", label: "锁定保留 (hi)" });
  });

  it("declares sortable name, version, and size columns for installed packages plus upgradable & repository columns", () => {
    expect(
      installedPackageColumns().map((col) => ({
        field: col.field,
        sortable: Boolean(col.sortable),
      })),
    ).toEqual([
      { field: "name", sortable: true },
      { field: "version", sortable: true },
      { field: "installedSizeBytes", sortable: true },
      { field: "architecture", sortable: false },
      { field: "status", sortable: false },
      { field: "summary", sortable: false },
      { field: "actions", sortable: false },
    ]);
    expect(upgradablePackageColumns().some((col) => col.field === "isSecurity")).toBe(true);
    expect(repositoryPackageColumns().some((col) => col.field === "installed")).toBe(true);
  });

  it("computes Sudo remaining countdown accurately", () => {
    const now = Date.parse("2026-12-20T01:00:00Z");
    const status = createSudoStatus({
      elevated: true,
      elevatedUntil: "2026-12-20T01:09:30Z",
      remainingSeconds: 570,
    });
    expect(computeSudoRemainingSeconds(status, now)).toBe(570);
    expect(formatCountdownMmSs(570)).toBe("09:30");
  });
});

describe("host-packages sort parameter mapping & security patch ordering", () => {
  it("maps VxeGrid column sort descriptors to backend sortBy (name/size/version) and sortOrder", () => {
    expect(mapColumnToPackageSortField("name")).toBe("name");
    expect(mapColumnToPackageSortField("installedSizeBytes")).toBe("size");
    expect(mapColumnToPackageSortField("installedSize")).toBe("size");
    expect(mapColumnToPackageSortField("size")).toBe("size");
    expect(mapColumnToPackageSortField("version")).toBe("version");
    expect(mapColumnToPackageSortField("architecture")).toBeUndefined();

    expect(resolveInstalledSortQuery({})).toEqual({ sortBy: "name", sortOrder: "asc" });
    expect(
      resolveInstalledSortQuery({ sort: { field: "installedSizeBytes", order: "desc" } }),
    ).toEqual({ sortBy: "size", sortOrder: "desc" });
    expect(
      resolveInstalledSortQuery({ sorts: [{ field: "installedSizeBytes", order: "asc" }] }),
    ).toEqual({ sortBy: "size", sortOrder: "asc" });
    expect(
      resolveInstalledSortQuery({ sort: { field: "installedSizeBytes", order: null } }),
    ).toEqual({ sortBy: "name", sortOrder: "asc" });
  });

  it("sorts installed packages by size/name and prioritizes security updates in upgradable view", () => {
    const installed = [
      createInstalledItem({ name: "zlib1g", installedSizeBytes: 180_000 }),
      createInstalledItem({ name: "linux-image-generic", installedSizeBytes: 85_000_000 }),
      createInstalledItem({ name: "bash", installedSizeBytes: 3_400_000 }),
    ];
    expect(sortInstalledPackages(installed, "size", "desc").map((i) => i.name)).toEqual([
      "linux-image-generic",
      "bash",
      "zlib1g",
    ]);
    expect(sortInstalledPackages(installed, "name", "asc").map((i) => i.name)).toEqual([
      "bash",
      "linux-image-generic",
      "zlib1g",
    ]);

    const upgradable: DesktopHostUpgradablePackageItem[] = [
      {
        name: "vim",
        currentVersion: "2:9.1.0",
        candidateVersion: "2:9.1.1",
        architecture: "amd64",
        repository: "noble-updates",
        isSecurity: false,
        summary: null,
      },
      {
        name: "openssl",
        currentVersion: "3.0.13-0ubuntu3.1",
        candidateVersion: "3.0.13-0ubuntu3.4",
        architecture: "amd64",
        repository: "noble-security",
        isSecurity: true,
        summary: null,
      },
      {
        name: "ca-certificates",
        currentVersion: "20240203",
        candidateVersion: "20240203ubuntu1",
        architecture: "all",
        repository: "noble-security",
        isSecurity: true,
        summary: null,
      },
    ];

    expect(sortUpgradablePackages(upgradable).map((u) => u.name)).toEqual([
      "ca-certificates",
      "openssl",
      "vim",
    ]);
  });
});

describe("host-packages streaming job logs, status & Sudo auto-elevation retry", () => {
  it("merges incremental getJob(jobId, afterSeq) log batches monotonically without duplicates", () => {
    const initialJob = createPackageJob();
    const first = mergeStreamingJobLogs([], initialJob, 0);
    expect(first.lines.map((l) => l.seq)).toEqual([1, 2]);
    expect(first.nextCursorSeq).toBe(2);

    const nextSnapshot = createPackageJob({
      status: "succeeded",
      exitCode: 0,
      nextSeq: 4,
      logs: [
        {
          seq: 2,
          timestamp: "2026-12-20T00:00:02Z",
          stream: "stdout",
          line: "Building dependency tree...",
        },
        { seq: 3, timestamp: "2026-12-20T00:00:03Z", stream: "stdout", line: "Setting up htop..." },
        { seq: 4, timestamp: "2026-12-20T00:00:04Z", stream: "stderr", line: "Done." },
      ],
    });
    const second = mergeStreamingJobLogs(first.lines, nextSnapshot, first.nextCursorSeq);
    expect(second.lines.map((l) => l.seq)).toEqual([1, 2, 3, 4]);
    expect(second.nextCursorSeq).toBe(4);

    expect(classifyPackageJobStatus("running")).toEqual({
      tone: "warning",
      label: "执行中",
      terminal: false,
    });
    expect(classifyPackageJobStatus("succeeded")).toEqual({
      tone: "success",
      label: "执行成功",
      terminal: true,
    });
    expect(isTerminalPackageJobStatus("queued")).toBe(false);
    expect(isTerminalPackageJobStatus("running")).toBe(false);
    expect(isTerminalPackageJobStatus("succeeded")).toBe(true);
    expect(isTerminalPackageJobStatus("failed")).toBe(true);

    expect(getPackageJobActionMeta("remove").requiresConfirm).toBe(true);
    expect(getPackageJobActionMeta("upgrade-all").requiresConfirm).toBe(true);
    expect(getPackageJobActionMeta("upgrade-all").commandHint).toBe(
      "apt-get upgrade --with-new-pkgs -y",
    );
    expect(getPackageJobActionMeta("install").requiresConfirm).toBe(false);
    expect(formatJobHeadline({ action: "update", packages: [] })).toContain("刷新软件源索引");
    expect(formatJobHeadline({ action: "install", packages: ["htop"] })).toBe("安装软件包：htop");
  });

  it("automatically invokes Sudo elevation and retries startJob on 403 sudo_elevation_required", async () => {
    const sudoErr = Object.assign(new Error("执行软件包安装升级与卸载需要先完成 Sudo 提权验证"), {
      code: "sudo_elevation_required",
      status: 403,
    });
    expect(isSudoElevationRequiredError(sudoErr)).toBe(true);

    const elevatedStatus = createSudoStatus({ elevated: true });
    const requestElevation = vi.fn().mockResolvedValue(elevatedStatus);
    const onElevated = vi.fn();
    const expectedJob = createPackageJob({ action: "update", packages: [] });
    const operation = vi
      .fn<() => Promise<DesktopHostPackageJob>>()
      .mockRejectedValueOnce(sudoErr)
      .mockResolvedValueOnce(expectedJob);

    const job = await executePackageMutationWithSudo({
      requestElevation,
      onElevated,
      reason: "执行软件包事务：刷新软件源索引",
      operation,
    });

    expect(job.jobId).toBe(expectedJob.jobId);
    expect(requestElevation).toHaveBeenCalledTimes(1);
    expect(requestElevation).toHaveBeenCalledWith("执行软件包事务：刷新软件源索引");
    expect(onElevated).toHaveBeenCalledWith(elevatedStatus);
    expect(operation).toHaveBeenCalledTimes(2);
  });

  it("formats 409 apt/dpkg lock conflict and user cancellation errors cleanly", async () => {
    const conflictErr = Object.assign(new Error("后台已有正在运行的软件包变更作业"), {
      code: "package_job_conflict",
      status: 409,
    });
    expect(isConflictError(conflictErr)).toBe(true);
    expect(formatPackageErrorMessage(conflictErr, "操作失败")).toBe(
      "软件包事务冲突 (409)：后台已有正在运行的软件包变更作业",
    );

    const cancelErr = Object.assign(new Error("已取消提权"), { code: "USER_CANCELLED" });
    expect(isUserCancelledError(cancelErr)).toBe(true);

    const sudoErr = Object.assign(new Error("需要 Sudo 提权"), {
      code: "sudo_elevation_required",
      status: 403,
    });
    const requestElevation = vi.fn().mockRejectedValue(cancelErr);
    const operation = vi.fn().mockRejectedValueOnce(sudoErr);

    await expect(
      executePackageMutationWithSudo({
        requestElevation,
        reason: "执行软件包事务：卸载软件包 (htop)",
        operation,
      }),
    ).rejects.toMatchObject({ code: "USER_CANCELLED" });
    expect(operation).toHaveBeenCalledTimes(1);
  });
});

describe("host-packages SDK 1.2.0 layout, loading & host feedback compliance", () => {
  it("uses AppSidebarLayout & useMistyBerryDesktop with zero FeedbackToast, window.alert, .banner/.notice-strip, <h1>, or hardcoded colors", async () => {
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
      path.join(srcRoot, "host-packages/HostPackagesApp.vue"),
      "utf8",
    );
    expect(appSource).toContain("AppSidebarLayout");
    expect(appSource).toContain("useMistyBerryDesktop");

    for (const filePath of files) {
      const content = fs.readFileSync(filePath, "utf8");
      expect(content, filePath).not.toMatch(/FeedbackToast|useToastFeedback/);
      expect(content, filePath).not.toMatch(/window\.(alert|confirm)\b/);
      expect(content, filePath).not.toMatch(/crypto\.randomUUID|navigator\.clipboard/);
      expect(content, filePath).not.toMatch(/hp-alert-banner|hp-notice-strip/);
      if (filePath.endsWith(".vue") || filePath.endsWith(".css")) {
        expect(content, filePath).not.toMatch(/<h1[\s>]/i);
        expect(content, filePath).not.toMatch(/#[0-9a-fA-F]{3,8}\b/);
      }
    }
  });
});
