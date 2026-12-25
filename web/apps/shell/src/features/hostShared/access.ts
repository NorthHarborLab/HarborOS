import { canOpenApp, type AppManifest } from "@desktop/core";
import { request } from "../auth/api";
import { requestUrl } from "../auth/requestUrl";
import { canUseModulePermission } from "../desktop/moduleAccess";

export interface HostAccess {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
}
export function hostAccess(
  capability: "hostGateway" | "hostLogs" | "hostBackup" | "hostDisks",
  resource: string,
) {
  return (
    running: AppManifest,
    installed: AppManifest | undefined,
    permissions: readonly string[],
    permission: string,
  ) =>
    Boolean(
      installed &&
      running[capability] === true &&
      installed[capability] === true &&
      canOpenApp(running, permissions) &&
      canOpenApp(installed, permissions) &&
      canUseModulePermission(running, installed, permissions, resource + "/read") &&
      canUseModulePermission(running, installed, permissions, permission),
    );
}

export function hostRequest(options: HostAccess, resource: string) {
  let busy = false;
  return async function send<T>(
    action: string,
    path: string,
    method: "GET" | "POST" | "PUT" | "DELETE",
    parse: (value: unknown) => T,
    body?: object,
    query?: object,
    isMutation = action !== "read",
  ) {
    function check() {
      if (options.signal.aborted || !options.active() || !options.can(resource + "/" + action))
        throw Object.assign(new Error("宿主机操作权限已撤销或会话失效"), {
          code: "FORBIDDEN",
          status: 403,
        });
    }
    check();
    if (isMutation && busy)
      throw Object.assign(new Error("操作正在提交，请稍候"), { code: "BUSY", status: 409 });
    if (isMutation) busy = true;
    try {
      const result = await request<T>(
        requestUrl(path, query),
        {
          method,
          signal: options.signal,
          body: body === undefined ? undefined : JSON.stringify(body),
        },
        (source) => parse(JSON.parse(source)),
      );
      check();
      return result;
    } finally {
      if (isMutation) busy = false;
    }
  };
}
