import type { StorageService } from "@desktop/contracts";
import {
  isTaskActive,
  isTaskTerminal,
  type ServerTaskProvider,
  type ServerTaskDownload,
  type ServerTaskResource,
  type UnifiedTask,
} from "./models";

const HIDDEN_KEY = "server-task-hidden:v1";
const PAGE_SIZE = 100;

export interface ServerTaskService {
  items(): UnifiedTask[];
  historyTotal(): number;
  hasMoreHistory(): boolean;
  loadMoreHistory(): Promise<void>;
  refresh(resource?: ServerTaskResource): Promise<void>;
  detail(task: UnifiedTask): Promise<UnifiedTask>;
  cancel(task: UnifiedTask): Promise<void>;
  download(task: UnifiedTask, format?: string): Promise<void>;
  hide(ids?: readonly string[]): Promise<void>;
  restoreHidden(): Promise<void>;
  permissionsChanged(): Promise<void>;
  subscribe(listener: () => void): () => void;
  dispose(): void;
}

export function createServerTaskService(options: {
  storage: StorageService;
  providers: readonly ServerTaskProvider[];
  permissions(): readonly string[];
}): ServerTaskService {
  const listeners = new Set<() => void>();
  const activeCache = new Map<ServerTaskResource, UnifiedTask[]>();
  const historyCache = new Map<ServerTaskResource, UnifiedTask[]>();
  const historyTotals = new Map<ServerTaskResource, number>();
  const refreshVersions = new Map<ServerTaskResource, number>();
  const historyVersions = new Map<ServerTaskResource, number>();
  const hidden = new Set<string>();
  let authorizationEpoch = 0;
  let disposed = false;
  let deletePoll: ReturnType<typeof setTimeout> | undefined;
  let initialized: Promise<void> | undefined;

  function activeProviders(): ServerTaskProvider[] {
    const permissions = options.permissions();
    return options.providers.filter((provider) => permissions.includes(provider.permission));
  }

  function initialize(): Promise<void> {
    if (initialized) return initialized;
    initialized = options.storage.get<string[]>(HIDDEN_KEY).then((stored) => {
      if (stored?.value && Array.isArray(stored.value))
        for (const id of stored.value) if (typeof id === "string") hidden.add(id);
    });
    return initialized;
  }

  function notify(): void {
    for (const listener of listeners) listener();
  }

  async function loadActive(
    provider: ServerTaskProvider,
    current: () => boolean,
  ): Promise<UnifiedTask[] | undefined> {
    const rows: UnifiedTask[] = [];
    let offset = 0;
    for (;;) {
      const page = await provider.list(offset, PAGE_SIZE, "active");
      if (!current()) return;
      rows.push(...page.items);
      offset += page.items.length;
      if (page.items.length === 0 || offset >= page.total) break;
    }
    return rows;
  }

  async function loadFirstHistory(
    provider: ServerTaskProvider,
    current: () => boolean,
  ): Promise<{ items: UnifiedTask[]; total: number } | undefined> {
    const page = await provider.list(0, PAGE_SIZE, "history");
    if (!current()) return;
    return page;
  }

  async function refresh(resource?: ServerTaskResource): Promise<void> {
    await initialize();
    if (disposed) return;
    const expectedEpoch = authorizationEpoch;
    const providers = activeProviders().filter(
      (provider) => resource === undefined || provider.resource === resource,
    );
    const results = await Promise.allSettled(
      providers.map(async (provider) => {
        const expectedRefresh = nextVersion(refreshVersions, provider.resource);
        nextVersion(historyVersions, provider.resource);
        const current = () =>
          !disposed &&
          expectedEpoch === authorizationEpoch &&
          expectedRefresh === refreshVersions.get(provider.resource);
        try {
          // 删除可能在两次读取之间完成，先读活动列表，避免快速完成的任务从两页同时漏掉。
          const activeRequest = loadActive(provider, current);
          if (provider.resource === "storage.local-delete") await activeRequest;
          const [active, history] = await Promise.all([
            activeRequest,
            loadFirstHistory(provider, current),
          ]);
          if (!current() || !active || !history) return;
          activeCache.set(provider.resource, active);
          historyCache.set(provider.resource, history.items);
          historyTotals.set(provider.resource, history.total);
        } catch (error) {
          if (!current()) return;
          if (accessFailure(error)) clearProvider(provider.resource);
          throw error;
        }
      }),
    );
    if (disposed || expectedEpoch !== authorizationEpoch) return;
    if (resource === undefined) {
      const allowed = new Set(activeProviders().map((provider) => provider.resource));
      for (const key of activeCache.keys()) if (!allowed.has(key)) activeCache.delete(key);
      for (const key of historyCache.keys()) if (!allowed.has(key)) historyCache.delete(key);
      for (const key of historyTotals.keys()) if (!allowed.has(key)) historyTotals.delete(key);
    }
    if (resource === undefined || resource === "storage.local-delete") {
      clearTimeout(deletePoll);
      if (
        activeCache.get("storage.local-delete")?.length &&
        activeProviders().some((p) => p.resource === "storage.local-delete")
      ) {
        deletePoll = setTimeout(
          () => void refresh("storage.local-delete").catch(() => undefined),
          1000,
        );
      }
    }
    notify();
    const failures = results.filter((result) => result.status === "rejected");
    const failure = failures[0];
    if (failure?.status === "rejected") throw failure.reason;
  }

  function provider(task: UnifiedTask): ServerTaskProvider {
    if (task.resource === "local") throw new Error("本地任务不属于服务器任务提供器");
    const match = activeProviders().find((item) => item.resource === task.resource);
    if (!match) throw forbidden();
    return match;
  }

  async function detail(task: UnifiedTask): Promise<UnifiedTask> {
    const current = provider(task);
    const expectedEpoch = authorizationEpoch;
    const expectedRefresh = refreshVersions.get(current.resource);
    const expectedHistory = historyVersions.get(current.resource);
    let item: UnifiedTask;
    try {
      item = await current.detail(task.businessId);
    } catch (error) {
      if (expectedEpoch !== authorizationEpoch)
        throw new DOMException("任务权限已更新", "AbortError");
      if (accessFailure(error)) {
        clearProvider(current.resource);
        notify();
      }
      throw error;
    }
    if (
      disposed ||
      expectedEpoch !== authorizationEpoch ||
      expectedRefresh !== refreshVersions.get(current.resource) ||
      expectedHistory !== historyVersions.get(current.resource) ||
      provider(task) !== current
    )
      throw new DOMException("任务权限已更新", "AbortError");
    const wasActive = (activeCache.get(current.resource) ?? []).some(
      (entry) => entry.id === item.id,
    );
    const target =
      isTaskActive(item) || (!item.statusReadable && wasActive) ? activeCache : historyCache;
    const other = target === activeCache ? historyCache : activeCache;
    const rows = target.get(current.resource) ?? [];
    const index = rows.findIndex((entry) => entry.id === item.id);
    if (index >= 0) rows.splice(index, 1, item);
    else rows.unshift(item);
    target.set(current.resource, rows);
    other.set(
      current.resource,
      (other.get(current.resource) ?? []).filter((entry) => entry.id !== item.id),
    );
    notify();
    return item;
  }

  async function cancel(task: UnifiedTask): Promise<void> {
    const current = provider(task);
    if (!task.canCancel || !current.cancel) throw forbidden();
    try {
      await current.cancel(task.businessId);
    } catch (error) {
      if (accessFailure(error)) {
        clearProvider(current.resource);
        notify();
      }
      throw error;
    }
    await refresh(current.resource);
  }

  async function download(task: UnifiedTask, format?: string): Promise<void> {
    const current = provider(task);
    const expectedEpoch = authorizationEpoch;
    if (!task.canDownload || !current.download) throw forbidden();
    let downloads: ServerTaskDownload[];
    try {
      downloads = await current.download(task.businessId, format);
    } catch (error) {
      if (expectedEpoch !== authorizationEpoch)
        throw new DOMException("任务权限已更新", "AbortError");
      if (accessFailure(error)) {
        clearProvider(current.resource);
        notify();
      }
      throw error;
    }
    if (disposed || expectedEpoch !== authorizationEpoch || provider(task) !== current)
      throw new DOMException("任务权限已更新", "AbortError");
    for (const item of downloads) saveDownload(item.blob, item.fileName);
  }

  async function hide(ids?: readonly string[]): Promise<void> {
    await initialize();
    const selected = ids
      ? items().filter((task) => ids.includes(task.id))
      : items().filter(isTaskTerminal);
    for (const task of selected) {
      if (!isTaskTerminal(task)) throw new Error("只有状态可见的已结束服务器任务可以清理");
      hidden.add(task.id);
    }
    await options.storage.set(HIDDEN_KEY, [...hidden], { ttlMs: null });
    notify();
  }

  async function permissionsChanged(): Promise<void> {
    authorizationEpoch += 1;
    activeCache.clear();
    historyCache.clear();
    historyTotals.clear();
    notify();
    await refresh();
  }

  async function restoreHidden(): Promise<void> {
    await initialize();
    hidden.clear();
    await options.storage.remove(HIDDEN_KEY);
    notify();
  }

  function items(): UnifiedTask[] {
    const unique = new Map<string, UnifiedTask>();
    for (const task of [...activeCache.values(), ...historyCache.values()].flat())
      if (!hidden.has(task.id) && !unique.has(task.id)) unique.set(task.id, task);
    return [...unique.values()].sort((left, right) =>
      (right.createdAt ?? "").localeCompare(left.createdAt ?? ""),
    );
  }

  function historyTotal(): number {
    return [...historyTotals.values()].reduce((sum, value) => sum + value, 0);
  }

  function hasMoreHistory(): boolean {
    return activeProviders().some(
      (provider) =>
        (historyCache.get(provider.resource)?.length ?? 0) <
        (historyTotals.get(provider.resource) ?? 0),
    );
  }

  async function loadMoreHistory(): Promise<void> {
    await initialize();
    const expectedEpoch = authorizationEpoch;
    const providers = activeProviders().filter(
      (provider) =>
        (historyCache.get(provider.resource)?.length ?? 0) <
        (historyTotals.get(provider.resource) ?? 0),
    );
    const results = await Promise.allSettled(
      providers.map(async (provider) => {
        const expectedRefresh = refreshVersions.get(provider.resource);
        const expectedHistory = nextVersion(historyVersions, provider.resource);
        const current = [...(historyCache.get(provider.resource) ?? [])];
        const isCurrent = () =>
          !disposed &&
          expectedEpoch === authorizationEpoch &&
          expectedRefresh === refreshVersions.get(provider.resource) &&
          expectedHistory === historyVersions.get(provider.resource);
        let page;
        try {
          page = await provider.list(current.length, PAGE_SIZE, "history");
        } catch (error) {
          if (!isCurrent()) return;
          if (accessFailure(error)) clearProvider(provider.resource);
          throw error;
        }
        if (!isCurrent()) return;
        historyCache.set(provider.resource, [...current, ...page.items]);
        historyTotals.set(provider.resource, page.total);
      }),
    );
    if (disposed || expectedEpoch !== authorizationEpoch) return;
    notify();
    const failure = results.find((result) => result.status === "rejected");
    if (failure?.status === "rejected") throw failure.reason;
  }

  return {
    items,
    historyTotal,
    hasMoreHistory,
    loadMoreHistory,
    refresh,
    detail,
    cancel,
    download,
    hide,
    restoreHidden,
    permissionsChanged,
    subscribe(listener) {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    dispose() {
      disposed = true;
      clearTimeout(deletePoll);
      authorizationEpoch += 1;
      listeners.clear();
      activeCache.clear();
      historyCache.clear();
      historyTotals.clear();
      refreshVersions.clear();
      historyVersions.clear();
    },
  };

  function clearProvider(resource: ServerTaskResource): void {
    activeCache.delete(resource);
    historyCache.delete(resource);
    historyTotals.delete(resource);
  }

  function nextVersion(map: Map<ServerTaskResource, number>, resource: ServerTaskResource): number {
    const value = (map.get(resource) ?? 0) + 1;
    map.set(resource, value);
    return value;
  }
}

function forbidden(): Error {
  return Object.assign(new Error("当前没有执行此任务操作的权限"), {
    code: "FORBIDDEN",
    status: 403,
  });
}

function accessFailure(error: unknown): boolean {
  return Boolean(
    error &&
    typeof error === "object" &&
    "status" in error &&
    (error.status === 401 || error.status === 403),
  );
}

function saveDownload(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  try {
    const anchor = document.createElement("a");
    anchor.href = url;
    anchor.download = fileName;
    anchor.rel = "noopener";
    anchor.click();
  } finally {
    window.setTimeout(() => URL.revokeObjectURL(url), 0);
  }
}
