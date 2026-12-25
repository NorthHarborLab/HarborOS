import { storageDatabaseName, type StorageIdentity } from "./namespace";
interface Pending {
  owner: symbol;
  resolve(value: unknown): void;
  reject(reason: unknown): void;
  timer: ReturnType<typeof setTimeout>;
}
interface Pool {
  worker: Worker;
  owners: Set<symbol>;
  pending: Map<number, Pending>;
  sequence: number;
  error?: Error;
}
const pools = new Map<string, Pool>();
function unavailable(message: string) {
  return Object.assign(new Error(message), { code: "STORAGE_UNAVAILABLE" });
}
function rejectPending(pool: Pool, reason: Error, owner?: symbol) {
  for (const [id, item] of pool.pending) {
    if (owner && item.owner !== owner) continue;
    clearTimeout(item.timer);
    pool.pending.delete(id);
    item.reject(reason);
  }
}
/** A single SQLite/WASM worker per account and environment, with independently disposable leases. */
export function acquireStorageWorker(identity: StorageIdentity) {
  const boundIdentity = { ...identity };
  const key = storageDatabaseName(boundIdentity);
  let pool = pools.get(key);
  if (!pool) {
    const worker = new Worker(new URL("./sqlite-worker.ts", import.meta.url), {
      type: "module",
      name: "desktop-storage",
    });
    pool = { worker, owners: new Set(), pending: new Map(), sequence: 0 };
    pools.set(key, pool);
    const current = pool;
    const fail = () => {
      current.error = unavailable("Persistent storage worker is unavailable");
      rejectPending(current, current.error);
    };
    worker.onerror = fail;
    worker.onmessageerror = fail;
    worker.onmessage = ({
      data,
    }: MessageEvent<{
      id: number;
      ok: boolean;
      result?: unknown;
      error?: { code?: string; message?: string };
    }>) => {
      const item = current.pending.get(data.id);
      if (!item) return;
      clearTimeout(item.timer);
      current.pending.delete(data.id);
      if (data.ok) item.resolve(data.result);
      else
        item.reject(
          Object.assign(new Error(data.error?.message ?? "Storage request failed"), {
            code: data.error?.code ?? "STORAGE_ERROR",
          }),
        );
    };
  }
  const current = pool,
    owner = Symbol(key);
  current.owners.add(owner);
  let disposed = false;
  return {
    call(method: string, params: unknown[] = []): Promise<unknown> {
      if (disposed) return Promise.reject(unavailable("Storage service disposed"));
      if (current.error) return Promise.reject(current.error);
      if (current.pending.size >= 256)
        return Promise.reject(unavailable("Too many pending storage requests"));
      return new Promise((resolve, reject) => {
        const id = ++current.sequence;
        const timer = setTimeout(() => {
          current.pending.delete(id);
          reject(unavailable("Persistent storage worker timed out"));
        }, 10_000);
        current.pending.set(id, { owner, resolve, reject, timer });
        try {
          current.worker.postMessage({ id, identity: boundIdentity, method, params });
        } catch (reason) {
          clearTimeout(timer);
          current.pending.delete(id);
          reject(reason);
        }
      });
    },
    dispose() {
      if (disposed) return;
      disposed = true;
      rejectPending(current, unavailable("Storage service disposed"), owner);
      current.owners.delete(owner);
      if (current.owners.size) return;
      current.worker.onmessage = null;
      current.worker.onerror = null;
      current.worker.onmessageerror = null;
      current.worker.terminate();
      if (pools.get(key) === current) pools.delete(key);
    },
  };
}
export function storageWorkerStats() {
  return {
    workers: pools.size,
    leases: [...pools.values()].reduce((n, pool) => n + pool.owners.size, 0),
    pending: [...pools.values()].reduce((n, pool) => n + pool.pending.size, 0),
  };
}
