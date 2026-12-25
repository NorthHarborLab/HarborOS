import type * as Vue from "vue";
import { afterEach, beforeEach, expect, it, vi } from "vitest";
import { useLocalVoice } from "./useLocalVoice";

const cleanup = vi.hoisted(() => ({ run: () => {} }));
vi.mock("vue", async (load) => {
  const vue = await load<typeof Vue>();
  return {
    ...vue,
    onBeforeUnmount: (cb: () => void) => {
      cleanup.run = cb;
    },
    onMounted: (cb: () => void) => cb(),
  };
});

class Speech {
  static available = vi.fn(async () => "available");
  static install = vi.fn(async () => true);
  static started: Speech | undefined;
  private offline = false;
  get processLocally() {
    return this.offline;
  }
  set processLocally(value: boolean) {
    this.offline = value;
  }
  start() {
    Speech.started = this;
  }
  abort = vi.fn();
  stop = vi.fn();
  onerror = vi.fn();
  onend = vi.fn();
  onresult = vi.fn();
}
class Recorder {
  static active: Recorder;
  static isTypeSupported = () => true;
  state = "inactive";
  ondataavailable = vi.fn();
  onstop = vi.fn();
  start() {
    this.state = "recording";
    Recorder.active = this;
  }
  stop() {
    this.state = "inactive";
  }
}
class Microphone {
  readyState = "live";
  onended: (() => void) | null = null;
  stop = vi.fn(() => {
    this.readyState = "ended";
  });
}
let track: Microphone;
function mount() {
  const words = vi.fn(),
    files = vi.fn(),
    issue = vi.fn();
  const voice = useLocalVoice(files, words, issue);
  return { voice, files, words, issue };
}
beforeEach(() => {
  vi.useFakeTimers();
  track = new Microphone();
  vi.stubGlobal("MediaRecorder", Recorder);
  vi.stubGlobal("navigator", {
    mediaDevices: {
      getUserMedia: vi.fn(async () => ({
        getTracks: () => [track],
        getAudioTracks: () => [track],
      })),
    },
  });
  Speech.started = undefined;
  vi.stubGlobal("document", new EventTarget());
  vi.stubGlobal(
    "window",
    Object.assign(new EventTarget(), {
      SpeechRecognition: Speech,
      setInterval,
      clearInterval,
      setTimeout,
      clearTimeout,
    }),
  );
});
afterEach(() => {
  cleanup.run();
  vi.unstubAllGlobals();
  vi.useRealTimers();
  vi.clearAllMocks();
});
it("requires on-device support and an explicit install before a new request", async () => {
  const { voice } = mount();
  Speech.available.mockResolvedValueOnce("downloadable");
  await voice.dictate();
  expect(Speech.available).toHaveBeenCalledWith({ langs: ["zh-CN"], processLocally: true });
  expect(Speech.started).toBeUndefined();
  expect(voice.downloadable.value).toBe("zh-CN");
  expect(navigator.mediaDevices.getUserMedia).not.toHaveBeenCalled();
  expect(Speech.install).not.toHaveBeenCalled();
  const install = voice.dictate(true);
  expect(Speech.install).toHaveBeenCalledExactlyOnceWith({
    langs: ["zh-CN"],
    processLocally: true,
  });
  await install;
  expect(voice.downloadable.value).toBe("");
  expect(Speech.started).toBeUndefined();
});
it.each(["reject", "cancel", "timeout"])(
  "removes an old installation offer when another check ends with %s",
  async (outcome) => {
    const { voice } = mount();
    Speech.available.mockResolvedValueOnce("downloadable");
    await voice.dictate();
    expect(voice.downloadable.value).toBe("zh-CN");
    let complete!: (status: string) => void;
    if (outcome === "reject") Speech.available.mockRejectedValueOnce(new Error());
    else
      Speech.available.mockReturnValueOnce(
        new Promise((resolve) => {
          complete = resolve;
        }),
      );
    const pending = voice.dictate();
    if (outcome === "cancel") voice.clear();
    if (outcome === "timeout") vi.advanceTimersByTime(10000);
    if (outcome !== "reject") complete("downloadable");
    await pending;
    expect(voice.mode.value).toBe("idle");
    expect(voice.downloadable.value).toBe("");
    await voice.dictate(true);
    expect(Speech.install).not.toHaveBeenCalled();
    expect(navigator.mediaDevices.getUserMedia).not.toHaveBeenCalled();
  },
);
it("requires a fresh offer after switching language, leaving or failing installation", async () => {
  const { voice } = mount();
  for (const action of ["switch", "leave", "decline"]) {
    Speech.available.mockResolvedValueOnce("downloadable");
    await voice.dictate();
    expect(voice.downloadable.value).toBe("zh-CN");
    if (action === "switch") {
      voice.lang.value = "en-US";
      voice.lang.value = "zh-CN";
    } else if (action === "leave") window.dispatchEvent(new Event("pagehide"));
    else {
      Speech.install.mockResolvedValueOnce(false);
      await voice.dictate(true);
    }
    expect(voice.downloadable.value).toBe("");
    await voice.dictate(true);
  }
  expect(Speech.install).toHaveBeenCalledOnce();
  Speech.available.mockResolvedValueOnce("downloadable");
  await voice.dictate();
  await voice.dictate(true);
  expect(Speech.install).toHaveBeenCalledTimes(2);
  expect(navigator.mediaDevices.getUserMedia).not.toHaveBeenCalled();
});
it("releases a failed recognizer without waiting for end and accepts an immediate retry", async () => {
  const { voice, words, issue } = mount();
  await voice.dictate();
  const failed = Speech.started!;
  failed.onerror({ error: "language-not-supported" });
  expect(failed.abort).toHaveBeenCalledOnce();
  expect(track.stop).toHaveBeenCalledOnce();
  expect(voice.mode.value).toBe("idle");
  expect(issue.mock.lastCall?.[0]).toContain("本机听写失败");
  expect(vi.getTimerCount()).toBe(0);
  track = new Microphone();
  await voice.dictate();
  failed.onend();
  failed.onresult({ resultIndex: 0, results: [{ 0: { transcript: "late" }, isFinal: true }] });
  expect(voice.mode.value).toBe("listening");
  expect(track.stop).not.toHaveBeenCalled();
  expect(words).not.toHaveBeenCalled();
});
it("cannot fall back to an online-only recognizer", async () => {
  const start = vi.fn();
  class Other {
    static available = vi.fn(async () => "available");
    start = start;
  }
  Object.assign(window, { SpeechRecognition: Other });
  const { voice, issue } = mount();
  await voice.dictate();
  expect(start).not.toHaveBeenCalled();
  expect(issue.mock.lastCall?.[0]).toContain("本机听写");
});
it("ignores intermediate, duplicate and late results and stops on page exit", async () => {
  const { voice, words } = mount();
  await voice.dictate();
  const instance = Speech.started!;
  expect(instance.processLocally).toBe(true);
  const first = { 0: { transcript: "hello" }, isFinal: true };
  const last = { 0: { transcript: "late" }, isFinal: false };
  const result = { results: [first, last], resultIndex: 0 };
  instance.onresult(result);
  instance.onresult(result);
  expect(words).toHaveBeenCalledExactlyOnceWith("hello");
  window.dispatchEvent(new Event("pagehide"));
  expect(navigator.mediaDevices.getUserMedia).toHaveBeenCalledOnce();
  expect(instance.abort).toHaveBeenCalledOnce();
  last.isFinal = true;
  instance.onresult(result);
  expect(words).toHaveBeenCalledOnce();
  expect(voice.mode.value).toBe("idle");
});
it("bounds listening time and clears an unresponsive recognizer", async () => {
  const { voice } = mount();
  await voice.dictate();
  const instance = Speech.started!;
  vi.advanceTimersByTime(120000);
  expect(instance.stop).toHaveBeenCalledOnce();
  vi.advanceTimersByTime(5000);
  expect(instance.abort).toHaveBeenCalledOnce();
  expect(voice.mode.value).toBe("idle");
});
it("closes a delayed microphone grant after permission loss without recording", async () => {
  const stop = vi.fn();
  type Device = { getTracks: () => { stop: () => void }[] };
  let resolveGrant!: (value: Device) => void;
  const grant = new Promise<Device>((resolve) => {
    resolveGrant = resolve;
  });
  const getUserMedia = vi.fn(() => grant);
  vi.stubGlobal("navigator", { mediaDevices: { getUserMedia } });
  vi.stubGlobal("MediaRecorder", { isTypeSupported: () => true });
  const { voice, files } = mount();
  const pending = voice.record();
  expect(getUserMedia).toHaveBeenCalledWith({ audio: true, video: false });
  cleanup.run();
  resolveGrant({ getTracks: () => [{ stop }] });
  await pending;
  expect(stop).toHaveBeenCalledOnce();
  expect(files).not.toHaveBeenCalled();
});
it("discards interrupted recording and ignores stale events after retry", async () => {
  const { voice, files, issue } = mount();
  await voice.record();
  const first = Recorder.active;
  first.ondataavailable({ data: new Blob(["discard"]) });
  const lost = track.onended!;
  track.readyState = "ended";
  lost();
  expect(voice.mode.value).toBe("idle");
  expect(issue.mock.lastCall?.[0]).toContain("麦克风已断开");
  expect(track.onended).toBeNull();
  expect(first.state).toBe("inactive");
  expect(vi.getTimerCount()).toBe(0);
  track = new Microphone();
  await voice.record();
  first.onstop();
  lost();
  expect(files).not.toHaveBeenCalled();
  expect(voice.mode.value).toBe("recording");
  const second = Recorder.active;
  const late = track.onended!;
  voice.finish();
  late();
  expect(track.onended).toBeNull();
  expect(track.stop).toHaveBeenCalledOnce();
  second.ondataavailable({ data: new Blob(["keep"]) });
  second.onstop();
  expect(files).toHaveBeenCalledOnce();
  expect(await files.mock.lastCall?.[0].text()).toBe("keep");
  expect(voice.mode.value).toBe("idle");
});
it("does not retain audio when the input ends just before a manual stop", async () => {
  const { voice, files } = mount();
  await voice.record();
  const recording = Recorder.active;
  recording.ondataavailable({ data: new Blob(["discard"]) });
  track.readyState = "ended";
  voice.finish();
  recording.onstop();
  expect(voice.mode.value).toBe("idle");
  expect(files).not.toHaveBeenCalled();
});
it("aborts local recognition on device loss and discards late results", async () => {
  const { voice, words, issue } = mount();
  await voice.dictate();
  const instance = Speech.started!;
  track.readyState = "ended";
  track.onended!();
  instance.onresult({ resultIndex: 0, results: [{ 0: { transcript: "late" }, isFinal: true }] });
  expect(instance.abort).toHaveBeenCalledOnce();
  expect(words).not.toHaveBeenCalled();
  expect(issue.mock.lastCall?.[0]).toContain("麦克风已断开");
  expect(voice.mode.value).toBe("idle");
});
it("detaches the input on unmount before pending recorder callbacks", async () => {
  const { voice, files, issue } = mount();
  await voice.record();
  const late = track.onended!;
  cleanup.run();
  expect(track.onended).toBeNull();
  expect(track.stop).toHaveBeenCalledOnce();
  late();
  Recorder.active.ondataavailable({ data: new Blob(["late"]) });
  Recorder.active.onstop();
  expect(files).not.toHaveBeenCalled();
  expect(issue.mock.lastCall?.[0]).toBe("");
});
