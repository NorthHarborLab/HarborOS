export interface GovernedOperationEventDto {
  state: string;
  atMs: number;
  recorded: boolean;
}

export interface GovernedOperationViewDto {
  consentId: string;
  operationId?: string | null;
  requestedByAccountId: number;
  requestedByUsername: string;
  appId?: string | null;
  appVersion?: string | null;
  batchId?: string | null;
  operationKind: string;
  title: string;
  targetVersion: string;
  inputDigest: string;
  costMicros: number;
  settledMicros?: number | null;
  status: string;
  reversible: boolean;
  recoveryBoundary: string;
  createdAtMs: number;
  expiresAtMs: number;
  dispatchedAtMs?: number | null;
  decidedAtMs?: number | null;
  decidedByUsername?: string | null;
  decisionReason?: string | null;
  journal: GovernedOperationEventDto[];
}

export interface UnconfirmedAiInvocationDto {
  invocationId: string;
  accountId: number;
  callerSource: string;
  modelLogicalName: string;
  meter: string;
  costDecimal: string;
  createdAtMs: number;
  taskScope?: string | null;
  dispatched: boolean;
}

export interface TimeLockChallengeViewDto {
  id: string;
  operationKind: string;
  operationDigest: string;
  reason: string;
  status: string;
  createdAtMs: number;
  unlocksAtMs: number;
  expiresAtMs: number;
  remainingSeconds?: number;
}

export interface BackgroundDelegationDto {
  id: string;
  accountId: number;
  appId: string;
  scopes: string[];
  generation: number;
  expiresAtMs: number;
  paused: boolean;
  revokedAtMs?: number | null;
  updatedAtMs: number;
}

export interface GovernanceOverviewResponse {
  pendingCount: number;
  unresolvedCount: number;
  unconfirmedAiCount: number;
  operations: GovernedOperationViewDto[];
  unconfirmedAi: UnconfirmedAiInvocationDto[];
  timeLocks: TimeLockChallengeViewDto[];
  delegations: BackgroundDelegationDto[];
}

export interface AuditChainVerificationResult {
  month: string;
  valid: boolean;
  entryCount: number;
  brokenSequence?: number | null;
  detail?: string | null;
}

export interface DissentingOpinionDto {
  id: string;
  actorUsername: string;
  target: string;
  detail: string;
  createdAtMs: number;
  entryHash: string;
}

export interface ForgeBuildDto {
  id: string;
  appId: string;
  version: string;
  sourcePath: string;
  status: string;
  consentTicketId?: string | null;
  packageSha256?: string | null;
  previousVersion?: string | null;
  verificationLog: string;
  errorCode?: string | null;
  requestedByUsername: string;
  createdAtMs: number;
  updatedAtMs: number;
}

export interface TimeLockConsumeResultDto {
  timeLockId?: string | null;
  allowed: boolean;
  breakGlassUsed: boolean;
  remainingSeconds: number;
  status: string;
  errorCode?: string | null;
  auditEventId?: string | null;
}

export type GovernanceSection = "pending" | "unresolved" | "delegations" | "timelocks" | "forge";
