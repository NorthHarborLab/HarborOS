<script setup lang="ts">
import type {
  DesktopLocalTrashItem,
  DesktopLocalTrashPolicy,
  DesktopStorageAdmin,
} from "@mistyberry/desktop-sdk";
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { File, Folder, RefreshCw, Undo2 } from "lucide-vue-next";
import { computed, nextTick, ref, shallowRef, watch } from "vue";
import { errorMessage } from "./format";

const props = defineProps<{
  open: boolean;
  api: DesktopStorageAdmin;
  canRestore: boolean;
  canPurge: boolean;
  revision: number;
  policyRevision?: number;
}>();
type Action = "还原" | "永久删除" | "清空回收站";
type Selection = { ids: string[] } | { snapshot: string };
const emit = defineEmits<{ close: []; submitted: [id: string, count: number, action: Action] }>();
const submitting = ref(false);
const message = ref("");
const selected = ref<string[]>([]);
const snapshot = ref<string>();
const pending = shallowRef<{ action: Action; selection: Selection; count: number }>();
const total = ref(0);
const policy = ref<DesktopLocalTrashPolicy>();
const policySummary = computed(() => {
  if (!policy.value) return "正在读取自动清理策略…";
  if (!policy.value.enabled) return `自动清理已暂停（默认保留 ${policy.value.retentionDays} 天）。`;
  const next = policy.value.nextRunAt
    ? formatDesktopDateTime(policy.value.nextRunAt, { includeZoneLabel: false })
    : "待调度";
  return `保留 ${policy.value.retentionDays} 天，下次清理：${next}。`;
});
async function loadPolicy() {
  try {
    policy.value = await props.api.localTrashPolicy();
  } catch {
    policy.value = undefined;
  }
}
const [TrashGrid, grid] = useVbenVxeGrid<DesktopLocalTrashItem>({
  persistenceKey: "local-files-trash",
  tableFeatures: { export: false, filter: false, refresh: false, settings: false, views: false },
  gridEvents: { checkboxChange: syncSelection, checkboxAll: syncSelection },
  gridOptions: {
    checkboxConfig: {
      reserve: true,
      highlight: true,
      checkMethod: () => (props.canRestore || props.canPurge) && !submitting.value,
    },
    height: 350,
    rowConfig: { keyField: "id", isHover: true },
    showOverflow: "ellipsis",
    toolbarConfig: { enabled: false },
    pagerConfig: { enabled: true, pageSize: 20, pageSizes: [20, 50, 100], currentPage: 1 },
    proxyConfig: {
      ajax: {
        query: async ({ page }) => {
          pending.value = undefined;
          snapshot.value = undefined;
          try {
            const result = await props.api.localTrashList(
              page?.currentPage ?? 1,
              Math.min(100, page?.pageSize ?? 20),
            );
            snapshot.value = result.snapshot;
            total.value = result.total;
            return { result: result.items, page: { total: result.total } };
          } catch (error) {
            total.value = 0;
            message.value = errorMessage(error, "读取回收站失败");
            return { result: [], page: { total: 0 } };
          }
        },
      },
    },
    columns: [
      { type: "checkbox", width: 40 },
      { field: "originalPath", title: "原位置", minWidth: 180, slots: { default: "path" } },
      { field: "deletedAt", title: "移入时间", width: 162, slots: { default: "deleted" } },
      { field: "id", title: "操作", width: 88, fixed: "right", slots: { default: "actions" } },
    ],
  },
});
watch(
  () => props.open,
  async (open) => {
    message.value = "";
    pending.value = undefined;
    selected.value = [];
    snapshot.value = undefined;
    total.value = 0;
    if (open) {
      await nextTick();
      void loadPolicy();
      await grid.reload();
    }
  },
);
watch(
  () => props.revision,
  () => {
    if (props.open) void refresh();
  },
);
watch(
  () => props.policyRevision,
  () => {
    if (props.open) void loadPolicy();
  },
);
function syncSelection() {
  if (!grid.grid) return;
  pending.value = undefined;
  selected.value = [
    ...new Set(
      [...grid.grid.getCheckboxReserveRecords(), ...grid.grid.getCheckboxRecords()].map(
        (row) => row.id,
      ),
    ),
  ];
}
async function refresh() {
  if (!grid.grid) return;
  message.value = "";
  selected.value = [];
  pending.value = undefined;
  await grid.grid.clearCheckboxReserve();
  await grid.grid.clearCheckboxRow();
  await grid.refreshPending();
}
function confirmAll(action: "清空回收站" | "还原") {
  if (!snapshot.value || !total.value) return;
  pending.value = { action, selection: { snapshot: snapshot.value }, count: total.value };
}
function confirmSelected() {
  pending.value = {
    action: "永久删除",
    selection: { ids: [...selected.value] },
    count: selected.value.length,
  };
}
async function submit(action: Action, selection: Selection) {
  if (submitting.value || !(action === "还原" ? props.canRestore : props.canPurge)) return;
  submitting.value = true;
  message.value = "";
  try {
    const payload =
      "ids" in selection ? { ids: [...selection.ids] } : { snapshot: selection.snapshot };
    const job =
      action === "还原"
        ? await props.api.localStartRestore(payload)
        : await props.api.localStartPurge(payload);
    emit("submitted", job.id, job.total, action);
  } catch (error) {
    message.value = errorMessage(error, "提交" + action + "任务失败");
  } finally {
    submitting.value = false;
    pending.value = undefined;
  }
}
</script>
<template>
  <FormModal
    :open="open"
    title="回收站"
    :show-reset="false"
    :busy="submitting"
    confirm-text="关闭"
    @confirm="emit('close')"
    @cancel="emit('close')"
  >
    <div class="lf-form-stack">
      <span>{{ policySummary }} 还原不会覆盖同名项目。还原和勾选删除每批最多 5,000 项。</span>
      <div class="lf-inline-row lf-trash-actions">
        <template v-if="pending">
          <span v-if="pending.action === '还原'">还原全部 {{ pending.count }} 项到原位置？</span>
          <span v-else role="alert"
            >{{ pending.action === "清空回收站" ? "清空回收站，永久删除全部" : "永久删除选中的" }}
            {{ pending.count }} 项？删除后无法还原。</span
          >
          <button type="button" class="lf-btn" :disabled="submitting" @click="pending = undefined">
            取消
          </button>
          <button
            type="button"
            class="lf-btn"
            :class="pending.action === '还原' ? 'primary' : 'danger'"
            :disabled="submitting"
            @click="submit(pending.action, pending.selection)"
          >
            {{
              pending.action === "还原"
                ? "确认全部还原"
                : pending.action === "永久删除"
                  ? "确认永久删除"
                  : "确认清空"
            }}
          </button>
        </template>
        <template v-else>
          <button
            type="button"
            class="lf-btn primary"
            :disabled="!canRestore || submitting || !selected.length || selected.length > 5000"
            @click="submit('还原', { ids: selected })"
          >
            <Undo2 :size="14" />还原选中（{{ selected.length }}）
          </button>
          <button
            type="button"
            class="lf-btn"
            :disabled="!canRestore || submitting || !snapshot || total > 5000"
            @click="confirmAll('还原')"
          >
            还原全部（{{ total }}）
          </button>
          <button
            type="button"
            class="lf-btn danger"
            :disabled="
              !canPurge || submitting || !selected.length || selected.length > 5000 || !snapshot
            "
            @click="confirmSelected"
          >
            永久删除选中（{{ selected.length }}）
          </button>
          <button
            type="button"
            class="lf-btn danger"
            :disabled="!canPurge || submitting || !snapshot"
            @click="confirmAll('清空回收站')"
          >
            清空回收站（{{ total }}）
          </button>
          <button
            type="button"
            class="lf-btn"
            aria-label="刷新回收站"
            :disabled="submitting"
            @click="refresh"
          >
            <RefreshCw :size="14" />
          </button>
        </template>
      </div>
      <div v-if="message" role="status">{{ message }}</div>
      <TrashGrid v-if="open">
        <template #path="{ row }"
          ><Folder v-if="row.isDirectory" :size="14" /><File v-else :size="14" />
          {{ row.originalPath }}</template
        >
        <template #deleted="{ row }">{{
          formatDesktopDateTime(row.deletedAt, { includeZoneLabel: false })
        }}</template>
        <template #actions="{ row }">
          <div class="table-row-actions">
            <button
              type="button"
              class="table-row-action"
              :disabled="!canRestore || submitting"
              :aria-description="canRestore ? '还原到原位置' : '还原需要新建权限'"
              @click="submit('还原', { ids: [row.id] })"
            >
              还原
            </button>
          </div>
        </template>
      </TrashGrid>
    </div>
  </FormModal>
</template>
