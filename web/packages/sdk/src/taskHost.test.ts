import { describe, expect, it, vi } from "vitest";
import type { DesktopTask, DesktopTasks } from "@desktop/contracts";
import { dispatchTasks } from "./taskHost";

function tasks(): DesktopTasks {
  return {
    create: vi.fn(async (input): Promise<DesktopTask> => ({ ...baseTask(), ...input })),
    update: vi.fn(async (_id, input) => ({ ...baseTask(), ...input })),
    complete: vi.fn(async (): Promise<DesktopTask> => ({
      ...baseTask(),
      status: "completed",
    })),
    fail: vi.fn(async (_id, error, retryable): Promise<DesktopTask> => ({
      ...baseTask(),
      status: "failed",
      error,
      retryable: retryable ?? false,
    })),
    list: vi.fn(async () => ({ items: [], cursor: null })),
    open: vi.fn(async () => undefined),
  };
}

function baseTask() {
  return {
    id: "task-1",
    sourceAppId: "reports",
    title: "导出",
    detail: null,
    status: "running" as const,
    progress: null,
    error: null,
    retryable: false,
    createdAt: "2026-10-13T00:00:00.000Z",
    updatedAt: "2026-10-13T00:00:00.000Z",
    completedAt: null,
    result: null,
  };
}

describe("task host dispatcher", () => {
  it("accepts typed task lifecycle calls", async () => {
    const capability = tasks();
    await dispatchTasks(
      "tasks.create",
      { input: { title: " 导出报表 ", retryable: true } },
      capability,
    );
    await dispatchTasks("tasks.update", { id: "task-1", input: { progress: 42.5 } }, capability);
    await dispatchTasks(
      "tasks.complete",
      {
        id: "task-1",
        completion: {
          fileName: "report.csv",
          mediaType: "text/csv",
          bytes: new Uint8Array([1, 2]),
        },
      },
      capability,
    );
    await dispatchTasks(
      "tasks.complete",
      {
        id: "task-1",
        completion: {
          fileName: "large.csv",
          mediaType: "text/csv",
          size: 5_000_000,
          unavailableReason: "文件已直接下载",
        },
      },
      capability,
    );
    expect(capability.create).toHaveBeenCalledWith({ title: "导出报表", retryable: true });
    expect(capability.update).toHaveBeenCalledWith("task-1", { progress: 42.5 });
    expect(capability.complete).toHaveBeenCalledWith(
      "task-1",
      expect.objectContaining({ fileName: "report.csv", mediaType: "text/csv" }),
    );
    expect(capability.complete).toHaveBeenCalledWith(
      "task-1",
      expect.objectContaining({ size: 5_000_000, unavailableReason: "文件已直接下载" }),
    );
  });

  it.each([
    ["tasks.create", { input: { title: "导出", sourceAppId: "other" } }],
    ["tasks.update", { id: "../task", input: { progress: 10 } }],
    ["tasks.update", { id: "task-1", input: { progress: 101 } }],
    [
      "tasks.complete",
      { id: "task-1", completion: { fileName: "../secret.csv", bytes: new Uint8Array() } },
    ],
    [
      "tasks.complete",
      {
        id: "task-1",
        completion: { fileName: "x.csv", mediaType: "bad", bytes: new Uint8Array() },
      },
    ],
    ["tasks.list", { options: { limit: 101 } }],
    ["tasks.list", { options: { status: "queued" } }],
    ["tasks.complete", { id: "task-1", completion: { fileName: "large.csv", size: 5 } }],
    ["tasks.open", { id: "task-1", appId: "other" }],
  ] as const)("rejects invalid %s input", async (method, params) => {
    await expect(
      Promise.resolve().then(() => dispatchTasks(method, params, tasks())),
    ).rejects.toMatchObject({
      code: "INVALID_ARGUMENT",
      status: 400,
    });
  });

  it("rejects unavailable capability and excessive transfer bytes", async () => {
    await expect(
      Promise.resolve().then(() => dispatchTasks("tasks.list", {}, undefined)),
    ).rejects.toMatchObject({
      code: "NOT_SUPPORTED",
    });
    await expect(
      Promise.resolve().then(() =>
        dispatchTasks(
          "tasks.complete",
          {
            id: "task-1",
            completion: {
              fileName: "huge.csv",
              bytes: new Uint8Array(16 * 1024 * 1024 + 1),
            },
          },
          tasks(),
        ),
      ),
    ).rejects.toMatchObject({ code: "INVALID_ARGUMENT", status: 400 });
  });
});
