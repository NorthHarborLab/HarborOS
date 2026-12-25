import type { DesktopHostLadder, LadderRuntime } from "@desktop/contracts";
import { canOpenApp, type AppManifest } from "@desktop/core";
import { request, requestStream } from "../auth/api";
import { canUseModulePermission } from "../desktop/moduleAccess";

export function canUseHostLadder(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  permission: string,
): boolean {
  return Boolean(
    installed &&
    running.hostLadder === true &&
    installed.hostLadder === true &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    canUseModulePermission(running, installed, permissions, "host.ladder/read") &&
    canUseModulePermission(running, installed, permissions, permission),
  );
}

type Action = "read" | "inspect" | "manage" | "network";
const base = "/api/host/ladder/";
export function createHostLadderBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  can(permission: string): boolean;
}): DesktopHostLadder {
  function check(action: Action) {
    if (options.signal.aborted || !options.active() || !options.can("host.ladder/" + action))
      throw Object.assign(new Error("分流权限已失效"), { status: 403, code: "FORBIDDEN" });
  }
  async function send<T>(
    action: Action,
    path: string,
    body?: object,
    method?: "GET" | "POST" | "PUT",
  ): Promise<T> {
    check(action);
    const result = await request<T>(base + path, {
      signal: options.signal,
      method: method ?? (body ? "POST" : "GET"),
      body: body ? JSON.stringify(body) : undefined,
    });
    check(action);
    return result;
  }
  let latest: LadderRuntime | undefined;
  let listening = false,
    lastRequest = 0;
  async function snapshot() {
    check("read");
    lastRequest = Date.now();
    if (!listening) {
      listening = true;
      void requestStream(base + "events", { signal: options.signal }, async (stream) => {
        const decoder = new TextDecoder();
        const reader = stream.getReader();
        let buffer = "";
        try {
          while (Date.now() - lastRequest < 8000) {
            const { done, value } = await reader.read();
            if (done) return;
            check("read");
            buffer += decoder.decode(value, { stream: true });
            if (buffer.length > 4194304) throw new Error("流量数据过大");
            let end = buffer.indexOf("\n\n");
            while (end >= 0) {
              const frame = buffer.slice(0, end);
              buffer = buffer.slice(end + 2);
              if (frame.startsWith("data: ")) {
                const data: LadderRuntime = JSON.parse(frame.slice(6));
                if (
                  !Array.isArray(data.connections) ||
                  typeof data.running !== "boolean" ||
                  typeof data.download !== "number"
                )
                  throw new Error("流量数据无效");
                latest = data;
              }
              end = buffer.indexOf("\n\n");
            }
          }
        } finally {
          await reader.cancel();
        }
      })
        .catch(() => {
          latest = undefined;
        })
        .finally(() => {
          listening = false;
          latest = undefined;
        });
    }
    return (
      latest ??
      (await send<Awaited<ReturnType<DesktopHostLadder["state"]>>>("read", "state")).runtime
    );
  }
  return {
    snapshot,
    evaluate: (input) => send("read", "policy/evaluate", input),
    refreshSchedule: () => send("read", "refresh-schedule"),
    updateRefreshSchedule: (input) => send("manage", "refresh-schedule", input, "PUT"),
    validate: (input) => send("read", "policy/validate", input),
    importSet: (input) => send("manage", "rule-sets/import", input),
    refreshSet: (input) => send("manage", "rule-sets/refresh", input),
    dnsPreview: (input) => send("read", "dns/preview", input),
    dnsTest: (input) => send("network", "dns/test", input),
    state: () => send("read", "state"),
    connections: () => send("inspect", "connections"),
    logs: () => send("inspect", "logs"),
    save: (input) => send("manage", "save", input),
    importNodes: (input) => send("manage", "import", input),
    remove: (input) => send("manage", "remove", input),
    preview: (version) => send("read", "preview", { version, action: "preview", pending: "" }),
    control: (input) => send("network", "control", input),
    disconnect: (id) => send("network", "disconnect", { version: 0, id }),
    test: (id) => send("manage", "test", { version: 0, id }),
  };
}
