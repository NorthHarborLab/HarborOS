export type DesktopRemoteHostAuthType = "private-key" | "password";

export type DesktopTerminalTargetKind = "local" | "remote" | "docker-exec";

export interface DesktopRemoteHostItem {
  id: string;
  name: string;
  host: string;
  port: number;
  username: string;
  authType: DesktopRemoteHostAuthType;
  secretReference: string;
  passphraseSecretReference: string | null;
  pinnedFingerprint: string | null;
  defaultCwd: string | null;
  defaultShell: string | null;
  tags: string[];
  description: string | null;
  lastProbedAt: string | null;
  lastProbeStatus: string | null;
  lastOsSummary: string | null;
  version: number;
  createdAt: string;
  updatedAt: string;
}

export interface DesktopRemoteHostList {
  hostAgentConnected: boolean;
  canConnect: boolean;
  canManageRemote: boolean;
  allowSudo?: boolean;
  sudoElevated?: boolean;
  localUsername?: string;
  localHomePath?: string;
  items: DesktopRemoteHostItem[];
  total: number;
}

export interface DesktopRemoteHostSecretOption {
  reference: string;
  label: string;
  path?: string;
  key?: string;
}

export interface DesktopCreateRemoteHostInput {
  name: string;
  host: string;
  port?: number;
  username: string;
  authType: DesktopRemoteHostAuthType;
  secretReference: string;
  passphraseSecretReference?: string | null;
  pinnedFingerprint?: string | null;
  defaultCwd?: string | null;
  defaultShell?: string | null;
  tags?: string[];
  description?: string | null;
}

export interface DesktopUpdateRemoteHostInput {
  name: string;
  host: string;
  port?: number;
  username: string;
  authType: DesktopRemoteHostAuthType;
  secretReference?: string;
  passphraseSecretReference?: string | null;
  pinnedFingerprint?: string | null;
  defaultCwd?: string | null;
  defaultShell?: string | null;
  tags?: string[];
  description?: string | null;
  version?: number;
}

export interface DesktopProbeRemoteHostInput {
  trustFingerprint?: string;
}

export interface DesktopRemoteHostProbeResult {
  reachable: boolean;
  authenticated: boolean;
  trustedHostKey: boolean;
  serverFingerprint: string | null;
  pinnedFingerprint: string | null;
  hostKeyAlgorithm: string | null;
  osPrettyName: string | null;
  kernelVersion: string | null;
  architecture: string | null;
  uptimeSummary: string | null;
  loadAverage: string | null;
  latencyMs: number | null;
  errorCode: string | null;
  message: string | null;
}

export interface DesktopCreateTerminalTicketInput {
  targetKind: DesktopTerminalTargetKind;
  remoteHostId?: string;
  containerId?: string;
  sudo?: boolean;
  cwd?: string | null;
  shell?: string;
  cols?: number;
  rows?: number;
  trustFingerprint?: string;
}

export interface DesktopTerminalTicket {
  ticket?: string;
  wsPath: string;
  wsUrl: string;
  expiresAt: string;
  targetKind?: DesktopTerminalTargetKind;
  title?: string;
}

export type DesktopTerminalClientFrame =
  | { type: "input"; data: string }
  | { type: "resize"; cols: number; rows: number }
  | { type: "ping"; timestamp?: number };

export type DesktopTerminalServerFrame =
  | { type: "ready"; cols?: number; rows?: number; shell?: string; title?: string }
  | { type: "output"; data: string }
  | { type: "exit"; exitCode: number | null; signal?: string | null }
  | { type: "error"; code?: string; message: string }
  | { type: "pong"; timestamp?: number };

export interface DesktopHostTerminal {
  remoteHosts(): Promise<DesktopRemoteHostList>;
  secretOptions(): Promise<DesktopRemoteHostSecretOption[]>;
  createRemoteHost(input: DesktopCreateRemoteHostInput): Promise<DesktopRemoteHostItem>;
  updateRemoteHost(id: string, input: DesktopUpdateRemoteHostInput): Promise<DesktopRemoteHostItem>;
  deleteRemoteHost(id: string, version?: number): Promise<{ deleted: boolean }>;
  probeRemoteHost(
    id: string,
    input?: DesktopProbeRemoteHostInput,
  ): Promise<DesktopRemoteHostProbeResult>;
  createTerminalTicket(input: DesktopCreateTerminalTicketInput): Promise<DesktopTerminalTicket>;
}

export type DesktopHostTerminalMethod = `hostTerminal.${keyof DesktopHostTerminal}`;
