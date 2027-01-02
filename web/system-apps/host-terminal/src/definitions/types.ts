import type {
  DesktopRemoteHostAuthType,
  DesktopRemoteHostItem,
  DesktopRemoteHostProbeResult,
} from "@mistyberry/desktop-sdk";

export type ResolvedThemeMode = "light" | "dark";

export type SemanticTone = "success" | "danger" | "warning" | "info" | "neutral";

export type TerminalConnectionStatus =
  | "connecting"
  | "connected"
  | "exited"
  | "untrusted-key"
  | "error";

export type TerminalSessionKind = "local-user" | "local-sudo" | "remote-ssh";

export interface TerminalTabDescriptor {
  id: string;
  kind: TerminalSessionKind;
  title: string;
  subtitle: string;
  tooltip?: string;
  remoteHostId?: string;
  cwd?: string;
  shell?: string;
  trustFingerprint?: string;
  reconnectNonce: number;
  status: TerminalConnectionStatus;
  cols: number;
  rows: number;
  activeShell: string;
  exitCode: number | null;
  exitSignal: string | null;
  errorCode: string | null;
  errorMessage: string | null;
  untrustedFingerprint: string | null;
  untrustedKeyAlgorithm: string | null;
  keyMismatch: boolean;
  latencyMs: number | null;
}

export interface RemoteHostFormDraft {
  id?: string;
  version?: number;
  name: string;
  group: string;
  extraTagsText: string;
  host: string;
  port: string;
  username: string;
  authType: DesktopRemoteHostAuthType;
  secretReference: string;
  passphraseSecretReference: string;
  defaultCwd: string;
  defaultShell: string;
  description: string;
}

export interface RemoteHostGroupBucket {
  group: string;
  items: DesktopRemoteHostItem[];
}

export interface TofuVerificationPrompt {
  source: "probe" | "terminal";
  host: DesktopRemoteHostItem;
  tabId?: string;
  serverFingerprint: string;
  pinnedFingerprint: string | null;
  hostKeyAlgorithm: string | null;
  mismatch: boolean;
  message: string | null;
}

export interface ProbeSnapshotDialogState {
  host: DesktopRemoteHostItem;
  result: DesktopRemoteHostProbeResult;
}
