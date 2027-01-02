import type {
  DesktopHostFirewallPolicy,
  DesktopHostFirewallProtocol,
  DesktopHostFirewallRule,
  DesktopHostFirewallTarget,
} from "@mistyberry/desktop-sdk";

export type PrimaryChainName = "INPUT" | "DOCKER-USER" | "FORWARD" | "OUTPUT";

export type SemanticTone = "success" | "danger" | "warning" | "info" | "neutral";

export type FirewallRuleOrigin = "server" | "draft-added" | "draft-edited";

export interface FirewallRuleRow extends DesktopHostFirewallRule {
  origin: FirewallRuleOrigin;
  dirty: boolean;
}

export interface FirewallChainDraft {
  name: string;
  table: string;
  policy: DesktopHostFirewallPolicy | null;
  packets: number;
  bytes: number;
  /** Whether backend currently applies structured rule mutations for this chain. */
  serverEditable: boolean;
  /** Whether users can stage draft edits for this chain in the UI (INPUT, OUTPUT). */
  draftEditable: boolean;
  rules: FirewallRuleRow[];
}

export type RuleSourceMode = "any" | "specific" | "except";
export type RulePlacement = "append" | "prepend";

export type ServicePresetKey =
  | "all-traffic"
  | "web"
  | "http"
  | "https"
  | "ssh"
  | "mistyberry"
  | "postgres"
  | "mysql"
  | "redis"
  | "dns-udp"
  | "icmp-ping"
  | "custom";

export interface RuleEditorFormModel {
  chain: "INPUT" | "DOCKER-USER" | "OUTPUT";
  target: DesktopHostFirewallTarget;
  placement: RulePlacement;
  servicePreset: ServicePresetKey;
  protocol: DesktopHostFirewallProtocol;
  destinationPorts: string;
  allPorts: boolean;
  sourceMode: RuleSourceMode;
  sourceAddress: string;
  destinationMode: RuleSourceMode;
  destinationAddress: string;
  inInterface: string;
  outInterface: string;
  sourcePorts: string;
  connectionStates: string[];
  comment: string;
}

export type RuleEditorValidationErrors = Partial<
  Record<
    | "destinationPorts"
    | "sourceAddress"
    | "destinationAddress"
    | "inInterface"
    | "outInterface"
    | "sourcePorts"
    | "comment",
    string
  >
>;

export type ScenarioPresetId =
  | "web-services"
  | "subnet-port"
  | "block-ip"
  | "loopback-established"
  | "docker-user-restrict";

export interface ScenarioPresetParams {
  subnetCidr: string;
  targetPort: string;
  protocol: "tcp" | "udp";
  dropOtherSources: boolean;
  suspiciousSource: string;
  suspiciousPorts: string;
  dockerAllowedSubnet: string;
  dockerExternalInterface: string;
  dockerContainerPorts: string;
}

export interface ScenarioPresetMeta {
  id: ScenarioPresetId;
  title: string;
  shortLabel: string;
  badge: string;
  targetChain: "INPUT" | "DOCKER-USER";
  placement: RulePlacement;
  tone: SemanticTone;
  description: string;
}

export interface FirewallPolicyDiffItem {
  chain: string;
  before: DesktopHostFirewallPolicy | null;
  after: DesktopHostFirewallPolicy | null;
}

export interface FirewallRuleDiffItem {
  kind: "added" | "modified" | "removed";
  chain: string;
  index: number;
  humanSummary: string;
  rawSpec: string;
  previousSummary?: string;
}

export interface FirewallDiffSummary {
  hasChanges: boolean;
  totalChanges: number;
  policyChanges: FirewallPolicyDiffItem[];
  ruleChanges: FirewallRuleDiffItem[];
  reorderedChains: string[];
}

export interface RollbackCountdownSnapshot {
  open: boolean;
  active: boolean;
  expired: boolean;
  rollbackToken: string | null;
  expiresAtMs: number | null;
  totalSeconds: number;
  remainingSeconds: number;
  recoveredFromServer: boolean;
}
