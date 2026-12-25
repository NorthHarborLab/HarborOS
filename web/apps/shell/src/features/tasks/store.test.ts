import { createPinia, setActivePinia } from "pinia";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { DesktopTask, DesktopTaskListOptions, DesktopTaskPage } from "@desktop/contracts";
import type { DesktopTaskService } from "./service";
import type { UnifiedTask } from "./models";
import type { ServerTaskService } from "./serverService";
import { useDesktopTaskStore } from "./store";

function task(id: string): DesktopTask {
  return {
    id,
    sourceAppId: "reports",
    title: id,
    detail: null,
    status: "completed",
    progress: 100,
    error: null,
    retryable: false,
    createdAt: "2026-10-13T00:00:00.000Z",
    updatedAt: "2026-10-13T00:00:00.000Z",
    completedAt: "2026-10-13T00:00:00.000Z",
    result: null,
  };
}

function service(list: (options?: DesktopTaskListOptions) => Promise<DesktopTaskPage>) {
  return {
    list,
    subscribe: vi.fn(() => () => undefined),
    open: vi.fn(async () => undefined),
    cancel: vi.fn(async () => undefined),
    registerCancellation: vi.fn(() => () => undefined),
    forSource: vi.fn(),
    interruptInstance: vi.fn(async () => undefined),
    clear: vi.fn(async () => undefined),
    clearHistory: vi.fn(async (): Promise<void> => undefined),
    dispose: vi.fn(async () => undefined),
  } satisfies DesktopTaskService;
}

function serverTask(id: string): UnifiedTask {
  return {
    id: `ai.job:${id}`,
    businessId: id,
    resource: "ai.job",
    sourceAppId: null,
    sourceLabel: "AI 任务",
    title: id,
    detail: null,
    status: "succeeded",
    rawStatus: "succeeded",
    statusLabel: "已完成",
    statusReadable: true,
    progress: 100,
    error: null,
    cancellationRequested: false,
    createdAt: "2026-10-15T00:00:00Z",
    updatedAt: "2026-10-15T00:01:00Z",
    completedAt: "2026-10-15T00:01:00Z",
    canCancel: false,
    canDownload: true,
    canOpen: true,
    details: [],
  };
}

function serverService(
  detail: ServerTaskService["detail"],
  rows: UnifiedTask[] = [],
): ServerTaskService {
  return {
    items: () => rows,
    historyTotal: () => 0,
    hasMoreHistory: () => false,
    loadMoreHistory: vi.fn(async () => undefined),
    refresh: vi.fn(async () => undefined),
    detail,
    cancel: vi.fn(async () => undefined),
    download: vi.fn(async () => undefined),
    hide: vi.fn(async () => undefined),
    restoreHidden: vi.fn(async () => undefined),
    permissionsChanged: vi.fn(async () => undefined),
    subscribe: vi.fn(() => () => undefined),
    dispose: vi.fn(),
  };
}

function deferred<T>(): { promise: Promise<T>; resolve(value: T): void } {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((done) => (resolve = done));
  return { promise, resolve };
}

