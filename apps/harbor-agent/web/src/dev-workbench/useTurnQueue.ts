import type {
  DesktopDevQueueCommand,
  DesktopDevSession,
  DesktopDevTurnQueue,
  DesktopDevWorkbench,
} from "@harbor/desktop-sdk";
import { computed, onScopeDispose, reactive, ref, shallowRef, watch, type Ref } from "vue";
import {
  formatErrorMessage,
  isConflictError,
  isForbiddenError,
  isSessionActive,
} from "./helpers/validationAndState";

type QueueApi = Pick<DesktopDevWorkbench, "turnQueue" | "dispatchQueuedTurn">;
export type QueueEdit = "up" | "down" | "cancel" | "pause" | "resume";
type NewTurn = Extract<DesktopDevQueueCommand, { action: "enqueue" }>["turn"];

/** 服务端保存待发内容。当前窗口只为明确开启续发的会话保留版本，不保存凭据。 */
export function useTurnQueue(
  api: QueueApi,
  selected: Ref<string | null>,
  enabled: Ref<boolean>,
  onSent: (session: DesktopDevSession) => Promise<void>,
  notify: (message: string) => void,
) {
  const armed = reactive(new Map<string, number>());
  const writing = reactive(new Set<string>());
  const checking = new Set<string>();
  const current = shallowRef<DesktopDevTurnQueue>();
  const issue = ref("");
  const busy = computed(() => !!selected.value && writing.has(selected.value));
  const automatic = computed(() => !!selected.value && armed.has(selected.value));
  let epoch = 0;
  let closed = false;
  let ticks = 0;
  function allowed(generation: number) {
    return !closed && generation === epoch && enabled.value;
  }

  function accept(id: string, state: DesktopDevTurnQueue) {
    if (state.paused || !state.items.length || armed.get(id) !== state.revision) armed.delete(id);
    if (selected.value === id) {
      current.value = state;
      issue.value = "";
    }
  }

  function fail(id: string, error: unknown) {
    armed.delete(id);
    const message = isConflictError(error)
      ? formatErrorMessage(error, "待发列表、会话或引用已变化，请核对后继续")
      : formatErrorMessage(error, "同步待发指令失败，已停止自动发送");
    if (selected.value === id) {
      issue.value = message;
      if (isForbiddenError(error)) current.value = undefined;
    }
    if (!isForbiddenError(error)) notify(message);
  }

  async function refresh(id: string, dispatch = false) {
    if (closed || !enabled.value || writing.has(id) || checking.has(id)) return;
    checking.add(id);
    const generation = epoch;
    let sending = false;
    try {
      const state = await api.turnQueue(id, { action: "snapshot" });
      if (!allowed(generation) || writing.has(id)) return;
      if (selected.value === id && current.value && current.value.revision > state.revision) return;
      accept(id, state);
      const head = state.items[0];
      if (!dispatch || !head || !armed.has(id) || isSessionActive(state.status)) return;
      writing.add(id);
      sending = true;
      const sent = await api.dispatchQueuedTurn(
        id,
        head.clientRequestId,
        state.revision,
        state.latestSequence,
      );
      if (!allowed(generation)) return;
      if (armed.get(id) === state.revision) armed.set(id, state.revision + 1);
      await onSent(sent);
      if (!allowed(generation)) return;
      const next = await api.turnQueue(id, { action: "snapshot" });
      if (allowed(generation)) accept(id, next);
    } catch (error) {
      if (allowed(generation) && (selected.value === id || armed.has(id))) fail(id, error);
    } finally {
      checking.delete(id);
      if (sending) writing.delete(id);
    }
  }

  async function change(command: DesktopDevQueueCommand) {
    const id = selected.value;
    if (!id || !enabled.value || writing.has(id) || closed) return false;
    const generation = epoch;
    const start =
      command.action === "resume" || (command.action === "enqueue" && !current.value?.items.length);
    const active = armed.has(id);
    writing.add(id);
    try {
      const state = await api.turnQueue(id, command);
      if (!allowed(generation)) return false;
      if (active || start) armed.set(id, state.revision);
      accept(id, state);
      return true;
    } catch (error) {
      if (allowed(generation)) {
        fail(id, error);
        if (isConflictError(error)) {
          const latest = await api.turnQueue(id, { action: "snapshot" }).catch(() => undefined);
          if (latest && allowed(generation)) accept(id, latest);
        }
      }
      return false;
    } finally {
      writing.delete(id);
    }
  }
  function enqueue(turn: NewTurn) {
    if (!current.value || issue.value) return Promise.resolve(false);
    return change({ action: "enqueue", revision: current.value.revision, turn });
  }
  function edit(action: QueueEdit, clientRequestId?: string) {
    const state = current.value;
    if (!state || issue.value) return;
    const revision = state.revision;
    if (action === "pause") return change({ action, revision });
    if (action === "resume")
      return change({ action, revision, expectedSequence: state.latestSequence });
    if (clientRequestId) return change({ action, revision, clientRequestId });
  }

  watch(
    [selected, enabled],
    ([id, access], [, previous]) => {
      if (!access || previous === false) {
        epoch++;
        armed.clear();
      }
      current.value = undefined;
      issue.value = "";
      if (id && access) void refresh(id);
    },
    { immediate: true, flush: "sync" },
  );

  // 会话切换不打断本窗口已开启的其他队列。窗口关闭或丢失权限后不再续发。
  const timer = setInterval(() => {
    if (!enabled.value || closed) return;
    for (const id of armed.keys()) void refresh(id, true);
    const id = selected.value;
    if (id && !armed.has(id) && !issue.value && (!current.value || ++ticks % 5 === 0))
      void refresh(id);
  }, 2000);
  onScopeDispose(() => {
    closed = true;
    clearInterval(timer);
    armed.clear();
    current.value = undefined;
  });
  return {
    current,
    busy,
    automatic,
    issue,
    edit,
    enqueue,
    reload: () => selected.value && refresh(selected.value),
  };
}
