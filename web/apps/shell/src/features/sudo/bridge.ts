import type { DesktopSudo, DesktopSudoStatus } from "@desktop/contracts";

export interface SudoHostCoordinator {
  refreshStatus(signal?: AbortSignal): Promise<DesktopSudoStatus>;
  requestElevation(options?: {
    appName?: string;
    reason?: string;
    signal?: AbortSignal;
  }): Promise<DesktopSudoStatus>;
  revoke(signal?: AbortSignal): Promise<DesktopSudoStatus>;
}

export function createSudoBridge(options: {
  appName: string;
  signal: AbortSignal;
  active(): boolean;
  coordinator: SudoHostCoordinator;
}): DesktopSudo {
  function ensure(): void {
    if (options.signal.aborted || !options.active()) {
      throw Object.assign(new Error("桌面会话或模块连接已失效"), {
        code: "FORBIDDEN",
        status: 403,
      });
    }
  }

  return {
    async status() {
      ensure();
      const result = await options.coordinator.refreshStatus(options.signal);
      ensure();
      return result;
    },
    async requestElevation(reason) {
      ensure();
      const result = await options.coordinator.requestElevation({
        appName: options.appName,
        reason,
        signal: options.signal,
      });
      ensure();
      return result;
    },
    async revoke() {
      ensure();
      const result = await options.coordinator.revoke(options.signal);
      ensure();
      return result;
    },
  };
}
