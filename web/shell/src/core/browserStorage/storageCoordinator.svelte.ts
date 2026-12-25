import { kernelApi, type DesktopStorageEntryDto } from "../api";
import { createIndexedDbEngine, createMemoryEngine, supportsIndexedDb } from "./indexedDbEngine";
import { tryCreateOpfsSqliteEngine } from "./opfsSqliteEngine";
import type {
  AppStorageUsageRow,
  LocalStorageEngine,
  StorageEngineStatus,
  StorageMutationItem,
  StoredCacheEntry,
  SyncStatus,
} from "./types";

export type { AppStorageUsageRow } from "./types";

const MAX_BATCH_SIZE = 150;
const BASE_RETRY_MS = 1500;
const MAX_RETRY_MS = 30000;

function composeKey(appId: string, key: string): string {
  return `${appId}::${key}`;
}

function byteLength(text: string): number {
  return new TextEncoder().encode(text).byteLength;
}

/**
 * 双层浏览器存储与服务端实时双写协调器：
 * - 优先使用 @sqlite.org/sqlite-wasm OPFS SAHPool（HTTPS / localhost）；
 * - 在纯 HTTP LAN IP (!window.isSecureContext) 自动无缝回退至 IndexedDB 事务引擎；
 * - 登录时先瞬时读取本地缓存，再从服务器拉取最新权威快照对齐（换浏览器/换 IP 风格与数据完全一致）；
 * - 任何修改先写本地浏览器数据库再实时批量同步至服务器 os_core.db (desktop_storage)。
 */
class DesktopStorageCoordinator {
  private entries = $state<Record<string, StoredCacheEntry>>({});
  private engine: LocalStorageEngine | null = null;
  private accountId: string | null = null;
  private channel: BroadcastChannel | null = null;
  private queue: StorageMutationItem[] = [];
  private inFlight: Promise<void> | null = null;
  private retryTimer: ReturnType<typeof setTimeout> | undefined;
  private retryCount = 0;
  private epoch = 0;
  private listeners = new Set<(appId: string, key: string) => void>();

  loaded = $state(false);
  engineStatus = $state<StorageEngineStatus>({ engine: "memory", persistent: false });
  syncStatus = $state<SyncStatus>("idle");
  pendingCount = $state(0);
  lastSyncedAtMs = $state<number | null>(null);
  lastError = $state("");

  private readonly visibilityHandler = () => {
    if (typeof document !== "undefined" && document.visibilityState === "visible" && this.accountId) {
      void this.syncFromServer();
    }
  };

  private readonly focusHandler = () => {
    if (this.accountId && this.queue.length === 0) {
      void this.syncFromServer();
    }
  };

