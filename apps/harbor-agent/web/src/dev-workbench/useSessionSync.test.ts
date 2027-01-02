import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { effectScope, nextTick, ref } from "vue";
import type {
  DesktopDevSession,
  DesktopDevSessionEvent,
  DesktopDevSessionEventsResult,
  DesktopDevWorkbench,
} from "@mistyberry/desktop-sdk";
import { useSessionSync } from "./useSessionSync";

const initial: DesktopDevSession = {
  id: "1",
  workspaceId: "2",
  projectId: "3",
  title: "会话",
  engine: "codex",
  mode: "plan",
  model: null,
  effort: null,
  externalSessionId: null,
  pendingApproval: null,
  lastError: null,
  ownerAccountId: null,
  status: "idle",
  latestSequence: 0,
  lastSequence: 0,
  createdAt: "",
  updatedAt: "",
};
const entry = (sequence: number): DesktopDevSessionEvent => ({
  sessionId: "1",
  sequence,
  kind: "user",
  content: "local",
  role: null,
  payload: null,
  metadata: null,
  approvalId: null,
  toolName: null,
  createdAt: "",
});
function snapshot(
  status: DesktopDevSession["status"],
  latest: number,
  ...events: DesktopDevSessionEvent[]
): DesktopDevSessionEventsResult {
  return { sessionId: "1", status, latestSequence: latest, nextSeq: latest, events, items: events };
}
function delayedSnapshot() {
  let resolve!: (value: DesktopDevSessionEventsResult) => void;
  const promise = new Promise<DesktopDevSessionEventsResult>((done) => {
    resolve = done;
  });
  return { promise, resolve };
}

