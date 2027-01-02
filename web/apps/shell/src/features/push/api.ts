import { ApiError } from "../auth/api";
import type { MonitorSubscription, MonitorFrame } from "@desktop/contracts";
import { parseHostMonitorSnapshot, parseMonitorSummary } from "../hostMonitor/json";
import { monitorDecoder } from "../hostMonitor/stream";
import { monitorSnapshot } from "../hostMonitor/bridge";
import type { DesktopNotificationEvent } from "../notifications/types";

export interface DesktopPushEvent {
  version: 1;
  eventId: string;
  cursor: string;
  type:
    | "data.changed"
    | "control.changed"
    | "task.changed"
    | "reset"
    | "heartbeat"
    | "session.revoked";
  resource?: string;
  occurredAt: string;
  taskId?: string;
  resourceVersion?: string;
  operationId?: string;
  resources?: string[];
  permissionResource?: string;
  permissionAction?: string;
}
export interface DesktopPushVersion {
  resource: string;
  version: string;
  permissionResource?: string;
  permissionAction?: string;
  taskId?: string;
}
export interface DesktopPushVersions {
  version: 1;
  cursor: string;
  versions: DesktopPushVersion[];
  resources: string[];
}
export interface DesktopTransientInvalidation {
  version: 1;
  eventId: string;
  resource: string;
  occurredAt: string;
}
export interface DesktopStreamMetadata {
  streamId?: string;
  capabilities: ReadonlySet<string>;
}
export interface DesktopPushCallbacks {
  versions?(snapshot: DesktopPushVersions): void;
  monitorHeader?: string;
  monitor?(event: MonitorFrame): void;
  invalidate?(event: DesktopTransientInvalidation): void;
  streamOpened?(meta: DesktopStreamMetadata): void;
  notificationCursor: string;
  notification(event: DesktopNotificationEvent): void;
}

export const SSE_STREAM_ENDPOINTS = [
  "/api/system/events/stream",
  "/api/desktop/events/stream",
] as const;

export const SUBSCRIPTION_ENDPOINTS = [
  "/api/desktop/events/subscription",
  "/api/system/events/subscription",
] as const;

export const VERSIONS_ENDPOINT = "/api/desktop/events/versions";
const FALLBACK_POLL_INTERVAL_MS = 15_000;
const MONITOR_SSE_HANDSHAKE_GRACE_MS = 750;

export function parsePushEvent(value: unknown): DesktopPushEvent {
  const data = (value && typeof value === "object" ? value : {}) as Record<string, unknown>;
  if (
    data.version !== 1 ||
    typeof data.eventId !== "string" ||
    !data.eventId ||
    typeof data.type !== "string" ||
    ![
      "data.changed",
      "control.changed",
      "task.changed",
      "reset",
      "heartbeat",
      "session.revoked",
    ].includes(data.type) ||
    (data.resources != null &&
      (!Array.isArray(data.resources) ||
        data.resources.some((item) => typeof item !== "string"))) ||
    (data.resource != null && typeof data.resource !== "string") ||
    typeof data.cursor !== "string" ||
    !/^\d+$/.test(data.cursor)
  ) {
    throw new Error("桌面推送事件格式无效");
  }
  if (data.type === "data.changed" && (typeof data.resource !== "string" || !data.resource)) {
    throw new Error("桌面推送事件缺少资源标识");
  }
  return data as unknown as DesktopPushEvent;
}

export function parsePushVersions(value: unknown): DesktopPushVersions {
  const data = (value && typeof value === "object" ? value : {}) as Record<string, unknown>;
  if (
    data.version !== 1 ||
    typeof data.cursor !== "string" ||
    !/^\d+$/.test(data.cursor) ||
    !Array.isArray(data.versions) ||
    data.versions.some(
      (entry) => !entry || typeof entry.resource !== "string" || typeof entry.version !== "string",
    )
  ) {
    throw new Error("桌面推送版本快照无效");
  }
  const resources = Array.isArray(data.resources)
    ? [...new Set(data.resources.filter((item): item is string => typeof item === "string"))]
    : [];
  return {
    ...(data as unknown as DesktopPushVersions),
    resources,
  };
}

export interface ParsedSseFrame {
  event?: string;
  id?: string;
  data: string;
}

