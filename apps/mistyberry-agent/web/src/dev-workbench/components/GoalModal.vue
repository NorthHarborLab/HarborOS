<script setup lang="ts">
import { isDesktopCliEngine } from "@mistyberry/desktop-sdk";
import { routeName } from "../helpers/engineRoutes";
import { tAgent } from "../agentLocale";
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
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
const dispatch = ref<"remind" | "window">("remind");
const delay = ref(5);
const unit = ref(60);
const delaySeconds = computed(() => delay.value * unit.value);
const canSchedule = computed(
  () => !!state.value && ["ready", "paused", "next"].includes(state.value.status),
);
const cancelSchedule = computed(() => !!state.value?.scheduledFor && state.value.status !== "due");
function stopScheduling() {
  scheduling.value = false;
  dispatch.value = "remind";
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
      ? dispatch.value === "window"
        ? "预约并在线推进"
        : "预约提醒"
      : props.goal.waiting.value || cancelSchedule.value
        ? "取消预约"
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
      (dispatch.value === "window" && !props.model) ||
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
              : isDesktopCliEngine(engine)
                ? routeName(engine) + tAgent(" · 本机账号", " · Local account")
                : engine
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
                </select>
              </label>
              <p v-if="dispatch === 'remind'">
                可预约 10 秒到 7 天后。到时在目标面板提示，不会自动调用模型。
              </p>
              <p v-else-if="dispatch === 'window'">
                请保持此会话打开，切换会话、刷新或关闭窗口后只保留预约时间。自动调用模型可能产生费用。
              </p>
              <p v-if="!model">
                {{ tAgent("自动推进需要指定模型。", "Choose a model to enable automatic turns.") }}
              </p>
            </template>
            <p v-else-if="goal.waiting.value">
              已允许本窗口自动推进一轮。关闭窗口或切换会话后只保留预约时间。
            </p>
            <p v-else-if="automatic">
              连续推进已开启。暂停只取消后续派发，结束当前轮次请使用会话中断。
            </p>
            <template v-else>
              <p v-if="state.status === 'scheduled'">
                {{
                  tAgent(
                    "到时请在本窗口确认或推进。",
                    "Return to this window when the reminder is due.",
                  )
                }}
              </p>
              <p v-if="state.status === 'missed'">
                预约已过期。请取消预约并核对会话、队列和剩余预算。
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
                  v-if="state.status === 'due'"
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
