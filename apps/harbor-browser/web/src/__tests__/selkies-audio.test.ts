import { afterEach, expect, it, vi } from "vitest";
import { SelkiesAudio } from "../selkiesAudio";

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

function setup() {
  const subscribe = vi.fn();
  const state = vi.fn();
  const start = vi.fn();
  const close = vi.fn(async () => {});
  vi.stubGlobal(
    "AudioContext",
    class {
      state = "running";
      currentTime = 1;
      resume = async () => {};
      close = close;
      createBuffer() {
        return { getChannelData: () => new Float32Array(960), duration: 0.02 };
      }
      createBufferSource() {
        return { connect: vi.fn(), start };
      }
    },
  );
  return { audio: new SelkiesAudio(subscribe, state), start, close, subscribe, state };
}

// A standard silent Opus packet, 20 ms.
const silence = new Uint8Array([1, 0, 0xf8, 0xff, 0xfe]);
it("plays only on request, bounds the queue and closes on mute", async () => {
  const { audio, start, subscribe, close } = setup();
  audio.receive(silence);
  expect(subscribe).not.toHaveBeenCalled();
  await audio.toggle();
  expect(subscribe).toHaveBeenCalledWith(true);
  audio.receive(new Uint8Array([1, 0]));
  audio.receive(new Uint8Array([1, 1, 0xf8, 0xff, 0xfe]));
  expect(start).not.toHaveBeenCalled();
  for (let i = 0; i < 20; i++) audio.receive(silence);
  expect(start).toHaveBeenCalledWith(1.06);
  expect(start.mock.calls.length).toBeLessThanOrEqual(6);
  await audio.toggle();
  expect(close).toHaveBeenCalledOnce();
  expect(subscribe).toHaveBeenLastCalledWith(false);
  start.mockClear();
  audio.receive(silence);
  expect(start).not.toHaveBeenCalled();
});
it("cancels pending setup when a session changes", async () => {
  const { audio, subscribe, close } = setup();
  const pending = audio.toggle();
  audio.close();
  await pending;
  expect(close).toHaveBeenCalledOnce();
  expect(subscribe).not.toHaveBeenCalled();
});
it("stops a failed subscription but leaves a confirmed quiet session open", async () => {
  vi.useFakeTimers();
  const { audio, subscribe, state } = setup();
  await audio.toggle();
  vi.advanceTimersByTime(8001);
  expect(subscribe).toHaveBeenLastCalledWith(false);
  expect(state).toHaveBeenLastCalledWith(false, true);
  await audio.toggle();
  audio.receive(new Uint8Array([1, 0]));
  vi.advanceTimersByTime(8001);
  expect(state).toHaveBeenLastCalledWith(true, false);
  audio.close();
});
