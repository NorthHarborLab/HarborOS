import type {
  DesktopAiStreamEvent,
  DesktopAiStreamPayload,
  DesktopAiUsage,
} from "@mistyberry/desktop-sdk";
import { t } from "../i18n";
import type { AiTestRunStatus } from "./testTypes";

export interface AiTestRunResult {
  durationMs?: number;
  error: string;
  eventCount: number;
  finishReason?: string;
  firstTokenMs?: number;
  model?: string;
  output: string;
  phase: "completed" | "idle" | "interrupted" | "responding" | "thinking";
  provider?: string;
  providerRequestId?: string;
  reasoning: string;
  status: AiTestRunStatus;
  usage?: DesktopAiUsage;
}

interface StreamPayload extends DesktopAiStreamPayload {
  code?: string;
  finishReason?: string;
  message?: string;
  model?: string;
  provider?: string;
  providerRequestId?: string;
  reasoningDelta?: string;
  textDelta?: string;
  usage?: DesktopAiUsage;
}

export function emptyRunResult(): AiTestRunResult {
  return {
    error: "",
    eventCount: 0,
    output: "",
    phase: "idle",
    reasoning: "",
    status: "idle",
  };
}

export function runningResult(thinkingEnabled = false): AiTestRunResult {
  return {
    error: "",
    eventCount: 0,
    output: "",
    phase: thinkingEnabled ? "thinking" : "responding",
    reasoning: "",
    status: "running",
  };
}

export function applyStreamEvent(
  result: AiTestRunResult,
  event: DesktopAiStreamEvent,
  elapsedMs: number,
): void {
  if (event.done) {
    if (result.status === "running") {
      result.status = result.output.trim() ? "succeeded" : "empty";
      result.phase = "completed";
    }
    result.durationMs = elapsedMs;
    return;
  }
  result.eventCount += 1;
  const type = event.event.toLowerCase();
  const payload = parseStreamPayload(event.data);
  if (payload.model) result.model = payload.model;
  if (payload.provider) result.provider = payload.provider;
  if (payload.providerRequestId) result.providerRequestId = payload.providerRequestId;
  if (payload.usage) result.usage = payload.usage;
  if (payload.finishReason) result.finishReason = payload.finishReason;
  if (type === "textdelta" && payload.textDelta) {
    if (result.firstTokenMs === undefined) result.firstTokenMs = elapsedMs;
    result.phase = "responding";
    result.output += payload.textDelta;
  }
  if (type === "reasoningdelta" && payload.reasoningDelta) {
    if (result.firstTokenMs === undefined) result.firstTokenMs = elapsedMs;
    result.phase = "thinking";
    result.reasoning += payload.reasoningDelta;
  }
  if (type === "completed" && result.status === "running") result.phase = "completed";
  if (type === "error") {
    result.error = payload.message || payload.code || t("run.streamInterrupted");
    result.status = "failed";
    result.phase = "interrupted";
    result.durationMs = elapsedMs;
  }
}

export function parseStreamPayload(data: string): StreamPayload {
  if (!data.trim()) return {};
  let value: unknown;
  try {
    value = JSON.parse(data);
  } catch {
    throw new Error(t("run.streamInvalidJson"));
  }
  if (!value || typeof value !== "object" || Array.isArray(value))
    throw new Error(t("run.streamInvalidShape"));
  const source = value as Record<string, unknown>;
  return {
    code: text(source.code),
    finishReason: text(source.finishReason),
    message: text(source.message),
    model: text(source.model),
    provider: text(source.provider),
    providerRequestId: text(source.providerRequestId),
    reasoningDelta: nullableText(source.reasoningDelta) ?? undefined,
    textDelta: text(source.textDelta),
    usage: usage(source.usage),
  };
}

function usage(value: unknown): DesktopAiUsage | undefined {
  if (!value || typeof value !== "object" || Array.isArray(value)) return;
  const source = value as Record<string, unknown>;
  const inputTokens = tokenCount(source.inputTokens);
  const outputTokens = tokenCount(source.outputTokens);
  const totalTokens = tokenCount(source.totalTokens);
  if (inputTokens === undefined || outputTokens === undefined || totalTokens === undefined) return;
  return {
    cacheHitInputTokens: nullableTokenCount(source.cacheHitInputTokens),
    cacheMissInputTokens: nullableTokenCount(source.cacheMissInputTokens),
    inputTokens,
    outputTokens,
    totalTokens,
  };
}

function tokenCount(value: unknown): string | undefined {
  if (typeof value === "string") {
    if (!/^(?:0|[1-9]\d*)$/.test(value)) throw new Error(t("run.streamTokenNonNegative"));
    return value;
  }
  if (typeof value !== "number") return;
  if (!Number.isSafeInteger(value) || value < 0) throw new Error(t("run.streamTokenSafeRange"));
  return String(value);
}

function nullableTokenCount(value: unknown): string | null | undefined {
  return value === null ? null : tokenCount(value);
}

function text(value: unknown): string | undefined {
  return typeof value === "string" ? value : undefined;
}

function nullableText(value: unknown): string | null | undefined {
  return value === null ? null : text(value);
}
