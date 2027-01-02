<script setup lang="ts">
import { t } from "../i18n";
import type {
  DesktopHostDockerContainerAction,
  DesktopHostDockerContainerItem,
  DesktopHostDockerStackAction,
  DesktopHostDockerStackSummary,
} from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { Layers, Plus, Search } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import type { HostDockerModuleApi } from "../api";
import DockerContainersWorkspace from "./DockerContainersWorkspace.vue";
import ProjectLogs from "./ProjectLogs.vue";
import { matchesStack, projectContainers } from "../stackProjects";
import {
  classifyStackStatusTone,
  formatBytes,
  formatContainerStateLabel,
  formatCpuPercent,
  formatDateTime,
  formatPortBindings,
  formatStackStatusLabel,
  isContainerRunning,
} from "../helpers";
const props = defineProps<{
  api: HostDockerModuleApi;
  items: DesktopHostDockerContainerItem[];
  projects: DesktopHostDockerStackSummary[];
  canManage: boolean;
  busy: boolean;
  hasRecentJob: boolean;
}>();

const emit = defineEmits<{
  notify: [message: string, kind?: "success" | "error"];
  "import-stack": [stack: DesktopHostDockerStackSummary];
  "create-stack": [];
  "request-action": [row: DesktopHostDockerContainerItem, action: DesktopHostDockerContainerAction];
  "open-exec": [row: DesktopHostDockerContainerItem];
  "edit-stack": [stack: DesktopHostDockerStackSummary];
  "stack-action": [stack: DesktopHostDockerStackSummary, action: DesktopHostDockerStackAction];
  "open-job-drawer": [];
}>();