  subscribe(listener: (appId: string, key: string) => void): () => void {
    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
    };
  }

  private emitChange(appId: string, key: string, broadcast = true): void {
    for (const fn of this.listeners) {
      fn(appId, key);
    }
    if (broadcast && this.channel) {
      try {
        this.channel.postMessage({ appId, key });
      } catch {
        // Best-effort cross-tab signal
      }
    }
  }

  private setMapFromRows(rows: readonly StoredCacheEntry[]): void {
    const next: Record<string, StoredCacheEntry> = {};
    for (const row of rows) {
      next[composeKey(row.appId, row.key)] = row;
    }
    this.entries = next;
  }

  private async ensureEngine(accountId: string): Promise<LocalStorageEngine> {
    if (this.engine && this.accountId === accountId) {
      return this.engine;
    }
    this.disposeEngine();
    this.accountId = accountId;

    let selected = await tryCreateOpfsSqliteEngine(accountId);
    if (!selected) {
      selected = supportsIndexedDb()
        ? createIndexedDbEngine(
            accountId,
            typeof window !== "undefined" && window.isSecureContext
              ? "OPFS SQLite unavailable; using IndexedDB"
              : "Plain HTTP IP context (!isSecureContext); using IndexedDB cache",
          )
        : createMemoryEngine();
    }
    this.engine = selected;
    this.engineStatus = selected.status();

    if (typeof BroadcastChannel !== "undefined") {
      try {
        this.channel = new BroadcastChannel(`harbor-os-storage:${accountId}`);
        this.channel.onmessage = () => {
          void this.reloadLocalIntoMemory();
        };
      } catch {
        this.channel = null;
      }
    }

    if (typeof window !== "undefined") {
      window.addEventListener("focus", this.focusHandler);
      document.addEventListener("visibilitychange", this.visibilityHandler);
    }

    return selected;
  }

  private disposeEngine(): void {
    if (this.channel) {
      this.channel.close();
      this.channel = null;
    }
    if (typeof window !== "undefined") {
      window.removeEventListener("focus", this.focusHandler);
      document.removeEventListener("visibilitychange", this.visibilityHandler);
    }
    this.engine?.dispose();
    this.engine = null;
  }

  private async reloadLocalIntoMemory(): Promise<void> {
    if (!this.engine) {
      return;
    }
    try {
      const rows = await this.engine.getAll();
      this.setMapFromRows(rows);
      this.emitChange("*", "*", false);
    } catch {
      // Ignore read glitch
    }
  }

  /**
   * 登录后启动双层缓存：先瞬时挂载本地 SQLite/IndexedDB 缓存，再拉取服务端快照覆盖并通知 UI。
   */
  async hydrateForAccount(accountId: string, onServerUpdated?: () => void): Promise<void> {
    const myEpoch = ++this.epoch;
    this.syncStatus = "hydrating";
    this.lastError = "";

    const engine = await this.ensureEngine(accountId);
    if (myEpoch !== this.epoch) {
      return;
    }

    // 1. Instant local read for zero-flash hydration
    try {
      const cached = await engine.getAll();
      if (myEpoch === this.epoch && cached.length > 0) {
        this.setMapFromRows(cached);
        this.loaded = true;
        onServerUpdated?.();
      }
    } catch {
      // Proceed to server pull
    }

    // 2. Pull authoritative snapshot from kernel SQLite
    const synced = await this.syncFromServer();
    if (myEpoch === this.epoch) {
      this.loaded = true;
      if (synced) {
        onServerUpdated?.();
      }
    }
  }

  async syncFromServer(): Promise<boolean> {
    const engine = this.engine;
    const myEpoch = this.epoch;
    if (!engine) {
      return false;
    }
    if (this.queue.length > 0 || this.inFlight) {
      return false;
    }

    try {
      const res = await kernelApi.getStorage();
      if (myEpoch !== this.epoch) {
        return false;
      }
      const rows: StoredCacheEntry[] = res.entries.map((item: DesktopStorageEntryDto) => ({
        appId: item.appId,
        key: item.key,
        valueJson: item.valueJson,
        revision: item.revision,
        updatedAtMs: item.updatedAtMs,
      }));
      await engine.replaceAll(rows);
      this.setMapFromRows(rows);
      this.lastSyncedAtMs = Date.now();
      this.lastError = "";
      this.syncStatus = this.queue.length > 0 ? "syncing" : "synced";
      this.emitChange("*", "*", false);
      return true;
    } catch (err) {
      if (myEpoch !== this.epoch) {
        return false;
      }
      this.lastError = err instanceof Error ? err.message : "Failed to sync from server";
      this.syncStatus = "offline";
      return false;
    }
  }

  /**
   * 仅供单元测试或初始化注入使用。
   */
  hydrate(rows: readonly DesktopStorageEntryDto[]): void {
    this.setMapFromRows(rows);
    this.loaded = true;
  }

  clear(): void {
    this.epoch += 1;
    clearTimeout(this.retryTimer);
    this.retryTimer = undefined;
    this.queue = [];
    this.pendingCount = 0;
    this.inFlight = null;
    this.retryCount = 0;
    this.entries = {};
    this.loaded = false;
    this.lastError = "";
    this.syncStatus = "idle";
    this.lastSyncedAtMs = null;
    this.disposeEngine();
    this.accountId = null;
  }

  readRaw(appId: string, key: string): string | null {
    return this.entries[composeKey(appId, key)]?.valueJson ?? null;
  }

  readJson<T>(appId: string, key: string, fallback: T): T {
    const raw = this.readRaw(appId, key);
    if (!raw) {
      return fallback;
    }
    try {
      return JSON.parse(raw) as T;
    } catch {
      return fallback;
    }
  }

  listByPrefix<T>(appId: string, prefix: string): Array<{ key: string; value: T; revision: number; updatedAtMs: number }> {
    const needle = `${appId}::${prefix}`;
    const result: Array<{ key: string; value: T; revision: number; updatedAtMs: number }> = [];
    for (const [ck, entry] of Object.entries(this.entries)) {
      if (!ck.startsWith(needle)) {
        continue;
      }
      try {
        result.push({
          key: entry.key,
          value: JSON.parse(entry.valueJson) as T,
          revision: entry.revision,
          updatedAtMs: entry.updatedAtMs,
        });
      } catch {
        // Skip corrupt entry
      }
    }
    return result.sort((a, b) => (a.key < b.key ? -1 : a.key > b.key ? 1 : 0));
  }

  async writeJson(appId: string, key: string, value: unknown | null): Promise<void> {
    const serialized = value === null ? null : JSON.stringify(value);
    await this.mutateBatch([{ appId, key, valueJson: serialized }]);
  }

  async mutateBatch(items: readonly StorageMutationItem[]): Promise<void> {
    if (items.length === 0) {
      return;
    }
    const now = Date.now();
    const copy = { ...this.entries };

    for (const item of items) {
      const ck = composeKey(item.appId, item.key);
      if (item.valueJson === null) {
        delete copy[ck];
        if (this.engine) {
          void this.engine.remove(item.appId, item.key).catch(() => undefined);
        }
      } else {
        const rev = (copy[ck]?.revision ?? 0) + 1;
        const nextEntry: StoredCacheEntry = {
          appId: item.appId,
          key: item.key,
          valueJson: item.valueJson,
          revision: rev,
          updatedAtMs: now,
        };
        copy[ck] = nextEntry;
        if (this.engine) {
          void this.engine
            .set(item.appId, item.key, item.valueJson, rev, now)
            .catch(() => undefined);
        }
      }

      // Coalesce queued writes for the same (appId, key)
      const existingIdx = this.queue.findIndex((q) => q.appId === item.appId && q.key === item.key);
      if (existingIdx >= 0) {
        this.queue.splice(existingIdx, 1);
      }
      this.queue.push(item);
      this.emitChange(item.appId, item.key, true);
    }

    this.entries = copy;
    this.pendingCount = this.queue.length;
    clearTimeout(this.retryTimer);
    this.retryTimer = undefined;
    await this.drain();
  }

  private async drain(): Promise<void> {
    if (this.inFlight) {
      return this.inFlight;
    }
    if (this.queue.length === 0) {
      return;
    }
    const myEpoch = this.epoch;
    this.syncStatus = "syncing";

    const run = (async () => {
      while (this.queue.length > 0 && myEpoch === this.epoch) {
        const batch = this.queue.splice(0, MAX_BATCH_SIZE);
        this.pendingCount = this.queue.length;
        try {
          const res = await kernelApi.mutateStorage(batch);
          if (myEpoch !== this.epoch) {
            return;
          }
          this.lastSyncedAtMs = res.updatedAtMs;
          this.lastError = "";
          this.retryCount = 0;
        } catch (err) {
          if (myEpoch !== this.epoch) {
            return;
          }
          this.lastError = err instanceof Error ? err.message : "Sync failed";
          this.syncStatus = "error";
          // Re-queue unsuperseded items
          const superseded = new Set(this.queue.map((q) => composeKey(q.appId, q.key)));
          const retryItems = batch.filter((b) => !superseded.has(composeKey(b.appId, b.key)));
          this.queue.unshift(...retryItems);
          this.pendingCount = this.queue.length;
          this.retryCount += 1;
          const delay = Math.min(BASE_RETRY_MS * 2 ** (this.retryCount - 1), MAX_RETRY_MS);
          clearTimeout(this.retryTimer);
          this.retryTimer = setTimeout(() => {
            this.retryTimer = undefined;
            void this.drain();
          }, delay);
          return;
        }
      }
      if (myEpoch === this.epoch && this.queue.length === 0) {
        this.syncStatus = "synced";
      }
    })();

    this.inFlight = run.finally(() => {
      if (this.inFlight === run) {
        this.inFlight = null;
      }
    });
    return this.inFlight;
  }

  /**
   * 统计每个应用在双层缓存中占用的条目数与字节数。
   */
  inspectUsage(): AppStorageUsageRow[] {
    const map = new Map<string, { count: number; bytes: number }>();
    for (const entry of Object.values(this.entries)) {
      const prev = map.get(entry.appId) ?? { count: 0, bytes: 0 };
      prev.count += 1;
      prev.bytes += byteLength(entry.key) + byteLength(entry.valueJson);
      map.set(entry.appId, prev);
    }
    return [...map.entries()]
      .map(([appId, stats]) => ({ appId, count: stats.count, bytes: stats.bytes }))
      .sort((a, b) => b.bytes - a.bytes);
  }

  async clearApp(appId: string): Promise<void> {
    const keys = Object.values(this.entries)
      .filter((e) => e.appId === appId)
      .map((e) => ({ appId, key: e.key, valueJson: null }));
    if (this.engine) {
      await this.engine.deleteApp(appId).catch(() => undefined);
    }
    if (keys.length > 0) {
      await this.mutateBatch(keys);
    }
  }

  async rebuildLocalFromServer(): Promise<boolean> {
    if (this.engine) {
      await this.engine.clearAll().catch(() => undefined);
    }
    this.queue = [];
    this.pendingCount = 0;
    return this.syncFromServer();
  }

  purgeLocalApp(appId: string): void {
    const next = { ...this.entries };
    let changed = false;
    for (const [ck, entry] of Object.entries(next)) {
      if (entry.appId === appId) {
        delete next[ck];
        changed = true;
      }
    }
    if (changed) {
      this.entries = next;
      this.emitChange(appId, "*", true);
    }
    if (this.engine) {
      void this.engine.deleteApp(appId).catch(() => undefined);
    }
  }
}

export const desktopStorage = new DesktopStorageCoordinator();