class Channel {
  static all: Channel[] = [];
  postMessage = vi.fn();
  close = vi.fn();
  onmessage?: (message: { data: unknown }) => void;
  constructor(readonly name: string) {
    Channel.all.push(this);
  }
}
function setup() {
  const cursor = ref(0);
  const session = ref<DesktopDevSession>({ ...initial });
  const visible = ref(true);
  const allowed = ref(true);
  const denied = vi.fn();
  const settled = vi.fn();
  const read = vi.fn<DesktopDevWorkbench["sessionEvents"]>().mockResolvedValue(snapshot("idle", 0));
  const start = vi.fn<DesktopDevWorkbench["streamSession"]>(async (_id, _seq, key) => ({
    streamId: key!,
  }));
  const stop = vi.fn<DesktopDevWorkbench["stopSessionStream"]>(async () => undefined);
  const receive = vi.fn((events: DesktopDevSessionEvent[]) => {
    cursor.value = events.at(-1)!.sequence;
  });
  const scope = effectScope();
  const sync = scope.run(() =>
    useSessionSync(
      { sessionEvents: read, streamSession: start, stopSessionStream: stop },
      {
        session,
        cursor,
        visible,
        allowed,
        receive,
        denied,
        settled,
        update(value) {
          session.value = value;
        },
      },
    ),
  )!;
  sync.attach("1");
  return {
    scope,
    sync,
    cursor,
    session,
    visible,
    allowed,
    denied,
    settled,
    read,
    start,
    stop,
    receive,
  };
}
describe("当前会话跨窗口同步", () => {
  beforeEach(() => {
    vi.useFakeTimers();
    Channel.all = [];
    vi.stubGlobal("BroadcastChannel", Channel);
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.useRealTimers();
  });
  it("提交冲突后的增量检测接入唯一订阅，中断后关闭并丢弃旧流", async () => {
    const { scope, sync, read, start, stop, settled, cursor, session } = setup();
    read
      .mockResolvedValueOnce(snapshot("running", 1, entry(1)))
      .mockResolvedValue(snapshot("running", 1));
    await sync.pull("1");
    await sync.pull("1");
    expect(start).toHaveBeenCalledTimes(1);
    expect(start).toHaveBeenCalledWith("1", 1, expect.any(String));
    const streamId = start.mock.calls[0]![2]!;
    read.mockResolvedValue(snapshot("interrupted", 2));
    sync.event({ streamId, sessionId: "1", type: "event", event: { ...entry(2), kind: "status" } });
    await vi.advanceTimersByTimeAsync(3000);
    expect(session.value.status).toBe("interrupted");
    expect(settled).toHaveBeenCalledOnce();
    expect(stop).toHaveBeenCalledWith(streamId);
    expect(read).toHaveBeenCalledTimes(3);
    sync.event({ streamId, sessionId: "1", type: "event", event: entry(3) });
    expect(cursor.value).toBe(2);
    scope.stop();
  });
  it("仅本地明确提交才发空通知，成批通知合并，延迟响应期间最多保留一次补读", async () => {
    const { scope, sync, read } = setup();
    const channel = Channel.all[0]!;
    sync.announce("2");
    sync.announce("1");
    expect(channel.postMessage.mock.calls).toEqual([[null]]);
    channel.onmessage!({ data: { sessionId: "2" } });
    await vi.advanceTimersByTimeAsync(550);
    expect(read).not.toHaveBeenCalled();
    const pending = delayedSnapshot();
    read.mockReturnValueOnce(pending.promise);
    for (let i = 0; i < 30; i++) channel.onmessage!({ data: null });
    await vi.advanceTimersByTimeAsync(550);
    for (let i = 0; i < 30; i++) channel.onmessage!({ data: null });
    await vi.advanceTimersByTimeAsync(3000);
    expect(read.mock.calls).toEqual([["1", 0]]);
    pending.resolve(snapshot("completed", 1, entry(1)));
    await vi.advanceTimersByTimeAsync(1000);
    expect(read.mock.calls).toEqual([
      ["1", 0],
      ["1", 1],
    ]);
    expect(channel.postMessage).toHaveBeenCalledOnce();
    scope.stop();
    expect(channel.close).toHaveBeenCalledOnce();
  });
  it("没有广播能力时窗口恢复仍增量补读，无订阅自旋", async () => {
    vi.stubGlobal("BroadcastChannel", undefined);
    const { scope, sync, visible, read, start } = setup();
    read.mockResolvedValue(snapshot("running", 1, entry(1)));
    visible.value = false;
    await nextTick();
    visible.value = true;
    await nextTick();
    await vi.advanceTimersByTimeAsync(600);
    expect(start).toHaveBeenCalledOnce();
    const streamId = start.mock.calls[0]![2]!;
    sync.event({ sessionId: "1", streamId, type: "error" });
    await vi.advanceTimersByTimeAsync(5300);
    expect(read).toHaveBeenCalledTimes(2);
    expect(start).toHaveBeenCalledTimes(2);
    expect(start.mock.calls[1]![1]).toBe(1);
    scope.stop();
    await vi.advanceTimersByTimeAsync(6000);
    expect(read).toHaveBeenCalledTimes(2);
  });
  it("旧会话或旧权限下的回包不能接流或覆盖新选择", async () => {
    const { scope, sync, session, allowed, read, start, cursor } = setup();
    read.mockResolvedValue(snapshot("running", 1, entry(1)));
    const prior = sync.pull("1");
    session.value = { ...initial, id: "2" };
    session.value = { ...initial };
    sync.attach("1");
    await prior;
    const latest = sync.pull("1");
    allowed.value = false;
    allowed.value = true;
    await latest;
    Channel.all[0]!.onmessage!({ data: null });
    await vi.advanceTimersByTimeAsync(1000);
    expect(read).toHaveBeenCalledTimes(2);
    expect(start).not.toHaveBeenCalled();
    expect(cursor.value).toBe(0);
    scope.stop();
  });
  it("拒绝授权后立即停流并丢弃迟到事件", async () => {
    const { scope, sync, read, start, stop, denied, cursor } = setup();
    read.mockResolvedValueOnce(snapshot("running", 1, entry(1))).mockRejectedValue({ status: 403 });
    await sync.pull("1");
    const streamId = start.mock.calls[0]![2]!;
    await sync.pull("1");
    sync.event({ sessionId: "1", streamId, type: "event", event: entry(2) });
    await vi.advanceTimersByTimeAsync(6000);
    expect(cursor.value).toBe(1);
    expect(denied).toHaveBeenCalledOnce();
    expect(stop).toHaveBeenCalledWith(streamId);
    expect(read).toHaveBeenCalledTimes(2);
    scope.stop();
  });
  it("乱序快照与错会话流都不能推进游标，流缺口从旧游标补齐", async () => {
    const { scope, sync, read, start, cursor, session } = setup();
    const pending = delayedSnapshot();
    read
      .mockReturnValueOnce(pending.promise)
      .mockResolvedValueOnce(snapshot("running", 1, entry(1)));
    const stale = sync.pull("1");
    await sync.pull("1");
    pending.resolve(snapshot("idle", 0));
    await stale;
    expect(session.value.status).toBe("running");
    const streamId = start.mock.calls[0]![2]!;
    sync.event({ sessionId: "1", streamId, type: "event", event: { ...entry(2), sessionId: "2" } });
    sync.event({ sessionId: "1", streamId, type: "event", event: entry(3) });
    expect(cursor.value).toBe(1);
    read.mockResolvedValue(snapshot("completed", 3, entry(2), entry(3)));
    await vi.advanceTimersByTimeAsync(600);
    expect(read).toHaveBeenLastCalledWith("1", 1);
    expect(cursor.value).toBe(3);
    expect(session.value.status).toBe("completed");
    scope.stop();
  });
});
