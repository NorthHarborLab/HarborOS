import { beforeEach, describe, expect, it, vi } from "vitest";
import { createPinia, setActivePinia } from "pinia";
import { useDesktopFeedbackStore } from "./store";

describe("desktop feedback store", () => {
  beforeEach(() => {
    setActivePinia(createPinia());
    vi.useRealTimers();
  });

  it("serializes dialogs and returns the selected button", async () => {
    const feedback = useDesktopFeedbackStore();
    const first = feedback.message({ content: "第一条" });
    const second = feedback.message({ type: "question", content: "第二条" });
    expect(feedback.active?.content).toBe("第一条");
    feedback.choose("ok");
    await expect(first).resolves.toEqual({ buttonId: "ok" });
    expect(feedback.active?.content).toBe("第二条");
    feedback.choose("cancel");
    await expect(second).resolves.toEqual({ buttonId: "cancel" });
  });

  it("shows tips in the right-top stack and dismisses them after the delay", async () => {
    vi.useFakeTimers();
    const feedback = useDesktopFeedbackStore();
    await feedback.tip({ type: "success", content: "已保存", durationMs: 1_000 });
    expect(feedback.tips).toHaveLength(1);
    await vi.advanceTimersByTimeAsync(1_000);
    expect(feedback.tips).toHaveLength(0);
  });
});
