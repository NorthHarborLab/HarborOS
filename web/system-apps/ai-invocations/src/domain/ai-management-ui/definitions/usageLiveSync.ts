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

export function shouldAcceptIncomingQuotas(
  current: DesktopAiCliQuotasResponse | undefined,
  incoming: DesktopAiCliQuotasResponse,
): boolean {
  if (!current?.capturedAt || !incoming.capturedAt) return true;
  const currentMs = Date.parse(current.capturedAt);
  const incomingMs = Date.parse(incoming.capturedAt);
  if (!Number.isFinite(currentMs) || !Number.isFinite(incomingMs)) return true;
  return incomingMs >= currentMs;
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
    } else if (raw.type === "quotas" && isRecord(raw.quotas)) {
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
