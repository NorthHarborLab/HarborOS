<script setup lang="ts">
import { computed, nextTick, onMounted, onScopeDispose, ref, shallowRef } from "vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import TeamMerge from "./TeamMerge.vue";
import type { DesktopDevWorkbench, DesktopDevSession, DesktopDevTask } from "@mistyberry/desktop-sdk";
import { formatEngineLabel } from "../definitions/constants";
import { agentFeedback, tFeedback } from "../agentFeedback";
import { formatErrorMessage } from "../helpers/validationAndState";
import { goalLabels } from "../useSessionGoal";
import {
  conflicts,
  readTeam,
  sendTeamTurn,
  teamStop,
  type TeamApi,
  type TeamMember,
} from "../helpers/worktreeTeam";

import TeamAutomation from "./TeamAutomation.vue";
import type { ProjectTeam } from "../useProjectTeam";
const props = defineProps<{
  book: ProjectTeam;
  projectId: string | null;
  api: TeamApi & Pick<DesktopDevWorkbench, "mergeTeam">;
  canMerge: boolean;
  custom: boolean;
  automatic: boolean;
  onSent: (session: DesktopDevSession) => Promise<void>;
  select: (task: DesktopDevTask) => Promise<void>;
}>();
const { slots, saved, limit, dirty } = props.book;
const merging = ref(false);
const online = ref(false);
const pending = ref<"clear" | "discard">();
const targetProject = computed(() => saved.value?.projectId ?? props.projectId);
const saveDisabled = computed(
  () =>
    !slots.value.length ||
    !dirty.value ||
    busy.value ||
    !!saved.value?.unavailable ||
    !Number.isInteger(limit.value) ||
    limit.value < Math.max(1, saved.value?.usedTurns ?? 0) ||
    limit.value > 32,
);

