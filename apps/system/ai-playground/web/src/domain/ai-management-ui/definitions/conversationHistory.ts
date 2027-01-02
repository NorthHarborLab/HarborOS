import type { DesktopAiMessagePart } from "@mistyberry/desktop-sdk";
import { kindShortLabel, t } from "../i18n";
import type { AiTestRunResult } from "./streamResult";
import {
  AI_TEST_DEFINITIONS,
  cloneConfiguration,
  type AiTestConfiguration,
  type AiTestKind,
  type AiTestTurn,
} from "./testTypes";

export const CONVERSATION_META_PREFIX = "conversation-meta:v1:";
export const CONVERSATION_DATA_PREFIX = "conversation-data:v1:";
export const HISTORY_CHUNK_BYTES = 96 * 1024;

export interface ConversationHistorySummary {
  chunkCount: number;
  conversationId: string;
  createdAt: string;
  kind: AiTestKind;
  storageId: string;
  title: string;
  updatedAt: string;
}

export interface StoredConversation {
  composer: string;
  configuration: AiTestConfiguration;
  conversationId: string;
  createdAt: string;
  kind: AiTestKind;
  title: string;
  turns: StoredConversationTurn[];
  updatedAt: string;
  version: 1;
}

export interface StoredConversationTurn {
  contextAvailable: boolean;
  id: string;
  imageLabel?: string;
  kind: AiTestKind;
  mediaTaskId?: string;
  prompt: string;
  requestParts: DesktopAiMessagePart[];
  result: AiTestRunResult;
}

export function createStoredConversation(input: {
  composer: string;
  configuration: AiTestConfiguration;
  conversationId: string;
  createdAt: string;
  kind: AiTestKind;
  turns: readonly AiTestTurn[];
  updatedAt: string;
}): StoredConversation {
  const turns = input.turns
    .filter((turn) => turn.result.status !== "idle")
    .map((turn) => storedTurn(turn));
  return {
    composer: input.composer,
    configuration: cloneConfiguration(input.configuration),
    conversationId: input.conversationId,
    createdAt: input.createdAt,
    kind: input.kind,
    title: conversationTitle(input.kind, turns, input.composer),
    turns,
    updatedAt: input.updatedAt,
    version: 1,
  };
}

export function restoreConversationTurns(value: StoredConversation): AiTestTurn[] {
  return value.turns.map((turn) => ({
    contextAvailable: turn.contextAvailable,
    id: turn.id,
    imageLabel: turn.imageLabel,
    imagePreview: imagePreview(turn.requestParts),
    kind: turn.kind,
    prompt: turn.prompt,
    requestParts: turn.requestParts.map((part) => ({ ...part })),
    result: { ...turn.result, usage: turn.result.usage ? { ...turn.result.usage } : undefined },
  }));
}

export function splitHistoryPayload(value: StoredConversation): string[] {
  const source = JSON.stringify(value);
  const encoder = new TextEncoder();
  const decoder = new TextDecoder();
  const bytes = encoder.encode(source);
  const chunks: string[] = [];
  let offset = 0;
  while (offset < bytes.byteLength) {
    let end = Math.min(offset + HISTORY_CHUNK_BYTES, bytes.byteLength);
    while (end < bytes.byteLength && (bytes[end]! & 0xc0) === 0x80) end -= 1;
    if (end === offset) throw new Error(t("history.unchunkableChar"));
    chunks.push(decoder.decode(bytes.subarray(offset, end)));
    offset = end;
  }
  return chunks;
}

export function parseStoredConversation(chunks: readonly string[]): StoredConversation {
  const value: unknown = JSON.parse(chunks.join(""));
  if (!isStoredConversation(value)) throw new Error(t("history.invalidFormat"));
  return value;
}

export function historyMetaKey(storageId: string): string {
  return `${CONVERSATION_META_PREFIX}${storageId}`;
}

export function historyChunkKey(storageId: string, index: number): string {
  return `${CONVERSATION_DATA_PREFIX}${storageId}:${String(index).padStart(3, "0")}`;
}

function storedTurn(turn: AiTestTurn): StoredConversationTurn {
  const embeddingOmitted = Boolean(turn.embedding);
  const result = {
    ...turn.result,
    error: embeddingOmitted
      ? t("history.embeddingOmitted")
      : turn.result.status === "running"
        ? t("history.runningMediaSaved")
        : turn.result.error,
    status:
      embeddingOmitted || turn.result.status === "running"
        ? ("detached" as const)
        : turn.result.status,
    usage: turn.result.usage ? { ...turn.result.usage } : undefined,
  };
  return {
    contextAvailable: turn.contextAvailable !== false,
    id: turn.id,
    imageLabel: turn.imageLabel,
    kind: turn.kind,
    mediaTaskId: turn.media?.id,
    prompt: turn.prompt,
    requestParts: turn.requestParts.map((part) => ({ ...part })),
    result,
  };
}

function conversationTitle(
  kind: AiTestKind,
  turns: readonly StoredConversationTurn[],
  composer: string,
): string {
  const source = turns.find((turn) => turn.prompt.trim())?.prompt.trim() || composer.trim();
  if (!source) return kindShortLabel(kind);
  return source.length > 36 ? `${source.slice(0, 36)}…` : source;
}

function imagePreview(parts: readonly DesktopAiMessagePart[]): string | undefined {
  return parts.find((part) => part.type === "image")?.url;
}

function isStoredConversation(value: unknown): value is StoredConversation {
  if (!value || typeof value !== "object" || Array.isArray(value)) return false;
  const record = value as Record<string, unknown>;
  return (
    record.version === 1 &&
    typeof record.conversationId === "string" &&
    typeof record.createdAt === "string" &&
    typeof record.updatedAt === "string" &&
    typeof record.title === "string" &&
    typeof record.composer === "string" &&
    isAiTestKind(record.kind) &&
    Boolean(record.configuration) &&
    typeof record.configuration === "object" &&
    !Array.isArray(record.configuration) &&
    Array.isArray(record.turns) &&
    record.turns.every(isStoredTurn)
  );
}

function isStoredTurn(value: unknown): value is StoredConversationTurn {
  if (!value || typeof value !== "object" || Array.isArray(value)) return false;
  const record = value as Record<string, unknown>;
  return (
    typeof record.id === "string" &&
    isAiTestKind(record.kind) &&
    typeof record.prompt === "string" &&
    typeof record.contextAvailable === "boolean" &&
    Array.isArray(record.requestParts) &&
    Boolean(record.result) &&
    typeof record.result === "object" &&
    !Array.isArray(record.result)
  );
}

function isAiTestKind(value: unknown): value is AiTestKind {
  return AI_TEST_DEFINITIONS.some((item) => item.id === value);
}
