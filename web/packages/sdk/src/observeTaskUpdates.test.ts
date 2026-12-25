import { afterEach, describe, expect, it, vi } from "vitest";
import type { DesktopDataInvalidation, DesktopPushState } from "@desktop/contracts";
import { observeTaskUpdates } from "./observeTaskUpdates";

function setup(state: DesktopPushState) {
  const events = new Set<(value: DesktopDataInvalidation) => void>();
  const connections = new Set<(value: DesktopPushState) => void>();
  const client = {
    dataLinks: {
      connection: () => state,
      subscribe(listener: (value: DesktopDataInvalidation) => void) {
        events.add(listener);
        return () => {
          events.delete(listener);
        };
      },
      subscribeConnection(listener: (value: DesktopPushState) => void) {
        connections.add(listener);
        return () => {
          connections.delete(listener);
        };
      },
    },
  };
  return {
    client,
    event: (taskId: string) =>
      events.forEach((listener) =>
        listener({
          resource: "task",
          taskId,
          sourceAppId: "server",
          occurredAt: "2026-10-14T00:00:00Z",
        }),
      ),
    connection: (value: DesktopPushState) => {
      state = value;
      connections.forEach((listener) => listener(value));
    },
    events,
    connections,
  };
}

afterEach(() => vi.useRealTimers());
describe("task push observers", () => {
  it("replaces covered polling with exact task events and ends on terminal state", async () => {
    vi.useFakeTimers();
    const fixture = setup({ connected: true, resources: ["task"] });
    const refresh = vi.fn().mockResolvedValueOnce(true).mockResolvedValueOnce(false);
    const stop = observeTaskUpdates({
      client: fixture.client,
      resource: "task",
      taskId: "one",
      refresh,
      legacyIntervalMs: 1000,
    });
    await vi.advanceTimersByTimeAsync(5000);
    expect(refresh).toHaveBeenCalledTimes(1);
    fixture.event("two");
    expect(refresh).toHaveBeenCalledTimes(1);
    fixture.event("one");
    await Promise.resolve();
    await Promise.resolve();
    expect(refresh).toHaveBeenCalledTimes(2);
    expect(fixture.events.size).toBe(0);
    expect(fixture.connections.size).toBe(0);
    stop();
  });
  it("keeps uncovered fallback and relies on the host's combined version checks when covered", async () => {
    vi.useFakeTimers();
    const fixture = setup({ connected: false, resources: [] });
    const refresh = vi.fn().mockResolvedValue(true);
    const stop = observeTaskUpdates({
      client: fixture.client,
      resource: "task",
      taskId: "one",
      refresh,
      legacyIntervalMs: 1000,
    });
    await vi.advanceTimersByTimeAsync(1000);
    expect(refresh).toHaveBeenCalledTimes(2);
    fixture.connection({ connected: true, resources: ["task"] });
    await vi.advanceTimersByTimeAsync(10_000);
    const count = refresh.mock.calls.length;
    fixture.connection({ connected: false, resources: ["task"] });
    await vi.advanceTimersByTimeAsync(59_999);
    expect(refresh).toHaveBeenCalledTimes(count);
    await vi.advanceTimersByTimeAsync(1);
    expect(refresh).toHaveBeenCalledTimes(count);
    fixture.event("one");
    await Promise.resolve();
    expect(refresh).toHaveBeenCalledTimes(count + 1);
    stop();
  });
  it("coalesces events arriving while the initial snapshot is pending", async () => {
    vi.useFakeTimers();
    const fixture = setup({ connected: true, resources: ["task"] });
    let resolve!: (value: boolean) => void;
    const refresh = vi
      .fn()
      .mockImplementationOnce(
        () =>
          new Promise<boolean>((done) => {
            resolve = done;
          }),
      )
      .mockResolvedValue(true);
    const stop = observeTaskUpdates({
      client: fixture.client,
      resource: "task",
      taskId: "one",
      refresh,
      legacyIntervalMs: 1000,
    });
    fixture.event("one");
    fixture.event("one");
    resolve(true);
    await vi.advanceTimersByTimeAsync(0);
    expect(refresh).toHaveBeenCalledTimes(2);
    stop();
  });
});
