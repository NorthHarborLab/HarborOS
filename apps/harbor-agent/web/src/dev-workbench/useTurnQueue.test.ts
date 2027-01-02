import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { effectScope, ref } from "vue";
import type {
  DesktopDevQueueCommand,
  DesktopDevTurnQueue,
  DesktopDevSession,
} from "@mistyberry/desktop-sdk";
import { useTurnQueue } from "./useTurnQueue";

const turn = {
  clientRequestId: "b".repeat(32),
  prompt: "next",
  model: "second",
  effort: "high",
  mode: "plan",
  native: true,
} as const;
import { turnSignalFixture } from "./helpers/turnSignalFixture";
function setup(restored = false) {
  const events = turnSignalFixture();
  const owner = ref<string | null>("a");
  const allowed = ref(true);
  const scope = effectScope();
  let state: DesktopDevTurnQueue = {
    revision: 0,
    status: "running",
    latestSequence: 3,
    paused: false,
    items: [],
  };
  const item = { ...turn, serviceTier: null };
  if (restored) state = { ...state, status: "completed", revision: 3, items: [item] };
  const read = vi.fn(async (_id: string, cmd: DesktopDevQueueCommand) => {
    if (cmd.action !== "snapshot") {
      if (cmd.revision !== state.revision) throw Object.assign(new Error("stale"), { status: 409 });
      state = {
        ...state,
        revision: state.revision + 1,
        paused: cmd.action === "pause",
        items: cmd.action === "cancel" ? [] : [item],
      };
    }
    return state;
  });
  const send = vi.fn(async (): Promise<DesktopDevSession> => {
    throw new Error("应答中断");
  });
  const notify = vi.fn();
  const queue = scope.run(() =>
    useTurnQueue(
      { ...events.api, turnQueue: read, dispatchQueuedTurn: send },
      owner,
      allowed,
      async () => {},
      notify,
    ),
  )!;
  return {
    events,
    queue,
    send,
    owner,
    read,
    allowed,
    scope,
    notify,
    update: (patch: Partial<DesktopDevTurnQueue>) => {
      state = { ...state, ...patch };
      if (patch.status === "completed") events.signal();
    },
  };
}

describe("工作台待发续发策略", () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });
  afterEach(() => {
    vi.useRealTimers();
  });
  it("引用发生变更时显示拒绝原因，保留待发项并停止自动续发", async () => {
    const { queue, send, scope, update } = setup();
    await vi.advanceTimersByTimeAsync(0);
    await queue.enqueue(turn);
    update({ status: "completed" });
    send.mockRejectedValueOnce(
      Object.assign(new Error("引用内容已变化，请重新预览"), { status: 409 }),
    );
    await vi.advanceTimersByTimeAsync(12000);
    expect(send).toHaveBeenCalledTimes(1);
    expect(queue.issue.value).toContain("重新预览");
    expect(queue.current.value?.items).toHaveLength(1);
    expect(queue.automatic.value).toBe(false);
    scope.stop();
  });
  it("审批期间保留指令，切换会话后仍按原会话派发，响应丢失后不循环重试", async () => {
    const { queue, send, owner, scope, update, notify } = setup();
    await vi.advanceTimersByTimeAsync(0);
    expect(await queue.enqueue(turn)).toBe(true);
    update({ status: "waiting-approval" });
    await vi.advanceTimersByTimeAsync(4000);
    expect(send).not.toHaveBeenCalled();
    owner.value = null;
    update({ status: "completed", latestSequence: 14 });
    await vi.advanceTimersByTimeAsync(12000);
    expect(send).toHaveBeenCalledExactlyOnceWith("a", turn.clientRequestId, 1, 14);
    expect(notify).toHaveBeenCalledOnce();
    scope.stop();
  });
  it("恢复快照默认不执行，显式继续后可暂停，外部调序后旧窗口不接管", async () => {
    const { queue, send, read, scope, update } = setup(true);
    await vi.advanceTimersByTimeAsync(10000);
    expect(send).not.toHaveBeenCalled();
    await queue.edit("resume");
    expect(read).toHaveBeenLastCalledWith("a", {
      action: "resume",
      revision: 3,
      expectedSequence: 3,
    });
    expect(queue.automatic.value).toBe(true);
    await queue.edit("pause");
    await vi.advanceTimersByTimeAsync(4000);
    expect(send).not.toHaveBeenCalled();
    await queue.edit("resume");
    update({ revision: 7 });
    await vi.advanceTimersByTimeAsync(5000);
    expect(queue.automatic.value).toBe(false);
    expect(send).not.toHaveBeenCalled();
    scope.stop();
  });
  it.each(["close", "revoke", "failed"])("读取待发内容期间发生 %s 时禁止派发", async (reason) => {
    const { events, queue, send, read, scope, allowed } = setup();
    await vi.advanceTimersByTimeAsync(0);
    await queue.enqueue(turn);
    let resolve!: (state: DesktopDevTurnQueue) => void;
    const promise = new Promise<DesktopDevTurnQueue>((finished) => {
      resolve = finished;
    });
    read.mockReturnValueOnce(promise);
    events.signal();
    await vi.advanceTimersByTimeAsync(2000);
    const before = queue.current.value!;
    if (reason === "close") scope.stop();
    if (reason === "revoke") allowed.value = false;
    resolve({
      ...before,
      status: reason === "failed" ? "failed" : "completed",
      paused: reason === "failed",
    });
    await vi.advanceTimersByTimeAsync(3000);
    expect(send).not.toHaveBeenCalled();
    expect(queue.automatic.value).toBe(false);
    scope.stop();
  });
});
