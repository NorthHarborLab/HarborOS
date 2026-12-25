import { request } from "../auth/api";

/** Share account snapshot verification and loads across all module windows. */
export function createAccountPermissionCache() {
  let epoch = 0;
  const values = new Map<string, unknown>();
  const pending = new Map<string, Promise<unknown>>();
  return {
    clear() {
      epoch += 1;
      values.clear();
      pending.clear();
    },
    async load(path: string): Promise<unknown> {
      if (values.has(path)) return values.get(path);
      const expected = epoch;
      const inflight = pending.get(path);
      if (inflight) return inflight;
      const loading = request<unknown>(path)
        .then((value) => {
          if (expected !== epoch) throw new DOMException("权限版本已更新", "AbortError");
          values.set(path, value);
          return value;
        })
        .finally(() => {
          if (pending.get(path) === loading) pending.delete(path);
        });
      pending.set(path, loading);
      return loading;
    },
  };
}
