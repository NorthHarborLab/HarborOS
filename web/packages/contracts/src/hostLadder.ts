export interface LadderNode {
  id: string;
  name: string;
  protocol: string;
  reality?: boolean;
  server: string;
  port: number;
  subscription: string;
  available: boolean;
}
export interface LadderSkippedNode {
  location: string;
  name: string;
  reason: string;
}
export interface LadderSubscription {
  report?: { imported: number; skipped: LadderSkippedNode[] } | null;
  id: string;
  name: string;
  interval: number;
  updated: string;
  traffic: string;
}
export interface LadderGroup {
  name: string;
  mode: "select" | "url-test" | "fallback" | "load-balance";
  members: string[];
}
export interface LadderAppBinding {
  forced?: boolean;
  name: string;
  path: string;
  outbound: string;
}
export interface LadderCondition {
  kind: string;
  value: string;
  negate: boolean;
}
export interface LadderRule {
  general?: boolean;
  id?: string;
  name: string;
  enabled: boolean;
  matchAll: boolean;
  conditions: LadderCondition[];
  outbound: string;
}
export interface LadderSettings {
  tun: boolean;
  ipv6: boolean;
  dns: boolean;
  fakeIp: boolean;
  mixedPort: number;
  outbound: string;
  resolver: string;
  exclusions: string[];
  lanCidr?: string;
  desktopProxy?: boolean;
}
export interface LadderPolicy {
  schema?: number;
  sets?: LadderRuleSet[] | null;
  dnsPolicy?: LadderDnsPolicy | null;
  settings: LadderSettings;
  bindings: LadderAppBinding[];
  groups: LadderGroup[];
  rules: LadderRule[];
}
export interface LadderApp {
  name: string;
  path: string;
  processes: number;
  icon: string;
}
export interface LadderConnection {
  id: string;
  path: string;
  target: string;
  network: string;
  outbound: string;
  rule: string;
  upload: number;
  download: number;
  started: string;
}
export interface LadderRuntime {
  installed: boolean;
  running: boolean;
  tun: boolean;
  conflict: string;
  pending: string;
  activeVersion: number;
  upload: number;
  download: number;
  connections: LadderConnection[];
  apps: LadderApp[];
  delays: Record<string, number>;
  message: string;
}
export interface LadderState {
  version: number;
  nodes: LadderNode[];
  subscriptions: LadderSubscription[];
  policy: LadderPolicy;
  runtime: LadderRuntime;
}
export interface LadderImport {
  version: number;
  data: string;
  name: string;
  subscription: string;
  interval: number;
}
export interface LadderChange {
  version: number;
  policy: LadderPolicy;
}
export interface LadderRuleSet {
  id: string;
  name: string;
  kind: "ipcidr" | "domain";
  entries: string[];
  remote: boolean;
  interval: number;
  updated: string;
  added: number;
  removed: number;
}
export interface LadderSetInput {
  version: number;
  id: string;
  name: string;
  kind: string;
  remote: boolean;
  interval: number;
  data: string;
}
export interface LadderDnsRule {
  kind: string;
  value: string;
  servers: string[];
  outbound: string;
}
export interface LadderDnsPolicy {
  servers: string[];
  bootstrap: string[];
  rules: LadderDnsRule[];
}
export interface LadderProbe {
  host: string;
  ip: string;
  source: string;
  path: string;
  port: number;
  network: string;
  uid: string;
}
export interface LadderSimulation {
  version: number;
  probe: LadderProbe;
}
export interface LadderTrace {
  id: string;
  name: string;
  layer: number;
  status: string;
  detail: string;
  outbound: string;
}
export interface LadderEvaluation {
  outbound: string;
  dns: string;
  steps: LadderTrace[];
  warnings: string[];
}
export interface LadderRefreshSchedule {
  autoRefreshEnabled: boolean;
  scheduleKind: "interval" | "cron";
  intervalSeconds: number;
  cronExpression: string | null;
  timeZoneId: string;
  revision: string;
  updatedAtUtc: string;
  nextRunAt?: string | null;
  lastStatus?: string | null;
  lastSucceededAt?: string | null;
  synced?: boolean;
}
export interface LadderRefreshScheduleUpdate {
  autoRefreshEnabled: boolean;
  scheduleKind: "interval" | "cron";
  intervalSeconds: number;
  cronExpression: string | null;
  timeZoneId: string;
  revision?: string | null;
}
export interface DesktopHostLadder {
  evaluate(input: LadderSimulation): Promise<LadderEvaluation>;
  refreshSchedule(): Promise<LadderRefreshSchedule>;
  updateRefreshSchedule(input: LadderRefreshScheduleUpdate): Promise<LadderRefreshSchedule>;
  validate(input: LadderChange): Promise<LadderEvaluation>;
  importSet(input: LadderSetInput): Promise<LadderState>;
  refreshSet(input: { version: number; id: string }): Promise<LadderState>;
  dnsPreview(input: LadderSimulation): Promise<{ description: string }>;
  dnsTest(
    input: LadderSimulation,
  ): Promise<{ description: string; elapsed: number; addresses: string[] }>;
  state(): Promise<LadderState>;
  snapshot(): Promise<LadderRuntime>;
  connections(): Promise<LadderConnection[]>;
  logs(): Promise<string[]>;
  save(input: LadderChange): Promise<LadderState>;
  importNodes(input: LadderImport): Promise<LadderState>;
  remove(input: { version: number; id: string }): Promise<LadderState>;
  preview(version: number): Promise<string[]>;
  control(input: {
    version: number;
    action: "apply" | "stop" | "confirm" | "rollback";
    pending: string;
  }): Promise<LadderRuntime>;
  disconnect(id: string): Promise<void>;
  test(id: string): Promise<number>;
}
export type DesktopHostLadderMethod = `hostLadder.${keyof DesktopHostLadder}`;
