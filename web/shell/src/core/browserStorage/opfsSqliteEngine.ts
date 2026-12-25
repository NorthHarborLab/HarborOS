import type { LocalStorageEngine, StorageEngineStatus, StoredCacheEntry } from "./types";

interface PendingCall {
  resolve: (value: unknown) => void;
  reject: (reason: Error) => void;
}

/**
 * 在安全上下文（HTTPS 或 localhost）下检查是否可使用单线程 OPFS SAHPool SQLite WASM。
 * 无需 SharedArrayBuffer 或 COOP/COEP 响应头，因此不会破坏 :82 跨源 .hpkg 沙箱 iframe 嵌入。
 */
export function canTryOpfsSqlite(): boolean {
  return (
    typeof window !== "undefined" &&
    Boolean(window.isSecureContext) &&
    typeof Worker !== "undefined" &&
    typeof navigator !== "undefined" &&
    typeof navigator.storage?.getDirectory === "function"
  );
}

/**
 * 通过独立 Web Worker 挂载 @sqlite.org/sqlite-wasm OPFS SAHPool 持久化引擎。
 */
export async function tryCreateOpfsSqliteEngine(accountId: string): Promise<LocalStorageEngine | null> {
  if (!canTryOpfsSqlite()) {
    return null;
  }

  let worker: Worker;
  try {
    worker = new Worker(new URL("./sqliteWorker.ts", import.meta.url), { type: "module" });
  } catch {
    return null;
  }

  let seq = 0;
  const pending = new Map<number, PendingCall>();

  worker.onmessage = (event: MessageEvent<{ id: number; ok: boolean; result?: unknown; error?: string }>) => {
    const entry = pending.get(event.data.id);
    if (!entry) {
      return;
    }
    pending.delete(event.data.id);
    if (event.data.ok) {
      entry.resolve(event.data.result);
    } else {
      entry.reject(new Error(event.data.error ?? "OPFS SQLite error"));
    }
  };

  worker.onerror = () => {
    for (const [, call] of pending) {
      call.reject(new Error("SQLite worker crashed"));
    }
    pending.clear();
  };

  function call<T>(method: string, args: unknown[] = []): Promise<T> {
    return new Promise<T>((resolve, reject) => {
      const id = ++seq;
      const timer = setTimeout(() => {
        pending.delete(id);
        reject(new Error(`OPFS SQLite timeout: ${method}`));
      }, 10000);
      pending.set(id, {
        resolve: (val) => {
          clearTimeout(timer);
          resolve(val as T);
        },
        reject: (err) => {
          clearTimeout(timer);
          reject(err);
        },
      });
      worker.postMessage({ id, accountId, method, args });
    });
  }

  try {
    await call("init");
  } catch {
    worker.terminate();
    return null;
  }

  return {
    kind: "opfs-sqlite",
    status(): StorageEngineStatus {
      return {
        engine: "opfs-sqlite",
        persistent: true,
        reason: "SQLite WASM (OPFS SAHPool) active",
      };
    },
    getAll: () => call<StoredCacheEntry[]>("getAll"),
    set: (appId, key, valueJson, revision, updatedAtMs) =>
      call<void>("set", [appId, key, valueJson, revision, updatedAtMs]),
    remove: (appId, key) => call<void>("remove", [appId, key]),
    replaceAll: (entries) => call<void>("replaceAll", [entries]),
    deleteApp: (appId) => call<void>("deleteApp", [appId]),
    clearAll: () => call<void>("clearAll"),
    dispose() {
      for (const [, p] of pending) {
        p.reject(new Error("SQLite engine disposed"));
      }
      pending.clear();
      worker.terminate();
    },
  };
}
