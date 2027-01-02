import { ref, type Ref } from "vue";
import type {
  StorageBatchOperation,
  StorageListEntry,
  StorageService,
  StorageSetOptions,
} from "@desktop/contracts";
import {
  clearAccountData,
  replaceAccountData,
  snapshotJson,
  type AccountStorageEntry,
  type StorageIdentity,
  type StorageJson,
} from "@desktop/storage";
import { createDesktopStorageApi } from "./api";
import type { DesktopStorageMutation, DesktopStorageSyncState } from "./types";

const FORBIDDEN_KEYS = new Set(["mistyberry-desktop-session"]);
const MAX_BATCH_SIZE = 200;
const BASE_RETRY_MS = 1_500;
const MAX_RETRY_MS = 30_000;

export interface DesktopStorageCoordinatorOptions {
  identity: () => Pick<StorageIdentity, "accountId" | "environmentId"> | undefined;
  api?: ReturnType<typeof createDesktopStorageApi>;
  onHydrated?: () => Promise<void> | void;
  onError?: (error: unknown) => void;
}

export interface DesktopStorageCoordinator {
  state: Ref<DesktopStorageSyncState>;
  pendingCount: Ref<number>;
  lastSyncedAt: Ref<string | null>;
  lastError: Ref<string>;
  hydrateOnLogin(owner?: Pick<StorageIdentity, "accountId" | "environmentId">): Promise<boolean>;
  reloadFromServer(): Promise<boolean>;
  createSyncedStorage(appId: string, base: StorageService): StorageService;
  clearApp(appId: string, base?: StorageService): Promise<void>;
  clearAll(): Promise<void>;
  flush(): Promise<void>;
  reset(): void;
}

function shouldSkipServerSync(appId: string, key: string): boolean {
  if (FORBIDDEN_KEYS.has(key)) return true;
  if (appId === "__desktop__" && key === "permissions") return true;
  return false;
}

function mutationTargetKey(mutation: DesktopStorageMutation): string | null {
  if (mutation.type === "set" || mutation.type === "remove") {
    return `${mutation.appId}\u0000${mutation.key}`;
  }
  return null;
}

function toJsonValue(value: unknown): StorageJson {
  return snapshotJson(value) as StorageJson;
}

