import type { DesktopMethod } from "@desktop/contracts";
import type { AppManifest } from "@desktop/core";

export function gridExportAccess(
  _app: AppManifest,
  _method: DesktopMethod,
): { action: string; resource: string } | undefined {
  void _app;
  void _method;
  return undefined;
}

/** MistyBerry 无字段级 RBAC 脱敏；默认允许导出当前表格可见字段。 */
export async function loadGridExportFields(_options: {
  app: AppManifest;
  installed: AppManifest | undefined;
  method: DesktopMethod;
  params: unknown;
  permissions: readonly string[];
  signal: AbortSignal;
}): Promise<string[]> {
  void _options;
  return [];
}