const projectName = defineModel<string>("projectName", { required: true });
const search = ref("");
const filtered = computed(() =>
  props.projects.filter((item) => matchesStack(item, search.value.trim().toLowerCase())),
);
const selected = computed(
  () => filtered.value.find((item) => item.name === projectName.value) ?? filtered.value[0],
);
const group = computed(() => projectContainers(props.items, selected.value?.name ?? "", "", false));
const current = ref("");
const member = computed(() => group.value.visible.find((item) => item.id === current.value));
const logItems = computed(() => (member.value ? [member.value] : []));
const projectLogs = ref(false);
const details = ref(false);
const pendingDown = ref<DesktopHostDockerStackSummary>();
function confirmDown() {
  const stack = pendingDown.value;
  if (!stack || props.busy || !props.canManage || !stack.managed) return;
  pendingDown.value = undefined;
  emit("stack-action", stack, "down");
}
const stackActions = ["up", "pull", "restart", "down"] as const;
watch(
  () => selected.value?.name,
  () => {
    projectLogs.value = false;
    details.value = false;
  },
);
watch(
  group,
  ({ visible }) => {
    if (!visible.some((item) => item.id === current.value)) current.value = visible[0]?.id ?? "";
  },
  { immediate: true },
);
function showLogs(item: DesktopHostDockerContainerItem) {
  current.value = item.id;
  details.value = false;
}
</script>
<template>
  <section class="projects" :aria-label="t('Docker Compose 项目')">
    <aside>
      <div class="hd-inline">
        <h2>
          {{ t("项目") }} <span>{{ projects.length }}</span>
        </h2>
        <button
          v-if="canManage"
          class="hd-link"
          :disabled="busy"
          data-testid="docker-compose-create"
          @click="emit('create-stack')"
        >
          <Plus :size="16" />{{ t("新建项目") }}
        </button>
      </div>
      <label class="hd-search-form"
        ><Search :size="16" /><input
          v-model="search"
          type="search"
          :aria-label="t('搜索项目')"
          :placeholder="t('搜索项目')"
      /></label>
      <div class="project-list">
        <button
          v-for="stack in filtered"
          :key="stack.name"
          :aria-current="stack.name === selected?.name ? 'true' : undefined"
          :aria-description="stack.name"
          @click="projectName = stack.name"
        >
          <Layers :size="18" /><strong class="hd-truncate">{{ stack.name }}</strong
          ><span>{{ stack.runningServices }} / {{ stack.totalServices }}</span>
          <span class="hd-inline hd-muted"
            ><i class="hd-dot" :data-tone="classifyStackStatusTone(stack.status)" />{{
              formatStackStatusLabel(stack.status)
            }}</span
          >
        </button>
      </div>
      <button v-if="hasRecentJob" class="hd-link" @click="emit('open-job-drawer')">
        {{ t("部署日志流") }}
      </button>
    </aside>
    <div v-if="selected" class="project-body">
      <div class="project-heading">
        <Layers :size="22" />
        <div class="heading">
          <div class="hd-inline">
            <h2 class="hd-truncate">{{ selected.name }}</h2>
            <span class="hd-mini-tag">{{ selected.managed ? t("已纳管") : t("外部项目") }}</span>
          </div>
          <div class="hd-muted hd-truncate">
            {{ group.running }} {{ t("个运行中 ·") }} {{ group.total - group.running }}
            {{ t("个未运行") }}
            <span v-if="selected.managed"> · {{ selected.composeFile }}</span>
          </div>
        </div>
        <button
          v-if="selected.managed"
          class="button"
          :disabled="busy"
          @click="emit('edit-stack', selected)"
        >
          {{ canManage ? t("编辑编排") : t("查看编排") }}
        </button>
        <button
          v-else-if="canManage"
          class="button primary"
          :disabled="busy"
          @click="emit('import-stack', selected)"
        >
          {{ t("导入纳管") }}
        </button>
      </div>
      <div v-if="selected.managed && canManage" class="hd-tools">
        <button
          v-for="action in stackActions"
          :key="action"
          class="hd-link"
          :class="{ danger: action === 'down' }"
          :disabled="busy"
          @click="
            action === 'down' ? (pendingDown = selected) : emit('stack-action', selected, action)
          "
        >
          {{ action === "up" ? "up -d" : action }}
        </button>
      </div>
      <div class="hd-tabs">
        <button :aria-pressed="!projectLogs" @click="projectLogs = false">
          {{ t("容器") }} {{ group.total }}
        </button>
        <button :aria-pressed="projectLogs" @click="projectLogs = true">{{ t("项目日志") }}</button>
      </div>
      <ProjectLogs
        v-if="projectLogs"
        :api="api"
        :items="group.visible"
        aggregate
        @notify="(msg, kind) => emit('notify', msg, kind)"
      />
      <template v-else>
        <DockerContainersWorkspace
          :key="selected.name"
          v-model:current="current"
          project
          :items="group.visible"
          :busy="busy"
          :can-manage="canManage"
          @request-action="(row, action) => emit('request-action', row, action)"
          @open-logs="showLogs"
          @notify="(msg, kind) => emit('notify', msg, kind)"
        />
        <section v-if="member" class="inspect">
          <div class="hd-tabs">
            <h3 class="hd-truncate">{{ member.name }}</h3>
            <button :aria-pressed="!details" @click="details = false">{{ t("日志") }}</button>
            <button
              v-if="canManage"
              :disabled="busy || !isContainerRunning(member)"
              :aria-description="
                isContainerRunning(member) ? t('打开交互式容器终端') : t('容器运行中才可进入终端')
              "
              @click="emit('open-exec', member)"
            >
              {{ t("终端") }}
            </button>
            <button :aria-pressed="details" @click="details = true">{{ t("详情") }}</button>
            <div id="hd-log-actions" class="hd-spacer" />
          </div>
          <dl v-if="details" class="hd-details">
            <dt>{{ t("容器 ID") }}</dt>
            <dd class="hd-mono">{{ member.id }}</dd>
            <dt>{{ t("服务") }}</dt>
            <dd>{{ member.composeService || "—" }}</dd>
            <dt>{{ t("状态") }}</dt>
            <dd>{{ formatContainerStateLabel(member.state) }} · {{ member.status }}</dd>
            <dt>{{ t("映像") }}</dt>
            <dd>{{ member.image }}</dd>
            <dt>{{ t("端口") }}</dt>
            <dd>{{ formatPortBindings(member.ports, 20).fullText || "—" }}</dd>
            <dt>{{ t("创建时间") }}</dt>
            <dd>{{ formatDateTime(member.createdAt) }}</dd>
            <dt>{{ t("CPU / 内存") }}</dt>
            <dd>
              {{ formatCpuPercent(member.cpuPercent) }} / {{ formatBytes(member.memoryUsageBytes) }}
            </dd>
            <dt>{{ t("网络 I/O") }}</dt>
            <dd>
              ↓{{ formatBytes(member.networkRxBytes) }} ↑{{ formatBytes(member.networkTxBytes) }}
            </dd>
            <dt v-if="canManage">{{ t("操作") }}</dt>
            <dd v-if="canManage">
              <button
                class="hd-link danger"
                :disabled="busy"
                @click="emit('request-action', member, 'remove')"
              >
                {{ t("删除容器") }}
              </button>
            </dd>
          </dl>
          <ProjectLogs
            v-else
            :api="api"
            :items="logItems"
            @notify="(msg, kind) => emit('notify', msg, kind)"
          />
        </section>
      </template>
    </div>
    <div v-else class="hd-empty-state">{{ search ? t("没有匹配的项目") : t("暂无项目") }}</div>
  </section>
  <FormModal
    v-if="pendingDown && canManage"
    open
    :title="t('停止并移除项目容器')"
    :show-reset="false"
    :maximizable="false"
    initial-focus="cancel"
    :confirm-text="t('停止并移除')"
    @cancel="pendingDown = undefined"
    @confirm="confirmDown"
  >
    {{ t("将停止并移除项目") }}
    {{ pendingDown.name }} {{ t("的容器、孤立容器和项目网络。未挂载到数据卷的容器内数据会丢失。") }}
  </FormModal>