const emit = defineEmits<{ close: []; merged: [workspaceId: string] }>();
const members = shallowRef<TeamMember[]>([]);
const selected = shallowRef<TeamMember>();
const busy = ref(false);
const problems = computed(() => conflicts(members.value));
const budget = computed(() =>
  members.value.reduce((sum, row) => sum + Math.max(0, row.goal.maxTurns - row.goal.usedTurns), 0),
);
let alive = true;
onScopeDispose(() => {
  alive = false;
});
async function load(refresh = false) {
  members.value = [];
  selected.value = undefined;
  await nextTick();
  if (!alive) return;
  if (refresh && targetProject.value) await props.book.load(targetProject.value);
  if (alive && slots.value.length) members.value = await readTeam(props.api, slots.value);
}
async function act(operation: () => Promise<void>) {
  if (busy.value) return;
  busy.value = true;
  try {
    await operation();
  } catch (error) {
    selected.value = undefined;
    members.value = [];
    void agentFeedback.tip.error(formatErrorMessage(error, tFeedback("teamUnavailableError")));
  } finally {
    busy.value = false;
  }
}
function reload() {
  return act(() => load(true));
}
onMounted(reload);
function remove(id: string) {
  if (slots.value.some((row) => row.after === id)) {
    void agentFeedback.tip.warning(tFeedback("teamDependencyError"));
    return;
  }
  slots.value = slots.value.filter((row) => row.sessionId !== id);
  void reload();
}
function dependency(row: TeamMember, event: Event) {
  const after = (event.target as HTMLSelectElement).value;
  slots.value = slots.value.map((slot) =>
    slot.sessionId === row.slot.sessionId ? { ...slot, after: after || undefined } : slot,
  );
  void reload();
}
function open(row: TeamMember) {
  const { session, slot, workspace, queued } = row;
  return act(() =>
    props.select({
      ...slot,
      title: session.title,
      projectName: "",
      workspaceName: workspace,
      status: session.status,
      paused: false,
      queued,
      goal: null,
    }),
  );
}
function apply(action: "save" | "pause" | "resume" | "clear" | "discard") {
  pending.value = undefined;
  return act(async () => {
    if (action === "discard") {
      if (targetProject.value) await props.book.load(targetProject.value, false);
    } else await props.book.change(action);
    void agentFeedback.tip.success(
      action === "clear"
        ? tFeedback("teamCleared")
        : action === "discard"
          ? tFeedback("teamDiscarded")
          : tFeedback("teamUpdated"),
    );
    await load();
  });
}
const title = computed(() =>
  pending.value === "clear"
    ? "删除已保存的团队"
    : pending.value === "discard"
      ? "放弃团队修改"
      : selected.value
        ? "核对成员推进"
        : "混合团队",
);
const label = computed(() =>
  pending.value === "clear"
    ? "确认删除"
    : pending.value === "discard"
      ? "放弃并重新读取"
      : selected.value
        ? "确认推进一轮"
        : "刷新",
);
function confirm() {
  if (pending.value) return apply(pending.value);
  const target = selected.value;
  if (!target) return reload();
  return act(async () => {
    const sent = await sendTeamTurn(
      props.api,
      members.value,
      target.slot.sessionId,
      () => alive && !props.automatic && !props.book.stop.value,
      saved.value?.revision ?? 0,
    );
    void agentFeedback.tip.success(tFeedback("teamTurnAccepted"));
    if (!alive) return;
    await props.onSent(sent);
    await load(true);
  });
}
function cancel() {
  if (pending.value) pending.value = undefined;
  else if (selected.value) selected.value = undefined;
  else emit("close");
}
const visible = computed(() => (selected.value ? [selected.value] : members.value));
function name(row: TeamMember) {
  return row.workspace + " · " + formatEngineLabel(row.slot.engine);
}
function stop(row: TeamMember) {
  return props.automatic
    ? "请先暂停当前窗口自动推进"
    : teamStop(row, members.value) || props.book.stop.value;
}
</script>
<template>
  <TeamMerge
    v-if="merging && saved && !dirty && !saved.unavailable && canMerge && !automatic"
    :key="[saved.projectId, saved.revision, custom].join('-')"
    :api="api"
    :team="saved"
    :custom="custom"
    @merged="emit('merged', $event)"
    @close="
      merging = false;
      reload();
    "
  />
  <TeamAutomation
    v-else-if="online && saved"
    :members="members"
    :book="book"
    :api="api"
    :team="saved"
    :automatic="automatic"
    :on-sent="onSent"
    @close="
      online = false;
      reload();
    "
  />
  <FormModal
    v-else
    open
    :busy="busy"
    :title="title"
    :show-reset="false"
    :confirm-disabled="!!selected && automatic"
    :confirm-text="label"
    @confirm="confirm"
    @cancel="cancel"
  >
    <p v-if="pending === 'clear'">
      删除当前项目已保存的团队、依赖和共享预算，放弃本地修改。原有会话、目标和工作树会保留，已受理轮次仍将继续。
    </p>
    <p v-else-if="pending === 'discard'">
      将丢弃未保存的成员、依赖和预算修改，从服务端读取最新团队。
    </p>
    <div v-else data-testid="worktree-team" class="dw-single-form-stack team">
      <template v-if="!selected">
        <p>
          在任务中心为同一项目选择不同工作树中已保存目标的会话，最多 4 个。可混用 Codex、Antigravity
          和自定义 AI。保存后可在此项目重新打开，团队轮次与会话目标分别计数。
        </p>
        <p v-if="saved?.unavailable" class="dw-muted">
          {{ tFeedback("teamUnavailableHint") }}
        </p>
        <p v-if="!targetProject">请先打开项目或从任务列表加入成员。</p>
        <div class="actions" v-if="saved">
          <strong>项目 #{{ saved.projectId.slice(-6) }}</strong>
          <span v-if="saved.maxTurns"
            >版本 {{ saved.revision }} · 团队已用 {{ saved.usedTurns }} / {{ saved.maxTurns }} 轮{{
              saved.paused ? " · 暂停中" : ""
            }}</span
          >
          <span v-if="dirty">有未保存的修改</span>
          <button
            class="button"
            type="button"
            v-if="dirty"
            :disabled="busy"
            @click="pending = 'discard'"
          >
            放弃修改
          </button>
          <template v-if="saved.maxTurns">
            <button
              v-if="canMerge && !saved.unavailable"
              type="button"
              class="button"
              :disabled="busy || automatic || dirty || !members.length"
              @click="merging = true"
            >
              合并分支
            </button>
            <button
              type="button"
              class="button"
              :disabled="
                busy || automatic || !!book.stop.value || members.length < 2 || !!problems.length
              "
              @click="online = true"
            >
              在线编排
            </button>
            <button
              class="button"
              type="button"
              v-if="!saved.unavailable"
              :disabled="busy || dirty"
              @click="apply(saved.paused ? 'resume' : 'pause')"
            >
              {{ saved.paused ? "恢复团队" : "暂停团队" }}
            </button>
            <button class="button" type="button" :disabled="busy" @click="pending = 'clear'">
              删除团队
            </button>
          </template>
        </div>
        <div class="actions" v-if="slots.length">
          <strong>已选 {{ slots.length }} 个成员</strong>
          <span v-if="members.length">各目标合计剩余 {{ budget }} 轮</span>
          <label class="dw-field"
            >团队轮次上限（1–32）<input
              type="number"
              min="1"
              max="32"
              v-model.number="limit"
              :disabled="busy"
              aria-label="团队轮次上限"
          /></label>
          <button type="button" class="button" :disabled="saveDisabled" @click="apply('save')">
            保存团队
          </button>
        </div>
        <p v-if="slots.length">
          可手动推进一轮，或开启在线编排按名单顺序推进。暂停和预算仅约束团队入口，修改名单不重置已用轮次。请在原会话核对结果、确认达标或中断。
        </p>
        <details v-if="problems.length" open>
          <summary>请先在 Git 中处理冲突，再刷新</summary>
          <p v-for="path in problems" :key="path">{{ path }}</p>
        </details>
        <p v-else-if="members.length" class="dw-muted">
          当前未发现未解决的 Git 冲突或重复修改的路径。仅核对未提交变更，合并前仍需检查提交差异。
        </p>
      </template>
      <p v-else>
        即将用下列会话的本机账号或自定义 AI
        计费场景，按计划模式推进一轮。只发送该成员自己的目标和验收条件，可能产生费用。
      </p>
      <article v-for="(row, index) in visible" :key="row.slot.sessionId">
        <strong>{{ name(row) }} · {{ row.session.model || "默认模型" }}</strong>
        <p>
          {{ row.session.title }} · {{ row.git.branchName }} · {{ row.git.files.length }} 个变更
        </p>
        <p>
          {{ goalLabels[row.goal.status] }} · 已用 {{ row.goal.usedTurns }} /
          {{ row.goal.maxTurns }} 轮
        </p>
        <p>目标 {{ row.goal.objective }}</p>
        <p>验收 {{ row.goal.criterion }}</p>
        <template v-if="!selected">
          <label v-if="index" class="dw-field"
            >等待前置成员达标
            <select
              :value="row.slot.after || ''"
              :disabled="busy"
              @change="dependency(row, $event)"
            >
              <option value="">无依赖</option>
              <option
                v-for="prev in members.slice(0, index)"
                :key="prev.slot.sessionId"
                :value="prev.slot.sessionId"
              >
                {{ name(prev) }}
              </option>
            </select>
          </label>
          <div class="actions">
            <button
              type="button"
              class="button"
              :disabled="busy || !!stop(row)"
              @click="selected = row"
            >
              推进一轮
            </button>
            <button type="button" class="button" :disabled="busy" @click="open(row)">
              打开会话
            </button>
            <button
              type="button"
              class="button"
              :disabled="busy"
              @click="remove(row.slot.sessionId)"
            >
              移出
            </button>
            <span class="dw-muted">{{ stop(row) }}</span>
          </div>
        </template>
      </article>
    </div>
  </FormModal>
</template>
<style scoped>
.team {
  overflow-wrap: anywhere;
}
.team p {
  margin: 0;
  white-space: pre-wrap;
  line-height: 1.5;
}
.team article {
  display: grid;
  gap: 8px;
  min-width: 0;
  padding: 12px;
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 6px;
}
.actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}
</style>
