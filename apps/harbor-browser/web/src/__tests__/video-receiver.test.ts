import { afterEach, expect, it, vi } from "vitest";
import { VideoReceiver, type VideoCommand } from "../videoReceiver";
import { parseStreamTextFrame } from "../viewportProtocol";

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

function motion() {
  vi.useFakeTimers();
  vi.stubGlobal("document", { hidden: false });
  vi.stubGlobal("location", { hostname: "192.0.2.1" });
  vi.stubGlobal(
    "RTCPeerConnection",
    class {
      close = vi.fn();
      setRemoteDescription = vi.fn().mockRejectedValue(new Error("invalid SDP"));
    },
  );
  const sent: VideoCommand[] = [];
  const element = {
    requestVideoFrameCallback: vi.fn(),
    classList: { remove: vi.fn() },
  } as unknown as HTMLVideoElement;
  const receiver = new VideoReceiver(
    () => element,
    (command) => sent.push(command),
  );
  function sample(size: number) {
    for (let i = 0; i < 60; i++) {
      vi.advanceTimersByTime(34);
      receiver.sample(size);
    }
  }
  return { receiver, sent, sample };
}

it("leaves cheap images alone and recovers when media signalling is unavailable", () => {
  const { receiver, sent, sample } = motion();
  sample(1024);
  expect(sent).toEqual([]);
  sample(80000);
  expect(sent).toEqual([{ type: "rtc-start", text: "192.0.2.1" }]);
  vi.advanceTimersByTime(8000);
  expect(sent.at(-1)?.type).toBe("rtc-stop");
  sample(80000);
  expect(sent).toHaveLength(2);
  receiver.stop();
});

it("keeps JPEG active on invalid offers or unsupported codecs", async () => {
  const { receiver, sent, sample } = motion();
  sample(65000);
  await receiver.offer("not valid SDP");
  expect(sent.map((msg) => msg.type)).toEqual(["rtc-start", "rtc-stop"]);
  expect(parseStreamTextFrame(JSON.stringify({ type: "rtc-offer", sdp: 1 }))).toBeNull();
  expect(parseStreamTextFrame(JSON.stringify({ type: "rtc-end" }))).toEqual({ type: "rtc-end" });
  receiver.stop();
});

it("does not negotiate in background or after teardown", async () => {
  const { receiver, sent, sample } = motion();
  vi.stubGlobal("document", { hidden: true });
  sample(80000);
  expect(sent).toEqual([]);
  vi.stubGlobal("document", { hidden: false });
  sample(80000);
  receiver.stop();
  await receiver.offer("late offer");
  vi.advanceTimersByTime(10000);
  expect(sent.map((msg) => msg.type)).toEqual(["rtc-start"]);
});

it("falls back to JPEG if Selkies H.264 does not present its first frame", async () => {
  vi.useFakeTimers();
  vi.stubGlobal("isSecureContext", true);
  const close = vi.fn();
  vi.stubGlobal(
    "VideoDecoder",
    class {
      configure = vi.fn();
      close = close;
    },
  );
  const { SelkiesVideo } = await import("../selkiesVideo");
  const request = vi.fn();
  const stream = new SelkiesVideo(request, vi.fn());
  stream.start();
  expect(request).toHaveBeenCalledWith("h264");
  vi.advanceTimersByTime(5001);
  expect(close).toHaveBeenCalledOnce();
  expect(request).toHaveBeenLastCalledWith("jpeg");
  expect(stream.playing).toBe(false);
});

it("never requests WebCodecs on a plain HTTP desktop", async () => {
  vi.stubGlobal("isSecureContext", false);
  const { SelkiesVideo } = await import("../selkiesVideo");
  const request = vi.fn();
  new SelkiesVideo(request, vi.fn()).start();
  expect(request).not.toHaveBeenCalled();
});

