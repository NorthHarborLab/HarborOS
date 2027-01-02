import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { encodeAppIntent, setDesktopLocale } from "@mistyberry/desktop-sdk";
import { afterEach, describe, expect, it, vi } from "vitest";
import { operationMessage } from "../operationMessages";
import { createTerminalSftpApi } from "./api";
import { MAX_INLINE_TEXT_BYTES } from "./definitions/constants";
import type {
  DesktopSftpEntry,
  DesktopSftpTransferJob,
  RemoteFilesDesktopClient,
} from "./definitions/types";
import {
  buildPosixBreadcrumbs,
  buildTransferTargetPaths,
  canAcceptPaneDrop,
  canEditRemoteTextEntry,
  chmodMatrixToOctal,
  clampSftpDockHeight,
  classifyTransferStatusMeta,
  clampSplitRatio,
  computeTransferProgressPercent,
  countActiveTransferJobs,
  decodeDragPayload,
  encodeDragPayload,
  formatBytes,
  formatHostOptionLabel,
  formatResumedOffsetLabel,
  formatSymbolicFromMatrix,
  formatTransferSpeed,
  getParentPosixPath,
  hasActiveTransferJobs,
  isFileConflictError,
  isFingerprintMismatchError,
  isForbiddenError,
  isSftpUnsupportedError,
  isUntrustedFingerprintError,
  joinPosixPath,
  normalizeOctalPermissions,
  normalizePosixPath,
  octalToChmodMatrix,
  resolveIncomingRemoteFilesIntent,
  sortRemoteEntries,
  validateAbsolutePosixPath,
  validateSingleEntryName,
} from "./helpers";

