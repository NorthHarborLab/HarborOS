import { onScopeDispose, watch, type Ref } from "vue";
import type {
  DesktopDevSession,
  DesktopDevSessionEvent,
  DesktopDevSessionStreamEvent,
  DesktopDevWorkbench,
} from "@mistyberry/desktop-sdk";
import { isForbiddenError, isSessionActive } from "./helpers/validationAndState";

type SessionApi = Pick<
  DesktopDevWorkbench,
  "sessionEvents" | "streamSession" | "stopSessionStream"
>;

/** 每次完整加载详情后绑定。跨页只通知重新读取，序号、正文和状态都来自当前窗口有权访问的宿主接口。 */
export function useSessionSync(
  api: SessionApi,
  state: {
    session: Readonly<Ref<DesktopDevSession | null>>;
    allowed: Readonly<Ref<boolean>>;
    visible: Readonly<Ref<boolean>>;
    cursor: Readonly<Ref<number>>;
    receive(events: DesktopDevSessionEvent[]): void;
    update(session: DesktopDevSession): void;
    denied(): void;
    settled(): void;
  },
) {
  let bound: string | undefined;
  let stream: string | undefined;
  let channel: BroadcastChannel | undefined;
  let scheduled: ReturnType<typeof setTimeout> | undefined;
  let reconnect: ReturnType<typeof setTimeout> | undefined;
  let failures = 0;
  let epoch = 0;
  let serial = 0;
  let applied = 0;
  let reading = false;
  let queued = false;
  let closed = false;

  function current(id: string, version: number) {
    return (
      !closed &&
      version === epoch &&
      state.allowed.value &&
      bound === id &&
      state.session.value?.id === id
    );
  }

  function stop() {
    clearTimeout(reconnect);
    reconnect = undefined;
    failures = 0;
    const previous = stream;
    stream = undefined;
    if (previous) void api.stopSessionStream(previous).catch(() => undefined);
  }

  function detach() {
    epoch++;
    bound = undefined;
    reading = queued = false;
    stop();
    clearTimeout(scheduled);
    scheduled = undefined;
    channel?.close();
    channel = undefined;
  }

  function reject(id: string, version: number, error: unknown) {
    if (!current(id, version)) return;
    if (
      isForbiddenError(error) ||
      (typeof error === "object" && error !== null && "status" in error && error.status === 401)
    ) {
      detach();
      state.denied();
    }
  }

  // 断流后按退避时间重新订阅, 健康流不发起周期性查询。
  function retry(id: string) {
    const version = epoch;
    if (!current(id, version) || reconnect !== undefined || failures >= 5) return;
    reconnect = setTimeout(
      () => {
        reconnect = undefined;
        if (current(id, version)) void pull(id);
      },
      500 * 2 ** failures++,
    );
  }

  function follow(id: string) {
    if (stream || reconnect !== undefined || !current(id, epoch)) return;
    // 先占用订阅槽。SSE 可能早于 streamSession 回包到达。
    const version = epoch;
    const key = `stream-${id}-${Date.now()}-${++serial}`;
    stream = key;
    void api
      .streamSession(id, state.cursor.value, key)
      .then(({ streamId }) => {
        if (streamId !== key || !current(id, version) || stream !== key)
          void api.stopSessionStream(streamId).catch(() => undefined);
      })
      .catch((error: unknown) => {
        if (stream !== key) return;
        stream = undefined;
        reject(id, version, error);
        retry(id);
      });
  }

  async function pull(id: string) {
    const version = epoch;
    if (!current(id, version)) return;
    const request = ++serial;
    try {
      const snapshot = await api.sessionEvents(id, state.cursor.value);
      const session = state.session.value;
      if (
        !current(id, version) ||
        !session ||
        snapshot.sessionId !== id ||
        request < applied ||
        snapshot.latestSequence < state.cursor.value ||
        snapshot.events.some((event) => event.sessionId && event.sessionId !== id)
      )
        return;
      applied = request;
      if (snapshot.events.length) state.receive(snapshot.events);
      const status = snapshot.status ?? session.status;
      state.update({
        ...session,
        status,
        pendingApproval:
          snapshot.pendingApproval === undefined
            ? session.pendingApproval
            : snapshot.pendingApproval,
        latestSequence: state.cursor.value,
        lastSequence: state.cursor.value,
      });
      if (isSessionActive(status)) follow(id);
      else {
        stop();
        if (status !== session.status) state.settled();
      }
    } catch (error) {
      reject(id, version, error);
      if (current(id, version) && isSessionActive(state.session.value?.status)) follow(id);
    }
  }

  function event(message: DesktopDevSessionStreamEvent) {
    const { sessionId: id, event: entry } = message;
    const session = state.session.value;
    if (!session || !current(id, epoch) || !stream || message.streamId !== stream) return;
    if (message.type !== "event") {
      stream = undefined;
      if (message.type === "error") retry(id);
      else void pull(id);
      return;
    }
    if (
      !entry ||
      (entry.sessionId && entry.sessionId !== id) ||
      entry.sequence <= state.cursor.value
    )
      return;
    if (entry.sequence !== state.cursor.value + 1) {
      schedule();
      return;
    }
    failures = 0;
    state.receive([entry]);
    state.update({
      ...session,
      latestSequence: state.cursor.value,
      lastSequence: state.cursor.value,
    });
    if (entry.kind === "approval" || entry.kind === "status" || entry.kind === "error")
      void pull(id);
  }

  // 广播和恢复事件可能成批到达，外部通知既不指定读取对象，也不直接触发派发。
  function schedule() {
    const id = bound;
    if (!id || scheduled !== undefined || !current(id, epoch)) return;
    if (reading) {
      queued = true;
      return;
    }
    const version = epoch;
    scheduled = setTimeout(async () => {
      scheduled = undefined;
      reading = true;
      await pull(id);
      if (!current(id, version)) return;
      reading = false;
      if (queued) {
        queued = false;
        schedule();
      }
    }, 500);
  }

  function attach(id: string) {
    if (closed || !state.allowed.value || id !== state.session.value?.id || bound === id) return;
    detach();
    bound = id;
    const version = epoch;
    try {
      channel = new BroadcastChannel("mistyberry:dev-workbench:session:" + id);
      channel.onmessage = (message) => {
        if (message.data === null && current(id, version)) schedule();
      };
    } catch {
      // 受限 iframe 可依赖窗口恢复与已有的队列快照。
    }
    if (isSessionActive(state.session.value.status)) follow(id);
  }

  function announce(id: string) {
    if (!current(id, epoch)) return;
    try {
      channel?.postMessage(null);
    } catch {
      // 通知不可用不影响已经提交的轮次。
    }
  }

  function resume() {
    if (state.visible.value && !document.hidden) schedule();
  }
  watch(
    [state.allowed, () => state.session.value?.id],
    ([allowed, id]) => {
      if (!allowed || id !== bound) detach();
    },
    { flush: "sync" },
  );
  watch(state.visible, (visible) => {
    if (visible) schedule();
  });
  if (typeof document !== "undefined") document.addEventListener("visibilitychange", resume);
  onScopeDispose(() => {
    closed = true;
    detach();
    if (typeof document !== "undefined") document.removeEventListener("visibilitychange", resume);
  });
  return { attach, detach, pull, event, announce, schedule };
}
