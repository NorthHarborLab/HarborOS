import type {
  DesktopModulePermissionSnapshot,
  DesktopResourceQuerySchema,
} from "@desktop/contracts";
import { request } from "../auth/api";
import { optionProviders, resolveQueryOptions } from "./optionSources";
import type { OptionPage } from "./optionSources";
import type { OptionCache } from "./optionCache";

export function createResourceQueryBridge(options: {
  snapshot?: () => DesktopModulePermissionSnapshot | undefined;
  signal: AbortSignal;
  active: () => boolean;
  can: (permission: string) => boolean;
  optionCache?: OptionCache;
  cacheScope?: () => string;
}) {
  function ensure(resource: string, action: string): void {
    if (options.signal.aborted || !options.active() || !options.can(`${resource}/${action}`))
      throw Object.assign(new Error("当前模块无权读取此资源的查询配置"), {
        code: "FORBIDDEN",
        status: 403,
      });
  }
  async function resolve<T>(key: string, load: (signal: AbortSignal) => Promise<T>): Promise<T> {
    const snapshot = options.snapshot?.();
    const scope = options.cacheScope?.();
    // A current permission snapshot is mandatory; never reuse options on unverified access.
    if (!snapshot || !scope || !options.optionCache) return load(options.signal);
    const fingerprint = JSON.stringify(snapshot);
    const result = await options.optionCache.read(
      JSON.stringify([scope, fingerprint, key]),
      options.signal,
      load,
    );
    if (scope !== options.cacheScope?.() || fingerprint !== JSON.stringify(options.snapshot?.()))
      throw new Error("查询权限已发生变化，请重新打开筛选");
    return result;
  }
  return {
    async optionSources() {
      ensure("identity.permission", "read");
      const result = await resolve("providers", () => optionProviders());
      ensure("identity.permission", "read");
      return result;
    },
    async schema(resource: string, action: string): Promise<DesktopResourceQuerySchema | null> {
      if (
        ![resource, action].every(
          (value) => value.length <= 150 && /^[a-z][a-z0-9._-]*$/.test(value),
        )
      )
        throw Object.assign(new Error("资源或操作无效"), { code: "INVALID_ARGUMENT", status: 400 });
      ensure(resource, action);
      const query = new URLSearchParams({ queryResource: resource, queryAction: action });
      const cached = options.snapshot?.();
      const response = cached
        ? {
            querySchema:
              cached.entries.find((entry) => entry.resource === resource && entry.action === action)
                ?.querySchema ?? null,
          }
        : await request<{ querySchema: DesktopResourceQuerySchema | null }>(
            `/api/identity/admin/access?${query}`,
            { signal: options.signal },
          );
      ensure(resource, action);
      const schema = response?.querySchema;
      if (schema === null) return null;
      if (
        !schema ||
        schema.resource !== resource ||
        schema.action !== action ||
        !Array.isArray(schema.fields) ||
        !schema.view ||
        !Array.isArray(schema.view.filters) ||
        !Array.isArray(schema.view.sortableFields) ||
        !Array.isArray(schema.view.defaultSort)
      )
        throw new Error("资源查询配置响应无效");
      const result = await resolve(`schema:${resource}/${action}`, (signal) =>
        resolveQueryOptions(schema, async (path) => {
          return request<OptionPage>(path, { signal });
        }),
      );
      ensure(resource, action);
      return result;
    },
  };
}
