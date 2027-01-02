import type { DesktopAiCliQuotasResponse, DesktopAiUsageOverview } from "@mistyberry/desktop-sdk";
import { plainDto } from "./plainDto";

const CHANNEL_NAME = "mistyberry:ai-invocations:live-sync:v1";

export type UsageLiveSyncMessage =
  | {
      senderId: string;
      type: "hello";
      updatedAtMs: number;
    }
  | {
      overview: DesktopAiUsageOverview;
      senderId: string;
      type: "overview";
      updatedAtMs: number;
    }
  | {
      quotas: DesktopAiCliQuotasResponse;
      senderId: string;
      type: "quotas";
      updatedAtMs: number;
    }
  | {
      engine: string;
      fullLabel: string;
      senderId: string;
      type: "pool-select";
      updatedAtMs: number;
    };

export interface UsageLiveSyncHandlers {
  onHello?: () => void;
  onOverview?: (overview: DesktopAiUsageOverview) => void;
  onPoolSelect?: (engine: string, fullLabel: string) => void;
  onQuotas?: (quotas: DesktopAiCliQuotasResponse) => void;
}

export interface UsageLiveSyncChannel {
  announceHello(): void;
  close(): void;
  publishOverview(overview: DesktopAiUsageOverview): void;
  publishPoolSelect(engine: string, fullLabel: string): void;
  publishQuotas(quotas: DesktopAiCliQuotasResponse): void;
}

let instanceCounter = 0;

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null;
}

const QUOTA_STALE_FALLBACK_MS = 30 * 60_000;

function preserveUnexpiredQuotasOnTransientEmpty(
  previous: DesktopAiCliQuotasResponse["engines"][number] | undefined,
  next: DesktopAiCliQuotasResponse["engines"][number],
  nowMs: number,
): DesktopAiCliQuotasResponse["engines"][number] {
  if (
    !previous ||
    previous.engine !== next.engine ||
    !next.enabled ||
    !next.available ||
    next.loginRequired ||
    next.quotas.length > 0 ||
    previous.quotas.length === 0 ||
    (next.accountType !== null &&
      previous.accountType !== null &&
      next.accountType !== previous.accountType)
  ) {
    return next;
  }
  const previousCapturedMs = Date.parse(previous.capturedAt);
  if (
    !Number.isFinite(previousCapturedMs) ||
    nowMs - previousCapturedMs >= QUOTA_STALE_FALLBACK_MS
  ) {
    return next;
  }
  const validQuotas = previous.quotas.filter((window) => {
    if (!window.resetsAt) return true;
    const resetMs = Date.parse(window.resetsAt);
    return Number.isFinite(resetMs) && resetMs > nowMs;
  });
  if (validQuotas.length === 0) {
    return next;
  }
  return {
    ...previous,
    fromCache: true,
    quotas: validQuotas,
    warnings: next.warnings,
  };
}

// A single-engine refresh must not replace the other engine, roll back a newer reading,
// or let a transient empty reading erase unexpired quota windows.
export function mergeQuotaSnapshots(
  current: DesktopAiCliQuotasResponse | undefined,
  incoming: DesktopAiCliQuotasResponse,
  nowMs = Date.now(),
): DesktopAiCliQuotasResponse {
  const engines = new Map(current?.engines.map((engine) => [engine.engine, engine]));
  for (const next of incoming.engines) {
    const previous = engines.get(next.engine);
    if (previous && Date.parse(previous.capturedAt) > Date.parse(next.capturedAt)) continue;
    engines.set(next.engine, preserveUnexpiredQuotasOnTransientEmpty(previous, next, nowMs));
  }
  return {
    capturedAt:
      current && Date.parse(current.capturedAt) > Date.parse(incoming.capturedAt)
        ? current.capturedAt
        : incoming.capturedAt,
    engines: [...engines.values()].sort((a, b) => a.engine.localeCompare(b.engine)),
  };
}

export function createUsageLiveSync(handlers: UsageLiveSyncHandlers): UsageLiveSyncChannel {
  instanceCounter += 1;
  const senderId = `sync-${Date.now()}-${instanceCounter}-${Math.random().toString(36).slice(2, 8)}`;
  let closed = false;
  let channel: BroadcastChannel | undefined;

  const dispatch = (raw: unknown): void => {
    if (closed || !isRecord(raw)) return;
    if (typeof raw.senderId !== "string" || raw.senderId === senderId) return;
    if (raw.type === "hello") {
      handlers.onHello?.();
    } else if (raw.type === "overview" && isRecord(raw.overview)) {
      handlers.onOverview?.(raw.overview as unknown as DesktopAiUsageOverview);
    } else if (
      raw.type === "quotas" &&
      isRecord(raw.quotas) &&
      Array.isArray(raw.quotas.engines) &&
      raw.quotas.engines.every(
        (entry) =>
          isRecord(entry) && typeof entry.engine === "string" && Array.isArray(entry.quotas),
      )
    ) {
      handlers.onQuotas?.(raw.quotas as unknown as DesktopAiCliQuotasResponse);
    } else if (
      raw.type === "pool-select" &&
      typeof raw.engine === "string" &&
      typeof raw.fullLabel === "string"
    ) {
      handlers.onPoolSelect?.(raw.engine, raw.fullLabel);
    }
  };

  if (typeof BroadcastChannel !== "undefined") {
    try {
      channel = new BroadcastChannel(CHANNEL_NAME);
      channel.onmessage = (event: MessageEvent<unknown>) => {
        dispatch(event.data);
      };
    } catch {
      channel = undefined;
    }
  }

  const onStorage = (event: StorageEvent): void => {
    if (closed || event.key !== CHANNEL_NAME || !event.newValue) return;
    try {
      dispatch(JSON.parse(event.newValue));
    } catch {
      // Ignore malformed cross-tab payloads.
    }
  };

  if (typeof window !== "undefined") {
    window.addEventListener("storage", onStorage);
  }

  const post = (message: UsageLiveSyncMessage): void => {
    if (closed) return;
    const payload = plainDto(message);
    try {
      channel?.postMessage(payload);
    } catch {
      // Ignore closed or unsupported channel errors.
    }
    if (typeof window !== "undefined") {
      try {
        window.localStorage?.setItem(CHANNEL_NAME, JSON.stringify(payload));
      } catch {
        // Sandboxed iframes without localStorage rely on BroadcastChannel.
      }
    }
  };

  return {
    announceHello(): void {
      post({
        type: "hello",
        senderId,
        updatedAtMs: Date.now(),
      });
    },
    publishOverview(overview: DesktopAiUsageOverview): void {
      post({
        type: "overview",
        senderId,
        overview,
        updatedAtMs: Date.now(),
      });
    },
    publishQuotas(quotas: DesktopAiCliQuotasResponse): void {
      post({
        type: "quotas",
        senderId,
        quotas,
        updatedAtMs: Date.now(),
      });
    },
    publishPoolSelect(engine: string, fullLabel: string): void {
      post({
        type: "pool-select",
        senderId,
        engine,
        fullLabel,
        updatedAtMs: Date.now(),
      });
    },
    close(): void {
      if (closed) return;
      closed = true;
      if (typeof window !== "undefined") {
        window.removeEventListener("storage", onStorage);
      }
      try {
        channel?.close();
      } catch {
        // Ignore close errors.
      }
      channel = undefined;
    },
  };
}
