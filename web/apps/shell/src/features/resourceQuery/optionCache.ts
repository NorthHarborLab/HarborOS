interface CachedValue {
  value: unknown;
  expires: number;
  bytes: number;
}
interface PendingValue {
  controller: AbortController;
  promise: Promise<unknown>;
  waiters: number;
  finished: boolean;
}

const cancelled = () => new DOMException("下拉项读取已取消，请重新打开筛选", "AbortError");

/** Host-only cache for complete option resolutions, never ordinary business list queries. */
export function createOptionCache(
  options: {
    capacity?: number;
    ttlMs?: number;
    now?: () => number;
  } = {},
) {
  const capacity = Math.max(1, Math.min(128, options.capacity ?? 128));
  const ttl = Math.max(1, Math.min(60_000, options.ttlMs ?? 60_000));
  const now = options.now ?? Date.now;
  const values = new Map<string, CachedValue>();
  const pending = new Map<string, PendingValue>();
  let revision = 0;
  let bytes = 0;
  const statistics = {
    hits: 0,
    misses: 0,
    coalesced: 0,
    failures: 0,
    evictions: 0,
    invalidations: 0,
  };

  function remove(key: string) {
    const existing = values.get(key);
    if (existing) bytes -= existing.bytes;
    values.delete(key);
  }
  function clear() {
    revision++;
    statistics.invalidations++;
    values.clear();
    bytes = 0;
    for (const item of pending.values()) item.controller.abort();
    pending.clear();
  }
  async function read<T>(
    key: string,
    signal: AbortSignal,
    load: (signal: AbortSignal) => Promise<T>,
  ): Promise<T> {
    if (signal.aborted) throw cancelled();
    const epoch = revision;
    const cached = values.get(key);
    if (cached && cached.expires > now()) {
      statistics.hits++;
      values.delete(key);
      values.set(key, cached);
      await Promise.resolve();
      if (signal.aborted || revision !== epoch) throw cancelled();
      return structuredClone(cached.value) as T;
    }
    remove(key);
    let shared = pending.get(key);
    if (shared) statistics.coalesced++;
    else {
      statistics.misses++;
      // Bound in-flight cardinality as well as retained entries.
      if (pending.size >= capacity) throw new Error("下拉项读取繁忙，请稍后重试");
      const controller = new AbortController();
      const created: PendingValue = {
        controller,
        waiters: 0,
        finished: false,
        promise: Promise.resolve().then(async () => {
          try {
            const result = await load(controller.signal);
            if (revision !== epoch || controller.signal.aborted) throw cancelled();
            const size = new TextEncoder().encode(key + JSON.stringify(result)).byteLength;
            if (size <= 1_048_576) {
              for (const [oldKey, value] of values) if (value.expires <= now()) remove(oldKey);
              while (values.size >= capacity || bytes + size > 8_388_608) {
                const oldest = values.keys().next().value;
                if (oldest === undefined) break;
                remove(oldest);
                statistics.evictions++;
              }
              values.set(key, {
                value: structuredClone(result),
                expires: now() + ttl,
                bytes: size,
              });
              bytes += size;
            }
            return result;
          } catch (error) {
            statistics.failures++;
            throw error;
          } finally {
            created.finished = true;
            if (pending.get(key) === created) pending.delete(key);
          }
        }),
      };
      pending.set(key, created);
      shared = created;
    }
    const item = shared;
    item.waiters++;
    return new Promise<T>((resolve, reject) => {
      let settled = false;
      const finish = (error?: unknown, result?: unknown) => {
        if (settled) return;
        settled = true;
        signal.removeEventListener("abort", abort);
        item.controller.signal.removeEventListener("abort", abort);
        item.waiters--;
        if (!item.waiters && !item.finished) {
          if (pending.get(key) === item) pending.delete(key);
          item.controller.abort();
        }
        if (error !== undefined) reject(error);
        else resolve(structuredClone(result) as T);
      };
      const abort = () => finish(cancelled());
      signal.addEventListener("abort", abort, { once: true });
      item.controller.signal.addEventListener("abort", abort, { once: true });
      item.promise.then(
        (result) => finish(revision !== epoch ? cancelled() : undefined, result),
        (error: unknown) => finish(error),
      );
      if (signal.aborted || item.controller.signal.aborted) abort();
    });
  }
  return {
    read,
    clear,
    stats: () => ({ ...statistics, entries: values.size, pending: pending.size, bytes }),
  };
}
export type OptionCache = ReturnType<typeof createOptionCache>;
