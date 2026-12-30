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

export type CompanionVoiceVisualState = "idle" | "listening" | "thinking" | "prelude" | "speaking";

export interface MindCompanionScreenCardDto {
  cardId: string;
  cardType: string;
  title: string;
  summary: string;
  badge?: string | null;
  choreographyJson?: string | null;
  targetAppId?: string | null;
  targetIntent?: string | null;
  targetReference?: string | null;
  dedupeKey?: string | null;
  metrics?: string[];
}

export interface MindCompanionReferenceDto {
  id: string;
  kind: string;
  label: string;
  path?: string | null;
}

export interface MindCompanionTurnDto {
  turnId: string;
  conversationId: string;
  role: "user" | "assistant";
  inputModality: "text" | "voice";
  content: string;
  spokenBrief?: string | null;
  screenCards: MindCompanionScreenCardDto[];
  references: MindCompanionReferenceDto[];
  brainCoreUsed: string;
  createdAtMs: number;
}

export interface MindCompanionOverviewDto {
  persona: {
    brainCoreMode: string;
    voiceEnabled: boolean;
    moodPhrase: string;
    curfewEnabled: boolean;
  };
  modulators: Array<{
    key: string;
    label: string;
    percent: number;
    statusCode: string;
  }>;
  physicalGate: {
    throttled: boolean;
    acousticCurfewActive: boolean;
    effectiveMaxOutputTokens: number;
  };
  activeConversation: {
    conversationId: string;
    title: string;
  };
  turns: MindCompanionTurnDto[];
}

export interface MindCompanionTurnResultDto {
  conversation: {
    conversationId: string;
    title: string;
  };
  userTurn: MindCompanionTurnDto;
  assistantTurn: MindCompanionTurnDto;
  audioBase64?: string | null;
  audioMimeType?: string | null;
  preludeRequired: boolean;
  curfewSuppressedAudio: boolean;
  modulators: MindCompanionOverviewDto["modulators"];
  physicalGate: MindCompanionOverviewDto["physicalGate"];
}
