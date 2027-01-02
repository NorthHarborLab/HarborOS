<script setup lang="ts">
import { activeFilterItems, useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import EnumTag from "@mistyberry/desktop-sdk/ui/EnumTag.vue";
import { Filter, RefreshCw, ShieldCheck, X } from "lucide-vue-next";
import type { DesktopAuditKind, DesktopAuditRecord } from "@mistyberry/desktop-sdk";
import type { useToastFeedback } from "@mistyberry/desktop-sdk/ui/useToastFeedback";
import { computed, nextTick, onMounted, ref, toRef, watch } from "vue";
import AuditDetail from "./AuditDetail.vue";
import AuditExportDialog from "./AuditExportDialog.vue";
import AuditFilterDialog from "./AuditFilterDialog.vue";
import { auditColumns, exportColumns } from "../definitions/columns";
import { categoryLabels, outcomeLabels, PAGE_SIZE } from "../definitions/constants";
import { actorText, dateTime, operationText, targetText } from "../definitions/presentation";
import { auditKindResource, auditKindTitle } from "../definitions/tabs";
import type { AuditExportRow, AuditFilterDraft, AuditRow } from "../definitions/types";
import { useAuditManagement, type AuditDesktopClient } from "../useAuditManagement";

const props = defineProps<{
  client: AuditDesktopClient;
  kind: DesktopAuditKind;
  initialFilters?: AuditFilterDraft;
  ready: boolean;
  canRead: boolean;
  canExport: boolean;
  toast: ReturnType<typeof useToastFeedback>;
}>();

const emit = defineEmits<{
  revokeRead: [kind: DesktopAuditKind];
  revokeExport: [kind: DesktopAuditKind];
}>();

const resource = auditKindResource(props.kind);
const title = auditKindTitle(props.kind);
const activeTable = ref<"exports" | "records">("records");

const manager = useAuditManagement({
  client: props.client,
  kind: props.kind,
  ready: toRef(props, "ready"),
  canRead: toRef(props, "canRead"),
  canExport: toRef(props, "canExport"),
  toast: props.toast,
  onRevokeRead: () => emit("revokeRead", props.kind),
  onRevokeExport: () => emit("revokeExport", props.kind),
});

// 表格挂载后会异步恢复已保存的视图, 用户操作前优先保留图表筛选。
let preserveDrillDown = !!props.initialFilters;
if (props.initialFilters) manager.applyFilters(props.initialFilters);

function allowViewChange() {
  preserveDrillDown = false;
}

const filterOpen = ref(false);
const exportOpen = ref(false);
const taskProgress = computed(() =>
  manager.exports.value.filter((item) => ["queued", "retrying", "running"].includes(item.status)),
);

const [AuditGrid, auditGridApi] = useVbenVxeGrid<AuditRow>({
  permissionResource: resource,
  dataRefreshBlocked: () => manager.exporting.value || exportOpen.value || filterOpen.value,
  tableFeatures: { export: false },
  viewAdapter: {
    capture: () => ({ ...manager.filters.value }),
    apply: (value: unknown) => {
      if (preserveDrillDown) return;
      const source = value && typeof value === "object" ? (value as Record<string, unknown>) : {};
      const target = manager.filters.value as unknown as Record<string, string>;
      for (const key of Object.keys(target))
        target[key] = typeof source[key] === "string" ? source[key].slice(0, 2_000) : "";
    },
  },
  activeFilters: () =>
    activeFilterItems([
      {
        key: "from",
        label: "开始时间（北京时间）",
        value: manager.filters.value.from,
        clear: () => {
          manager.filters.value.from = "";
        },
      },
      {
        key: "to",
        label: "结束时间（北京时间）",
        value: manager.filters.value.to,
        clear: () => {
          manager.filters.value.to = "";
        },
      },
      {
        key: "actorId",
        label: "操作人 ID",
        value: manager.filters.value.actorId,
        clear: () => {
          manager.filters.value.actorId = "";
        },
      },
      {
        key: "category",
        label: "类别",
        value: manager.filters.value.category,
        clear: () => {
          manager.filters.value.category = "";
        },
        displayValue: manager.filters.value.category
          ? categoryLabels[manager.filters.value.category]
          : undefined,
      },
      {
        key: "operation",
        label: "操作",
        value: manager.filters.value.operation,
        clear: () => {
          manager.filters.value.operation = "";
        },
      },
      {
        key: "outcome",
        label: "结果",
        value: manager.filters.value.outcome,
        clear: () => {
          manager.filters.value.outcome = "";
        },
        displayValue: manager.filters.value.outcome
          ? outcomeLabels[manager.filters.value.outcome]
          : undefined,
      },
      {
        key: "sourceService",
        label: "来源服务",
        value: manager.filters.value.sourceService,
        clear: () => {
          manager.filters.value.sourceService = "";
        },
      },
      {
        key: "targetId",
        label: "目标 ID",
        value: manager.filters.value.targetId,
        clear: () => {
          manager.filters.value.targetId = "";
        },
      },
      {
        key: "targetResource",
        label: "目标资源",
        value: manager.filters.value.targetResource,
        clear: () => {
          manager.filters.value.targetResource = "";
        },
      },
    ]),
  gridOptions: {
    columns: auditColumns(new Set()),
    height: "100%",
    pagerConfig: { enabled: true, pageSize: PAGE_SIZE },
    proxyConfig: {
      ajax: {
        query: async (input) => {
          const result = await manager.queryRecords(input);
          const fields = new Set<keyof DesktopAuditRecord>(
            result.result.flatMap(
              (row) =>
                Object.keys(row).filter((field) => field !== "__rowKey") as Array<
                  keyof DesktopAuditRecord
                >,
            ),
          );
          auditGridApi.setGridOptions({ columns: auditColumns(fields) });
          return result;
        },
      },
    },
    rowConfig: { isHover: true, keyField: "__rowKey" },
    showHeaderOverflow: "ellipsis",
    showOverflow: "ellipsis",
    toolbarConfig: { custom: true },
  },
});

const [ExportGrid, exportGridApi] = useVbenVxeGrid<AuditExportRow>({
  dataResources: ["audit.export"],
  tableTitle: `${title}导出任务`,
  dataRefreshBlocked: () => manager.exporting.value || exportOpen.value,
  tableFeatures: { export: false },
  gridOptions: {
    columns: exportColumns,
    proxyConfig: { response: { list: "result" }, ajax: { query: () => manager.queryExports() } },
    height: "100%",
    pagerConfig: { enabled: false },
    rowConfig: { isHover: true, keyField: "id" },
    showHeaderOverflow: "ellipsis",
    showOverflow: "ellipsis",
    toolbarConfig: { custom: true },
  },
});

let exportsLoaded = false;

onMounted(() => void loadWhenReady());
watch(
  () => props.ready,
  () => void loadWhenReady(),
  { flush: "post" },
);
watch(
  manager.exportRevision,
  () => {
    if (exportsLoaded && exportGridApi.isMounted) exportGridApi.invalidate();
  },
  { flush: "post" },
);
watch(
  activeTable,
  async (value) => {
    if (value !== "exports" || !manager.actions.export) return;
    await nextTick();
    if (exportGridApi.isMounted && !exportsLoaded) {
      exportsLoaded = true;
      try {
        await exportGridApi.query();
      } catch {
        exportsLoaded = false;
      }
    }
  },
  { flush: "post" },
);
watch(
  () => manager.actions.export,
  (allowed) => {
    if (allowed) return;
    exportsLoaded = false;
    exportGridApi.clearProtected();
    exportOpen.value = false;
    if (activeTable.value === "exports") activeTable.value = "records";
  },
);

async function loadWhenReady(): Promise<void> {
  if (!props.ready || !manager.actions.read) return;
  await nextTick();
  if (auditGridApi.isMounted) await auditGridApi.reload();
}

async function refresh(): Promise<void> {
  manager.toast.dismiss();
  if (activeTable.value === "records" && auditGridApi.isMounted) await auditGridApi.query();
  else if (activeTable.value === "exports" && exportGridApi.isMounted) await exportGridApi.query();
}

async function applyFilters(filters: AuditFilterDraft): Promise<void> {
  if (!manager.applyFilters(filters)) return;
  filterOpen.value = false;
  activeTable.value = "records";
  await nextTick();
  if (auditGridApi.isMounted) await auditGridApi.reload();
}

async function openExport(): Promise<void> {
  manager.toast.dismiss();
  if (await manager.refreshExportOptions()) exportOpen.value = true;
}

async function generateExport(fields: Parameters<typeof manager.createExport>[0]): Promise<void> {
  if (!manager.actions.export) return;
  if (await manager.createExport(fields)) {
    exportOpen.value = false;
    exportsLoaded = true;
    activeTable.value = "exports";
    await nextTick();
    if (exportGridApi.isMounted) {
      try {
        await exportGridApi.query();
      } catch {
        exportsLoaded = false;
      }
    }
  }
}

function clearFilters(): void {
  const empty: AuditFilterDraft = {
    actorId: "",
    category: "",
    from: "",
    operation: "",
    outcome: "",
    sourceService: "",
    targetId: "",
    targetResource: "",
    to: "",
  };
  void applyFilters(empty);
}

function hasFilters(): boolean {
  return Object.values(manager.filters.value).some(Boolean);
}

function expired(item: AuditExportRow): boolean {
  return new Date(item.expiresAt).getTime() <= Date.now();
}

function setActiveTable(value: "exports" | "records"): void {
  activeTable.value = value;
}

defineExpose({
  activeTable,
  canRead: computed(() => manager.actions.read),
  canExport: computed(() => manager.actions.export),
  exportsCount: computed(() => manager.exports.value.length),
  setActiveTable,
});
</script>

<template>
  <section
    v-if="manager.actions.read"
    class="audit-workspace"
    @pointerdown.capture.once="allowViewChange"
    @keydown.capture.once="allowViewChange"
  >
    <div v-if="taskProgress.length" class="audit-task-progress" role="status">
      <span v-for="task in taskProgress" :key="task.id">
        导出进度：{{ task.progress }}%（任务 {{ task.id }}）
      </span>
    </div>
    <section v-show="activeTable === 'records'" class="audit-grid-shell" :aria-label="title">
      <AuditGrid>
        <template #toolbar-actions>
          <button
            data-grid-action="filter"
            class="button"
            :class="{ active: hasFilters() }"
            type="button"
            data-testid="open-audit-filter"
            @click="
              manager.toast.dismiss();
              filterOpen = true;
            "
          >
            <Filter :size="14" />筛选
          </button>
          <button
            v-if="hasFilters()"
            class="icon-button"
            type="button"
            aria-label="清空筛选"
            @click="clearFilters"
          >
            <X :size="14" />
          </button>
        </template>
        <template #toolbar-tools>
          <button
            data-grid-action="refresh"
            class="button"
            type="button"
            data-testid="refresh-audit"
            @click="refresh"
          >
            <RefreshCw :size="14" />刷新
          </button>
          <button
            v-if="manager.actions.export"
            data-grid-action="export"
            class="button primary"
            type="button"
            data-testid="open-audit-export"
            :disabled="manager.exporting.value"
            @click="openExport"
          >
            <ShieldCheck :size="14" />选择字段并导出
          </button>
        </template>
        <template #occurredAtUtc="{ row }">{{ dateTime(row.occurredAtUtc) }}</template>
        <template #eventId="{ row }"
          ><span class="mono-cell">{{ row.eventId }}</span></template
        >
        <template #actor="{ row }">{{ actorText(row) }}</template>
        <template #operation="{ row }">{{ operationText(row) }}</template>
        <template #target="{ row }">{{ targetText(row) }}</template>
        <template #outcome="{ row }">
          <EnumTag
            :dictionaries="manager.client.enumDictionaries"
            dictionary="enum.audit-outcome"
            :value="row.outcome"
          />
        </template>
        <template #actions="{ row }">
          <div v-if="row.eventId" role="group" aria-label="行操作" class="table-row-actions">
            <button
              type="button"
              class="table-row-action"
              :data-testid="`audit-detail-${row.eventId}`"
              :disabled="manager.detailLoading.value"
              @click="manager.showDetail(row.eventId)"
            >
              查看详情
            </button>
          </div>
        </template>
      </AuditGrid>
    </section>
    <section v-show="activeTable === 'exports'" class="audit-grid-shell" aria-label="本次导出">
      <ExportGrid>
        <template #toolbar-tools>
          <button
            data-grid-action="export"
            class="button primary"
            type="button"
            data-testid="create-audit-export"
            @click="openExport"
          >
            <ShieldCheck :size="14" />新建导出
          </button>
        </template>
        <template #status="{ row }">
          <EnumTag
            :dictionaries="manager.client.enumDictionaries"
            dictionary="enum.audit-export-status"
            :value="row.status"
          />
          <span v-if="['queued', 'retrying', 'running'].includes(row.status)"
            >{{ row.progress }}%</span
          >
        </template>
        <template #expiresAt="{ row }">{{ dateTime(row.expiresAt) }}</template>
        <template #actions="{ row }">
          <div role="group" aria-label="行操作" class="table-row-actions">
            <button
              v-if="row.status === 'succeeded'"
              type="button"
              class="table-row-action"
              :data-testid="`audit-publish-${row.id}`"
              :disabled="manager.exporting.value"
              @click="manager.publishExport(row)"
            >
              发布
            </button>
            <button
              v-else
              type="button"
              class="table-row-action"
              :data-testid="`audit-download-${row.id}`"
              :disabled="manager.exporting.value || expired(row)"
              @click="manager.downloadExport(row)"
            >
              下载
            </button>
          </div>
        </template>
      </ExportGrid>
    </section>

    <AuditFilterDialog
      :open="filterOpen"
      :value="manager.filters.value"
      @cancel="filterOpen = false"
      @apply="applyFilters"
    />
    <AuditExportDialog
      :open="exportOpen"
      :busy="manager.exporting.value"
      :fields="manager.exportFields.value"
      :selected="manager.selectedFields.value"
      @cancel="exportOpen = false"
      @generate="generateExport"
    />
    <AuditDetail
      :open="Boolean(manager.detail.value) || manager.detailLoading.value"
      :loading="manager.detailLoading.value"
      :row="manager.detail.value"
      @close="manager.detail.value = undefined"
    />
  </section>
  <section v-else class="empty-state">
    {{ ready ? `没有${title}查看权限` : "正在连接桌面…" }}
  </section>
</template>
