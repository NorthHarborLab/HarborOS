export type BrainCoreMode = "hybrid" | "api" | "cli" | "offline";
export type InputModality = "text" | "voice";
export type VoiceVisualState = "idle" | "listening" | "thinking" | "prelude" | "speaking";

export interface MindModulatorDto {
  key: string;
  label: string;
  dynamicsKind: string;
  value: number;
  percent: number;
  breakdownThreshold: number;
  statusCode: string;
  summary: string;
  tareable: boolean;
  updatedAtMs: number;
}

export interface MindPhysicalGateDto {
  throttled: boolean;
  effectiveMaxOutputTokens: number;
  allowSubagentDispatch: boolean;
  phaseLockedFlow: boolean;
  acousticCurfewActive: boolean;
  winnerChannel: string;
  lastEventCursor: number;
}

export interface MindSystemPulseDto {
  cpuPercent: number;
  memoryAvailableMb: number;
  maxTemperatureCelsius?: number | null;
  globalSpentTodayUsd: string;
  remainingBudgetUsd: string;
  availableApiModels: string[];
  availableCliEngines: string[];
  presenceState: string;
  collectedAtMs: number;
  diskCount?: number | null;
  diskAlerts?: number | null;
  budgetKnown?: boolean;
  cliVersions?: string[];
}

export interface MindPersonaProfileDto {
  brainCoreMode: BrainCoreMode;
  apiModelName?: string | null;
  cliEngine: string;
  voiceEnabled: boolean;
  voiceModelName?: string | null;
  voiceId: string;
  curfewEnabled: boolean;
  curfewStartHour: number;
  curfewEndHour: number;
  candor: number;
  dryHumor: number;
  antiEntropy: number;
  empathy: number;
  proactivity: number;
  driftCandor: number;
  driftHumor: number;
  driftEntropy: number;
  driftEmpathy: number;
  driftProactivity: number;
  moodCode: string;
  moodPhrase: string;
  trustStake: number;
  updatedAtMs: number;
}

export interface MindReferenceChipDto {
  id: string;
  kind: "file" | "window" | "board" | "text";
  label: string;
  path?: string | null;
}

export interface MindScreenCardDto {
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
  metrics?: string[] | null;
}

export interface MindConversationDto {
  conversationId: string;
  title: string;
  createdAtMs: number;
  updatedAtMs: number;
}

export interface MindTurnDto {
  turnId: string;
  projectId?: string;
  conversationId: string;
  role: "user" | "assistant";
  inputModality: InputModality;
  content: string;
  spokenBrief?: string | null;
  screenCards: MindScreenCardDto[];
  references: MindReferenceChipDto[];
  brainCoreUsed: string;
  tokenCount: number;
  costDecimal: string;
  durationMs: number;
  createdAtMs: number;
}

export interface MindMemoryItemDto {
  memoryId: string;
  projectId: string;
  status: "active" | "pending";
  purpose: "chat" | "journal";
  evidenceCount: number;
  relatedIds?: string[] | null;
  conflictWith?: string | null;
  kind: "preference" | "fact" | "episodic" | "ephemeral";
  title: string;
  content: string;
  sourceRef?: string | null;
  sensitivity: "normal" | "local_only";
  locked: boolean;
  version: number;
  expiresAtMs?: number | null;
  updatedAtMs: number;
}

export interface MindSanctuaryNoteDto {
  noteId: string;
  category: string;
  title: string;
  body: string;
  sourceRef?: string | null;
  createdAtMs: number;
}

export interface MindVoiceOptionDto {
  id: string;
  name: string;
}

export interface MindSpeechModelInfoDto {
  logicalName: string;
  providerProtocol: string;
  capabilities: string;
  voices: MindVoiceOptionDto[];
}

export interface MindSpeechCatalogDto {
  synthesisModels: MindSpeechModelInfoDto[];
  transcriptionModels: MindSpeechModelInfoDto[];
}

export interface MindOverviewResponse {
  drillState?: string;
  accountId: number;
  username: string;
  persona: MindPersonaProfileDto;
  modulators: MindModulatorDto[];
  physicalGate: MindPhysicalGateDto;
  systemPulse: MindSystemPulseDto;
  speechCatalog: MindSpeechCatalogDto;
  activeConversation: MindConversationDto;
  conversations: MindConversationDto[];
  turns: MindTurnDto[];
  memories: MindMemoryItemDto[];
  sanctuaryNotes: MindSanctuaryNoteDto[];
}

export interface MindTurnResultResponse {
  conversation: MindConversationDto;
  userTurn: MindTurnDto;
  assistantTurn: MindTurnDto;
  audioBase64?: string | null;
  audioMimeType?: string | null;
  preludeRequired: boolean;
  curfewSuppressedAudio: boolean;
  modulators: MindModulatorDto[];
  physicalGate: MindPhysicalGateDto;
}

export interface MindStreamFrameDto {
  streamId?: string;
  type: "ready" | "prelude" | "delta" | "cards" | "tool" | "audio" | "done" | "error";
  tool?: "media.search" | "board.workspaces.match";
  phase?: "running" | "success" | "failed" | "empty";
  deltaText?: string | null;
  spokenBrief?: string | null;
  audioBase64?: string | null;
  audioMimeType?: string | null;
  cards?: MindScreenCardDto[] | null;
  result?: MindTurnResultResponse | null;
  errorCode?: string | null;
  errorMessage?: string | null;
}

export interface MindSomaEvaluationResponse {
  outcome: string;
  proposalTitle?: string | null;
  proposalSummary?: string | null;
  dedupeKey: string;
  modulators: MindModulatorDto[];
  physicalGate: MindPhysicalGateDto;
}

function isObject(val: unknown): val is Record<string, unknown> {
  return typeof val === "object" && val !== null && !Array.isArray(val);
}

export function parseOverviewResponse(raw: unknown): MindOverviewResponse {
  if (!isObject(raw) || typeof raw.accountId !== "number" || !isObject(raw.persona)) {
    throw new Error("Invalid MistyBerry Mind overview payload");
  }
  return raw as unknown as MindOverviewResponse;
}

export function parseStreamFrame(raw: unknown): MindStreamFrameDto | null {
  if (!isObject(raw) || typeof raw.type !== "string") {
    return null;
  }
  return raw as unknown as MindStreamFrameDto;
}
