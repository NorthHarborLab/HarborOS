import { canOpenApp, type AppManifest } from "@desktop/core";
import { canUseModulePermission } from "../desktop/moduleAccess";

export function canReceiveResourceChange(options: {
  running: AppManifest;
  installed: AppManifest | undefined;
  permissions: readonly string[];
  resource: string;
  permissionResource?: string;
  permissionAction?: string;
  replay?: boolean;
}): boolean {
  if (
    !options.installed ||
    !canOpenApp(options.running, options.permissions) ||
    !canOpenApp(options.installed, options.permissions)
  )
    return false;
  const resource = options.permissionResource ?? options.resource;
  let actions = options.permissionAction ? [options.permissionAction] : ["read", "list"];
  if (options.resource === "audit.export") {
    // Export jobs share a transport resource, but their personal/system permissions do not.
    if (!options.permissionResource) {
      return (
        options.replay === true &&
        ["audit.event/export", "audit.system/export"].some((permission) =>
          canUseModulePermission(
            options.running,
            options.installed,
            options.permissions,
            permission,
          ),
        )
      );
    }
    actions = [options.permissionAction ?? "export"];
  }
  return actions.some((action) =>
    canUseModulePermission(
      options.running,
      options.installed,
      options.permissions,
      `${resource}/${action}`,
    ),
  );
}