export function parseSseBuffer(buffer: string): { frames: ParsedSseFrame[]; rest: string } {
  // Preserve the unfinished block verbatim: a CR/LF pair can span reads.
  const blocks = buffer.split(/(?:\r\n|\r(?!\n)|\n)(?:\r\n|\r(?!\n)|\n)/);
  const rest = (blocks.pop() ?? "").replace(/^[\r\n]+/, "");
  const frames: ParsedSseFrame[] = [];
  for (const block of blocks) {
    if (!block.trim()) continue;
    let event: string | undefined;
    let id: string | undefined;
    const dataLines: string[] = [];
    for (const line of block.split(/\r\n?|\n/)) {
      if (line.startsWith(":")) continue;
      const sep = line.indexOf(":");
      const field = sep >= 0 ? line.slice(0, sep) : line;
      const rawValue = sep >= 0 ? line.slice(sep + 1) : "";
      const value = rawValue.startsWith(" ") ? rawValue.slice(1) : rawValue;
      if (field === "event") event = value;
      else if (field === "id" && !value.includes("\0")) id = value;
      else if (field === "data") dataLines.push(value);
    }
    if (dataLines.length) {
      frames.push({
        ...(event ? { event } : {}),
        ...(id ? { id } : {}),
        data: dataLines.join("\n"),
      });
    }
  }
  return { frames, rest };
}

function buildStreamUrl(
  endpoint: string,
  cursor: string,
  callbacks?: DesktopPushCallbacks,
): string {
  const params = new URLSearchParams();
  if (cursor) params.set("cursor", cursor);
  if (callbacks?.notificationCursor) params.set("notificationCursor", callbacks.notificationCursor);
  const query = params.toString();
  return query ? `${endpoint}?${query}` : endpoint;
}

function emptyVersionsSnapshot(): DesktopPushVersions {
  return {
    version: 1,
    cursor: String(Date.now()),
    versions: [],
    resources: [],
  };
}

function dispatchSseFrame(
  frame: ParsedSseFrame,
  receive: (event: DesktopPushEvent) => void,
  decodeMonitor: ReturnType<typeof monitorDecoder>,
  callbacks?: DesktopPushCallbacks,
): void {
  try {
    const payload: unknown = JSON.parse(frame.data);
    if (!payload || typeof payload !== "object") return;
    if (frame.event === "notification") {
      const event = payload as DesktopNotificationEvent;
      if (
        event.protocolVersion === 1 &&
        typeof event.eventId === "string" &&
        typeof event.cursor === "string" &&
        ["notification.created", "notifications.read", "reset", "heartbeat"].includes(event.type) &&
        typeof event.summary?.cursor === "string" &&
        typeof event.summary.inboxUnreadCount === "number" &&
        Array.isArray(event.summary.modules)
      )
        callbacks?.notification(event);
      return;
    }
    if (frame.event === "invalidate") {
      const event = payload as Partial<DesktopTransientInvalidation>;
      if (
        event.version === 1 &&
        typeof event.eventId === "string" &&
        event.eventId &&
        typeof event.resource === "string" &&
        event.resource
      ) {
        callbacks?.invalidate?.({
          version: 1,
          eventId: event.eventId,
          resource: event.resource,
          occurredAt: typeof event.occurredAt === "string" ? event.occurredAt : new Date().toISOString(),
        });
      }
      return;
    }
    if (frame.event === "monitor") {
      if (!callbacks?.monitor) return;
      if ("monitor" in payload) return decodeMonitor(payload);
      const event = payload as MonitorFrame;
      if (event.kind === "summary") {
        callbacks.monitor({ kind: "summary", sample: parseMonitorSummary(event.sample) });
      } else if (event.kind === "snapshot") {
        callbacks.monitor({ kind: "snapshot", sample: parseHostMonitorSnapshot(event.sample) });
      } else if (
        event.kind === "status" &&
        ["paused", "disconnected", "unavailable", "forbidden"].includes(event.state)
      ) {
        callbacks.monitor(event);
      }
      return;
    }
    receive(parsePushEvent(payload));
  } catch {
    // A malformed frame must not interrupt subsequent events.
  }
}

