import { describe, expect, it, vi } from "vitest";
import type { DesktopTask, DesktopTasks } from "@desktop/contracts";
import { runDesktopTask } from "./frameworkTasks";

function baseTask(): DesktopTask {
  return {
    id: "task-1",
    sourceAppId: "reports",
    title: "导出",
    detail: null,
    status: "running",
    progress: null,
    error: null,
    retryable: false,
    createdAt: "2026-10-13T00:00:00.000Z",
    updatedAt: "2026-10-13T00:00:00.000Z",
    completedAt: null,
    result: null,
  };
}

function tasks(overrides: Partial<DesktopTasks> = {}): DesktopTasks {
  return {
    create: vi.fn(async () => baseTask()),
    update: vi.fn(async () => baseTask()),
    complete: vi.fn(async (): Promise<DesktopTask> => ({
      ...baseTask(),
      status: "completed",
    })),
    fail: vi.fn(async (): Promise<DesktopTask> => ({ ...baseTask(), status: "failed" })),
    list: vi.fn(async () => ({ items: [], cursor: null })),
    open: vi.fn(async () => undefined),
    ...overrides,
  };
}

describe("framework tasks", () => {
  it("records oversized generated files as unavailable metadata without transferring bytes", async () => {
    const capability = tasks();
    await expect(
      runDesktopTask(
        capability,
        { title: "导出" },
        async () => "done",
        async () => ({ fileName: "large.csv", bytes: new Uint8Array(4 * 1024 * 1024 + 1) }),
      ),
    ).resolves.toBe("done");
    expect(capability.complete).toHaveBeenCalledWith(
      "task-1",
      expect.objectContaining({
        fileName: "large.csv",
        size: 4 * 1024 * 1024 + 1,
        unavailableReason: expect.any(String),
      }),
    );
    expect(vi.mocked(capability.complete).mock.calls[0]?.[1]).not.toHaveProperty("bytes");
  });

  it("does not turn a successful operation into a failure when completion recording fails", async () => {
    const complete = vi.fn().mockRejectedValue(new Error("bridge closed"));
    const fail = vi.fn();
    const capability = tasks({ complete, fail });
    await expect(runDesktopTask(capability, { title: "同步" }, async () => 42)).resolves.toBe(42);
    expect(complete).toHaveBeenCalledOnce();
    expect(fail).not.toHaveBeenCalled();
  });

  it("preserves success when building completion metadata fails", async () => {
    const capability = tasks();
    await expect(
      runDesktopTask(
        capability,
        { title: "导出" },
        async () => "done",
        async () => {
          throw new Error("blob read failed");
        },
      ),
    ).resolves.toBe("done");
    expect(capability.update).toHaveBeenCalledWith(
      "task-1",
      expect.objectContaining({ detail: expect.any(String) }),
    );
    expect(capability.complete).toHaveBeenCalledWith("task-1", undefined);
    expect(capability.fail).not.toHaveBeenCalled();
  });

  it("rethrows the operation error when failure reporting also fails", async () => {
    const original = new Error("query failed");
    const fail = vi.fn().mockRejectedValue(new Error("bridge closed"));
    await expect(
      runDesktopTask(tasks({ fail }), { title: "导出", retryable: true }, async () => {
        throw original;
      }),
    ).rejects.toBe(original);
    expect(fail).toHaveBeenCalledWith("task-1", "query failed", true);
  });
});
