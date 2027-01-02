<script setup lang="ts">
import { computed, onMounted, onScopeDispose, ref, watch } from "vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type { DesktopDevSession, DesktopDevTeam } from "@mistyberry/desktop-sdk";
import { agentFeedback, tFeedback } from "../agentFeedback";
import { automaticStop, runOnlineTeam } from "../helpers/teamAutomation";
import type { TeamApi, TeamMember } from "../helpers/worktreeTeam";
import { formatEngineLabel } from "../definitions/constants";
import { formatErrorMessage } from "../helpers/validationAndState";
import type { ProjectTeam } from "../useProjectTeam";
import { goalLabels } from "../useSessionGoal";

const props = defineProps<{
  api: TeamApi;
  members: TeamMember[];
  book: ProjectTeam;
  team: DesktopDevTeam;
  automatic: boolean;
  onSent: (session: DesktopDevSession) => Promise<void>;
}>();
const emit = defineEmits<{ close: [] }>();
const initial = props.team;
const rows = props.members.map((row) => ({ row, reason: automaticStop(row, props.members) }));
const selected = ref<string[]>([]);
const available = initial.maxTurns - initial.usedTurns;
const limit = ref(Math.min(2, available));
const running = ref(false);
const finished = ref(false);
const count = ref(0);
const message = ref("");
const stage = ref<Record<string, string>>({});
const controller = new AbortController();
let alive = true;

const order = computed(() => rows.filter(({ row }) => selected.value.includes(row.slot.sessionId)));
const maximum = computed(() =>
  Math.min(
    available,
    order.value.reduce((sum, { row }) => sum + row.goal.maxTurns - row.goal.usedTurns, 0),
  ),
);
const invalid = computed(
  () =>
    props.automatic ||
    Boolean(props.book.stop.value) ||
    !order.value.length ||
    !Number.isInteger(limit.value) ||
    limit.value < 1 ||
    limit.value > maximum.value,
);
const label = computed(() =>
  finished.value ? "返回团队" : running.value ? "停止续发" : "确认开始编排",
);

function reset() {
  selected.value = [];
  limit.value = Math.min(2, available);
}
function stop() {
  if (!running.value) return;
  controller.abort();
  message.value = "已停止后续派发。已提交的请求仍可能受理，请在原会话核对或中断。";
  finished.value = true;
  running.value = false;
}
function hidden() {
  if (document.hidden) stop();
}
watch(
  () => props.automatic,
  (enabled) => {
    if (enabled) stop();
  },
  { flush: "sync" },
);
onMounted(() => {
  document.addEventListener("visibilitychange", hidden);
  window.addEventListener("pagehide", stop);
  window.addEventListener("offline", stop);
});
onScopeDispose(() => {
  alive = false;
  controller.abort();
  document.removeEventListener("visibilitychange", hidden);
  window.removeEventListener("pagehide", stop);
  window.removeEventListener("offline", stop);
});
function cancel() {
  if (running.value) stop();
  else emit("close");
}
async function confirm() {
  if (finished.value || running.value) return cancel();
  if (invalid.value || document.hidden) return;
  if (!navigator.onLine) {
    void agentFeedback.tip.warning(tFeedback("teamOfflineCannotStart"));
    return;
  }
  running.value = true;
  message.value = "正在核对团队、目标和工作树";
  try {
    const result = await runOnlineTeam(props.api, {
      members: props.members,
      team: initial,
      selected: [...selected.value],
      limit: limit.value,
      signal: controller.signal,
      reload: async () => {
        await props.book.load(initial.projectId);
        return props.book.saved.value;
      },
      accepted: async (session, total) => {
        if (!alive) return;
        count.value = total;
        stage.value[session.id] = "已受理，请在原会话核对";
        if (!controller.signal.aborted) message.value = "已受理，等待本轮完成";
        await props.onSent(session);
      },
      progress(row, goal) {
        stage.value[row.slot.sessionId] = goalLabels[goal.status];
      },
    });
    if (!controller.signal.aborted)
      message.value = result
        ? "已停止续发 · " + goalLabels[result] + "，请在原会话核对。"
        : "已达到本次轮次上限，最后一轮可能仍在执行。";
  } catch (reason) {
    if (!controller.signal.aborted) {
      const detail = formatErrorMessage(reason, tFeedback("teamAdvanceFallback"));
      void agentFeedback.tip.error(tFeedback("teamAdvanceFailed", { reason: detail }));
    }
  } finally {
    finished.value = true;
    running.value = false;
  }
}
</script>

<template>
  <FormModal
    open
    title="团队在线编排"
    :show-reset="!running && !finished"
    :confirm-disabled="!running && !finished && invalid"
    :confirm-text="label"
    @cancel="cancel"
    @reset="reset"
    @confirm="confirm"
  >
    <div class="dw-single-form-stack batch" data-testid="team-automation">
      <template v-if="!running && !finished">
        <p>
          按名单顺序轮流推进勾选的成员，每次只发一轮。使用各会话的本机账号或自定义 AI
          计费场景，按计划模式发送各自的目标和验收条件，可能产生费用。
        </p>
        <p>
          仅当上一轮明确可继续时才发下一轮。需要核对、审批、冲突或状态变化时停止。隐藏页面、断网或关闭面板将停止续发，已提交的轮次需在原会话中断。
        </p>
        <label class="dw-field"
          >本次最多轮次
          <input
            type="number"
            aria-label="本次最多轮次"
            min="1"
            :max="available"
            v-model.number="limit"
          />
        </label>
        <p>
          团队剩余 {{ available }} 轮 · 已选 {{ order.length }} 位 · 本次最多可用 {{ maximum }} 轮
        </p>
        <p v-if="automatic" class="dw-field-hint">{{ tFeedback("teamPauseWindowHint") }}</p>
        <p v-else-if="order.length && invalid" class="dw-field-hint">
          {{ tFeedback("teamInvalidTurnsHint") }}
        </p>
      </template>
      <template v-else>
        <strong>本次已受理 {{ count }} / {{ limit }} 轮</strong>
        <p role="status">{{ message }}</p>
      </template>
      <article
        v-for="{ row, reason } in running || finished ? order : rows"
        :key="row.slot.sessionId"
      >
        <label class="choice">
          <input
            v-if="!running && !finished"
            type="checkbox"
            :value="row.slot.sessionId"
            v-model="selected"
            :disabled="!!reason"
          />
          <strong
            >{{ row.workspace }} · {{ formatEngineLabel(row.slot.engine) }} ·
            {{ row.session.model || "未指定模型" }}</strong
          >
        </label>
        <p>
          {{ row.session.title }} · {{ row.git.branchName }} · 开始前剩余
          {{ row.goal.maxTurns - row.goal.usedTurns }} 轮
        </p>
        <p v-if="running || finished">{{ stage[row.slot.sessionId] || "尚未派发" }}</p>
        <p v-else-if="reason" class="dw-muted">{{ reason }}</p>
        <p>目标 {{ row.goal.objective }}</p>
        <p>验收 {{ row.goal.criterion }}</p>
      </article>
    </div>
  </FormModal>
</template>

<style scoped>
.batch {
  overflow-wrap: anywhere;
}
.batch p {
  margin: 0;
  line-height: 1.5;
  white-space: pre-wrap;
}
.batch article {
  display: grid;
  gap: 8px;
  min-width: 0;
  padding: 12px;
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 6px;
}
.choice {
  display: flex;
  align-items: center;
  gap: 8px;
}
.choice input[type="checkbox"] {
  width: 18px;
  height: 18px;
  flex: none;
  margin: 0;
}
</style>
