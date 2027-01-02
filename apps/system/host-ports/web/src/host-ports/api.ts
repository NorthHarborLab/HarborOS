import { openAppIntent } from "@mistyberry/desktop-sdk";
import { HOST_PORTS_ACTIONS, HOST_PORTS_RESOURCE } from "./definitions/permissions";
import { buildDebugHttpEndpointIntent } from "./helpers";
import type {
  DesktopCreatePortPreviewTicketInput,
  DesktopHostPortProtocol,
  DesktopHostPortsList,
  DesktopHostPortsQuery,
  DesktopHostPortTerminateProcessInput,
  DesktopHostPortTerminateProcessResult,
  DesktopPortPreviewTicket,
  DesktopSudoStatus,
  HostPortsDesktopClient,
} from "./definitions/types";

export interface HostPortsModuleApi {
  canRead(): Promise<boolean>;
  canPreview(): Promise<boolean>;
  canManage(): Promise<boolean>;
  sudoStatus(): Promise<DesktopSudoStatus>;
  requestElevation(reason: string): Promise<DesktopSudoStatus>;
  revokeElevation(): Promise<DesktopSudoStatus>;
  listPorts(query?: DesktopHostPortsQuery): Promise<DesktopHostPortsList>;
  createPreviewTicket(
    port: number,
    input?: DesktopCreatePortPreviewTicketInput,
  ): Promise<DesktopPortPreviewTicket>;
  terminateProcess(
    pid: number,
    input?: DesktopHostPortTerminateProcessInput,
  ): Promise<DesktopHostPortTerminateProcessResult>;
  revealWorkingDirectory(path: string): Promise<void>;
  openFirewallRulePrefill(port: number, protocol: DesktopHostPortProtocol): Promise<void>;
  openProxyPort(upstreamPort: number): Promise<void>;
  openApiClientDebug(port: number): Promise<void>;
}

export function createHostPortsModuleApi(client: HostPortsDesktopClient): HostPortsModuleApi {
  return {
    canRead: () => client.permissions.can(HOST_PORTS_RESOURCE, HOST_PORTS_ACTIONS.read),
    canPreview: () => client.permissions.can(HOST_PORTS_RESOURCE, HOST_PORTS_ACTIONS.preview),
    canManage: () => client.permissions.can(HOST_PORTS_RESOURCE, HOST_PORTS_ACTIONS.manage),
    sudoStatus: () => client.sudo.status(),
    requestElevation: (reason) => client.sudo.requestElevation(reason),
    revokeElevation: () => client.sudo.revoke(),
    listPorts: (query) => client.hostPorts.list(query),
    createPreviewTicket: (port, input) => client.hostPorts.createPreviewTicket(port, input),
    terminateProcess: (pid, input) => client.hostPorts.terminateProcess(pid, input),
    revealWorkingDirectory: (path) =>
      openAppIntent(client, "local-files", {
        intent: "reveal-path",
        path,
      }),
    openFirewallRulePrefill: (port, protocol) =>
      openAppIntent(client, "host-firewall", {
        intent: "prefill-firewall-port",
        port,
        protocol,
      }),
    openProxyPort: (upstreamPort) =>
      openAppIntent(client, "host-gateway", { intent: "open-proxy-port", upstreamPort }),
    openApiClientDebug: (port) =>
      openAppIntent(client, "api-client", buildDebugHttpEndpointIntent(port)),
  };
}
