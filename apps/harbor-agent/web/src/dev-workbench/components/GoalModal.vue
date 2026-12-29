<script setup lang="ts">
import { formatDesktopDateTime } from "@harbor/desktop-sdk/ui/dateTime";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { computed, ref, watch } from "vue";
import { agentFeedback, tFeedback } from "../agentFeedback";
import { goalLabels, type SessionGoal } from "../useSessionGoal";
const props = defineProps<{
  goal: SessionGoal;
  engine: string;
  model?: string | null;
  locked: boolean;
}>();
const emit = defineEmits<{ cancel: [] }>();
const { current: state, busy, automatic, issue } = props.goal;
watch(
  issue,
  (val) => {
    if (val) void agentFeedback.tip.error(val);
  },
  { immediate: true },
);
const continuous = ref(false);
const scheduling = ref(false);
const dispatch = ref<"remind" | "window" | "offline">("remind");
const consent = ref(false);
const offline = computed(() => dispatch.value === "offline");
watch([dispatch, () => props.model, () => props.engine], () => {
  consent.value = false;
});
const delay = ref(5);
const unit = ref(60);
const delaySeconds = computed(() => delay.value * unit.value);
const canSchedule = computed(
  () => !!state.value && ["ready", "paused", "next"].includes(state.value.status),
);
const cancelSchedule = computed(
  () => !!state.value?.scheduledFor && (state.value.offline || state.value.status !== "due"),
);
function stopScheduling() {
  scheduling.value = false;
  dispatch.value = "remind";
  consent.value = false;
  delay.value = 5;
  unit.value = 60;
}
const clear = ref(false);
const draft = ref(blank());
function blank() {
  return { objective: "", criterion: "", maxTurns: 3, minutes: 15 };
}
function reset() {
  stopScheduling();
  draft.value = blank();
  continuous.value = false;
  clear.value = false;
}
watch(
  () => state.value?.revision,
  () => {
    stopScheduling();
    continuous.value = false;
    clear.value = false;
  },
);
const editing = computed(() => state.value?.status === "empty");
const canAdvance = computed(
  () =>
    state.value &&
    ["ready", "next", "review", "blocked", "paused", "failed", "due"].includes(state.value.status),
);
const label = computed(() =>
  clear.value
    ? "确认清除"
    : scheduling.value
      ? offline.value
        ? "授权离线推进一轮"
        : dispatch.value === "window"
          ? "预约并在线推进"
          : "预约提醒"
      : props.goal.waiting.value || cancelSchedule.value
        ? state.value?.offline
          ? "撤销离线预约"
          : "取消预约"
        : editing.value
          ? "保存目标"
          : automatic.value
            ? "暂停续发"
            : continuous.value
              ? "开始连续推进"
              : "推进一轮",
);
const disabled = computed(() => {
  if (!state.value || issue.value || busy.value) return true;
  if (automatic.value || cancelSchedule.value) return false;
  if (scheduling.value)
    return (
      props.locked ||
      !canSchedule.value ||
      (offline.value && (!consent.value || !props.model)) ||
      !Number.isInteger(delay.value) ||
      delaySeconds.value < 10 ||
      delaySeconds.value > 604800
    );
  if (props.locked) return true;
  if (clear.value) return false;
  if (!editing.value) return !canAdvance.value;
  const { objective, criterion, maxTurns, minutes } = draft.value;
  return (
    !objective.trim() ||
    !criterion.trim() ||
    !Number.isInteger(maxTurns) ||
    maxTurns < 1 ||
    maxTurns > 8 ||
    !Number.isInteger(minutes) ||
    minutes < 1 ||
    minutes > 120
  );
});
async function submit() {
  const snapshot = state.value;
  if (!snapshot || disabled.value) return;
  const revision = snapshot.revision;
  if (clear.value) {
    if (await props.goal.run({ action: "clear", revision })) reset();
  } else if (editing.value) {
    if (await props.goal.run({ action: "save", revision, ...draft.value })) reset();
  } else if (scheduling.value) {
    if (
      await props.goal.run(
        {
          action: "schedule",
          revision,
          expectedSequence: snapshot.latestSequence,
          delaySeconds: delaySeconds.value,
          ...(offline.value ? { offline: true } : {}),
        },
        dispatch.value === "window",
      )
    )
      stopScheduling();
  } else if (automatic.value || cancelSchedule.value) {
    await props.goal.run({ action: "pause", revision });
    continuous.value = false;
  } else if (await props.goal.run(continuous.value ? "continuous" : "single")) {
    emit("cancel");
  }
}
</script>

