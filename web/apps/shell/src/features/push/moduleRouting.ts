import { canOpenApp, type AppManifest } from "@desktop/core";
// Push topics are subscriptions shared across apps, independent of internal actions.
function subscribes(running: AppManifest, installed: AppManifest, permission: string) {
  return [running, installed].every(
    (app) => app.permissions.includes(permission) || app.optionalPermissions?.includes(permission),
  );
}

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
  const { installed } = options;
  const appScoped = /^app\.([^.]+)(?:\..+)?$/u.exec(options.resource);
  if (appScoped) {
    return options.running.id === appScoped[1] && installed.id === appScoped[1];
  }
  const resource = options.permissionResource ?? options.resource;
  let actions = options.permissionAction ? [options.permissionAction] : ["read", "list"];
  if (options.resource === "audit.export") {
    // Export jobs share a transport resource, but their personal/system permissions do not.
    if (!options.permissionResource) {
      return (
        options.replay === true &&
        ["audit.event/export", "audit.system/export"].some((permission) =>
          subscribes(options.running, installed, permission),
        )
      );
    }
    actions = [options.permissionAction ?? "export"];
  }
  return actions.some((action) => subscribes(options.running, installed, `${resource}/${action}`));
}
