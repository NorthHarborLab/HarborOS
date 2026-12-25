import type { DesktopHostLadder, DesktopHostLadderMethod } from "@desktop/contracts";
export function createHostLadderClient(
  call: <T>(method: DesktopHostLadderMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopHostLadder {
  return {
    evaluate: (input) => call("hostLadder.evaluate", input, 30000),
    refreshSchedule: () => call("hostLadder.refreshSchedule", {}),
    updateRefreshSchedule: (input) => call("hostLadder.updateRefreshSchedule", { input }),
    validate: (input) => call("hostLadder.validate", input, 30000),
    importSet: (input) => call("hostLadder.importSet", input, 30000),
    refreshSet: (input) => call("hostLadder.refreshSet", input, 30000),
    dnsPreview: (input) => call("hostLadder.dnsPreview", input, 30000),
    dnsTest: (input) => call("hostLadder.dnsTest", input, 30000),
    state: () => call("hostLadder.state", {}),
    snapshot: () => call("hostLadder.snapshot", {}),
    connections: () => call("hostLadder.connections", {}),
    logs: () => call("hostLadder.logs", {}),
    save: (input) => call("hostLadder.save", input),
    importNodes: (input) => call("hostLadder.importNodes", input, 60000),
    remove: (input) => call("hostLadder.remove", input),
    preview: (version) => call("hostLadder.preview", { version }),
    control: (input) => call("hostLadder.control", input, 60000),
    disconnect: (id) => call("hostLadder.disconnect", { id }),
    test: (id) => call("hostLadder.test", { id }, 15000),
  };
}
