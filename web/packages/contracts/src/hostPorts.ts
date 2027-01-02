export type DesktopHostPortProtocol = "tcp" | "udp";

export type DesktopHostPortProtocolFilter = "all" | DesktopHostPortProtocol;

export type DesktopHostPortExposure = "loopback" | "private" | "public";

export type DesktopHostPortExposureFilter = "all" | DesktopHostPortExposure;

export type DesktopHostPortIpFamily = "ipv4" | "ipv6";

export interface DesktopHostPortsQuery {
  search?: string;
  protocol?: DesktopHostPortProtocolFilter;
  exposure?: DesktopHostPortExposureFilter;
  pid?: number;
}

export interface DesktopHostPortsSummary {
  total: number;
  tcpCount: number;
  udpCount: number;
  publicCount: number;
  loopbackCount: number;
}

export interface DesktopHostPortItem {
  key: string;
  protocol: DesktopHostPortProtocol;
  localAddress: string;
  port: number;
  ipFamily: DesktopHostPortIpFamily;
  state: string;
  exposure: DesktopHostPortExposure;
  pid: number | null;
  processName: string | null;
  commandLine: string | null;
  username: string | null;
  uid: number | null;
  workingDirectory: string | null;
  isProtected: boolean;
  isMistyBerryPort: boolean;
  canPreviewPort: boolean;
  canTerminate: boolean;
}

export interface DesktopHostPortsList {
  hostAgentConnected: boolean;
  canPreview: boolean;
  canManage: boolean;
  allowSudo: boolean;
  sudoElevated: boolean;
  previewOrigin: string;
  summary: DesktopHostPortsSummary;
  items: DesktopHostPortItem[];
  total: number;
}

export interface DesktopCreatePortPreviewTicketInput {
  path?: string | null;
}

export interface DesktopPortPreviewTicket {
  port: number;
  ticket: string;
  bootstrapUrl: string;
  previewOrigin: string;
  targetPath: string;
  expiresAt: string;
}

export interface DesktopHostPortTerminateProcessInput {
  force?: boolean;
}

export interface DesktopHostPortTerminateProcessResult {
  pid: number;
  signal: string;
  terminated: boolean;
}

export interface DesktopHostPorts {
  list(query?: DesktopHostPortsQuery): Promise<DesktopHostPortsList>;
  createPreviewTicket(
    port: number,
    input?: DesktopCreatePortPreviewTicketInput,
  ): Promise<DesktopPortPreviewTicket>;
  terminateProcess(
    pid: number,
    input?: DesktopHostPortTerminateProcessInput,
  ): Promise<DesktopHostPortTerminateProcessResult>;
}

export type DesktopHostPortsMethod = `hostPorts.${keyof DesktopHostPorts}`;
