import type {
  DesktopDevGoal,
  DesktopDevGoalCommand,
  DesktopDevSession,
  DesktopDevWorkbench,
} from "@mistyberry/desktop-sdk";
import { computed, onScopeDispose, ref, shallowRef, watch, type Ref } from "vue";
import { waitForTurn, type TurnStream } from "./helpers/turnSignal";
import { createRequestId } from "./helpers/turnSubmission";
import { formatErrorMessage } from "./helpers/validationAndState";

export const goalLabels: Record<DesktopDevGoal["status"], string> = {
  empty: "未设置",
  ready: "待开始",
  scheduled: "等待预约时间",
  due: "预约已到时间",
  missed: "预约已失效",
  running: "执行中",
  approval: "等待审批",
  paused: "已暂停",
  review: "待核对结果",
  blocked: "需要帮助",
  changed: "会话或模型已变化",
  limit: "轮次已用完",
  expired: "已过截止时间",
  complete: "已确认达标",
  next: "可继续",
  failed: "上一轮未完成",
};

export function useSessionGoal(
  api: TurnStream & Pick<DesktopDevWorkbench, "sessionGoal" | "advanceGoal">,
  selected: Ref<string | null>,
  enabled: Ref<boolean>,
  onSent: (session: DesktopDevSession) => Promise<void>,
  notify: (message: string) => void,
) {
  const current = shallowRef<DesktopDevGoal>();
  const busy = ref(false);
  const issue = ref("");
  const armed = ref<number>();
  const planned = ref<number>();
  const waiting = computed(() => planned.value !== undefined);
  const automatic = computed(() => armed.value !== undefined || waiting.value);
  let epoch = 0;
  function reset() {
    epoch++;
    planned.value = undefined;
    armed.value = undefined;
    current.value = undefined;
    busy.value = false;
    issue.value = "";
  }
  async function run(
    command: DesktopDevGoalCommand | "single" | "continuous" | "tick",
    autoSchedule = false,
  ) {
    const id = selected.value;
    if (!enabled.value || !id || busy.value) return false;
    const version = epoch;
    busy.value = true;
    try {
      let state = current.value;
      if (typeof command !== "string" || command === "tick") {
        const result = await api.sessionGoal(
          id,
          command === "tick" ? { action: "snapshot" } : command,
        );
        if (version !== epoch) return false;
        if (
          typeof command !== "string" &&
          command.action === "schedule" &&
          !!result.offline !== !!command.offline
        )
          throw new Error("服务端未确认预约方式，请重新读取目标并核对预约");
        state = result;
        current.value = result;
        issue.value = "";
        if (armed.value !== state.revision || !["next", "running"].includes(state.status))
          armed.value = undefined;
        if (
          typeof command !== "string" &&
          command.action === "schedule" &&
          !command.offline &&
          autoSchedule &&
          state.sessionId === id &&
          state.status === "scheduled" &&
          state.revision === command.revision + 1 &&
          state.latestSequence === command.expectedSequence
        )
          planned.value = state.revision;
        if (
          state.offline ||
          planned.value !== state.revision ||
          !["scheduled", "due"].includes(state.status)
        )
          planned.value = undefined;
        if (
          command !== "tick" ||
          !(
            (waiting.value && state.status === "due") ||
            (armed.value !== undefined && state.status === "next")
          )
        )
          return true;
      }
      if (!state || state.offline || state.sessionId !== id || issue.value) return false;
      const once = waiting.value;
      planned.value = undefined;
      const nextRevision = state.revision + 1;
      const sent = await api.advanceGoal(
        id,
        createRequestId(),
        state.revision,
        state.latestSequence,
        command === "tick",
      );
      if (version !== epoch) return false;
      armed.value = command === "single" || once ? undefined : nextRevision;
      await onSent(sent);
      if (version !== epoch) return false;
      const refreshed = await api.sessionGoal(id, { action: "snapshot" });
      if (version !== epoch) return false;
      current.value = refreshed;
      if (refreshed.revision !== nextRevision || !["next", "running"].includes(refreshed.status))
        armed.value = undefined;
      return true;
    } catch (error) {
      if (version === epoch) {
        armed.value = undefined;
        planned.value = undefined;
        current.value = undefined;
        issue.value = formatErrorMessage(error, "目标同步失败，已停止续发。请重新读取后核对进度");
        notify(issue.value);
      }
      return false;
    } finally {
      if (version === epoch) busy.value = false;
    }
  }
  function refresh() {
    return run({ action: "snapshot" });
  }
  watch([selected, enabled], reset, { flush: "sync" });
  watch([current, busy], ([state, writing], _, cleanup) => {
    if (!state || writing || !enabled.value || state.sessionId !== selected.value) return;
    const wake = () => {
      if (state === current.value) void run("tick");
    };
    if (state.status === "scheduled" && state.scheduledFor) {
      const delay = Date.parse(state.scheduledFor) - Date.now();
      if (delay > 0) {
        const timer = setTimeout(wake, delay + 100);
        cleanup(() => clearTimeout(timer));
      }
    } else if (state.status === "next" && armed.value === state.revision) {
      queueMicrotask(wake);
    } else if (state.status === "running" || state.status === "approval") {
      const controller = new AbortController();
      cleanup(() => controller.abort());
      void waitForTurn(api, state.sessionId, state.latestSequence, controller.signal).then(
        wake,
        (error) => {
          if (controller.signal.aborted || state !== current.value) return;
          reset();
          issue.value = formatErrorMessage(error, "未收到轮次结果，已停止续发");
          notify(issue.value);
        },
      );
    }
  });
  onScopeDispose(reset);
  return { current, automatic, waiting, issue, busy, run, refresh };
}

export type SessionGoal = ReturnType<typeof useSessionGoal>;