async function consumeSseResponse(
  response: Response,
  signal: AbortSignal,
  receive: (event: DesktopPushEvent) => void,
  callbacks?: DesktopPushCallbacks,
): Promise<void> {
  const reader = response.body?.getReader();
  if (!reader) throw new Error("推送流响应正文不可读");
  const decoder = new TextDecoder();
  const decodeMonitor = monitorDecoder((event) => callbacks?.monitor?.(event));
  let buffer = "";
  const abortReader = () => {
    void reader.cancel().catch(() => undefined);
  };
  signal.addEventListener("abort", abortReader, { once: true });
  try {
    while (!signal.aborted) {
      const { done, value } = await reader.read();
      if (done) break;
      buffer += decoder.decode(value, { stream: true });
      const { frames, rest } = parseSseBuffer(buffer);
      if (rest.length > 1_048_576) throw new Error("推送事件过大");
      buffer = rest;
      for (const frame of frames) {
        if (signal.aborted) return;
        dispatchSseFrame(frame, receive, decodeMonitor, callbacks);
      }
    }
    // SSE requires a blank line. Discard an incomplete event at EOF.
  } catch (error) {
    if (!signal.aborted) throw error;
  } finally {
    signal.removeEventListener("abort", abortReader);
    if (!signal.aborted) abortReader();
    reader.releaseLock();
  }
}

async function openEventStream(
  cursor: string,
  signal: AbortSignal,
  callbacks?: DesktopPushCallbacks,
): Promise<Response | null> {
  const headers = new Headers({ Accept: "text/event-stream" });
  if (callbacks?.monitorHeader) headers.set("X-Desktop-Monitor", callbacks.monitorHeader);
  for (const endpoint of SSE_STREAM_ENDPOINTS) {
    if (signal.aborted) return null;
    try {
      const response = await fetch(buildStreamUrl(endpoint, cursor, callbacks), {
        method: "GET",
        headers,
        mode: "same-origin",
        credentials: "same-origin",
        cache: "no-store",
        signal,
      });
      if (
        !signal.aborted &&
        response.ok &&
        response.body &&
        response.headers.get("Content-Type")?.split(";")[0]?.trim().toLowerCase() ===
          "text/event-stream"
      ) {
        return response;
      }
      void response.body?.cancel().catch(() => undefined);
      if ([401, 403, 429].includes(response.status)) return null;
    } catch {
      if (signal.aborted) return null;
    }
  }
  return null;
}

function parseMonitorHeaderPayload(monitorHeader?: string): MonitorSubscription | null {
  if (!monitorHeader) return null;
  const header = Uint8Array.from(atob(monitorHeader), (c) => c.charCodeAt(0));
  return JSON.parse(new TextDecoder().decode(header)) as MonitorSubscription;
}

function parseStreamCapabilities(response: Response): DesktopStreamMetadata {
  const streamId = response.headers.get("X-MistyBerry-Stream-Id")?.trim() || undefined;
  const raw = response.headers.get("X-MistyBerry-Stream-Capabilities") ?? "";
  const capabilities = new Set(
    raw
      .split(",")
      .map((item) => item.trim().toLowerCase())
      .filter(Boolean),
  );
  return { streamId, capabilities };
}

// Legacy fallback when the SSE server does not advertise native monitor streaming.
function startMonitorPolling(signal: AbortSignal, callbacks?: DesktopPushCallbacks) {
  const receive = callbacks?.monitor;
  if (signal.aborted || !callbacks?.monitorHeader || !receive) return;
  const parsed = parseMonitorHeaderPayload(callbacks.monitorHeader);
  if (!parsed) return;
  const { query, interval } = parsed;
  if (interval !== 1000 && interval !== 2000 && interval !== 5000) return;
  let pending: AbortController | undefined;
  async function tick() {
    if (pending || signal.aborted) return;
    const controller = new AbortController();
    pending = controller;
    const timeout = setTimeout(() => controller.abort(), 10_000);
    try {
      const sample = await monitorSnapshot(controller.signal, query ?? { summaryOnly: true });
      if (!signal.aborted && !controller.signal.aborted)
        receive?.({ kind: query ? "snapshot" : "summary", sample });
    } catch (error) {
      if (!signal.aborted && pending === controller)
        receive?.({
          kind: "status",
          state: error instanceof ApiError && error.status === 403 ? "forbidden" : "unavailable",
        });
    } finally {
      clearTimeout(timeout);
      pending = undefined;
    }
  }
  const timer = setInterval(() => void tick(), interval);
  function stop() {
    clearInterval(timer);
    pending?.abort();
    pending = undefined;
    signal.removeEventListener("abort", stop);
  }
  signal.addEventListener("abort", stop, { once: true });
  void tick();
  return stop;
}

