import { afterEach, expect, it, vi } from "vitest";
import { createShellVoiceSymbiosis } from "../voiceSymbiosis";

function callbacks() {
  return {
    onInterimText: vi.fn(),
    onFinalText: vi.fn(),
    onAudioBlob: vi.fn(),
    onLevel: vi.fn(),
    onError: vi.fn(),
  };
}

afterEach(() => vi.unstubAllGlobals());

it("隐藏工作条时中止语音识别，保留草稿且不提交临时结果", async () => {
  const abort = vi.fn();
  class Recognition {
    onend?: () => void;
    onresult?: (event: unknown) => void;
    start() {
      this.onresult?.({ resultIndex: 0, results: [[{ transcript: "尚未说完" }]] });
    }
    abort() {
      abort();
      this.onend?.();
    }
  }
  vi.stubGlobal("window", { SpeechRecognition: Recognition });
  const voice = createShellVoiceSymbiosis();
  const capture = callbacks();
  await voice.startVoiceCapture(capture);
  expect(capture.onInterimText).toHaveBeenCalledWith("尚未说完");
  voice.stopVoiceCapture(true);
  expect(abort).toHaveBeenCalledOnce();
  expect(capture.onFinalText).not.toHaveBeenCalled();
});

it("隐藏工作条后才获得麦克风授权时立即释放音轨", async () => {
  const stop = vi.fn();
  const getUserMedia = vi.fn().mockResolvedValue({ getTracks: () => [{ stop }] });
  vi.stubGlobal("window", { isSecureContext: true });
  vi.stubGlobal("navigator", { mediaDevices: { getUserMedia } });
  const recorder = vi.fn();
  vi.stubGlobal("MediaRecorder", recorder);
  const voice = createShellVoiceSymbiosis();
  const capture = callbacks();
  const pending = voice.startVoiceCapture(capture);
  voice.stopVoiceCapture(true);
  expect(await pending).toBe(false);
  expect(stop).toHaveBeenCalledOnce();
  expect(recorder).not.toHaveBeenCalled();
  expect(capture.onError).not.toHaveBeenCalled();
});
