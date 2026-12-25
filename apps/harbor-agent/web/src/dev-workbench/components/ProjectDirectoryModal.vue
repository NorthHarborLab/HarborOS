<script setup lang="ts">
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { useVbenVxeGrid } from "@harbor/desktop-sdk/ui/grid";
import { nextTick, onMounted, watch } from "vue";
import { projectDirectoryColumns } from "../definitions/columns";
import { formatEngineLabel, formatModeLabel } from "../definitions/constants";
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
          const all = await props.loadProjects();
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
    await gridApi.reload();
  }
}

onMounted(() => {
  if (props.open) {
    void reloadIfMounted();
  }
});

watch(
  () => props.open,
  (isOpen) => {
    if (isOpen) {
      void reloadIfMounted();
    }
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
    title="研发项目目录管理"
    :busy="busy"
    :show-reset="false"
    :confirm-text="canManageProject ? '新建项目' : '完成'"
    @cancel="emit('close')"
    @confirm="handleConfirm"
  >
    <div class="dw-directory-grid-shell">
      <ProjectGrid>
        <template #project="{ row }">
          <div class="dw-grid-project-cell">
            <div class="dw-grid-project-top">
              <strong>{{ row.name }}</strong>
              <span v-if="row.id === activeProjectId" class="dw-tag" data-tone="success">
                当前活动
              </span>
            </div>
            <span class="dw-mono dw-muted dw-truncate">
              {{ row.rootPath }}
            </span>
          </div>
        </template>

        <template #engine="{ row }">
          <span class="dw-tag" data-tone="info">{{ formatEngineLabel(row.defaultEngine) }}</span>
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
              切换
            </button>
            <button
              v-if="canManageProject"
              type="button"
              class="table-row-action"
              :disabled="busy"
              @click="emit('edit', row)"
            >
              编辑
            </button>
            <button
              v-if="canManageProject"
              type="button"
              class="table-row-action"
              data-danger="true"
              :disabled="busy"
              @click="emit('remove', row)"
            >
              删除
            </button>
          </div>
        </template>
      </ProjectGrid>
    </div>
  </FormModal>
</template>
