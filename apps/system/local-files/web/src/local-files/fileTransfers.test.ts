import { describe, it, vi, expect } from "vitest";
import type { DesktopTasks, DesktopTask, DesktopStorageAdmin } from "@mistyberry/desktop-sdk";
import { createFileTransfers } from "./fileTransfers";

function setup() {
  const task: DesktopTask = {
    id: "upload1",
    title: "上传",
    sourceAppId: "local-files",
    detail: null,
    status: "running",
    progress: null,
    error: null,
    retryable: false,
    createdAt: "",
    updatedAt: "",
    completedAt: null,
    result: null,
  };
  const tasks = {
    create: vi.fn(async () => task),
    update: vi.fn(async () => task),
    fail: vi.fn(async () => task),
    complete: vi.fn(async () => task),
    list: vi.fn(),
    open: vi.fn(),
  } satisfies DesktopTasks;
  const api = {
    localCreateUploadSession: vi.fn<DesktopStorageAdmin["localCreateUploadSession"]>(
      async (input) => ({
        sessionId: input.relativePath,
        targetPath: input.directoryPath + "/" + input.relativePath,
        totalBytes: input.totalBytes,
        chunkSizeBytes: 4,
        totalParts: 1,
        uploadedParts: [],
        expiresAt: "",
      }),
    ),
    localUploadPart: vi.fn<DesktopStorageAdmin["localUploadPart"]>(
      async (sessionId, partNumber) => ({ sessionId, partNumber, uploadedParts: [partNumber] }),
    ),
    localCompleteUploadSession: vi.fn<DesktopStorageAdmin["localCompleteUploadSession"]>(
      async (id) => ({ sizeBytes: 4, targetPath: "/dst/" + id }),
    ),
    localAbortUploadSession: vi.fn(),
    localArchiveJob: vi.fn(),
    localCancelArchiveJob: vi.fn(),
  };
  const refresh = vi.fn(async () => undefined);
  const report = vi.fn();
  const transfers = createFileTransfers({ tasks, api, refresh, report });
  return { tasks, api, refresh, report, transfers };
}

function batch(...paths: string[]) {
  return {
    directory: "/dst",
    candidates: paths.map((relativePath) => ({
      relativePath,
      file: new File(["data"], relativePath.split("/").at(-1)!),
    })),
  };
}

describe("file task lifecycle", () => {
  it("groups nested paths into a folder and retries only failed children", async () => {
    const { api, tasks, refresh, transfers } = setup();
    api.localUploadPart.mockRejectedValueOnce(new Error("broken stream"));
    transfers.upload(batch("src/one.txt", "src/nested/two.txt", "top.txt"));
    const targets = [...transfers.active];
    expect(targets.map((t) => [t.name, t.entryKind, t.sizeBytes])).toEqual([
      ["src", "directory", 8],
      ["top.txt", "file", 4],
    ]);
    await vi.waitFor(() => expect(refresh).toHaveBeenCalledOnce());
    expect(targets[0]?.progress).toBe(50);
    expect(targets[1]?.progress).toBe(100);
    expect(tasks.fail).toHaveBeenCalledWith(
      "upload1",
      expect.stringContaining("broken stream"),
      true,
    );
    expect(transfers.active.size).toBe(0);
    expect(transfers.retry("upload1")).toBe(true);
    expect(transfers.retry("upload1")).toBe(false);
    await vi.waitFor(() => expect(tasks.complete).toHaveBeenCalledOnce());
    expect(api.localUploadPart.mock.calls.map((call) => call[0])).toEqual([
      "src/one.txt",
      "src/nested/two.txt",
      "top.txt",
      "src/one.txt",
    ]);
    expect(transfers.active.size).toBe(0);
  });

  it("removes failed copy targets and refreshes after a partial host operation", async () => {
    const { tasks, transfers, refresh } = setup();
    await expect(
      transfers.track("复制", [], async () => {
        throw new Error("failed");
      }),
    ).rejects.toThrow("failed");
    expect(tasks.fail).toHaveBeenCalledWith("upload1", "failed", false);
    expect(refresh).toHaveBeenCalledOnce();
    expect(tasks.complete).not.toHaveBeenCalled();
  });
});
