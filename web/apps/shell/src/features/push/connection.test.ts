import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createDesktopPushConnection } from "./connection";
import {
  parsePushEvent,
  parsePushVersions,
  type DesktopPushEvent,
  type DesktopPushVersions,
} from "./api";

const event = (cursor: string, resource = "identity.permission"): DesktopPushEvent => ({
  version: 1,
  eventId: `event-${cursor}`,
  cursor,
  type: "data.changed",
  resource,
  occurredAt: "2026-10-14T00:00:00Z",
});
describe("desktop push connection", () => {
  let stop: (() => void) | undefined;
  beforeEach(() => {
    vi.useFakeTimers();
    vi.stubGlobal("document", { hidden: false });
  });
  afterEach(() => {
    stop?.();
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });
  function setup(initial?: DesktopPushVersions) {
    let receive: (value: DesktopPushEvent) => void = () => undefined;
    let finish: () => void = () => undefined;
    const api = {
      versions: vi.fn(async (signal: AbortSignal): Promise<DesktopPushVersions> => {
        signal.throwIfAborted();
        return (
          initial ?? {
            version: 1 as const,
            cursor: "0",
            versions: [{ resource: "identity.permission", version: "0" }],
            resources: ["identity.permission"],
          }
        );
      }),
      events: vi.fn((_cursor: string, signal: AbortSignal, callback: typeof receive) => {
        receive = callback;
        return new Promise<void>((resolve) => {
          finish = resolve;
          signal.addEventListener("abort", () => resolve());
        });
      }),
    };
    const changed = vi.fn(),
      state = vi.fn(),
      reconcile = vi.fn();
    const connection = createDesktopPushConnection({
      active: () => true,
      api,
      event: changed,
      state,
      reconcile,
      error: vi.fn(),
    });
    stop = () => connection.stop(true);
    connection.start();
    return {
      api,
      connection,
      changed,
      state,
      reconcile,
      receive: (value: DesktopPushEvent) => receive(value),
      finish: () => finish(),
    };
  }
  it("delivers invalidations once, rejects stale cursor, and never queries business data", async () => {
    const test = setup();
    await vi.advanceTimersByTimeAsync(0);
    test.receive(event("2"));
    test.receive(event("2"));
    test.receive(event("1"));
    expect(test.changed).toHaveBeenCalledTimes(1);
    expect(test.api.versions).toHaveBeenCalledTimes(1);
    test.receive({ ...event("1"), eventId: "revoke", type: "session.revoked" });
    expect(test.changed).toHaveBeenLastCalledWith(
      expect.objectContaining({ type: "session.revoked" }),
    );
  });
  it("checks versions every five minutes while connected and emits changed metadata", async () => {
    const test = setup();
    await vi.advanceTimersByTimeAsync(0);
    test.receive({ ...event("0"), type: "heartbeat", resources: ["identity.permission"] });
    test.api.versions.mockResolvedValue({
      version: 1,
      cursor: "0",
      versions: [{ resource: "identity.permission", version: "1" }],
      resources: ["identity.permission"],
    });
    await vi.advanceTimersByTimeAsync(299_999);
    expect(test.api.versions).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(1);
    expect(test.reconcile).toHaveBeenLastCalledWith(expect.anything(), [
      { resource: "identity.permission", version: "1" },
    ]);
  });
  it("retains a cursor across visibility suspension but clears it for logout and ignores old callbacks", async () => {
    const test = setup();
    await vi.advanceTimersByTimeAsync(0);
    test.receive(event("3"));
    test.connection.stop();
    test.receive(event("4"));
    expect(test.changed).toHaveBeenCalledTimes(1);
    test.connection.start();
    expect(test.api.events.mock.lastCall?.[0]).toBe("3");
    test.connection.stop(true);
    test.connection.start();
    expect(test.api.events.mock.lastCall?.[0]).toBe("");
  });
  it("accepts an authoritative reset after the durable log is restored to an earlier cursor", async () => {
    const test = setup();
    await vi.advanceTimersByTimeAsync(0);
    test.receive(event("9"));
    test.receive({
      ...event("0"),
      type: "reset",
      eventId: "reset-after-restore",
      resource: undefined,
    });
    expect(test.changed).toHaveBeenLastCalledWith(
      expect.objectContaining({ type: "reset", cursor: "0" }),
    );
    test.receive(event("1"));
    expect(test.changed).toHaveBeenLastCalledWith(
      expect.objectContaining({ type: "data.changed", cursor: "1" }),
    );
  });
  it("uses a one-minute version fallback while the stream cannot connect", async () => {
    const test = setup();
    await vi.advanceTimersByTimeAsync(0);
    test.api.events.mockRejectedValue(new Error("offline"));
    test.finish();
    await vi.advanceTimersByTimeAsync(60_000);
    expect(test.api.versions).toHaveBeenCalledTimes(2);
    expect(test.changed).not.toHaveBeenCalled();
  });
  it("seeds covered task hints so an already-completed task cannot be missed while its stream is offline", async () => {
    const vector = {
      resource: "audit.export",
      version: "5",
      permissionResource: "audit.event",
      permissionAction: "export",
    };
    const test = setup({
      version: 1,
      cursor: "5",
      resources: ["audit.export"],
      versions: [vector],
    });
    await vi.advanceTimersByTimeAsync(0);
    expect(test.reconcile).toHaveBeenLastCalledWith(expect.anything(), [vector]);
  });
  it("keeps private audit scopes independent and uses event cursors rather than entity revisions", async () => {
    const personal = {
      resource: "audit.export",
      version: "1",
      permissionResource: "audit.event",
      permissionAction: "export",
    };
    const system = {
      resource: "audit.export",
      version: "7",
      permissionResource: "audit.system",
      permissionAction: "export",
    };
    const test = setup({
      version: 1,
      cursor: "7",
      resources: ["audit.export"],
      versions: [personal, system],
    });
    await vi.advanceTimersByTimeAsync(0);
    test.receive({
      ...event("8", "audit.export"),
      type: "task.changed",
      resourceVersion: "3",
      permissionResource: "audit.event",
      permissionAction: "export",
    });
    test.api.versions.mockResolvedValue({
      version: 1,
      cursor: "8",
      resources: ["audit.export"],
      versions: [{ ...personal, version: "8" }, system],
    });
    await test.connection.reconcile();
    expect(test.reconcile).toHaveBeenLastCalledWith(expect.anything(), []);
    test.api.versions.mockResolvedValue({
      version: 1,
      cursor: "9",
      resources: ["audit.export"],
      versions: [
        { ...personal, version: "8" },
        { ...system, version: "9" },
      ],
    });
    await test.connection.reconcile();
    expect(test.reconcile).toHaveBeenLastCalledWith(expect.anything(), [
      { ...system, version: "9" },
    ]);
  });
  it("does not abort or duplicate a version check when the SSE transport retries", async () => {
    const test = setup();
    await vi.advanceTimersByTimeAsync(0);
    let signal: AbortSignal | undefined;
    let finish: (value: DesktopPushVersions) => void = () => undefined;
    test.api.versions.mockImplementationOnce((requestSignal) => {
      signal = requestSignal;
      return new Promise((resolve) => {
        finish = resolve;
      });
    });
    const checking = test.connection.reconcile();
    const same = test.connection.reconcile();
    test.api.events.mockRejectedValue(new Error("offline"));
    test.finish();
    await vi.advanceTimersByTimeAsync(2_000);
    expect(test.api.events.mock.calls.length).toBeGreaterThan(1);
    expect(signal?.aborted).toBe(false);
    expect(test.api.versions).toHaveBeenCalledTimes(2);
    finish({ version: 1, cursor: "0", resources: [], versions: [] });
    await Promise.all([checking, same]);
  });
  it("merges a late version snapshot without regressing a streamed scope or hiding another scope's change", async () => {
    const test = setup();
    await vi.advanceTimersByTimeAsync(0);
    test.receive({ ...event("5", "orders"), resourceVersion: "1" });
    test.api.versions.mockResolvedValue({
      version: 1,
      cursor: "4",
      resources: ["identity.permission"],
      versions: [
        { resource: "orders", version: "4" },
        { resource: "identity.permission", version: "1" },
      ],
    });
    await test.connection.reconcile();
    expect(test.reconcile).toHaveBeenLastCalledWith(expect.anything(), [
      { resource: "identity.permission", version: "1" },
    ]);
    test.api.versions.mockResolvedValue({
      version: 1,
      cursor: "5",
      resources: ["identity.permission"],
      versions: [
        { resource: "orders", version: "5" },
        { resource: "identity.permission", version: "1" },
      ],
    });
    await test.connection.reconcile();
    expect(test.reconcile).toHaveBeenLastCalledWith(expect.anything(), []);
    test.receive({ ...event("5", "orders"), eventId: "already-reconciled" });
    expect(test.changed).toHaveBeenCalledTimes(1);
  });
  it("updates monitor subscriptions in place without reconnecting SSE and forwards transient invalidations", async () => {
    let streamOpened:
      | ((meta: { streamId?: string; capabilities: ReadonlySet<string> }) => void)
      | undefined;
    let invalidateCb:
      | ((value: { version: 1; eventId: string; resource: string; occurredAt: string }) => void)
      | undefined;
    let receive: (value: DesktopPushEvent) => void = () => undefined;
    const updateMonitorSubscription = vi.fn(async () => true);
    const api = {
      versions: vi.fn(async (): Promise<DesktopPushVersions> => ({
        version: 1,
        cursor: "0",
        versions: [],
        resources: [],
      })),
      updateMonitorSubscription,
      events: vi.fn(
        (
          _cursor: string,
          signal: AbortSignal,
          callback: typeof receive,
          callbacks?: {
            streamOpened?: typeof streamOpened;
            invalidate?: typeof invalidateCb;
          },
        ) => {
          receive = callback;
          streamOpened = callbacks?.streamOpened;
          invalidateCb = callbacks?.invalidate;
          return new Promise<void>((resolve) => {
            signal.addEventListener("abort", () => resolve());
          });
        },
      ),
    };
    const invalidated = vi.fn();
    let header = btoa(JSON.stringify({ interval: 2000 }));
    const connection = createDesktopPushConnection({
      active: () => true,
      api,
      event: vi.fn(),
      invalidate: invalidated,
      state: vi.fn(),
      reconcile: vi.fn(),
      error: vi.fn(),
      monitorHeader: () => header,
    });
    stop = () => connection.stop(true);
    connection.start();
    await vi.advanceTimersByTimeAsync(0);
    streamOpened?.({
      streamId: "stream-live-1",
      capabilities: new Set(["monitor", "notification", "invalidation"]),
    });
    receive({ ...event("1"), type: "heartbeat", resource: undefined });
    header = btoa(JSON.stringify({ interval: 1000, query: { limit: 100 } }));
    connection.resubscribe();
    await vi.advanceTimersByTimeAsync(0);
    expect(updateMonitorSubscription).toHaveBeenCalledWith(
      "stream-live-1",
      header,
      expect.any(AbortSignal),
    );
    expect(api.events).toHaveBeenCalledTimes(1);
    invalidateCb?.({
      version: 1,
      eventId: "live-1",
      resource: "ai.usage",
      occurredAt: "2026-12-29T00:00:00Z",
    });
    invalidateCb?.({
      version: 1,
      eventId: "live-1",
      resource: "ai.usage",
      occurredAt: "2026-12-29T00:00:00Z",
    });
    invalidateCb?.({
      version: 1,
      eventId: "live-2",
      resource: "ai.usage",
      occurredAt: "2026-12-29T00:00:02Z",
    });
    expect(invalidated).toHaveBeenCalledTimes(2);
  });
});
describe("desktop push wire validation", () => {
  it("accepts nullable optional fields and preserves operation identity", () => {
    expect(parsePushEvent({ ...event("9"), operationId: "operation", taskId: null })).toMatchObject(
      { operationId: "operation" },
    );
    expect(
      parsePushVersions({ version: 1, cursor: "0", resources: ["orders", "orders"], versions: [] })
        .resources,
    ).toEqual(["orders"]);
  });
  it("rejects unsupported envelopes and missing data resource", () => {
    expect(() => parsePushEvent({ ...event("1"), version: 2 })).toThrow();
    expect(() => parsePushEvent({ ...event("1"), resource: null })).toThrow();
    expect(() =>
      parsePushVersions({ version: 1, cursor: "nan", resources: [], versions: [] }),
    ).toThrow();
  });
});