describe("remote-files helpers and business rules", () => {
  it("parses open-remote-files cross-app intent with full and partial fields and ignores unrelated intents", () => {
    const encodedFull = encodeAppIntent({
      intent: "open-remote-files",
      hostId: "42",
      remotePath: "/srv/mistyberry//releases/",
      localPath: "/home/hope/builds/../artifacts",
    });
    expect(resolveIncomingRemoteFilesIntent(encodedFull)).toEqual({
      kind: "open-remote-files",
      hostId: "42",
      remotePath: "/srv/mistyberry/releases",
      localPath: "/home/hope/artifacts",
    });

    const partialParams = encodeAppIntent({
      intent: "open-remote-files",
      hostId: "7",
    });
    expect(resolveIncomingRemoteFilesIntent(partialParams)).toEqual({
      kind: "open-remote-files",
      hostId: "7",
    });

    expect(
      resolveIncomingRemoteFilesIntent(
        encodeAppIntent({ intent: "open-remote-host", hostId: "7" }),
      ),
    ).toBeNull();
    expect(resolveIncomingRemoteFilesIntent(null)).toBeNull();
    expect(
      resolveIncomingRemoteFilesIntent({ intent: "open-remote-files", remotePath: "bad\n" }),
    ).toBeNull();
  });

  it("normalizes POSIX paths, resolves parents, and builds breadcrumbs accurately", () => {
    expect(normalizePosixPath("/var/www//html/../app/")).toBe("/var/www/app");
    expect(normalizePosixPath("")).toBe("/");
    expect(joinPosixPath("/", "etc/nginx")).toBe("/etc/nginx");
    expect(joinPosixPath("/srv/app/", "/logs/access.log")).toBe("/srv/app/logs/access.log");
    expect(getParentPosixPath("/")).toBeNull();
    expect(getParentPosixPath("/srv")).toBe("/");
    expect(getParentPosixPath("/srv/mistyberry/releases")).toBe("/srv/mistyberry");
    expect(buildPosixBreadcrumbs("/srv/mistyberry")).toEqual([
      { name: "/", path: "/" },
      { name: "srv", path: "/srv" },
      { name: "mistyberry", path: "/srv/mistyberry" },
    ]);
  });

  it("validates single entry names and absolute POSIX paths", () => {
    expect(validateSingleEntryName("  config-2026.yml  ")).toEqual({
      ok: true,
      name: "config-2026.yml",
    });
    expect(validateSingleEntryName("..").ok).toBe(false);
    expect(validateSingleEntryName("sub/dir").ok).toBe(false);
    expect(validateAbsolutePosixPath("/home/hope/data/").ok).toBe(true);
    expect(validateAbsolutePosixPath("relative/path").ok).toBe(false);
  });

  it("computes upload and download destination file/folder paths without clobbering parent directories", () => {
    expect(
      buildTransferTargetPaths({
        direction: "upload",
        sourcePath: "/home/hope/releases/mistyberry-v2.tar.gz",
        targetDirectory: "/srv/deploy/",
      }),
    ).toEqual({
      localPath: "/home/hope/releases/mistyberry-v2.tar.gz",
      remotePath: "/srv/deploy/mistyberry-v2.tar.gz",
    });

    expect(
      buildTransferTargetPaths({
        direction: "download",
        sourcePath: "/var/log/nginx/error.log",
        targetDirectory: "/",
      }),
    ).toEqual({
      localPath: "/error.log",
      remotePath: "/var/log/nginx/error.log",
    });

    expect(
      buildTransferTargetPaths({
        direction: "upload",
        sourcePath: "/",
        targetDirectory: "/srv",
      }),
    ).toBeNull();
  });

  it("formats byte sizes, real-time speedBytesPerSec, and resumedFromBytes breakpoint offsets", () => {
    expect(formatBytes(0)).toBe("0 B");
    expect(formatBytes(512)).toBe("512 B");
    expect(formatBytes(2048)).toBe("2.00 KiB");
    expect(formatBytes(15 * 1024 * 1024)).toBe("15.0 MiB");

    expect(formatTransferSpeed(0)).toBe("—");
    expect(formatTransferSpeed(null)).toBe("—");
    expect(formatTransferSpeed(12.5 * 1024 * 1024)).toBe("12.5 MiB/s");

    expect(formatResumedOffsetLabel(0)).toBeNull();
    expect(formatResumedOffsetLabel(4 * 1024 * 1024)).toBe("断点续传 +4.00 MiB");
  });

  it("calculates transfer progress percentages and detects active jobs for 1.5s polling", () => {
    const runningJob = {
      status: "running",
      transferredBytes: 25 * 1024 * 1024,
      totalBytes: 100 * 1024 * 1024,
    } as Pick<DesktopSftpTransferJob, "status" | "transferredBytes" | "totalBytes">;
    expect(computeTransferProgressPercent(runningJob)).toBe(25);
    expect(
      computeTransferProgressPercent({
        status: "completed",
        transferredBytes: 0,
        totalBytes: 0,
      }),
    ).toBe(100);

    const jobs = [
      { status: "completed" },
      { status: "running" },
      { status: "queued" },
      { status: "failed" },
    ] as DesktopSftpTransferJob[];
    expect(hasActiveTransferJobs(jobs)).toBe(true);
    expect(countActiveTransferJobs(jobs)).toBe(2);
    expect(hasActiveTransferJobs([{ status: "failed" } as DesktopSftpTransferJob])).toBe(false);

    expect(classifyTransferStatusMeta("failed")).toMatchObject({
      canCancel: false,
      canRetryResume: true,
      tone: "danger",
    });
    expect(classifyTransferStatusMeta("cancelled")).toMatchObject({
      canCancel: false,
      canRetryResume: true,
      tone: "warning",
    });
    expect(classifyTransferStatusMeta("running")).toMatchObject({
      canCancel: true,
      canRetryResume: false,
    });
  });

  it("identifies 428 sftp_host_fingerprint_untrusted, 409 fingerprint mismatch, and 409 ETag file conflict errors", () => {
    expect(
      isUntrustedFingerprintError({
        status: 428,
        code: "sftp_host_fingerprint_untrusted",
        message: "该远程主机尚未完成首次公钥指纹确认",
      }),
    ).toBe(true);
    expect(isUntrustedFingerprintError({ status: 428, message: "Precondition Required" })).toBe(
      true,
    );
    expect(isUntrustedFingerprintError({ status: 500, code: "sftp_connection_failed" })).toBe(
      false,
    );

    expect(
      isFingerprintMismatchError({
        status: 409,
        code: "sftp_host_fingerprint_mismatch",
        message: "远程主机公钥指纹校验失败",
      }),
    ).toBe(true);

    expect(
      isFileConflictError({
        status: 409,
        code: "sftp_file_conflict",
        message: "远程文件已被并发修改",
      }),
    ).toBe(true);

    expect(isForbiddenError({ status: 403, code: "FORBIDDEN" })).toBe(true);
  });

  it("formats host option labels with pinned fingerprint status annotation", () => {
    expect(
      formatHostOptionLabel({
        id: "1",
        name: "Prod Node",
        host: "10.0.0.8",
        port: 2222,
        username: "root",
        authType: "privateKey",
        defaultCwd: "/root",
        pinnedFingerprint: "SHA256:abc",
        hasPinnedFingerprint: true,
      }),
    ).toBe("Prod Node (root@10.0.0.8:2222) · 已钉扎指纹");

    expect(
      formatHostOptionLabel({
        id: "2",
        name: "Staging",
        host: "10.0.0.9",
        port: 22,
        username: "ubuntu",
        authType: "password",
        defaultCwd: null,
        pinnedFingerprint: null,
        hasPinnedFingerprint: false,
      }),
    ).toBe("Staging (ubuntu@10.0.0.9:22) · 未信任指纹");
  });

  it("converts POSIX octal permissions to chmod matrix and symbolic preview bidirectionally", () => {
    expect(normalizeOctalPermissions("755")).toBe("0755");
    expect(normalizeOctalPermissions("1777")).toBe("1777");
    expect(normalizeOctalPermissions("999")).toBeNull();

    const matrix = octalToChmodMatrix("0750");
    expect(matrix).not.toBeNull();
    expect(chmodMatrixToOctal(matrix!)).toBe("0750");
    expect(formatSymbolicFromMatrix(matrix!)).toBe("rwxr-x---");

    const stickyMatrix = octalToChmodMatrix("1777");
    expect(formatSymbolicFromMatrix(stickyMatrix!)).toBe("rwxrwxrwt");
  });

  it("enforces <= 2 MiB file-only eligibility for inline remote text editing", () => {
    expect(canEditRemoteTextEntry({ kind: "file", sizeBytes: 1024 })).toBe(true);
    expect(canEditRemoteTextEntry({ kind: "file", sizeBytes: MAX_INLINE_TEXT_BYTES })).toBe(true);
    expect(canEditRemoteTextEntry({ kind: "file", sizeBytes: MAX_INLINE_TEXT_BYTES + 1 })).toBe(
      false,
    );
    expect(canEditRemoteTextEntry({ kind: "directory", sizeBytes: 4096 })).toBe(false);
  });

  it("encodes, decodes, and guards cross-pane HTML5 drag-and-drop transfer payloads", () => {
    const raw = encodeDragPayload({
      side: "local",
      path: "/home/hope/app.zip",
      name: "app.zip",
      entryKind: "file",
    });
    const decoded = decodeDragPayload(raw);
    expect(decoded).toEqual({
      side: "local",
      path: "/home/hope/app.zip",
      name: "app.zip",
      entryKind: "file",
    });

    expect(canAcceptPaneDrop("remote", decoded, true, "1")).toBe(true);
    expect(canAcceptPaneDrop("local", decoded, true, "1")).toBe(false);
    expect(canAcceptPaneDrop("remote", decoded, false, "1")).toBe(false);
    expect(canAcceptPaneDrop("remote", decoded, true, null)).toBe(false);
  });

  it("sorts directories before files and clamps dual-pane split ratio safely", () => {
    const items: DesktopSftpEntry[] = [
      {
        name: "zeta.txt",
        fullPath: "/srv/zeta.txt",
        kind: "file",
        sizeBytes: 10,
        permissionsOctal: "0644",
        permissionsSymbolic: "rw-r--r--",
        ownerUid: 0,
        groupGid: 0,
        updatedAt: null,
        isSymlink: false,
      },
      {
        name: "alpha-dir",
        fullPath: "/srv/alpha-dir",
        kind: "directory",
        sizeBytes: 4096,
        permissionsOctal: "0755",
        permissionsSymbolic: "rwxr-xr-x",
        ownerUid: 0,
        groupGid: 0,
        updatedAt: null,
        isSymlink: false,
      },
      {
        name: "beta.txt",
        fullPath: "/srv/beta.txt",
        kind: "file",
        sizeBytes: 500,
        permissionsOctal: "0644",
        permissionsSymbolic: "rw-r--r--",
        ownerUid: 0,
        groupGid: 0,
        updatedAt: null,
        isSymlink: false,
      },
    ];
    const sortedBySizeDesc = sortRemoteEntries(items, {
      sort: { field: "sizeBytes", order: "desc" },
    });
    expect(sortedBySizeDesc.map((entry) => entry.name)).toEqual([
      "alpha-dir",
      "beta.txt",
      "zeta.txt",
    ]);

    expect(clampSplitRatio(0.05)).toBe(0.28);
    expect(clampSplitRatio(0.95)).toBe(0.72);
    expect(clampSplitRatio(0.5)).toBe(0.5);
  });

  it("classifies unsupported SFTP subsystem errors and clamps dock height", () => {
    expect(isSftpUnsupportedError({ code: "sftp_subsystem_unsupported", status: 501 })).toBe(true);
    expect(isSftpUnsupportedError({ status: 501, message: "Not Implemented" })).toBe(true);
    expect(isSftpUnsupportedError(new Error("当前远程 SSH 服务器未启用或不支持 SFTP 子系统"))).toBe(
      true,
    );
    expect(isSftpUnsupportedError({ code: "sftp_authentication_failed", status: 401 })).toBe(false);
    expect(isSftpUnsupportedError({ code: "sftp_connection_failed", status: 502 })).toBe(false);

    expect(clampSftpDockHeight(80, 500)).toBe(180);
    expect(clampSftpDockHeight(900, 460)).toBe(460);
    expect(clampSftpDockHeight(320, 500)).toBe(320);
  });

  afterEach(() => {
    setDesktopLocale();
  });

  it("dispatches outbound local-files reveal-path intent via integrated terminal SFTP API", async () => {
    const openSpy = vi.fn().mockResolvedValue(undefined);
    const mockClient = {
      window: { open: openSpy },
      permissions: { can: vi.fn().mockResolvedValue(true) },
      hostSftp: {},
      storageAdmin: {},
    } as unknown as RemoteFilesDesktopClient;

    const api = createTerminalSftpApi(mockClient);
    await api.revealLocalPath("/home/hope/downloads");
    expect(openSpy).toHaveBeenCalledWith("local-files", {
      intent: "reveal-path",
      path: "/home/hope/downloads",
    });
  });

  it("uses SDK EmptyState and useAppFeedback across SFTP dock, panes, and modals with bilingual messages", () => {
    const sftpRoot = fileURLToPath(new URL(".", import.meta.url));
    const dockVue = readFileSync(resolve(sftpRoot, "TerminalSftpDock.vue"), "utf8");
    const remotePaneVue = readFileSync(resolve(sftpRoot, "components/RemoteFilesPane.vue"), "utf8");
    const editorModalVue = readFileSync(
      resolve(sftpRoot, "components/RemoteTextEditorModal.vue"),
      "utf8",
    );
    const sftpCss = readFileSync(resolve(sftpRoot, "sftp.css"), "utf8");

    expect(dockVue).toContain("useAppFeedback(props.client)");
    expect(dockVue).toContain("<AppLoadingState");
    expect(dockVue).toContain("<EmptyState");
    expect(remotePaneVue).toContain("<EmptyState");
    expect(remotePaneVue).toContain("remote-sftp-unsupported-state");
    expect(editorModalVue).toContain("<EmptyState");
    expect(sftpCss).toContain(".rf-path-code");

    setDesktopLocale("zh-CN");
    expect(operationMessage("sftpUnsupportedTitle")).toBe("该远程 SSH 主机不支持 SFTP 子系统");
    setDesktopLocale("en-US");
    expect(operationMessage("sftpUnsupportedTitle")).toBe("SFTP Subsystem Not Supported");
  });
});
