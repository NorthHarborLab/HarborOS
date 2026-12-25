import type { DesktopHostFirewall, DesktopHostFirewallMethod } from "@desktop/contracts";

const defined = <T extends object>(value: T): T =>
  Object.fromEntries(Object.entries(value).filter(([, item]) => item !== undefined)) as T;

export function createHostFirewallClient(
  call: <T>(method: DesktopHostFirewallMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopHostFirewall {
  return {
    state: () => call("hostFirewall.state", {}),
    preview: (input) => call("hostFirewall.preview", { input: defined({ ...input }) }, 30_000),
    apply: (input) => call("hostFirewall.apply", { input: defined({ ...input }) }, 60_000),
    confirm: (rollbackToken) => call("hostFirewall.confirm", { rollbackToken }),
    rollback: (rollbackToken) =>
      call("hostFirewall.rollback", rollbackToken === undefined ? {} : { rollbackToken }, 30_000),
  };
}
