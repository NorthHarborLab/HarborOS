import { describe, expect, it } from "vitest";
import { clearModulePermissionCache, createModulePermissionCache } from "./moduleCache";

describe("moduleCache (MistyBerry no field-level RBAC)", () => {
  it("returns undefined snapshot because OS only enforces app & capability grants", async () => {
    const controller = new AbortController();
    const cache = createModulePermissionCache({
      storage: () => undefined,
      active: () => true,
      app: () => undefined,
      signal: controller.signal,
    });
    expect(cache.get()).toBeUndefined();
    expect(await cache.refresh()).toBeUndefined();
    await clearModulePermissionCache(undefined);
  });
});
