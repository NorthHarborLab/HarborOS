import type { DesktopSudo, DesktopSudoMethod } from "@desktop/contracts";

export function createSudoClient(
  call: <T>(method: DesktopSudoMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopSudo {
  return {
    status: () => call("sudo.status", {}),
    requestElevation: (reason) =>
      call("sudo.requestElevation", reason === undefined ? {} : { reason }, 5 * 60_000),
    revoke: () => call("sudo.revoke", {}),
  };
}
