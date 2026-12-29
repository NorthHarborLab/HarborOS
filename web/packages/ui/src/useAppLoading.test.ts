import { effectScope } from "vue";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { useAppLoading } from "./useAppLoading";

describe("useAppLoading", () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it("suppresses overlay flicker for short tasks under delayMs (100ms) and shows after delayMs", () => {
    const scope = effectScope();
    const loading = scope.run(() => useAppLoading({ delayMs: 100 }))!;

    const doneFast = loading.start("Fast cache lookup");
    expect(loading.isLoading.value).toBe(true);
    expect(loading.visible.value).toBe(false);
    expect(loading.text.value).toBe("Fast cache lookup");

    vi.advanceTimersByTime(50);
    expect(loading.visible.value).toBe(false);
    doneFast();
    expect(loading.isLoading.value).toBe(false);
    expect(loading.visible.value).toBe(false);

    vi.advanceTimersByTime(100);
    expect(loading.visible.value).toBe(false);

    // Slow task exceeds 100ms anti-flicker threshold.
    const doneSlow = loading.start("Fetching cluster nodes");
    vi.advanceTimersByTime(100);
    expect(loading.visible.value).toBe(true);
    doneSlow();
    expect(loading.isLoading.value).toBe(false);
    expect(loading.visible.value).toBe(false);
    scope.stop();
  });

  it("maintains reference count and label stack across concurrent operations", async () => {
    const loading = useAppLoading({ delayMs: 0, initialText: "Default text" });
    expect(loading.text.value).toBe("Default text");

    const releaseFirst = loading.start("Loading users");
    const releaseSecond = loading.start("Loading permissions");
    expect(loading.pendingCount.value).toBe(2);
    expect(loading.visible.value).toBe(true);
    expect(loading.text.value).toBe("Loading permissions");

    // Idempotent release does not decrement twice.
    releaseSecond();
    releaseSecond();
    expect(loading.pendingCount.value).toBe(1);
    expect(loading.isLoading.value).toBe(true);
    expect(loading.text.value).toBe("Loading users");

    releaseFirst();
    expect(loading.pendingCount.value).toBe(0);
    expect(loading.isLoading.value).toBe(false);
    expect(loading.visible.value).toBe(false);
    expect(loading.text.value).toBe("Default text");
  });

  it("wraps async functions and promises via withLoading and cleans up on rejection", async () => {
    const loading = useAppLoading({ delayMs: 0 });
    const value = await loading.withLoading(async () => {
      expect(loading.isLoading.value).toBe(true);
      expect(loading.text.value).toBe("Saving");
      return 42;
    }, "Saving");
    expect(value).toBe(42);
    expect(loading.isLoading.value).toBe(false);

    await expect(
      loading.withLoading(async () => {
        expect(loading.isLoading.value).toBe(true);
        throw new Error("boom");
      }, "Failing"),
    ).rejects.toThrow("boom");
    expect(loading.isLoading.value).toBe(false);
    expect(loading.visible.value).toBe(false);
  });
});
