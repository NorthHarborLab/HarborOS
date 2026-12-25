export type DesktopHostFirewallPolicy = "ACCEPT" | "DROP";

export type DesktopHostFirewallTarget = "ACCEPT" | "DROP" | "REJECT";

export type DesktopHostFirewallProtocol = "all" | "tcp" | "udp" | "icmp";

export interface DesktopHostFirewallRule {
  id: string;
  chain: string;
  index: number;
  target: string;
  protocol: string;
  source: string | null;
  destination: string | null;
  inInterface: string | null;
  outInterface: string | null;
  sourcePorts: string | null;
  destinationPorts: string | null;
  connectionStates: string[];
  comment: string | null;
  rawSpec: string;
  packets: number;
  bytes: number;
  editable: boolean;
  protected: boolean;
  humanSummary: string;
}

export interface DesktopHostFirewallChain {
  name: string;
  table: string;
  policy: string | null;
  packets: number;
  bytes: number;
  editable: boolean;
  rules: DesktopHostFirewallRule[];
}

export interface DesktopHostFirewallPendingRollback {
  active: boolean;
  rollbackToken: string | null;
  expiresAt: string | null;
  remainingSeconds: number;
}

export interface DesktopHostFirewallState {
  hostAgentConnected: boolean;
  available: boolean;
  backend: string;
  canManage: boolean;
  protectedPorts: number[];
  managementClientIp: string | null;
  preservedTables: string[];
  preservedChains: string[];
  pendingRollback: DesktopHostFirewallPendingRollback;
  chains: DesktopHostFirewallChain[];
  revision?: string;
}

export interface DesktopHostFirewallRuleInput {
  id?: string;
  chain?: string;
  target: DesktopHostFirewallTarget | string;
  protocol?: DesktopHostFirewallProtocol | string;
  source?: string | null;
  destination?: string | null;
  inInterface?: string | null;
  outInterface?: string | null;
  sourcePorts?: string | null;
  destinationPorts?: string | null;
  connectionStates?: string[];
  comment?: string | null;
  rawSpec?: string | null;
}

export interface DesktopHostFirewallChainInput {
  name: string;
  policy?: DesktopHostFirewallPolicy | null;
  rules: DesktopHostFirewallRuleInput[];
}

export interface DesktopHostFirewallMutationInput {
  chains: DesktopHostFirewallChainInput[];
  timeoutSeconds?: number;
  ensureAntiLockout?: boolean;
}

export interface DesktopHostFirewallPreviewResult {
  valid: boolean;
  antiLockoutPassed: boolean;
  warnings: string[];
  blockingReasons: string[];
  humanSummaries: string[];
  compiledRestoreText: string;
  chains?: DesktopHostFirewallChain[];
}

export interface DesktopHostFirewallApplyResult {
  applied: boolean;
  rollbackToken: string;
  expiresAt: string;
  timeoutSeconds: number;
  warnings: string[];
  state: DesktopHostFirewallState;
}

export interface DesktopHostFirewallConfirmResult {
  confirmed: boolean;
  rollbackToken: string;
  state?: DesktopHostFirewallState;
}

export interface DesktopHostFirewallRollbackResult {
  rolledBack: boolean;
  state?: DesktopHostFirewallState;
}

export interface DesktopHostFirewall {
  state(): Promise<DesktopHostFirewallState>;
  preview(input: DesktopHostFirewallMutationInput): Promise<DesktopHostFirewallPreviewResult>;
  apply(input: DesktopHostFirewallMutationInput): Promise<DesktopHostFirewallApplyResult>;
  confirm(rollbackToken: string): Promise<DesktopHostFirewallConfirmResult>;
  rollback(rollbackToken?: string): Promise<DesktopHostFirewallRollbackResult>;
}

export type DesktopHostFirewallMethod = `hostFirewall.${keyof DesktopHostFirewall}`;
