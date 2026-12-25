import type {
  DesktopCreateTerminalTicketInput,
  DesktopHostTerminal,
  DesktopHostTerminalMethod,
  DesktopTerminalTicket,
} from "@desktop/contracts";

const defined = <T extends object>(value: T): T =>
  Object.fromEntries(Object.entries(value).filter(([, item]) => item !== undefined)) as T;

export interface DesktopHostTerminalClient extends DesktopHostTerminal {
  createTicket(input: DesktopCreateTerminalTicketInput): Promise<DesktopTerminalTicket>;
}

export function createHostTerminalClient(
  call: <T>(method: DesktopHostTerminalMethod, params: object, timeoutMs?: number) => Promise<T>,
): DesktopHostTerminalClient {
  const createTerminalTicket = (input: DesktopCreateTerminalTicketInput) =>
    call<DesktopTerminalTicket>(
      "hostTerminal.createTerminalTicket",
      { input: defined({ ...input }) },
      30_000,
    );
  return {
    remoteHosts: () => call("hostTerminal.remoteHosts", {}),
    secretOptions: () => call("hostTerminal.secretOptions", {}),
    createRemoteHost: (input) =>
      call("hostTerminal.createRemoteHost", { input: defined({ ...input }) }),
    updateRemoteHost: (id, input) =>
      call("hostTerminal.updateRemoteHost", { id, input: defined({ ...input }) }),
    deleteRemoteHost: (id, version) =>
      call("hostTerminal.deleteRemoteHost", version === undefined ? { id } : { id, version }),
    probeRemoteHost: (id, input) =>
      call(
        "hostTerminal.probeRemoteHost",
        input === undefined ? { id } : { id, input: defined({ ...input }) },
        30_000,
      ),
    createTerminalTicket,
    createTicket: createTerminalTicket,
  };
}