it("starts desktop RTC immediately on HTTP, cancels on timeout and can reconnect", async () => {
  const { receiver, sent } = motion();
  vi.stubGlobal("isSecureContext", false);
  const { SelkiesVideo } = await import("../selkiesVideo");
  const stream = new SelkiesVideo(vi.fn(), vi.fn(), () => receiver.begin(true));
  stream.start();
  expect(sent).toEqual([{ type: "rtc-start", text: "192.0.2.1" }]);
  vi.advanceTimersByTime(7600);
  expect(sent.at(-1)?.type).toBe("rtc-stop");
  receiver.begin(true);
  expect(sent).toHaveLength(2);
  receiver.reset();
  receiver.begin(true);
  expect(sent.at(-1)?.type).toBe("rtc-start");
  stream.close();
  receiver.stop();
});

it("adjusts the desktop rate from recent RTC loss and waits for sustained recovery", async () => {
  motion();
  const tune = vi.fn();
  let present!: VideoFrameRequestCallback;
  const video = {
    play: async () => {},
    classList: { add: vi.fn(), remove: vi.fn() },
    requestVideoFrameCallback(callback: VideoFrameRequestCallback) {
      present = callback;
      return 1;
    },
    cancelVideoFrameCallback: vi.fn(),
  } as unknown as HTMLVideoElement;
  const receiver = new VideoReceiver(() => video, vi.fn(), undefined, tune);
  let count = 0;
  vi.stubGlobal("MediaStream", class {});
  vi.stubGlobal(
    "RTCPeerConnection",
    class {
      ontrack?: (event: unknown) => void;
      close = vi.fn();
      async setRemoteDescription() {
        this.ontrack?.({ track: { kind: "video" }, receiver: {} });
      }
      async createAnswer() {
        return {
          sdp: "a=recvonly\r\na=setup:active\r\na=ice-ufrag:abcd\r\na=ice-pwd:pwd\r\na=fingerprint:sha-256 test",
        };
      }
      async setLocalDescription() {}
      async getStats() {
        count++;
        return [
          {
            type: "inbound-rtp",
            kind: "video",
            bytesReceived: count * 100000,
            framesDropped: 1,
            packetsLost: 7,
            packetsReceived: count * 100,
          },
          {
            type: "candidate-pair",
            state: "succeeded",
            nominated: true,
            currentRoundTripTime: 0.015,
          },
        ];
      }
    },
  );
  receiver.begin(true);
  await receiver.offer("test");
  present(0, {} as VideoFrameCallbackMetadata);
  expect(await receiver.stats()).toEqual({ bytes: 100000, dropped: 1, rttMs: 15 });
  expect(tune).toHaveBeenCalledWith(true);
  for (let i = 0; i < 5; i++) await receiver.stats();
  expect(tune).toHaveBeenCalledTimes(1);
  expect(await receiver.stats()).toEqual({ bytes: 100000, dropped: 0, rttMs: 15 });
  expect(tune).toHaveBeenLastCalledWith(false);
  receiver.stop();
  expect(await receiver.stats()).toBeUndefined();
});

it("reports presented frames and keeps JPEG coalescing out of video drop counts", async () => {
  vi.useFakeTimers();
  const { StreamMetrics } = await import("../streamMetrics");
  const sample = new StreamMetrics();
  sample.receive(1000000);
  sample.drop();
  sample.present("JPEG");
  sample.decode(2);
  vi.advanceTimersByTime(1000);
  expect(sample.sample()).toMatchObject({ path: "JPEG", fps: 1, mbps: 8, dropped: 1, decodeMs: 2 });
  sample.drop();
  sample.present("H.264 · WebRTC", 1280, 720);
  sample.decode(3);
  vi.advanceTimersByTime(1000);
  expect(sample.sample({ bytes: 375000, dropped: 0, rttMs: 11 })).toMatchObject({
    path: "H.264 · WebRTC",
    fps: 1,
    mbps: 3,
    dropped: 0,
    rttMs: 11,
    decodeMs: 3,
    width: 1280,
    height: 720,
  });
  vi.advanceTimersByTime(1000);
  expect(sample.sample()).toMatchObject({ fps: 0, mbps: 0, decodeMs: undefined });
});
