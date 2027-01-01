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
