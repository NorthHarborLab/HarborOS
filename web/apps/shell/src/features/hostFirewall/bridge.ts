import type { DesktopHostFirewall } from "@desktop/contracts";
import { canOpenApp, type AppManifest } from "@desktop/core";
import { request } from "../auth/api";
import { canUseModulePermission } from "../desktop/moduleAccess";
import {
  parseHostFirewallApply,
  parseHostFirewallConfirm,
  parseHostFirewallPreview,
  parseHostFirewallRollback,
  parseHostFirewallState,
} from "./json";

export function canUseHostFirewall(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  permission: string,
): boolean {
  return Boolean(
    installed &&
    running.hostFirewall === true &&
    installed.hostFirewall === true &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    canUseModulePermission(running, installed, permissions, "host.firewall/read") &&
    canUseModulePermission(running, installed, permissions, permission),
  );
}

export function createHostFirewallBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
}): DesktopHostFirewall {
  let saving = false;
  const permission = (action: "read" | "manage") => `host.firewall/${action}`;

  function requireAccess(action: "read" | "manage"): void {
    if (options.signal.aborted || !options.active() || !options.can(permission(action))) {
      throw Object.assign(new Error("没有宿主机防火墙操作权限，或模块权限已撤销"), {
        code: "FORBIDDEN",
        status: 403,
      });
    }
  }

  async function send<T>(
    action: "read" | "manage",
    path: string,
    method: "GET" | "POST",
    parse: (value: unknown) => T,
    body?: unknown,
    mutating = method !== "GET",
  ): Promise<T> {
    requireAccess(action);
    if (mutating && saving) {
      throw Object.assign(new Error("防火墙变更正在提交，请稍候"), {
        code: "BUSY",
        status: 409,
      });
    }
    if (mutating) saving = true;
    try {
      const result = await request<T>(
        path,
        {
          method,
          signal: options.signal,
          ...(body === undefined ? {} : { body: JSON.stringify(body) }),
        },
        (text) => parse(JSON.parse(text) as unknown),
      );
      requireAccess(action);
      return result;
    } finally {
      if (mutating) saving = false;
    }
  }

  return {
    state: () => send("read", "/api/host/firewall/state", "GET", parseHostFirewallState),
    preview: (input) =>
      send("read", "/api/host/firewall/preview", "POST", parseHostFirewallPreview, input, false),
    apply: (input) =>
      send("manage", "/api/host/firewall/apply", "POST", parseHostFirewallApply, input, true),
    confirm: (rollbackToken) =>
      send(
        "manage",
        "/api/host/firewall/confirm",
        "POST",
        parseHostFirewallConfirm,
        { rollbackToken },
        true,
      ),
    rollback: (rollbackToken) =>
      send(
        "manage",
        "/api/host/firewall/rollback",
        "POST",
        parseHostFirewallRollback,
        rollbackToken === undefined ? {} : { rollbackToken },
        true,
      ),
  };
}
