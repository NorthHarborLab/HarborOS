import type { MonitorFrame } from "@desktop/contracts";
import {
  desktopPushApi,
  type DesktopPushEvent,
  type DesktopPushVersion,
  type DesktopPushVersions,
  type DesktopTransientInvalidation,
} from "./api";
import type { DesktopNotificationEvent } from "../notifications/types";

export function createDesktopPushConnection(options: {
  active(): boolean;
  event(value: DesktopPushEvent): void;
  invalidate?(value: DesktopTransientInvalidation): void;
  state(value: { connected: boolean; resources: string[] }): void;
  reconcile(value: DesktopPushVersions, changed: DesktopPushVersion[]): void;
  error(error: unknown): void;
  monitorHeader?(): string | undefined;
  monitor?(event: MonitorFrame): void;
  monitorDisconnected?(): void;
  notificationCursor?(): string;
  notification?(event: DesktopNotificationEvent): void;
  api?: Pick<typeof desktopPushApi, "versions" | "events"> &
    Partial<Pick<typeof desktopPushApi, "updateMonitorSubscription">>;
}) {
  const api = options.api ?? desktopPushApi;
  let generation = 0;
  let controller: AbortController | undefined;
  let reconciliationController: AbortController | undefined;
  let reconciling: { generation: number; promise: Promise<void> } | undefined;
  let retryTimer: ReturnType<typeof setTimeout> | undefined;
  let checkTimer: ReturnType<typeof setTimeout> | undefined;
  let connected = false;
  let activeStreamId: string | undefined;
  let streamCapabilities: ReadonlySet<string> = new Set();
  let resources: string[] = [];
  let cursor = "";
  let attempts = 0;
  const seen = new Set<string>();
  const versions = new Map<string, string>();
  let hasBaseline = false;
  const current = (expected: number) =>
    expected === generation && options.active() && !document.hidden;

  function publishState() {
    options.state({ connected, resources: [...resources] });
  }
  function scheduleCheck(expected: number, replace = false) {
    if (checkTimer !== undefined && !replace) return;
    clearTimeout(checkTimer);
    if (!current(expected)) return;
    checkTimer = setTimeout(
      () => {
        checkTimer = undefined;
        void reconcile(expected);
      },
      connected ? 300_000 : 60_000,
    );
  }
  function reconcile(expected = generation, snapshot?: DesktopPushVersions): Promise<void> {
    if (!current(expected)) return Promise.resolve();
    if (reconciling?.generation === expected) return reconciling.promise;
    const signal = reconciliationController?.signal;
    if (!signal || signal.aborted) return Promise.resolve();
    const pending = (async () => {
      try {
        const value = snapshot ?? (await api.versions(signal));
        if (!current(expected)) return;
        resources = value.resources;
        // A snapshot can lag a frame for one resource while still reconciling another resource.
        const merged = value.versions.map((entry) => {
          const known = versions.get(versionKey(entry));
          return known &&
            /^\d+$/u.test(known) &&
            /^\d+$/u.test(entry.version) &&
            BigInt(known) > BigInt(entry.version)
            ? { ...entry, version: known }
            : entry;
        });
        const changed = merged.filter((entry) =>
          hasBaseline
            ? versions.get(versionKey(entry)) !== entry.version
            : value.resources.includes(entry.resource),
        );
        for (const entry of merged) versions.set(versionKey(entry), entry.version);
        hasBaseline = true;
        publishState();
        options.reconcile(value, changed);
      } catch (error) {
        if (current(expected)) options.error(error);
      } finally {
        scheduleCheck(expected);
      }
    })().finally(() => {
      if (reconciling?.promise === pending) reconciling = undefined;
    });
    reconciling = { generation: expected, promise: pending };
    return pending;
  }
  async function connect(expected: number) {
    if (!current(expected)) return;
    const connection = new AbortController();
    controller?.abort();
    controller = connection;
    try {
      await api.events(
        cursor,
        connection.signal,
        (event) => {
          if (!current(expected) || connection.signal.aborted) return;
          if (
            event.type !== "session.revoked" &&
            event.type !== "reset" &&
            cursor &&
            BigInt(event.cursor) < BigInt(cursor)
          )
            return;
          const wasConnected = connected;
          connected = true;
          attempts = 0;
          if (event.resources) resources = event.resources;
          publishState();
          if (!wasConnected) scheduleCheck(expected, true);
          if (seen.has(event.eventId)) return;
          if (event.type === "reset") {
            seen.clear();
            versions.clear();
            hasBaseline = false;
          }
          seen.add(event.eventId);
          if (seen.size > 1_000) seen.delete(seen.values().next().value ?? "");
          cursor = event.cursor;
          if (event.resource) {
            const key = versionKey({ ...event, resource: event.resource });
            const known = versions.get(key);
            if (
              hasBaseline &&
              ["data.changed", "control.changed", "task.changed"].includes(event.type) &&
              known &&
              /^\d+$/u.test(known) &&
              BigInt(event.cursor) <= BigInt(known)
            )
              return;
            if (!known || !/^\d+$/u.test(known) || BigInt(event.cursor) > BigInt(known))
              versions.set(key, event.cursor);
          }
          options.event(event);
        },
        {
          versions(snapshot) {
            if (current(expected) && !connection.signal.aborted) void reconcile(expected, snapshot);
          },
          streamOpened(meta) {
            if (!current(expected) || connection.signal.aborted) return;
            activeStreamId = meta.streamId;
            streamCapabilities = meta.capabilities;
          },
          monitorHeader: options.monitorHeader?.(),
          monitor(event) {
            if (current(expected) && !connection.signal.aborted) options.monitor?.(event);
          },
          invalidate(event) {
            if (!current(expected) || connection.signal.aborted) return;
            if (seen.has(event.eventId)) return;
            seen.add(event.eventId);
            if (seen.size > 1_000) seen.delete(seen.values().next().value ?? "");
            options.invalidate?.(event);
          },
          notificationCursor: options.notificationCursor?.() ?? "",
          notification(event) {
            if (!current(expected) || connection.signal.aborted) return;
            const wasConnected = connected;
            connected = true;
            attempts = 0;
            publishState();
            if (!wasConnected) scheduleCheck(expected, true);
            options.notification?.(event);
          },
        },
      );
    } catch (error) {
      if (current(expected) && !connection.signal.aborted) options.error(error);
    } finally {
      if (current(expected) && !connection.signal.aborted) {
        const wasConnected = connected;
        options.monitorDisconnected?.();
        connected = false;
        activeStreamId = undefined;
        streamCapabilities = new Set();
        publishState();
        scheduleCheck(expected, wasConnected);
        const maximum = Math.min(30_000, 1_000 * 2 ** Math.min(attempts++, 5));
        retryTimer = setTimeout(
          () => void connect(expected),
          maximum * (0.5 + Math.random() * 0.5),
        );
      }
    }
  }
  function stop(reset = false) {
    generation += 1;
    controller?.abort();
    controller = undefined;
    reconciliationController?.abort();
    reconciliationController = undefined;
    reconciling = undefined;
    clearTimeout(retryTimer);
    clearTimeout(checkTimer);
    checkTimer = undefined;
    connected = false;
    activeStreamId = undefined;
    streamCapabilities = new Set();
    if (reset) {
      cursor = "";
      resources = [];
      attempts = 0;
      seen.clear();
      versions.clear();
      hasBaseline = false;
    }
    publishState();
  }
  function start() {
    stop();
    if (!options.active() || document.hidden) return;
    const expected = generation;
    reconciliationController = new AbortController();
    void connect(expected);
    void reconcile(expected);
  }
  function resubscribe() {
    if (!current(generation) || !reconciliationController) return;
    const expected = generation;
    const streamId = activeStreamId;
    if (
      connected &&
      streamId &&
      streamCapabilities.has("monitor") &&
      typeof api.updateMonitorSubscription === "function"
    ) {
      const signal = controller?.signal;
      void api
        .updateMonitorSubscription(streamId, options.monitorHeader?.(), signal)
        .then((ok) => {
          if (!ok && current(expected) && activeStreamId === streamId) {
            clearTimeout(retryTimer);
            void connect(expected);
          }
        })
        .catch(() => {
          if (current(expected) && activeStreamId === streamId) {
            clearTimeout(retryTimer);
            void connect(expected);
          }
        });
      return;
    }
    clearTimeout(retryTimer);
    void connect(expected);
  }
  return { start, stop, resubscribe, reconcile: () => reconcile() };
}

function versionKey(
  value: Pick<
    DesktopPushVersion,
    "resource" | "permissionResource" | "permissionAction" | "taskId"
  >,
): string {
  return JSON.stringify([
    value.resource,
    value.permissionResource ?? value.resource,
    value.permissionAction ?? (value.resource === "audit.export" ? "export" : "read"),
    value.taskId ?? "",
  ]);
}
