import { afterEach, describe, expect, it, vi } from "vitest";
import {
  desktopPushApi,
  parsePushEvent,
  parsePushVersions,
  parseSseBuffer,
  SSE_STREAM_ENDPOINTS,
} from "./api";

afterEach(() => {
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

function createSseStream(chunks: string[]): ReadableStream<Uint8Array> {
  const encoder = new TextEncoder();
  return new ReadableStream<Uint8Array>({
    start(controller) {
      for (const chunk of chunks) {
        controller.enqueue(encoder.encode(chunk));
      }
      controller.close();
    },
  });
}

describe("desktopPushApi (MistyBerry)", () => {
  it("falls back cleanly to an empty versions snapshot when endpoint is unavailable", async () => {
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => new Response(null, { status: 404 })),
    );
    const controller = new AbortController();
    const versions = await desktopPushApi.versions(controller.signal);
    expect(versions.version).toBe(1);
    expect(versions.versions).toEqual([]);
  });

  it("validates event and version envelope shapes", () => {
    expect(
      parsePushEvent({ version: 1, eventId: "e1", cursor: "1", type: "heartbeat" }).eventId,
    ).toBe("e1");
    expect(() => parsePushEvent({ version: 2 })).toThrow();
    expect(parsePushVersions({ version: 1, cursor: "1", versions: [], resources: [] }).cursor).toBe(
      "1",
    );
    expect(() => parsePushVersions({ version: 1 })).toThrow();
  });

  it("parses chunked SSE frames including named events", () => {
    const first = parseSseBuffer('data: {"version":1,"eventId":"a","cursor":"1"');
    expect(first.frames).toEqual([]);
    const second = parseSseBuffer(
      `${first.rest},"type":"heartbeat"}\n\nevent: notification\ndata: {"id":"n1"}\n\n`,
    );
    expect(second.frames).toHaveLength(2);
    expect(second.frames[1]).toEqual({ event: "notification", data: '{"id":"n1"}' });
  });

  it("keeps CRLF, multiline data and named events intact across byte boundaries", () => {
    const frames = [];
    let rest = "";
    for (const char of ": ping\r\nevent: monitor\r\nid: 1\r\ndata: one\r\ndata: two\r\n\r\n") {
      const result = parseSseBuffer(rest + char);
      frames.push(...result.frames);
      rest = result.rest;
    }
    expect(rest).toBe("");
    expect(frames).toEqual([{ event: "monitor", id: "1", data: "one\ntwo" }]);
  });

  it("skips HTML fallback pages, malformed named events and incomplete final frames", async () => {
    const event = 'data: {"version":1,"eventId":"a","cursor":"1","type":"heartbeat"}';
    const fetch = vi
      .fn()
      .mockResolvedValueOnce(new Response("<html/>"))
      .mockResolvedValueOnce(
        new Response(
          createSseStream([
            "event: notification\ndata: null\n\nevent: monitor\ndata: {}\n\n",
            event + "\n\n" + event,
          ]),
          { headers: { "Content-Type": "text/event-stream; charset=utf-8" } },
        ),
      );
    vi.stubGlobal("fetch", fetch);
    const receive = vi.fn(),
      notification = vi.fn(),
      monitor = vi.fn();
    await desktopPushApi.events("", new AbortController().signal, receive, {
      notificationCursor: "",
      notification,
      monitor,
    });
    expect(receive).toHaveBeenCalledOnce();
    expect(notification).not.toHaveBeenCalled();
    expect(monitor).not.toHaveBeenCalled();
  });

  it("cancels an idle reader and releases the stream on abort", async () => {
    const cancel = vi.fn();
    const stream = new ReadableStream({ cancel });
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue(
        new Response(stream, {
          headers: { "Content-Type": "text/event-stream" },
        }),
      ),
    );
    const controller = new AbortController();
    const pending = desktopPushApi.events("", controller.signal, vi.fn());
    await vi.waitFor(() => expect(stream.locked).toBe(true));
    controller.abort();
    await pending;
    expect(cancel).toHaveBeenCalledOnce();
    expect(stream.locked).toBe(false);
  });

  it("falls back from /api/system/events/stream to /api/desktop/events/stream and delivers real events", async () => {
    const calls: string[] = [];
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL) => {
        const url = String(input);
        calls.push(url);
        if (url.startsWith(SSE_STREAM_ENDPOINTS[0])) {
          return new Response(null, { status: 404 });
        }
        return new Response(
          createSseStream([
            'data: {"version":1,"eventId":"ev-1","cursor":"12","type":"data.changed","resource":"orders","occurredAt":"2026-12-26T00:00:00Z"}\n\n',
          ]),
          {
            status: 200,
            headers: { "Content-Type": "text/event-stream" },
          },
        );
      }),
    );

    const received: unknown[] = [];
    const controller = new AbortController();
    await desktopPushApi.events("10", controller.signal, (event) => received.push(event));

    expect(calls[0]).toContain(SSE_STREAM_ENDPOINTS[0]);
    expect(calls[1]).toContain(SSE_STREAM_ENDPOINTS[1]);
    expect(received).toEqual([
      expect.objectContaining({
        eventId: "ev-1",
        cursor: "12",
        type: "data.changed",
        resource: "orders",
      }),
    ]);
  });

  it("falls back to periodic polling without emitting blind synthetic heartbeats when SSE is unavailable", async () => {
    vi.useFakeTimers();
    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      if (url.includes("/events/versions")) {
        return new Response(
          JSON.stringify({ version: 1, cursor: "9", versions: [], resources: ["tasks"] }),
          { status: 200, headers: { "Content-Type": "application/json" } },
        );
      }
      return new Response(null, { status: 404 });
    });
    vi.stubGlobal("fetch", fetchMock);

    const received: unknown[] = [];
    const controller = new AbortController();
    const versions = vi.fn();
    const promise = desktopPushApi.events("0", controller.signal, (event) => received.push(event), {
      notificationCursor: "",
      notification: vi.fn(),
      versions,
    });
    await vi.advanceTimersByTimeAsync(100);
    expect(received).toEqual([
      expect.objectContaining({
        eventId: "poll-9",
        cursor: "9",
        type: "heartbeat",
        resources: ["tasks"],
      }),
    ]);
    await vi.advanceTimersByTimeAsync(15_000);
    expect(versions).toHaveBeenCalledTimes(2);
    expect(received).toHaveLength(1);
    controller.abort();
    await promise;
    expect(vi.getTimerCount()).toBe(0);
  });
  it.each([1000, 2000, 5000])(
    "falls back to sampling every %i ms when event headers stay pending past the handshake grace window",
    async (interval) => {
      vi.useFakeTimers();
      const monitor = vi.fn();
      const controller = new AbortController();
      vi.stubGlobal(
        "fetch",
        vi.fn(async (input: RequestInfo | URL) => {
          if (String(input).includes("/events/stream")) {
            return new Promise<Response>((_, reject) => {
              controller.signal.addEventListener("abort", () => reject(new Error("aborted")));
            });
          }
          return Response.json({ cpu: { loadAvg1: 1 }, sampledAtUtc: new Date().toISOString() });
        }),
      );
      const events = desktopPushApi.events("123", controller.signal, vi.fn(), {
        notificationCursor: "",
        notification: vi.fn(),
        monitor,
        monitorHeader: btoa(JSON.stringify({ interval, query: { limit: 80 } })),
      });
      await vi.advanceTimersByTimeAsync(750);
      expect(monitor).toHaveBeenCalledExactlyOnceWith(
        expect.objectContaining({ kind: "snapshot" }),
      );
      await vi.advanceTimersByTimeAsync(interval * 2);
      expect(monitor).toHaveBeenCalledTimes(3);
      controller.abort();
      await events;
      expect(vi.getTimerCount()).toBe(0);
    },
  );
  it("skips HTTP monitor polling when SSE advertises native monitor capability and dispatches monitor + invalidate frames", async () => {
    const sample = {
      sampledAtUtc: "2026-12-29T00:00:00Z",
      hostAgentConnected: true,
      cpu: {
        modelName: "Test CPU",
        architecture: "x86_64",
        physicalCores: 4,
        logicalProcessors: 8,
        utilizationPercent: 12.5,
        currentMhz: 3200,
        loadAvg1: 0.4,
        loadAvg5: 0.3,
        loadAvg15: 0.2,
        uptimeSeconds: 1000,
        processCount: 120,
        runningCount: 2,
        threadCount: 300,
        contextSwitchesPerSec: 100,
        interruptsPerSec: 50,
        cores: [{ index: 0, utilizationPercent: 12.5, mhz: 3200 }],
      },
      memory: {
        totalBytes: 1024,
        usedBytes: 512,
        availableBytes: 512,
        freeBytes: 256,
        buffersBytes: 64,
        cachedBytes: 192,
        sharedBytes: 0,
        utilizationPercent: 50,
        swapTotalBytes: 0,
        swapUsedBytes: 0,
        swapFreeBytes: 0,
      },
      disks: [],
      networks: [],
    };
    const calls: string[] = [];
    vi.stubGlobal(
      "fetch",
      vi.fn(async (input: RequestInfo | URL) => {
        const url = String(input);
        calls.push(url);
        return new Response(
          createSseStream([
            `event: monitor\ndata: ${JSON.stringify({ kind: "summary", sample })}\n\n`,
            `event: invalidate\ndata: ${JSON.stringify({ version: 1, eventId: "live-1", resource: "ai.usage", occurredAt: "2026-12-29T00:00:01Z" })}\n\n`,
          ]),
          {
            status: 200,
            headers: {
              "Content-Type": "text/event-stream; charset=utf-8",
              "X-MistyBerry-Stream-Id": "stream-abc",
              "X-MistyBerry-Stream-Capabilities": "monitor,notification,invalidation",
            },
          },
        );
      }),
    );
    const monitor = vi.fn();
    const invalidate = vi.fn();
    const streamOpened = vi.fn();
    await desktopPushApi.events("0", new AbortController().signal, vi.fn(), {
      notificationCursor: "",
      notification: vi.fn(),
      monitor,
      invalidate,
      streamOpened,
      monitorHeader: btoa(JSON.stringify({ interval: 2000 })),
    });
    expect(calls.some((url) => url.includes("/monitor/snapshot"))).toBe(false);
    expect(streamOpened).toHaveBeenCalledWith({
      streamId: "stream-abc",
      capabilities: new Set(["monitor", "notification", "invalidation"]),
    });
    expect(monitor).toHaveBeenCalledWith(
      expect.objectContaining({
        kind: "summary",
        sample: expect.objectContaining({
          cpu: expect.objectContaining({ loadAvg1m: 0.4 }),
        }),
      }),
    );
    expect(invalidate).toHaveBeenCalledWith(
      expect.objectContaining({ eventId: "live-1", resource: "ai.usage" }),
    );
  });
});
