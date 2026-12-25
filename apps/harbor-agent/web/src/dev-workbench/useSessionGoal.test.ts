import { effectScope, ref } from "vue";
import { afterEach, expect, it, vi } from "vitest";
import type { DesktopDevGoal, DesktopDevSession } from "@harbor/desktop-sdk";
import { useSessionGoal } from "./useSessionGoal";

function fixture() {
  vi.useFakeTimers();
  const selected = ref<string | null>("1");
  const enabled = ref(true);
  const scope = effectScope();
  const state: DesktopDevGoal = {
    sessionId: "1",
    revision: 1,
    latestSequence: 1,
    objective: "测试",
    criterion: "检查",
    minutes: 15,
    deadline: null,
    scheduledFor: null,
    maxTurns: 3,
    usedTurns: 0,
    status: "ready",
  };
  const advanceGoal = vi.fn(async () => {
    state.revision++;
    state.usedTurns++;
    state.latestSequence += 3;
    state.status = "running";
    return { id: "1" } as DesktopDevSession;
  });
  const sessionGoal = vi.fn(async () => ({ ...state }));
  const goal = scope.run(() =>
    useSessionGoal({ sessionGoal, advanceGoal }, selected, enabled, async () => {}, vi.fn()),
  )!;
  return { goal, sessionGoal, advanceGoal, scope, state, selected, enabled };
}

afterEach(() => {
  vi.useRealTimers();
});

it("自动续发要求相同版本与明确继续信号，达到预算后解除", async () => {
  const { goal, state, advanceGoal, scope } = fixture();
  await goal.refresh();
  await goal.run("continuous");
  await vi.advanceTimersByTimeAsync(2500);
  expect(advanceGoal).toHaveBeenCalledTimes(1);
  state.status = "next";
  await vi.advanceTimersByTimeAsync(2500);
  expect(advanceGoal).toHaveBeenLastCalledWith("1", expect.any(String), 2, 4, true);
  state.status = "limit";
  await vi.advanceTimersByTimeAsync(2500);
  expect(goal.automatic.value).toBe(false);
  scope.stop();
});
it.each(["single", "changed", "approval", "switch", "denied", "dispose", "error"])(
  "停止条件 %s 不产生额外派发",
  async (reason) => {
    const { goal, sessionGoal, state, advanceGoal, scope, selected, enabled } = fixture();
    await goal.refresh();
    await goal.run(reason === "single" ? "single" : "continuous");
    state.status = reason === "approval" ? "approval" : "next";
    if (reason === "changed") state.revision++;
    if (reason === "switch") selected.value = "2";
    if (reason === "denied") enabled.value = false;
    if (reason === "dispose") scope.stop();
    if (reason === "error") sessionGoal.mockRejectedValueOnce(new Error("离线"));
    await vi.advanceTimersByTimeAsync(5000);
    expect(advanceGoal).toHaveBeenCalledTimes(1);
    expect(goal.automatic.value).toBe(false);
    scope.stop();
  },
);

it.each(["once", "reminder", "stale", "changed", "switch", "denied", "missed", "error", "dispose"])(
  "预约 %s 只在原窗口按授权推进一轮",
  async (reason) => {
    const { goal, sessionGoal, state, advanceGoal, scope, selected, enabled } = fixture();
    state.revision = reason === "stale" ? 3 : 2;
    state.status = "scheduled";
    state.scheduledFor = new Date(Date.now() + 120000).toISOString();
    await goal.run(
      { action: "schedule", revision: 1, expectedSequence: 1, delaySeconds: 120 },
      reason !== "reminder",
    );
    expect(goal.waiting.value).toBe(!["reminder", "stale"].includes(reason));
    await vi.advanceTimersByTimeAsync(90000);
    expect(sessionGoal).toHaveBeenCalledTimes(2);
    expect(advanceGoal).not.toHaveBeenCalled();
    if (reason === "switch") selected.value = "2";
    if (reason === "denied") enabled.value = false;
    if (reason === "dispose") scope.stop();
    if (reason === "error") sessionGoal.mockRejectedValueOnce(new Error("离线"));
    if (reason === "changed") state.revision++;
    state.status = reason === "missed" ? "missed" : "due";
    await vi.advanceTimersByTimeAsync(32500);
    expect(goal.automatic.value).toBe(false);
    state.status = "next";
    await vi.advanceTimersByTimeAsync(10000);
    if (reason === "once")
      expect(advanceGoal).toHaveBeenCalledWith("1", expect.any(String), 2, 1, true);
    expect(advanceGoal).toHaveBeenCalledTimes(reason === "once" ? 1 : 0);
    scope.stop();
  },
);

it("离线预约只轮询进度，关闭原窗口或重新打开都不代发", async () => {
  const { goal, state, advanceGoal, scope } = fixture();
  state.revision = 2;
  state.status = "scheduled";
  state.scheduledFor = new Date(Date.now() + 10000).toISOString();
  state.offline = true;
  expect(
    await goal.run(
      { action: "schedule", revision: 1, expectedSequence: 1, delaySeconds: 10, offline: true },
      true,
    ),
  ).toBe(true);
  expect(goal.waiting.value).toBe(false);
  state.status = "due";
  await vi.advanceTimersByTimeAsync(12000);
  expect(await goal.run("single")).toBe(false);
  await goal.refresh();
  state.status = "next";
  state.revision++;
  state.offline = false;
  await vi.advanceTimersByTimeAsync(3000);
  expect(goal.current.value?.status).toBe("next");
  expect(advanceGoal).not.toHaveBeenCalled();
  scope.stop();
});
it("服务未确认离线授权时保留错误并停止", async () => {
  const { goal, state, scope } = fixture();
  state.status = "scheduled";
  expect(
    await goal.run({
      action: "schedule",
      revision: 1,
      expectedSequence: 1,
      delaySeconds: 10,
      offline: true,
    }),
  ).toBe(false);
  expect(goal.issue.value).toContain("未确认预约方式");
  expect(goal.automatic.value).toBe(false);
  scope.stop();
});
