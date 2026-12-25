import type { LocalStorageEngine, StorageEngineStatus, StoredCacheEntry } from "./types";

const DB_VERSION = 1;
const STORE_NAME = "entries";

function dbNameFor(accountId: string): string {
  return `harbor-os-cache:${accountId}`;
}

export function supportsIndexedDb(): boolean {
  return (
    typeof globalThis.indexedDB !== "undefined" &&
    globalThis.indexedDB !== null &&
    typeof globalThis.indexedDB.open === "function"
  );
}

function idbRequest<T>(req: IDBRequest<T>): Promise<T> {
  return new Promise<T>((resolve, reject) => {
    req.onsuccess = () => resolve(req.result);
    req.onerror = () => reject(req.error ?? new Error("IndexedDB request failed"));
  });
}

function openDb(accountId: string): Promise<IDBDatabase> {
  return new Promise<IDBDatabase>((resolve, reject) => {
    const req = globalThis.indexedDB.open(dbNameFor(accountId), DB_VERSION);
    req.onupgradeneeded = () => {
      const db = req.result;
      if (!db.objectStoreNames.contains(STORE_NAME)) {
        const store = db.createObjectStore(STORE_NAME, { keyPath: ["appId", "key"] });
        store.createIndex("by_app", "appId", { unique: false });
      }
    };
    req.onsuccess = () => resolve(req.result);
    req.onerror = () => reject(req.error ?? new Error("Failed to open IndexedDB"));
    req.onblocked = () => reject(new Error("IndexedDB blocked by another tab"));
  });
}

/**
 * 兼容纯 HTTP LAN IP (!window.isSecureContext) 的 IndexedDB 事务引擎。
 * 在 HTTPS 或 localhost 下 OPFS SQLite 可用时优先使用 SQLite WASM Worker；
 * 在纯 HTTP IP 调试访问时无缝切换至本引擎，并配合服务器端实时双写保证跨浏览器一致。
 */
export function createIndexedDbEngine(
  accountId: string,
  reason = "OPFS SQLite unavailable in this context; using IndexedDB cache",
): LocalStorageEngine {
  let dbPromise: Promise<IDBDatabase> | null = openDb(accountId);

  async function withStore<T>(
    mode: IDBTransactionMode,
    fn: (store: IDBObjectStore) => Promise<T>,
  ): Promise<T> {
    if (!dbPromise) {
      dbPromise = openDb(accountId);
    }
    const db = await dbPromise;
    return new Promise<T>((resolve, reject) => {
      const tx = db.transaction(STORE_NAME, mode);
      const store = tx.objectStore(STORE_NAME);
      let outcome: T;
      let err: unknown;
      tx.oncomplete = () => resolve(outcome);
      tx.onerror = () => reject(err ?? tx.error ?? new Error("IndexedDB transaction failed"));
      tx.onabort = () => reject(err ?? tx.error ?? new Error("IndexedDB transaction aborted"));
      fn(store).then(
        (val) => {
          outcome = val;
        },
        (caught) => {
          err = caught;
          try {
            tx.abort();
          } catch {
            // Already settled
          }
          reject(caught);
        },
      );
    });
  }

  return {
    kind: "indexeddb",
    status(): StorageEngineStatus {
      return { engine: "indexeddb", persistent: true, reason };
    },
    getAll() {
      return withStore("readonly", async (store) => {
        const rows = await idbRequest(store.getAll() as IDBRequest<StoredCacheEntry[]>);
        return rows ?? [];
      });
    },
    set(appId, key, valueJson, revision, updatedAtMs) {
      return withStore("readwrite", async (store) => {
        await idbRequest(store.put({ appId, key, valueJson, revision, updatedAtMs } satisfies StoredCacheEntry));
      });
    },
    remove(appId, key) {
      return withStore("readwrite", async (store) => {
        await idbRequest(store.delete([appId, key]));
      });
    },
    replaceAll(entries) {
      return withStore("readwrite", async (store) => {
        await idbRequest(store.clear());
        for (const item of entries) {
          store.put({
            appId: item.appId,
            key: item.key,
            valueJson: item.valueJson,
            revision: item.revision,
            updatedAtMs: item.updatedAtMs,
          } satisfies StoredCacheEntry);
        }
      });
    },
    deleteApp(appId) {
      return withStore("readwrite", async (store) => {
        const index = store.index("by_app");
        const keys = await idbRequest(index.getAllKeys(IDBKeyRange.only(appId)));
        for (const k of keys) {
          store.delete(k);
        }
      });
    },
    clearAll() {
      return withStore("readwrite", async (store) => {
        await idbRequest(store.clear());
      });
    },
    dispose() {
      if (dbPromise) {
        void dbPromise.then((db) => db.close()).catch(() => undefined);
        dbPromise = null;
      }
    },
  };
}

export function createMemoryEngine(reason = "Browser persistent storage unavailable"): LocalStorageEngine {
  const map = new Map<string, StoredCacheEntry>();
  const keyOf = (appId: string, key: string) => `${appId}\u0000${key}`;
  return {
    kind: "memory",
    status: () => ({ engine: "memory", persistent: false, reason }),
    async getAll() {
      return [...map.values()];
    },
    async set(appId, key, valueJson, revision, updatedAtMs) {
      map.set(keyOf(appId, key), { appId, key, valueJson, revision, updatedAtMs });
    },
    async remove(appId, key) {
      map.delete(keyOf(appId, key));
    },
    async replaceAll(entries) {
      map.clear();
      for (const item of entries) {
        map.set(keyOf(item.appId, item.key), { ...item });
      }
    },
    async deleteApp(appId) {
      for (const [k, v] of map) {
        if (v.appId === appId) {
          map.delete(k);
        }
      }
    },
    async clearAll() {
      map.clear();
    },
    dispose() {
      map.clear();
    },
  };
}
