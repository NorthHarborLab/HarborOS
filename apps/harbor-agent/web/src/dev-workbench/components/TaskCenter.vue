<script setup lang="ts">
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import type { DesktopDevTask, DesktopDevTaskQuery, DesktopDevWorkbench } from "@mistyberry/desktop-sdk";
import type { DesktopDevSession } from "@mistyberry/desktop-sdk";
import WorktreeTeam from "./WorktreeTeam.vue";
import type { TeamApi } from "../helpers/worktreeTeam";
import type { ProjectTeam } from "../useProjectTeam";
import TaskInbox from "./TaskInbox.vue";
import type { TaskInboxApi } from "../helpers/taskNotifications";
import type { DesktopNotification } from "@mistyberry/desktop-sdk";

import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { computed, onMounted, ref, nextTick, watch } from "vue";
import { taskColumns } from "../definitions/columns";
import { routeName, routeOf } from "../helpers/engineRoutes";
import { formatSessionStatusMeta } from "../definitions/constants";
import { agentFeedback, tFeedback } from "../agentFeedback";
import { formatErrorMessage } from "../helpers/validationAndState";
import { goalLabels } from "../useSessionGoal";

const props = defineProps<{
  api: Pick<DesktopDevWorkbench, "taskCenter" | "mergeTeam"> & TeamApi;
  canMerge: boolean;
  automatic: boolean;
  book: ProjectTeam;
  projectId: string | null;
  onSent: (session: DesktopDevSession) => Promise<void>;
  inbox: TaskInboxApi;
  canReadInbox: boolean;
  canMark: boolean;
  visit: (item: DesktopNotification) => Promise<void>;
  goals: boolean;
  custom: boolean;
  select: (task: DesktopDevTask) => Promise<void>;
}>();
const team = props.book.slots;
const teamOpen = ref(false);
function joined(id: string) {
  return team.value.some((row) => row.sessionId === id);
}
async function invite(task: DesktopDevTask) {
  issue.value = "";
  if (!task.goal || joined(task.sessionId) || !props.goals) return;
  const { projectId, workspaceId, sessionId, engine } = task;
  if (opening.value) return;
  opening.value = true;
  try {
    await props.book.invite({ projectId, workspaceId, sessionId, engine });
  } catch (error) {
    issue.value = formatErrorMessage(error, tFeedback("taskJoinFailed"));
    void agentFeedback.tip.error(issue.value);
  } finally {
    opening.value = false;
  }
}
function closeTeam() {
  teamOpen.value = false;
  void reload();
}
const emit = defineEmits<{ merged: [workspaceId: string] }>();
const scope = ref<Exclude<DesktopDevTaskQuery["scope"], "notice"> | "inbox">("active");
const feed = ref<InstanceType<typeof TaskInbox>>();
const scopes = computed(() => [
  { key: "active", label: "进行中与待处理" },
  ...(props.canReadInbox ? [{ key: "inbox", label: "任务通知" }] : []),
  { key: "approval", label: "等待审批" },
  { key: "running", label: "正在运行" },
  { key: "queue", label: "有待发指令" },
  ...(props.goals
    ? [
        { key: "goals", label: "未完成目标" },
        { key: "complete", label: "已达标" },
      ]
    : []),
]);
const issue = ref("");
const opening = ref(false);
const [TaskGrid, grid] = useVbenVxeGrid<DesktopDevTask>({
  persistenceKey: props.goals ? "dev-task-goals" : "dev-task-sessions",
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridOptions: {
    columns: taskColumns(props.goals),
    height: "100%",
    rowConfig: { keyField: "sessionId", isHover: true },
    cellConfig: { height: 52 },
    showOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: true, pageSize: 20, pageSizes: [10, 20, 50, 100] },
    proxyConfig: {
      ajax: {
        query: async ({ page }) => {
          issue.value = "";
          try {
            const result = await props.api.taskCenter({
              scope: scope.value === "inbox" ? "active" : scope.value,
              goals: props.goals,
              custom: props.custom,
              page: page?.currentPage ?? 1,
              pageSize: page?.pageSize ?? 20,
            });
            return { result: result.items, page: { total: result.total } };
          } catch (error) {
            issue.value = formatErrorMessage(error, tFeedback("taskListFailed"));
            void agentFeedback.tip.error(issue.value);
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
  },
});
async function reload() {
  await nextTick();
  if (scope.value !== "inbox" && grid.isMounted) await grid.reload();
}
onMounted(reload);
watch(scope, reload);
async function open(task: DesktopDevTask) {
  if (opening.value) return;
  opening.value = true;
  issue.value = "";
  try {
    await props.select(task);
  } catch (error) {
    issue.value = formatErrorMessage(error, tFeedback("taskOpenFailed"));
    void agentFeedback.tip.error(issue.value);
  } finally {
    opening.value = false;
  }
}
function location(task: DesktopDevTask) {
  return [
    task.projectName || "项目 #" + task.projectId.slice(-4),
    task.workspaceName || "工作区 #" + task.workspaceId.slice(-4),
  ].join(" / ");
}
function budget(task: DesktopDevTask) {
  const goal = task.goal;
  if (!goal) return "—";
  return goalLabels[goal.status] + " · " + goal.usedTurns + "/" + goal.maxTurns + " 轮";
}
function time(task: DesktopDevTask) {
  const deadline = task.goal?.deadline;
  return deadline
    ? "截止 " + formatDesktopDateTime(deadline, { includeSeconds: false, includeZoneLabel: false })
    : "";
}
</script>
<template>
  <section v-show="!teamOpen" class="dw-docked-list">
    <div class="task-scope" data-testid="task-panel">
      <button
        class="button"
        type="button"
        :disabled="opening"
        @click="scope === 'inbox' ? feed?.refresh() : grid.query()"
      >
        刷新</button
      ><select v-model="scope" aria-label="任务分类" :disabled="opening">
        <option v-for="item in scopes" :key="item.key" :value="item.key">{{ item.label }}</option>
      </select>
      <button
        v-if="goals"
        class="button"
        type="button"
        :disabled="opening"
        @click="teamOpen = true"
      >
        混合团队<span v-if="team.length"> ({{ team.length }})</span>
      </button>
      <span v-if="scope === 'inbox'" class="dw-muted">{{
        canMark ? "打开会话后标为已读，审批仍需本人确认" : "仅可查看，打开会话后仍保留未读"
      }}</span
      ><span v-else class="dw-muted">本人未归档的会话，等待审批的任务排在前面</span>
    </div>
    <TaskInbox
      v-if="scope === 'inbox'"
      ref="feed"
      :api="inbox"
      :can-mark="canMark"
      :visit="visit"
      v-model:busy="opening"
    />
    <div v-show="scope !== 'inbox'" class="dw-directory-grid-shell">
      <TaskGrid>
        <template #session="{ row }">
          <div class="dw-grid-project-cell">
            <strong class="dw-truncate">{{
              row.title || "会话 #" + row.sessionId.slice(-4)
            }}</strong>
            <span class="dw-muted dw-truncate">{{ location(row) }}</span>
          </div>
        </template>
        <template #status="{ row }">
          <div class="dw-grid-project-cell">
            <span>{{ routeName(routeOf(row)) }}</span>
            <span class="dw-muted">{{ formatSessionStatusMeta(row.status).label }}</span>
          </div>
        </template>
        <template #queue="{ row }">
          <span class="dw-num">{{ row.queued || "—" }}</span>
          <span v-if="row.paused"> · 暂停</span>
        </template>
        <template #progress="{ row }">
          <div class="dw-grid-project-cell dw-num">
            <span>{{ budget(row) }}</span>
            <span v-if="row.goal?.deadline" class="dw-muted">{{ time(row) }}</span>
          </div>
        </template>
        <template #actions="{ row }">
          <div class="table-row-actions">
            <button type="button" class="table-row-action" :disabled="opening" @click="open(row)">
              打开会话
            </button>
            <button
              v-if="goals && row.goal"
              type="button"
              class="table-row-action"
              :disabled="opening || joined(row.sessionId)"
              @click="invite(row)"
            >
              {{ joined(row.sessionId) ? "已加入" : "加入团队" }}
            </button>
          </div>
        </template>
      </TaskGrid>
    </div>
  </section>
  <WorktreeTeam
    :can-merge="canMerge"
    :custom="custom"
    @merged="emit('merged', $event)"
    v-if="teamOpen && goals"
    :api="api"
    :book="book"
    :project-id="projectId"
    :select="select"
    :automatic="automatic"
    :on-sent="onSent"
    @close="closeTeam"
  />
</template>
<style scoped>
.task-scope {
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
  margin-bottom: 8px;
}
.task-scope select {
  width: auto;
  min-width: 156px;
}
</style>