describe("desktop task store", () => {
  beforeEach(() => setActivePinia(createPinia()));

  it("routes local upload cancellation to its existing local service", async () => {
    const running = { ...task("local-upload"), cancellable: true, status: "running" as const };
    const current = service(async () => ({ items: [running], cursor: null }));
    const remote = serverService(async (item) => item);
    const store = useDesktopTaskStore();
    store.bind(current, remote);
    await store.refresh();
    const item = store.allItems.find((entry) => entry.resource === "local")!;
    expect(item.canCancel).toBe(true);
    await store.cancel(item);
    expect(current.cancel).toHaveBeenCalledWith(running.id);
    expect(remote.cancel).not.toHaveBeenCalled();
  });

  it("loads every persisted history page", async () => {
    const list = vi.fn(async (options?: DesktopTaskListOptions) =>
      options?.cursor
        ? { items: [task("task-101")], cursor: null }
        : {
            items: Array.from({ length: 100 }, (_, index) => task(`task-${index + 1}`)),
            cursor: "next",
          },
    );
    const store = useDesktopTaskStore();
    store.bind(service(list));
    await store.refresh();
    expect(store.items).toHaveLength(101);
    expect(store.items.at(-1)?.id).toBe("task-101");
  });

  it("clears loading and ignores a stale page after unbinding", async () => {
    let resolve!: (page: DesktopTaskPage) => void;
    const pending = new Promise<DesktopTaskPage>((done) => (resolve = done));
    const store = useDesktopTaskStore();
    store.bind(service(() => pending));
    expect(store.loading).toBe(true);
    store.reset();
    expect(store.loading).toBe(false);
    resolve({ items: [task("stale")], cursor: null });
    await pending;
    await Promise.resolve();
    expect(store.items).toEqual([]);
  });

  it("refreshes after cleanup and exposes storage errors", async () => {
    const current = service(vi.fn(async () => ({ items: [task("record")], cursor: null })));
    const store = useDesktopTaskStore();
    store.bind(current);
    await store.refresh();
    await store.clearHistory("record");
    expect(current.clearHistory).toHaveBeenCalledWith(["record"]);
    current.clearHistory.mockRejectedValueOnce(new Error("清理失败"));
    await store.clearHistory();
    expect(store.error).toBe("清理失败");
    expect(store.cleaning).toBe(false);
  });

  it("ignores cleanup completion after the account binding changes", async () => {
    let reject!: (error: Error) => void;
    const pending = new Promise<void>((_resolve, fail) => (reject = fail));
    const current = service(async () => ({ items: [task("old")], cursor: null }));
    current.clearHistory.mockImplementationOnce(() => pending);
    const store = useDesktopTaskStore();
    store.bind(current);
    await store.refresh();
    const cleanup = store.clearHistory();
    store.bind(service(async () => ({ items: [task("new")], cursor: null })));
    await store.refresh();
    reject(new Error("旧账号清理失败"));
    await cleanup;
    expect(store.items.map((item) => item.id)).toEqual(["new"]);
    expect(store.error).toBe("");
    expect(store.cleaning).toBe(false);
  });

  it("keeps the newest detail selection and fences a closed request", async () => {
    const first = deferred<UnifiedTask>();
    const second = deferred<UnifiedTask>();
    const closing = deferred<UnifiedTask>();
    const current = serverService(
      vi.fn((task) => {
        if (task.businessId === "first") return first.promise;
        if (task.businessId === "second") return second.promise;
        return closing.promise;
      }),
    );
    const store = useDesktopTaskStore();
    store.bind(undefined, current);

    const loadingFirst = store.showDetails(serverTask("first"));
    const loadingSecond = store.showDetails(serverTask("second"));
    second.resolve({ ...serverTask("second"), detail: "newest" });
    await loadingSecond;
    first.resolve({ ...serverTask("first"), detail: "stale" });
    await loadingFirst;
    expect(store.selected?.businessId).toBe("second");
    expect(store.selected?.detail).toBe("newest");

    const loadingClosed = store.showDetails(serverTask("closed"));
    store.closeDetails();
    closing.resolve({ ...serverTask("closed"), detail: "late" });
    await loadingClosed;
    expect(store.selected).toBeUndefined();
    expect(store.detailsLoading).toBe(false);
  });

  it.each(["loadMoreHistory", "permissionsChanged"] as const)(
    "does not let stale %s completion overwrite a new account binding",
    async (operation) => {
      const pending = deferred<void>();
      const oldService = serverService(
        vi.fn(async (value) => value),
        [serverTask("old")],
      );
      vi.mocked(oldService[operation]).mockImplementation(() => pending.promise);
      const nextService = serverService(
        vi.fn(async (value) => value),
        [serverTask("new")],
      );
      const store = useDesktopTaskStore();
      store.bind(undefined, oldService);
      await store.refresh();

      const stale =
        operation === "loadMoreHistory"
          ? store.loadMoreServerHistory()
          : store.permissionsChanged();
      store.bind(undefined, nextService);
      await store.refresh();
      pending.resolve();
      await stale;

      expect(store.allItems.map((value) => value.businessId)).toEqual(["new"]);
      expect(store.error).toBe("");
      expect(store.loading).toBe(false);
    },
  );

  it("prevents duplicate cancellation requests while one is pending", async () => {
    const pending = deferred<void>();
    const current = serverService(vi.fn(async (value) => value));
    vi.mocked(current.cancel).mockImplementation(() => pending.promise);
    const store = useDesktopTaskStore();
    const running = {
      ...serverTask("running"),
      status: "running" as const,
      rawStatus: "processing",
      statusLabel: "运行中",
      progress: 50,
      completedAt: null,
      canCancel: true,
    };
    store.bind(undefined, current);
    await store.refresh();

    const first = store.cancel(running);
    const duplicate = store.cancel(running);
    expect(current.cancel).toHaveBeenCalledTimes(1);
    expect(store.isCancelling(running.id)).toBe(true);

    pending.resolve();
    await Promise.all([first, duplicate]);
    expect(store.isCancelling(running.id)).toBe(false);
  });
});
