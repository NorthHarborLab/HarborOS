import type { DesktopLocalArchiveJob, DesktopLocalUploadSession } from "@mistyberry/desktop-sdk";
import { describe, expect, it, vi } from "vitest";
import {
  computeArchiveJobProgressPercent,
  computeUploadedBytesFromParts,
  extractUploadCandidatesFromDataTransfer,
  extractUploadCandidatesFromFiles,
  isSupportedArchiveEntry,
  isUploadCancelledError,
  normalizeUploadRelativePath,
  pollArchiveJobUntilSettled,
  resolveCompressTargetPath,
  resolveSudoBulkGuard,
  runResumableUploadTask,
  SUDO_BULK_UNSUPPORTED_TITLE,
  suggestArchiveFileName,
  suggestExtractTargetDirectory,
  switchArchiveFileNameFormat,
  type ResumableUploadApi,
} from "./bulkOperations";

describe("local-files Sudo view mode guard for archive and chunked upload", () => {
  it("disables compress/extract/upload with exact explanatory title when Sudo view mode is active", () => {
    const active = resolveSudoBulkGuard(true, "正常提示");
    expect(active).toEqual({
      disabled: true,
      title: SUDO_BULK_UNSUPPORTED_TITLE,
    });
    expect(active.title).toBe("当前版本仅支持以普通进程用户身份执行压缩解压与分片上传");

    const normal = resolveSudoBulkGuard(false, "正常提示");
    expect(normal).toEqual({
      disabled: false,
      title: "正常提示",
    });
  });
});

describe("local-files archive detection, naming & background job polling", () => {
  it("detects .zip, .tar, .tar.gz, and .tgz files while excluding directories and unrelated files", () => {
    expect(
      isSupportedArchiveEntry({ name: "release.zip", entryKind: "file", extension: ".zip" }),
    ).toBe(true);
    expect(
      isSupportedArchiveEntry({ name: "backup.tar", entryKind: "file", extension: ".tar" }),
    ).toBe(true);
    expect(
      isSupportedArchiveEntry({ name: "source.tar.gz", entryKind: "file", extension: ".gz" }),
    ).toBe(true);
    expect(
      isSupportedArchiveEntry({ name: "sdk-1.0.117.tgz", entryKind: "file", extension: ".tgz" }),
    ).toBe(true);

    expect(
      isSupportedArchiveEntry({ name: "archive.zip", entryKind: "directory", extension: ".zip" }),
    ).toBe(false);
    expect(isSupportedArchiveEntry({ name: "notes.gz", entryKind: "file", extension: ".gz" })).toBe(
      false,
    );
    expect(
      isSupportedArchiveEntry({ name: "README.md", entryKind: "file", extension: ".md" }),
    ).toBe(false);
  });

  it("suggests archive filenames, switches extensions across zip/tar.gz/tar, and resolves target paths", () => {
    expect(suggestArchiveFileName([{ name: "src" }], "/home/hope/project", "zip")).toBe("src.zip");
    expect(
      suggestArchiveFileName([{ name: "a.ts" }, { name: "b.ts" }], "/home/hope/project", "tar.gz"),
    ).toBe("project.tar.gz");

    expect(switchArchiveFileNameFormat("project.zip", "tar.gz")).toBe("project.tar.gz");
    expect(switchArchiveFileNameFormat("project.tar.gz", "tar")).toBe("project.tar");
    expect(switchArchiveFileNameFormat("project.tgz", "zip")).toBe("project.zip");

    expect(resolveCompressTargetPath("/home/hope/project", "dist-bundle", "tar.gz")).toEqual({
      ok: true,
      targetPath: "/home/hope/project/dist-bundle.tar.gz",
    });
    expect(
      resolveCompressTargetPath("/home/hope/project", "/home/hope/out/app.zip", "zip"),
    ).toEqual({
      ok: true,
      targetPath: "/home/hope/out/app.zip",
    });
    expect(resolveCompressTargetPath("/home/hope/project", "../escape.zip", "zip").ok).toBe(false);

    expect(
      suggestExtractTargetDirectory(
        { name: "mistyberry-sdk.tar.gz", parentPath: "/home/hope/downloads" },
        "/home/hope",
      ),
    ).toBe("/home/hope/downloads/mistyberry-sdk");
  });

  it("polls localArchiveJob until settled and computes accurate progress percentages", async () => {
    const baseJob: DesktopLocalArchiveJob = {
      id: "job_001",
      operation: "compress",
      status: "running",
      targetPath: "/home/hope/out.tar.gz",
      processedEntries: 1,
      totalEntries: 4,
      processedBytes: 256,
      totalBytes: 1024,
      error: null,
      createdAt: "2026-12-20T05:00:00Z",
      updatedAt: "2026-12-20T05:00:00Z",
    };
    expect(computeArchiveJobProgressPercent(baseJob)).toBe(25);

    const step2: DesktopLocalArchiveJob = {
      ...baseJob,
      processedEntries: 3,
      processedBytes: 768,
    };
    const doneJob: DesktopLocalArchiveJob = {
      ...baseJob,
      status: "completed",
      processedEntries: 4,
      processedBytes: 1024,
    };
    expect(computeArchiveJobProgressPercent(doneJob)).toBe(100);

    const fetchJob = vi.fn().mockResolvedValueOnce(step2).mockResolvedValueOnce(doneJob);
    const updates: string[] = [];

    const settled = await pollArchiveJobUntilSettled({
      initialJob: baseJob,
      fetchJob,
      intervalMs: 10,
      onUpdate: (job) => updates.push(`${job.status}:${job.processedBytes}`),
    });

    expect(settled.status).toBe("completed");
    expect(fetchJob).toHaveBeenCalledTimes(2);
    expect(updates).toEqual(["running:256", "running:768", "completed:1024"]);
  });
});

