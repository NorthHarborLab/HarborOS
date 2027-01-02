import type { DesktopModulePermissionSnapshot, StorageService } from "@desktop/contracts";
import type { AppManifest } from "@desktop/core";

/**
 * MistyBerry 仅执行 OS 级软件开关与能力开关，不维护应用内字段级权限快照。
 */
export function createModulePermissionCache(_options: {
  storage(): StorageService | undefined;
  active(): boolean;
  app(): AppManifest | undefined;
  signal: AbortSignal;
  load?: (path: string) => Promise<unknown>;
}) {
  void _options;
  return {
    get: (): DesktopModulePermissionSnapshot | undefined => undefined,
    refresh: async (): Promise<DesktopModulePermissionSnapshot | undefined> => undefined,
  };
}

export async function clearModulePermissionCache(
  storage: StorageService | undefined,
): Promise<void> {
  if (!storage) return;
  const page = await storage.list({ prefix: "module-permissions:v1:", limit: 100 });
  if (!page.items.length) return;
  await storage.batch(page.items.map((item) => ({ type: "remove" as const, key: item.key })));
  if (page.cursor) await clearModulePermissionCache(storage);
}
