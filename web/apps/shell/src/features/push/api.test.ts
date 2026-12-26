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

describe("desktopPushApi (HarborOS)", () => {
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
});