describe("local-files chunked resumable upload & folder/drag-drop relative paths", () => {
  it("preserves webkitRelativePath for folder uploads and recursively extracts dropped directory trees", async () => {
    expect(normalizeUploadRelativePath("my-app\\src\\main.ts", "main.ts")).toBe(
      "my-app/src/main.ts",
    );
    expect(() => normalizeUploadRelativePath("../secret.txt", "secret.txt")).toThrow();

    const plainFile = new File(["hello"], "notes.txt");
    const folderFile = new File(["export {}"], "index.ts");
    Object.defineProperty(folderFile, "webkitRelativePath", {
      value: "pkg/src/index.ts",
    });

    const fromInput = extractUploadCandidatesFromFiles([plainFile, folderFile]);
    expect(fromInput.map((item) => item.relativePath)).toEqual(["notes.txt", "pkg/src/index.ts"]);

    // Simulate Chromium DataTransferItem.webkitGetAsEntry() nested directory reader
    const nestedFile = new File(["console.log(1)"], "app.js");
    let rootReadCount = 0;
    const fakeDirEntry = {
      isFile: false,
      isDirectory: true,
      name: "frontend",
      createReader: () => ({
        readEntries: (cb: (entries: unknown[]) => void) => {
          rootReadCount += 1;
          if (rootReadCount === 1) {
            cb([
              {
                isFile: true,
                isDirectory: false,
                name: "app.js",
                file: (ok: (f: File) => void) => ok(nestedFile),
              },
            ]);
          } else {
            cb([]);
          }
        },
      }),
    };

    const fakeDataTransfer = {
      items: [
        {
          kind: "file",
          webkitGetAsEntry: () => fakeDirEntry,
        },
      ],
      files: [],
    } as unknown as DataTransfer;

    const dropped = await extractUploadCandidatesFromDataTransfer(fakeDataTransfer);
    expect(dropped).toHaveLength(1);
    expect(dropped[0]?.relativePath).toBe("frontend/app.js");
  });

  it("slices Blob by chunkSizeBytes, skips server-reported uploadedParts for resume, and completes session", async () => {
    const payload = new Uint8Array([10, 11, 12, 13, 20, 21, 22, 23, 30, 31]);
    const blob = new Blob([payload]);

    expect(computeUploadedBytesFromParts([1, 3], 4, 10)).toBe(6);

    const session: DesktopLocalUploadSession = {
      sessionId: "sess_resume_1",
      targetPath: "/home/hope/uploads/sub/data.bin",
      totalBytes: 10,
      chunkSizeBytes: 4,
      totalParts: 3,
      uploadedParts: [1, 2], // Parts 1 and 2 already on server!
      expiresAt: "2026-12-21T00:00:00Z",
    };

    const uploadedCalls: Array<{ partNumber: number; bytes: number[] }> = [];
    const api: ResumableUploadApi = {
      localCreateUploadSession: vi.fn().mockResolvedValue(session),
      localUploadPart: vi.fn(async (_sid, partNumber, chunk) => {
        uploadedCalls.push({ partNumber, bytes: Array.from(chunk) });
        return {
          sessionId: session.sessionId,
          partNumber,
          uploadedParts: [1, 2, partNumber],
        };
      }),
      localCompleteUploadSession: vi.fn().mockResolvedValue({
        targetPath: session.targetPath,
        sizeBytes: 10,
      }),
      localAbortUploadSession: vi.fn().mockResolvedValue({ aborted: true }),
    };

    const snapshots: number[] = [];
    const completed = await runResumableUploadTask({
      directoryPath: "/home/hope/uploads",
      relativePath: "sub/data.bin",
      blob,
      api,
      onProgress: (snap) => snapshots.push(snap.uploadedBytes),
    });

    expect(completed).toEqual({
      targetPath: "/home/hope/uploads/sub/data.bin",
      sizeBytes: 10,
      resumedSkippedParts: 2,
    });
    // Only missing part #3 ([30, 31]) should have been uploaded over the wire
    expect(uploadedCalls).toEqual([{ partNumber: 3, bytes: [30, 31] }]);
    expect(snapshots[0]).toBe(8);
    expect(snapshots.at(-1)).toBe(10);
    expect(api.localCompleteUploadSession).toHaveBeenCalledWith("sess_resume_1");
    expect(api.localAbortUploadSession).not.toHaveBeenCalled();
  });

  it("handles zero-byte files cleanly and aborts server session on user cancellation", async () => {
    const emptySession: DesktopLocalUploadSession = {
      sessionId: "sess_empty",
      targetPath: "/home/hope/uploads/empty.txt",
      totalBytes: 0,
      chunkSizeBytes: 4096,
      totalParts: 0,
      uploadedParts: [],
      expiresAt: "2026-12-21T00:00:00Z",
    };
    const emptyApi: ResumableUploadApi = {
      localCreateUploadSession: vi.fn().mockResolvedValue(emptySession),
      localUploadPart: vi.fn(),
      localCompleteUploadSession: vi.fn().mockResolvedValue({
        targetPath: emptySession.targetPath,
        sizeBytes: 0,
      }),
      localAbortUploadSession: vi.fn(),
    };

    const emptyDone = await runResumableUploadTask({
      directoryPath: "/home/hope/uploads",
      relativePath: "empty.txt",
      blob: new Blob([]),
      api: emptyApi,
    });
    expect(emptyDone.sizeBytes).toBe(0);
    expect(emptyApi.localUploadPart).not.toHaveBeenCalled();
    expect(emptyApi.localCompleteUploadSession).toHaveBeenCalledWith("sess_empty");

    // User cancellation aborts session on server
    const controller = new AbortController();
    const cancelSession: DesktopLocalUploadSession = {
      sessionId: "sess_cancel",
      targetPath: "/home/hope/uploads/big.bin",
      totalBytes: 8,
      chunkSizeBytes: 4,
      totalParts: 2,
      uploadedParts: [],
      expiresAt: "2026-12-21T00:00:00Z",
    };
    const cancelApi: ResumableUploadApi = {
      localCreateUploadSession: vi.fn().mockResolvedValue(cancelSession),
      localUploadPart: vi.fn(async () => {
        controller.abort();
        return { sessionId: "sess_cancel", partNumber: 1, uploadedParts: [1] };
      }),
      localCompleteUploadSession: vi.fn(),
      localAbortUploadSession: vi.fn().mockResolvedValue({ aborted: true }),
    };

    await expect(
      runResumableUploadTask({
        directoryPath: "/home/hope/uploads",
        relativePath: "big.bin",
        blob: new Blob([new Uint8Array(8)]),
        api: cancelApi,
        signal: controller.signal,
      }),
    ).rejects.toSatisfy((err: unknown) => isUploadCancelledError(err));

    expect(cancelApi.localAbortUploadSession).toHaveBeenCalledWith("sess_cancel");
    expect(cancelApi.localCompleteUploadSession).not.toHaveBeenCalled();
  });
});
