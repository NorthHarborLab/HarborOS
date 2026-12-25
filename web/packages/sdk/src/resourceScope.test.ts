import { afterEach, expect, it, vi } from "vitest";
import { createResourceScope, isSupersededRequest } from "./resourceScope";

afterEach(() => {
  vi.useRealTimers();
  vi.restoreAllMocks();
});

it("keeps only the latest response for an intent and aborts the previous request", async () => {
  const scope = createResourceScope();
  let release!: (value: string) => void;
  let firstSignal!: AbortSignal;
  const first = scope.latest("rows", (signal) => {
    firstSignal = signal;
    return new Promise<string>((resolve) => {
      release = resolve;
    });
  });
  const second = scope.latest("rows", async () => "new");

  expect(firstSignal.aborted).toBe(true);
  release("old");
  await expect(first.catch(isSupersededRequest)).resolves.toBe(true);
  await expect(second).resolves.toBe("new");
});

it("aborts latest requests when the scope is disposed", async () => {
  const scope = createResourceScope();
  let signal!: AbortSignal;
  const pending = scope.latest("editor", (value) => {
    signal = value;
    return new Promise<string>((_resolve, reject) => {
      value.addEventListener("abort", () => reject(value.reason), { once: true });
    });
  });

  scope.dispose();

  expect(signal.aborted).toBe(true);
  await expect(pending).rejects.toBeDefined();
});

it("releases every resource once even when one cleanup throws; late resources release immediately", () => {
  const errors = vi.fn(),
    scope = createResourceScope(errors);
  const released: number[] = [];
  scope.onDispose(() => released.push(1));
  scope.onDispose(() => {
    throw new Error("broken cleanup");
  });
  const stop = scope.onDispose(() => released.push(2));
  stop();
  stop();
  scope.dispose();
  scope.dispose();
  scope.onDispose(() => released.push(3));
  expect(released).toEqual([2, 1, 3]);
  expect(errors).toHaveBeenCalledTimes(1);
  expect(scope.signal.aborted).toBe(true);
  expect(scope.size).toBe(0);
});

it("removes completed timers and cancels timers and events on disposal", () => {
  vi.useFakeTimers();
  const scope = createResourceScope(),
    tick = vi.fn(),
    event = vi.fn(),
    target = new EventTarget();
  scope.timeout(tick, 10);
  vi.advanceTimersByTime(10);
  expect(scope.size).toBe(0);
  scope.interval(tick, 10);
  scope.timeout(tick, 500);
  scope.listen(target, "change", event);
  target.dispatchEvent(new Event("change"));
  vi.advanceTimersByTime(10);
  scope.dispose();
  target.dispatchEvent(new Event("change"));
  vi.advanceTimersByTime(1000);
  expect(tick).toHaveBeenCalledTimes(2);
  expect(event).toHaveBeenCalledTimes(1);
  expect(vi.getTimerCount()).toBe(0);
});

it("terminates owned workers and revokes blob URLs", () => {
  const scope = createResourceScope();
  const terminate = vi.fn();
  scope.worker({ terminate } as unknown as Worker);
  const revoke = vi.spyOn(URL, "revokeObjectURL");
  const url = scope.objectUrl(new Blob(["temporary"]));
  scope.dispose();
  expect(terminate).toHaveBeenCalledTimes(1);
  expect(revoke).toHaveBeenCalledExactlyOnceWith(url);
  expect(() => scope.objectUrl(new Blob())).toThrow("disposed");
});
