import type { createDesktopClient } from "@mistyberry/desktop-sdk";
import { LOG_ACTION, LOG_RESOURCE, MANAGE_ACTION } from "./definitions/permissions";
import type { InstallTarget } from "./definitions/types";

export function createLogsApi(client: ReturnType<typeof createDesktopClient>) {
  return {
    canRead: () => client.permissions.can(LOG_RESOURCE, LOG_ACTION),
    canManage: () => client.permissions.can(LOG_RESOURCE, MANAGE_ACTION),
    logs: client.hostLogs,
    elevate: (reason: string) => client.sudo.requestElevation(reason),
    open: (target: InstallTarget) => client.window.open(target),
  };
}

export type LogsApi = ReturnType<typeof createLogsApi>;

export function errorMessage(error: unknown, context: string) {
  return error instanceof Error && error.message ? context + " · " + error.message : context;
}
