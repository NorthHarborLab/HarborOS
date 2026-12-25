import type { AppManifest } from "@desktop/core";
import { canOpenApp } from "@desktop/core";

export function canUseModulePermission(
  app: AppManifest,
  current: AppManifest | undefined,
  permissions: readonly string[],
  permission?: string,
): boolean {
  // The legacy SDK supplies an action name. The OS grants access to the application.
  void permission;
  return !!current && canOpenApp(app, permissions) && canOpenApp(current, permissions);
}

/** Resolve notification scope from both trusted manifests, never from iframe parameters. */
export function notificationModuleId(
  app: AppManifest,
  current: AppManifest | undefined,
  permissions: readonly string[],
  action: "read" | "mark-read" = "read",
): string {
  const permission = `notification.inbox/${action}`;
  if (
    !current ||
    !canOpenApp(app, permissions) ||
    !canOpenApp(current, permissions) ||
    !permissions.includes(permission)
  )
    throw new Error("没有访问通知的权限");
  if (app.notificationScope === "inbox") {
    if (
      current.notificationScope !== "inbox" ||
      !canUseModulePermission(app, current, permissions, permission)
    )
      throw new Error("收件箱访问权限已撤销");
    return "";
  }
  return app.id;
}