</template>
<style scoped>
.projects {
  flex: 1;
  display: flex;
  height: 100%;
  min-height: 0;
}
aside,
.project-body,
.inspect {
  display: flex;
  flex-direction: column;
  min-width: 0;
  min-height: 0;
}
aside {
  width: clamp(194px, 24vw, 306px);
  border-right: 1px solid var(--border-strong);
  padding: 14px 8px 0;
}
aside > .hd-inline {
  justify-content: space-between;
  padding: 0 6px;
}
aside h2 {
  font-size: 16px;
}
.hd-search-form {
  width: calc(100% - 12px);
  margin: 10px 6px;
}
.project-list {
  overflow: auto;
  border-top: 1px solid var(--border);
}
.project-list button {
  display: grid;
  width: 100%;
  grid-template-columns: auto minmax(0, 1fr) auto;
  align-items: center;
  gap: 4px 10px;
  text-align: left;
  padding: 8px 10px;
  background: transparent;
  color: var(--text);
  border: 0;
  border-bottom: 1px solid var(--border);
  cursor: pointer;
}
.project-list button:hover {
  background: var(--control-hover);
}
.project-list button[aria-current] {
  background: var(--hd-selected);
  box-shadow: inset 3px 0 var(--accent);
}
.project-list svg {
  grid-row: span 2;
}
.project-list .hd-muted {
  grid-column: 2/-1;
  font-size: 12px;
  line-height: 16px;
}
.project-list strong {
  font-weight: 600;
}
.project-body {
  flex: 1;
  padding: 14px 16px 0;
}
.project-heading {
  display: flex;
  align-items: flex-start;
  gap: 12px;
  margin: 0 6px 6px;
}
.heading {
  flex: 1;
  min-width: 0;
}
.heading .hd-muted {
  font-size: 12px;
  margin-top: 4px;
}
.inspect {
  flex: 1.5;
  border-top: 1px solid var(--border-strong);
}
.inspect .hd-tabs {
  padding-top: 4px;
}
h3 {
  margin: 0 12px 0 4px;
  font-size: 16px;
  font-weight: 600;
  max-width: 36%;
}
#hd-log-actions {
  display: flex;
  justify-content: flex-end;
}
@media (max-width: 1050px) {
  .project-body {
    padding: 10px 8px 0;
  }
  .project-list button {
    padding: 9px 4px;
    gap: 4px 6px;
  }
  .hd-tabs button {
    padding: 0 9px;
  }
  h3 {
    max-width: 24%;
  }
}
</style>