<template>
  <FormModal
    :open="true"
    :title="clear ? '清除会话目标' : '会话目标'"
    :busy="busy"
    :confirm-disabled="disabled"
    :confirm-text="label"
    :show-reset="editing || scheduling"
    @reset="reset"
    @confirm="submit"
    @cancel="clear ? (clear = false) : scheduling ? stopScheduling() : emit('cancel')"
  >
    <div class="dw-single-form-stack goal" data-testid="goal-panel">
      <p v-if="issue">
        <button class="button" type="button" @click="goal.refresh()">
          {{ tFeedback("reloadLabel") }}
        </button>
      </p>
      <p v-else-if="!state" role="status">正在读取目标…</p>
      <template v-else>
        <p>
          {{
            engine === "custom"
              ? "自定义 AI · 按场景计费"
              : engine === "agy"
                ? "Antigravity · 本机账号"
                : "Codex · 本机账号"
          }}
          · {{ model || "当前默认模型" }} · 计划模式
        </p>
        <template v-if="editing">
          <label class="dw-field"
            >研发目标<textarea
              v-model="draft.objective"
              rows="3"
              maxlength="2000"
              aria-label="研发目标"
              placeholder="例如，找出导入结果中重复行的来源"
            ></textarea>
          </label>
          <label class="dw-field"
            >验收条件<textarea
              v-model="draft.criterion"
              rows="2"
              maxlength="1000"
              aria-label="验收条件"
              placeholder="说明哪些证据可以确认目标已完成"
            ></textarea>
          </label>
          <div class="actions">
            <label class="dw-field"
              >最多轮次<input
                v-model.number="draft.maxTurns"
                aria-label="最多轮次"
                type="number"
                min="1"
                max="8"
            /></label>
            <label class="dw-field"
              >续发时限（分钟）<input
                v-model.number="draft.minutes"
                aria-label="续发时限"
                type="number"
                min="1"
                max="120"
            /></label>
          </div>
          <p>
            保存后手动开始。时限从首轮起算，暂停期间继续计时。已受理的轮次均占用预算，截止后不再派发新轮次。
          </p>
        </template>
        <template v-else>
          <div class="actions" role="status">
            <strong>{{ goalLabels[state.status] }}</strong>
            <progress
              :value="state.usedTurns"
              :max="state.maxTurns"
              aria-label="已用轮次"
            ></progress>
            {{ state.usedTurns }} / {{ state.maxTurns }} 轮
            <span>{{
              state.deadline
                ? "截止 " + formatDesktopDateTime(state.deadline, { includeZoneLabel: false })
                : "首轮起 " + state.minutes + " 分钟"
            }}</span>
          </div>
          <article>
            <strong>研发目标</strong>
            <p>{{ state.objective }}</p>
            <strong>验收条件</strong>
            <p>{{ state.criterion }}</p>
          </article>
          <p v-if="state.scheduledFor">
            预约时间 {{ formatDesktopDateTime(state.scheduledFor, { includeZoneLabel: false }) }} ·
            到时后 15 分钟内有效，仍受原目标预算约束。
          </p>
          <p v-if="clear">清除目标和进度后无法恢复。已发送的指令和回复仍保留在会话中。</p>
          <template v-else>
            <template v-if="scheduling">
              <div class="actions">
                <label class="dw-field"
                  >延迟时间<input
                    v-model.number="delay"
                    aria-label="延迟时间"
                    type="number"
                    min="1"
                    :max="604800 / unit"
                /></label>
                <label class="dw-field"
                  >时间单位<select v-model="unit" aria-label="时间单位">
                    <option :value="1">秒</option>
                    <option :value="60">分钟</option>
                    <option :value="3600">小时</option>
                  </select></label
                >
              </div>
              <label class="dw-field">
                到时操作
                <select v-model="dispatch" aria-label="到时操作" :disabled="busy">
                  <option value="remind">只提醒我</option>
                  <option value="window">本窗口在线时推进一轮</option>
                  <option value="offline" :disabled="!model">允许服务端离线推进一轮</option>
                </select>
              </label>
              <p v-if="dispatch === 'remind'">
                可预约 10 秒到 7 天后。到时只发送提醒，不会自动调用模型。
              </p>
              <p v-else-if="dispatch === 'window'">
                请保持此会话打开，切换会话、刷新或关闭窗口后只保留提醒。自动调用模型可能产生费用。
              </p>
              <template v-else>
                <p>
                  即使关闭窗口或退出登录，服务端也可按当前账号和模型推进一轮。预约时间起 15
                  分钟内有效，仍受目标预算限制。受理前可在这里撤销。
                </p>
                <label class="actions">
                  <input type="checkbox" v-model="consent" :disabled="busy" />
                  我同意离线发送目标和验收条件，并承担本轮模型费用
                </label>
              </template>
              <p v-if="!model">离线推进需要会话已指定模型。</p>
            </template>
            <p v-else-if="goal.waiting.value">
              已允许本窗口自动推进一轮。关闭窗口或切换会话后只保留提醒。
            </p>
            <p v-else-if="automatic">
              连续推进已开启。暂停只取消后续派发，结束当前轮次请使用会话中断。
            </p>
            <template v-else>
              <p v-if="state.offline && ['scheduled', 'due'].includes(state.status)">
                已授权服务端离线推进一轮，关闭窗口后仍然有效。撤销仅阻止尚未受理的轮次，已开始的轮次请在会话中断。
              </p>
              <p v-else-if="state.status === 'scheduled'">
                等待任务服务检查，到时可在此处推进一轮。若长时间未触发，请检查任务管理中的目标预约。
              </p>
              <p v-if="state.status === 'missed'">
                预约未执行。请取消预约并核对权限、会话、队列和剩余预算。
              </p>
              <label v-if="canAdvance && state.status !== 'due'" class="actions">
                <input v-model="continuous" type="checkbox" :disabled="locked" />
                允许在本窗口按预算连续推进
              </label>
              <p v-if="continuous && canAdvance">
                仅在上一轮明确请求继续时续发。切换会话、关闭窗口、审批或异常都会停止续发。
              </p>
              <div class="actions">
                <button
                  v-if="canSchedule"
                  class="button"
                  type="button"
                  :disabled="busy || locked"
                  @click="
                    continuous = false;
                    scheduling = true;
                  "
                >
                  预约推进
                </button>
                <button
                  v-if="state.status === 'due' && !state.offline"
                  class="button"
                  type="button"
                  :disabled="busy"
                  @click="goal.run({ action: 'pause', revision: state.revision })"
                >
                  取消预约
                </button>
                <button
                  v-if="state.status !== 'complete'"
                  :disabled="busy || locked"
                  class="button"
                  type="button"
                  @click="goal.run({ action: 'finish', revision: state.revision })"
                >
                  确认已达标
                </button>
                <button
                  :disabled="busy || locked"
                  class="button"
                  type="button"
                  @click="clear = true"
                >
                  清除目标
                </button>
              </div>
            </template>
            <button type="button" class="button" :disabled="busy" @click="goal.refresh()">
              刷新进度
            </button>
          </template>
        </template>
        <p v-if="locked && !automatic">
          会话忙碌、归档或有待发指令时暂不可变更，请先检查会话与队列。
        </p>
        <p v-else-if="!editing && !clear">
          推进时会把目标和验收条件发给当前会话模型。只读分析，不附带输入框草稿和附件。请核对会话中的结果后再确认达标。
        </p>
      </template>
    </div>
  </FormModal>
</template>
<style scoped>
.goal {
  overflow-wrap: anywhere;
}
p {
  margin: 0;
  white-space: pre-wrap;
  line-height: 1.55;
}
article {
  display: grid;
  gap: 6px;
  padding: 12px;
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 8px;
}
.actions {
  display: flex;
  gap: 10px;
  align-items: center;
  flex-wrap: wrap;
}
.actions .dw-field {
  flex: 1;
  min-width: 110px;
}
input[type="checkbox"] {
  flex: none;
  width: 18px;
  height: 18px;
}
select,
textarea,
input[type="number"] {
  background: var(--control);
  color: var(--text);
  border: 1px solid var(--border-strong);
  border-radius: 6px;
  padding: 6px;
  font: inherit;
  resize: vertical;
}
</style>
