import type { DesktopCompanionStatus } from "@desktop/contracts";

export interface DesktopCompanionStateDto {
  appId: string;
  status: DesktopCompanionStatus;
  summary?: string | null;
  badgeText?: string | null;
  updatedAtMs: number;
}

export interface CompanionProposalDto {
  proposalId: string;
  appId: string;
  dedupeKey: string;
  kind: "proposal" | "discovery" | "warning" | "choreography";
  title: string;
  summary: string;
  choreographyJson?: string | null;
  actionPayloadJson?: string | null;
  status: string;
  decisionNote?: string | null;
  createdAtMs: number;
  expiresAtMs: number;
  decidedAtMs?: number | null;
}

export interface DesktopCompanionSnapshotResponse {
  state?: DesktopCompanionStateDto | null;
  proposals: CompanionProposalDto[];
  pendingApprovals: number;
  unresolvedOperations: number;
}

export type CompanionProposalDecision = "accept" | "reject" | "ground";
