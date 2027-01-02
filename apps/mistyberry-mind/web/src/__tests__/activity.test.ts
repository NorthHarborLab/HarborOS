import { afterEach, describe, expect, it, vi } from "vitest";
import { createAcousticController } from "../acousticEngine";
import { deliverCard, resetChannels, turnFrames, updateChannel } from "../activity";
import type { MindStreamFrameDto } from "../types";

const photo = {
  cardId: "1",
  cardType: "photos",
  title: "",
  summary: "",
  choreographyJson: JSON.stringify({ steps: [{ appId: "mistyberry-photos", slot: "right" }] }),
  targetAppId: "mistyberry-photos",
  targetIntent: "open-results",
  targetReference: "photos:result",
};
const ready = { type: "ready", streamId: "stream_0123456789abcdef0123" };

describe("Desktop delivery", () => {
  it("delivers the selected reference exactly once after arranging windows", async () => {
    const send = vi.fn();
    const choreograph = vi.fn().mockResolvedValue({ ok: true, rejectedAppIds: [] });
    const client = { desktop: { choreograph }, intents: { send } } as unknown as Parameters<
      typeof deliverCard
    >[1];
    await deliverCard(photo, client);
    expect(send).toHaveBeenCalledTimes(1);
    expect(send).toHaveBeenCalledWith({
      appId: "mistyberry-photos",
      intent: "open-results",
      payload: { reference: "photos:result" },
    });
    expect(choreograph.mock.invocationCallOrder[0]).toBeLessThan(send.mock.invocationCallOrder[0]!);
    choreograph.mockResolvedValueOnce({ ok: true, rejectedAppIds: ["mistyberry-photos"] });
    await expect(deliverCard(photo, client)).rejects.toThrow("layout_failed");
    expect(send).toHaveBeenCalledTimes(1);
    await deliverCard(
      {
        ...photo,
        choreographyJson: null,
        targetAppId: "mistyberry-board",
        targetIntent: "open-workspace",
        targetReference: "ws1",
      },
      client,
    );
    expect(send).toHaveBeenLastCalledWith({
      appId: "mistyberry-board",
      intent: "open-workspace",
      payload: { workspaceId: "ws1" },
    });
  });

  it("does not resubmit a turn after reconnect or accept a forged stream path", async () => {
    for (const id of [ready.streamId, "../invalid"]) {
      const request = vi.fn().mockResolvedValue({ status: 204 });
      const backend = {
        request,
        async *streamSse() {
          yield { data: { ...ready, streamId: id } };
          yield { data: ready };
        },
      } as unknown as Parameters<typeof turnFrames>[0];
      const frames = turnFrames(backend, { text: "test" }, new AbortController());
      await expect(frames.next()).rejects.toThrow("invalid_stream");
      expect(request).toHaveBeenCalledTimes(id === ready.streamId ? 1 : 0);
    }
  });

  it("keeps independent MCP status for concurrent tools", () => {
    const channels = resetChannels();
    for (const phase of ["running", "success", "empty", "failed"] as const) {
      updateChannel(channels, { type: "tool", tool: "media.search", phase });
      expect(channels["media.search"]).toBe(phase);
      expect(channels["board.workspaces.match"]).toBe("idle");
    }
    updateChannel(channels, {
      type: "tool",
      tool: "__proto__",
      phase: "running",
    } as unknown as MindStreamFrameDto);
    expect(Object.keys(channels)).toHaveLength(2);
  });
});

describe("Audio visualization", () => {
  afterEach(() => vi.unstubAllGlobals());

  it("starts at real output and ignores stale callbacks after interruption", async () => {
    const spoken: SpeechSynthesisUtterance[] = [];
    vi.stubGlobal("window", {
      speechSynthesis: { speak: (u: SpeechSynthesisUtterance) => spoken.push(u), cancel: vi.fn() },
    });
    vi.stubGlobal("SpeechSynthesisUtterance", class {});
    const controller = createAcousticController();
    const onStateChange = vi.fn();
    const options = { spokenBrief: "test", locale: "zh-CN", withPrelude: false, onStateChange };
    const first = controller.playReplyVoice(options);
    expect(onStateChange).not.toHaveBeenCalled();
    spoken[0]!.onstart!(new Event("start") as SpeechSynthesisEvent);
    expect(onStateChange).toHaveBeenCalledWith("speaking");
    controller.interruptPlayback();
    await first;
    const next = controller.playReplyVoice(options);
    spoken[0]!.onend!(new Event("end") as SpeechSynthesisEvent);
    expect(onStateChange).toHaveBeenCalledTimes(1);
    spoken[1]!.onend!(new Event("end") as SpeechSynthesisEvent);
    await next;
    expect(onStateChange).toHaveBeenLastCalledWith("idle");
  });
});

describe("Voice ribbon lifecycle", () => {
  afterEach(() => vi.unstubAllGlobals());

  it("samples audio only for the current reply and releases the analyser on interrupt", async () => {
    const disconnect = vi.fn();
    const analyser = {
      fftSize: 256,
      disconnect,
      getByteTimeDomainData: (samples: Uint8Array) => samples.fill(144),
    };
    vi.stubGlobal("window", {
      AudioContext: class {
        state = "running";
        createAnalyser() {
          return analyser;
        }
        createMediaElementSource() {
          return { connect: vi.fn(), disconnect };
        }
      },
    });
    const cancel = vi.fn();
    let tick: (() => void) | undefined;
    vi.stubGlobal("requestAnimationFrame", (callback: () => void) => {
      tick = callback;
      return 17;
    });
    vi.stubGlobal("cancelAnimationFrame", cancel);
    vi.stubGlobal(
      "Audio",
      class {
        onplaying?: () => void;
        play() {
          this.onplaying?.();
          return Promise.resolve();
        }
        pause() {}
      },
    );
    const controller = createAcousticController();
    const onLevel = vi.fn();
    const onStateChange = vi.fn();
    const playback = controller.playReplyVoice({
      spokenBrief: "test",
      locale: "en-US",
      audioBase64: "AA==",
      withPrelude: false,
      onLevel,
      onStateChange,
    });
    tick?.();
    expect(onStateChange).toHaveBeenCalledWith("speaking");
    expect(onLevel).toHaveBeenCalledWith(0.5);
    controller.interruptPlayback();
    await playback;
    expect(cancel).toHaveBeenCalledWith(17);
    expect(onLevel).toHaveBeenLastCalledWith(0);
    expect(disconnect).toHaveBeenCalledTimes(2);
  });

  it("releases a microphone granted after capture has already stopped", async () => {
    const stop = vi.fn();
    vi.stubGlobal("window", { isSecureContext: true });
    vi.stubGlobal("navigator", {
      mediaDevices: {
        getUserMedia: async () => ({ getTracks: () => [{ stop }] }),
      },
    });
    const controller = createAcousticController();
    const start = controller.startVoiceCapture({ locale: "zh-CN" });
    controller.stopVoiceCapture(true);
    expect(await start).toBe(false);
    expect(stop).toHaveBeenCalledTimes(1);
  });
});