export function formatStorageBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KiB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MiB`;
}

export function useDesktopStorageCoordinator(
  options: DesktopStorageCoordinatorOptions,
): DesktopStorageCoordinator {
  const api =
    options.api ?? createDesktopStorageApi(() => options.identity()?.environmentId ?? "unknown");

  const state = ref<DesktopStorageSyncState>("idle");
  const pendingCount = ref(0);
  const lastSyncedAt = ref<string | null>(null);
  const lastError = ref("");

  let epoch = 0;
  let queue: DesktopStorageMutation[] = [];
  let inFlight: Promise<void> | undefined;
  let retryTimer: ReturnType<typeof setTimeout> | undefined;
  let retryAttempt = 0;

  function clearRetryTimer() {
    if (retryTimer !== undefined) {
      clearTimeout(retryTimer);
      retryTimer = undefined;
    }
  }

  function updatePendingCount() {
    pendingCount.value = queue.length;
  }

  function enqueue(mutations: DesktopStorageMutation[]) {
    if (!mutations.length) return;
    for (const item of mutations) {
      if (item.type === "clearAccount") {
        queue = [item];
        continue;
      }
      if (item.type === "clearApp") {
        queue = queue.filter((existing) => existing.appId !== item.appId);
        queue.push(item);
        continue;
      }
      const key = mutationTargetKey(item);
      if (key) {
        const index = queue.findIndex((existing) => mutationTargetKey(existing) === key);
        if (index >= 0) {
          queue.splice(index, 1);
        }
      }
      queue.push(item);
    }
    updatePendingCount();
    clearRetryTimer();
    void drain();
  }

  async function drain(): Promise<void> {
    if (inFlight) return inFlight;
    if (!queue.length) return;
    const currentEpoch = epoch;
    const owner = options.identity();
    if (!owner) return;

    const run = (async () => {
      state.value = "syncing";
      while (queue.length > 0 && currentEpoch === epoch) {
        const batch = queue.splice(0, MAX_BATCH_SIZE);
        updatePendingCount();
        try {
          const response = await api.mutate(batch);
          if (currentEpoch !== epoch) return;
          lastSyncedAt.value = response.updatedAt;
          lastError.value = "";
          retryAttempt = 0;
        } catch (error) {
          if (currentEpoch !== epoch) return;
          const message = error instanceof Error ? error.message : "同步到服务器失败";
          lastError.value = message;
          state.value = "error";
          options.onError?.(error);
          const status =
            error && typeof error === "object" && "status" in error
              ? Number((error as { status?: unknown }).status)
              : 0;
          // 4xx validation/quota errors won't recover on blind retry; keep state visible.
          if (status >= 400 && status < 500 && status !== 408 && status !== 429) {
            return;
          }
          // Re-queue failed items that weren't superseded by newer writes while in flight.
          const hasClearAccount = queue.some((item) => item.type === "clearAccount");
          if (!hasClearAccount) {
            const supersededKeys = new Set(
              queue.map((item) => mutationTargetKey(item)).filter((k): k is string => k !== null),
            );
            const clearedApps = new Set(
              queue.filter((item) => item.type === "clearApp").map((item) => item.appId),
            );
            const retryItems = batch.filter((item) => {
              if (item.type === "clearApp" && clearedApps.has(item.appId)) return false;
              const target = mutationTargetKey(item);
              if (target && (supersededKeys.has(target) || clearedApps.has(item.appId))) {
                return false;
              }
              return true;
            });
            queue.unshift(...retryItems);
            updatePendingCount();
          }
          retryAttempt += 1;
          const delay = Math.min(BASE_RETRY_MS * 2 ** (retryAttempt - 1), MAX_RETRY_MS);
          clearRetryTimer();
          retryTimer = setTimeout(() => {
            retryTimer = undefined;
            void drain();
          }, delay);
          return;
        }
      }
      if (currentEpoch === epoch && queue.length === 0) {
        state.value = "synced";
      }
    })();

    const tracked = run.finally(() => {
      if (inFlight === tracked) inFlight = undefined;
    });
    inFlight = tracked;
    return tracked;
  }

  async function hydrateOnLogin(owner = options.identity()): Promise<boolean> {
    if (!owner) return false;
    const currentEpoch = epoch;
    clearRetryTimer();
    state.value = "loading";
    lastError.value = "";
    try {
      const snapshot = await api.fetchSnapshot();
      if (currentEpoch !== epoch) return false;
      const entries: AccountStorageEntry[] = [];
      for (const entry of snapshot.entries) {
        if (shouldSkipServerSync(entry.appId, entry.key)) continue;
        entries.push({
          appId: entry.appId,
          key: entry.key,
          value: entry.value,
          revision: entry.revision,
          expiresAt: entry.expiresAt ?? null,
        });
      }
      await replaceAccountData(owner, entries);
      if (currentEpoch !== epoch) return false;
      lastSyncedAt.value = snapshot.updatedAt ?? new Date().toISOString();
      state.value = queue.length > 0 ? "syncing" : "synced";
      return true;
    } catch (error) {
      if (currentEpoch !== epoch) return false;
      const message =
        error instanceof Error ? error.message : "从服务器加载应用数据失败，已保留本地缓存";
      lastError.value = message;
      state.value = "error";
      options.onError?.(error);
      return false;
    }
  }

  async function reloadFromServer(): Promise<boolean> {
    const owner = options.identity();
    if (!owner) return false;
    const ok = await hydrateOnLogin(owner);
    if (ok) await options.onHydrated?.();
    return ok;
  }

  function resolveExpiresAt(setOptions?: StorageSetOptions): number | null {
    if (!setOptions || setOptions.ttlMs === undefined || setOptions.ttlMs === null) return null;
    if (!Number.isFinite(setOptions.ttlMs) || setOptions.ttlMs <= 0) return null;
    return Date.now() + setOptions.ttlMs;
  }

  function createSyncedStorage(appId: string, base: StorageService): StorageService {
    return {
      get: <T = unknown>(key: string) => base.get<T>(key),
      list: <T = unknown>(listOptions?: Parameters<StorageService["list"]>[0]) =>
        base.list<T>(listOptions) as Promise<{
          items: StorageListEntry<T>[];
          cursor: string | null;
        }>,
      status: () => base.status(),
      onChange: base.onChange ? (listener) => base.onChange!(listener) : undefined,
      dispose: base.dispose ? () => base.dispose!() : undefined,
      async set(key: string, value: unknown, setOptions?: StorageSetOptions) {
        const result = await base.set(key, value, setOptions);
        if (!shouldSkipServerSync(appId, key)) {
          enqueue([
            {
              type: "set",
              appId,
              key,
              value: toJsonValue(value),
              expiresAt: resolveExpiresAt(setOptions),
            },
          ]);
        }
        return result;
      },
      async remove(key: string, removeOptions?: Parameters<StorageService["remove"]>[1]) {
        const result = await base.remove(key, removeOptions);
        if (!shouldSkipServerSync(appId, key)) {
          enqueue([{ type: "remove", appId, key }]);
        }
        return result;
      },
      async clear() {
        await base.clear();
        if (appId === "__desktop__") {
          enqueue([{ type: "clearApp", appId }]);
        } else {
          enqueue([{ type: "clearApp", appId }]);
        }
      },
      async batch(operations: StorageBatchOperation[]) {
        await base.batch(operations);
        const mutations: DesktopStorageMutation[] = [];
        for (const operation of operations) {
          if (shouldSkipServerSync(appId, operation.key)) continue;
          if (operation.type === "set") {
            mutations.push({
              type: "set",
              appId,
              key: operation.key,
              value: toJsonValue(operation.value),
              expiresAt: resolveExpiresAt(operation),
            });
          } else if (operation.type === "remove") {
            mutations.push({
              type: "remove",
              appId,
              key: operation.key,
            });
          }
        }
        if (mutations.length > 0) enqueue(mutations);
      },
    };
  }

  async function clearApp(appId: string, base?: StorageService): Promise<void> {
    if (base) await base.clear();
    enqueue([{ type: "clearApp", appId }]);
    await flush();
  }

  async function clearAll(): Promise<void> {
    const owner = options.identity();
    if (!owner) return;
    await clearAccountData(owner);
    enqueue([{ type: "clearAccount", appId: "__desktop__" }]);
    await flush();
  }

  async function flush(): Promise<void> {
    clearRetryTimer();
    while (inFlight || queue.length > 0) {
      if (inFlight) await inFlight;
      if (queue.length > 0 && !inFlight) await drain();
      if (!inFlight && state.value === "error") break;
    }
  }

  function reset(): void {
    epoch += 1;
    clearRetryTimer();
    queue = [];
    updatePendingCount();
    inFlight = undefined;
    retryAttempt = 0;
    lastSyncedAt.value = null;
    lastError.value = "";
    state.value = "idle";
  }

  return {
    state,
    pendingCount,
    lastSyncedAt,
    lastError,
    hydrateOnLogin,
    reloadFromServer,
    createSyncedStorage,
    clearApp,
    clearAll,
    flush,
    reset,
  };
}
