<script setup lang="ts">
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { useVbenVxeGrid } from "@harbor/desktop-sdk/ui/grid";
import { nextTick, watch, ref, shallowRef } from "vue";
import { Pin, PinOff } from "lucide-vue-next";
import { pinProject } from "../../agentBackendClient";
import { agentFeedback } from "../agentFeedback";
import { tAgent } from "../agentLocale";
import { projectDirectoryColumns } from "../definitions/columns";
import { apiMode, routeName } from "../helpers/engineRoutes";
import { formatModeLabel } from "../definitions/constants";
import type { DesktopDevProject } from "../definitions/types";

const props = defineProps<{
  open: boolean;
  busy: boolean;
  activeProjectId: string | null;
  canManageProject: boolean;
  loadProjects: () => Promise<DesktopDevProject[]>;
}>();

const emit = defineEmits<{
  close: [];
  create: [];
  select: [project: DesktopDevProject];
  edit: [project: DesktopDevProject];
  remove: [project: DesktopDevProject];
}>();

const changing = ref(false);
function pinned(row: DesktopDevProject) {
  return "pinned" in row && row.pinned === true;
}
function counts(row: DesktopDevProject) {
  const total =
    "sessionCount" in row && typeof row.sessionCount === "number" ? row.sessionCount : 0;
  const active = "activeCount" in row && typeof row.activeCount === "number" ? row.activeCount : 0;
  return tAgent(`${total} 个会话 · ${active} 个进行中`, `${total} sessions · ${active} active`);
}
async function togglePin(row: DesktopDevProject) {
  if (changing.value || !props.canManageProject) return;
  changing.value = true;
  try {
    await pinProject(row.id, row.version, !pinned(row));
    await reloadIfMounted();
  } catch (error) {
    void agentFeedback.notifyError(error, tAgent("更新置顶状态失败", "Failed to update pin"));
  } finally {
    changing.value = false;
  }
}
const keyword = ref("");
const projects = shallowRef<DesktopDevProject[]>();
const projectRoute = (row: DesktopDevProject) =>
  row.defaultEngine === "custom" ? apiMode(row) : row.defaultEngine;
const engine = ref("");
watch([keyword, engine], () => {
  if (gridApi.isMounted) void gridApi.reload();
});

const [ProjectGrid, gridApi] = useVbenVxeGrid<DesktopDevProject>({
  persistenceKey: "dev-workbench-projects-grid",
  tableFeatures: {
    export: false,
    filter: false,
    refresh: false,
    settings: false,
    views: false,
  },
  gridOptions: {
    columns: projectDirectoryColumns(),
    height: "100%",
    rowConfig: { keyField: "id", isHover: true },
    showOverflow: "ellipsis",
    showHeaderOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: true, pageSize: 20 },
    proxyConfig: {
      ajax: {
        query: async ({ page }) => {
          projects.value ??= await props.loadProjects();
          const filter = keyword.value.toLowerCase().trim();
          const all = projects.value.filter(
            (row) =>
              (!engine.value || engine.value === projectRoute(row)) &&
              [row.name, row.rootPath, row.defaultModel].some((value) =>
                value?.toLowerCase().includes(filter),
              ),
          );
          const currentPage = page?.currentPage ?? 1;
          const pageSize = page?.pageSize ?? 20;
          const start = (currentPage - 1) * pageSize;
          return {
            result: all.slice(start, start + pageSize),
            page: { total: all.length },
          };
        },
      },
    },
  },
});

async function reloadIfMounted(): Promise<void> {
  await nextTick();
  if (props.open && gridApi.isMounted) {
    projects.value = undefined;
    await gridApi.reload();
  }
}

watch(
  () => props.open,
  (open) => {
    if (!open) projects.value = undefined;
    else if (gridApi.isMounted) void reloadIfMounted();
  },
  { flush: "post" },
);

defineExpose({
  reload: reloadIfMounted,
});

function handleConfirm(): void {
  if (props.canManageProject) {
    emit("create");
  } else {
    emit("close");
  }
}
</script>

<template>
  <FormModal
    class="dw-directory-modal"
    :open="open"
    :title="tAgent('项目目录', 'Projects')"
    :busy="busy"
    :show-reset="false"
    :confirm-text="canManageProject ? tAgent('新建项目', 'New project') : tAgent('完成', 'Done')"
    @cancel="emit('close')"
    @confirm="handleConfirm"
  >
    <div class="project-search">
      <input
        v-model="keyword"
        class="dw-input"
        type="search"
        :aria-label="tAgent('搜索项目', 'Search projects')"
        :placeholder="tAgent('搜索名称、路径或模型', 'Search names, paths or models')"
      />
      <select v-model="engine" :aria-label="tAgent('按引擎筛选', 'Filter by engine')">
        <option value="">{{ tAgent("全部引擎", "All engines") }}</option>
        <option
          v-for="key in ['codex', 'agy', 'assistant', 'direct'] as const"
          :key="key"
          :value="key"
        >
          {{ routeName(key) }}
        </option>
      </select>
      <button type="button" class="button" :disabled="busy" @click="reloadIfMounted">
        {{ tAgent("刷新", "Refresh") }}
      </button>
    </div>
    <div class="dw-directory-grid-shell">
      <ProjectGrid @vue:mounted="reloadIfMounted">
        <template #project="{ row }">
          <div class="dw-grid-project-cell">
            <div class="dw-grid-project-top">
              <button
                v-if="canManageProject"
                type="button"
                class="table-row-action"
                :aria-pressed="pinned(row)"
                :disabled="changing || busy"
                :aria-label="
                  pinned(row) ? tAgent('取消置顶', 'Unpin') : tAgent('置顶项目', 'Pin project')
                "
                @click.stop="togglePin(row)"
              >
                <component :is="pinned(row) ? PinOff : Pin" :size="14" />
              </button>
              <strong>{{ row.name }}</strong>
              <small class="dw-muted">{{ counts(row) }}</small>
              <span v-if="row.id === activeProjectId" class="dw-tag" data-tone="success">
                {{ tAgent("当前活动", "Current") }}
              </span>
            </div>
            <span class="dw-mono dw-muted dw-truncate">
              {{ row.rootPath }}
            </span>
          </div>
        </template>

        <template #engine="{ row }">
          <span class="dw-tag" data-tone="info">{{ routeName(projectRoute(row)) }}</span>
        </template>

        <template #strategy="{ row }">
          <span class="dw-muted">
            {{ formatModeLabel(row.defaultMode) }} · {{ row.defaultEffort }}
          </span>
        </template>

        <template #workspaces="{ row }">
          <span class="dw-num dw-mono">{{ row.workspacesCount ?? 1 }}</span>
        </template>

        <template #actions="{ row }">
          <div class="table-row-actions">
            <button
              type="button"
              class="table-row-action"
              :disabled="busy || row.id === activeProjectId"
              @click="emit('select', row)"
            >
              {{ tAgent("切换", "Switch") }}
            </button>
            <button
              v-if="canManageProject"
              type="button"
              class="table-row-action"
              :disabled="busy"
              @click="emit('edit', row)"
            >
              {{ tAgent("编辑", "Edit") }}
            </button>
            <button
              v-if="canManageProject"
              type="button"
              class="table-row-action"
              data-danger="true"
              :disabled="busy"
              @click="emit('remove', row)"
            >
              {{ tAgent("删除", "Remove") }}
            </button>
          </div>
        </template>
      </ProjectGrid>
    </div>
  </FormModal>
</template>
<style scoped>
.project-search {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 12px;
}
.project-search input {
  flex: 1;
  min-width: 0;
}
</style>
