import type { DesktopHostMonitor, DesktopHostMonitorMethod } from "@desktop/contracts";

const defined = <T extends object>(value: T): T =>
  Object.fromEntries(Object.entries(value).filter(([, item]) => item !== undefined)) as T;

export function createHostMonitorClient(
  call: <T>(method: DesktopHostMonitorMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopHostMonitor {
  return {
    snapshot: (query) =>
      call("hostMonitor.snapshot", query === undefined ? {} : { query: defined({ ...query }) }),
    history: (seconds) =>
      call("hostMonitor.history", seconds === undefined ? {} : { seconds }),
    processDetail: (pid) => call("hostMonitor.processDetail", { pid }),
    terminateProcess: (pid, input) =>
      call(
        "hostMonitor.terminateProcess",
        input === undefined ? { pid } : { pid, input: defined({ ...input }) },
        30_000,
      ),
    setProcessPriority: (pid, input) =>
      call("hostMonitor.setProcessPriority", { pid, input: defined({ ...input }) }, 30_000),
    startupItems: () => call("hostMonitor.startupItems", {}),
    toggleStartup: (unitName, input) =>
      call("hostMonitor.toggleStartup", { unitName, input: defined({ ...input }) }, 60_000),
  };
}