export const desktopPushApi = {
  async updateMonitorSubscription(
    streamId: string,
    monitorHeader: string | undefined,
    signal?: AbortSignal,
  ): Promise<boolean> {
    if (!streamId || signal?.aborted) return false;
    let monitor: MonitorSubscription | null = null;
    try {
      monitor = parseMonitorHeaderPayload(monitorHeader);
    } catch {
      return false;
    }
    const body = JSON.stringify({ streamId, monitor });
    for (const endpoint of SUBSCRIPTION_ENDPOINTS) {
      if (signal?.aborted) return false;
      try {
        const response = await fetch(endpoint, {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body,
          mode: "same-origin",
          credentials: "same-origin",
          cache: "no-store",
          signal,
        });
        if (response.ok) return true;
        if ([400, 401, 403, 404].includes(response.status)) return false;
      } catch {
        if (signal?.aborted) return false;
      }
    }
    return false;
  },
  async versions(signal: AbortSignal): Promise<DesktopPushVersions> {
    signal.throwIfAborted();
    try {
      const response = await fetch(VERSIONS_ENDPOINT, {
        method: "GET",
        headers: { Accept: "application/json" },
        credentials: "same-origin",
        cache: "no-store",
        signal,
      });
      signal.throwIfAborted();
      if (!response.ok) return emptyVersionsSnapshot();
      const payload: unknown = await response.json();
      signal.throwIfAborted();
      return parsePushVersions(payload);
    } catch {
      if (signal.aborted) throw new DOMException("Aborted", "AbortError");
      return emptyVersionsSnapshot();
    }
  },
  async events(
    cursor: string,
    signal: AbortSignal,
    receive: (event: DesktopPushEvent) => void,
    callbacks?: DesktopPushCallbacks,
  ): Promise<void> {
    let stopMonitor: (() => void) | undefined;
    let streamNegotiated = false;
    const ensureFallbackMonitorPolling = () => {
      if (!stopMonitor && !signal.aborted) {
        stopMonitor = startMonitorPolling(signal, callbacks);
      }
    };
    const clearFallbackMonitorPolling = () => {
      stopMonitor?.();
      stopMonitor = undefined;
    };
    // Give native SSE handshake a brief grace window so healthy servers never trigger HTTP monitor polling.
    const handshakeGraceTimer =
      callbacks?.monitorHeader && callbacks.monitor
        ? setTimeout(() => {
            if (!streamNegotiated) ensureFallbackMonitorPolling();
          }, MONITOR_SSE_HANDSHAKE_GRACE_MS)
        : undefined;
    try {
      const stream = await openEventStream(cursor, signal, callbacks);
      streamNegotiated = true;
      if (handshakeGraceTimer !== undefined) clearTimeout(handshakeGraceTimer);
      if (stream && !signal.aborted) {
        const meta = parseStreamCapabilities(stream);
        callbacks?.streamOpened?.(meta);
        if (meta.capabilities.has("monitor")) {
          clearFallbackMonitorPolling();
        } else {
          ensureFallbackMonitorPolling();
        }
        await consumeSseResponse(stream, signal, receive, callbacks);
        return;
      }
      if (signal.aborted) {
        void stream?.body?.cancel().catch(() => undefined);
        return;
      }
      ensureFallbackMonitorPolling();

      // Graceful polling fallback when backend SSE streams are unavailable.
      let lastPolledCursor = cursor;
      const pollVersions = async () => {
        if (signal.aborted) return;
        try {
          const response = await fetch(VERSIONS_ENDPOINT, {
            method: "GET",
            headers: { Accept: "application/json" },
            credentials: "same-origin",
            cache: "no-store",
            signal,
          });
          if (!response.ok) return;
          const snapshot = parsePushVersions((await response.json()) as unknown);
          if (signal.aborted) return;
          callbacks?.versions?.(snapshot);
          if (!signal.aborted && snapshot.cursor !== lastPolledCursor) {
            lastPolledCursor = snapshot.cursor;
            receive({
              version: 1,
              eventId: `poll-${snapshot.cursor}`,
              cursor: snapshot.cursor,
              type: "heartbeat",
              occurredAt: new Date().toISOString(),
              resources: snapshot.resources,
            });
          }
        } catch {
          // Stay quiet during transient polling failures; caller handles reconnects.
        }
      };

      let polling = false;
      async function tick() {
        if (polling || signal.aborted) return;
        polling = true;
        try {
          await pollVersions();
        } finally {
          polling = false;
        }
      }
      const timer = setInterval(() => void tick(), FALLBACK_POLL_INTERVAL_MS);
      void tick();
      await new Promise<void>((resolve) => {
        const done = () => {
          clearInterval(timer);
          resolve();
        };
        if (signal.aborted) done();
        else signal.addEventListener("abort", done, { once: true });
      });
    } finally {
      if (handshakeGraceTimer !== undefined) clearTimeout(handshakeGraceTimer);
      clearFallbackMonitorPolling();
    }
  },
};
