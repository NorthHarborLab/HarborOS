<script setup lang="ts">
import {
  EmptyState,
  EnumTag,
  type AppFeedbackController,
  type DesktopAuditKind,
  type DesktopAuditRecord,
} from "@mistyberry/desktop-sdk";
import { activeFilterItems, useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { Filter, RefreshCw, ShieldCheck, X } from "lucide-vue-next";
import { computed, nextTick, onMounted, ref, toRef, watch } from "vue";
import { auditColumns, getExportColumns } from "../definitions/columns";
import {
  auditFieldLabels,
  categoryLabels,
  outcomeLabels,
  PAGE_SIZE,
} from "../definitions/constants";
import { actorText, dateTime, operationText, targetText } from "../definitions/presentation";
import { auditKindResource, auditKindTitle } from "../definitions/tabs";
import type { AuditExportRow, AuditFilterDraft, AuditRow } from "../definitions/types";
import { desktopLocale, t } from "../i18n";
import { useAuditManagement, type AuditDesktopClient } from "../useAuditManagement";
import AuditDetail from "./AuditDetail.vue";
import AuditExportDialog from "./AuditExportDialog.vue";
import AuditFilterDialog from "./AuditFilterDialog.vue";

const props = withDefaults(
  defineProps<{
    client: AuditDesktopClient;
    kind: DesktopAuditKind;
    initialFilters?: AuditFilterDraft;
    ready: boolean;
    canRead: boolean;
    canExport: boolean;
    activeTable?: "exports" | "records";
    feedback?: AppFeedbackController;
  }>(),
  {
    initialFilters: undefined,
    activeTable: "records",
    feedback: undefined,
  },
);

const emit = defineEmits<{
  revokeRead: [kind: DesktopAuditKind];
  revokeExport: [kind: DesktopAuditKind];
  "update:activeTable": [value: "exports" | "records"];
  "update:exportsCount": [count: number];
}>();

const resource = auditKindResource(props.kind);
const title = computed(() => auditKindTitle(props.kind));
const internalTable = ref<"exports" | "records">(props.activeTable);
let lastVisibleFields = new Set<keyof DesktopAuditRecord>();

watch(
  () => props.activeTable,
  (val) => {
    internalTable.value = val;
  },
);

function setActiveTable(value: "exports" | "records"): void {
  internalTable.value = value;
  emit("update:activeTable", value);
}

const manager = useAuditManagement({
  client: props.client,
  kind: props.kind,
  ready: toRef(props, "ready"),
  canRead: toRef(props, "canRead"),
  canExport: toRef(props, "canExport"),
  feedback: props.feedback,
  onRevokeRead: () => emit("revokeRead", props.kind),
  onRevokeExport: () => emit("revokeExport", props.kind),
});

watch(
  () => manager.exports.value.length,
  (count) => {
    emit("update:exportsCount", count);
  },
  { immediate: true },
);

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
        label: t("events.fromLabel"),
        value: manager.filters.value.from,
        clear: () => {
          manager.filters.value.from = "";
        },
      },
      {
        key: "to",
        label: t("events.toLabel"),
        value: manager.filters.value.to,
        clear: () => {
          manager.filters.value.to = "";
        },
      },
      {
        key: "actorId",
        label: auditFieldLabels.actorId,
        value: manager.filters.value.actorId,
        clear: () => {
          manager.filters.value.actorId = "";
        },
      },
      {
        key: "category",
        label: auditFieldLabels.category,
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
        label: auditFieldLabels.operation,
        value: manager.filters.value.operation,
        clear: () => {
          manager.filters.value.operation = "";
        },
      },
      {
        key: "outcome",
        label: auditFieldLabels.outcome,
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
        label: auditFieldLabels.sourceService,
        value: manager.filters.value.sourceService,
        clear: () => {
          manager.filters.value.sourceService = "";
        },
      },
      {
        key: "targetId",
        label: auditFieldLabels.targetId,
        value: manager.filters.value.targetId,
        clear: () => {
          manager.filters.value.targetId = "";
        },
      },
      {
        key: "targetResource",
        label: auditFieldLabels.targetResource,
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
          lastVisibleFields = new Set<keyof DesktopAuditRecord>(
            result.result.flatMap(
              (row) =>
                Object.keys(row).filter((field) => field !== "__rowKey") as Array<
                  keyof DesktopAuditRecord
                >,
            ),
          );
          auditGridApi.setGridOptions({ columns: auditColumns(lastVisibleFields) });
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
  tableTitle: t("events.exportTableTitle", { title: title.value }),
  dataRefreshBlocked: () => manager.exporting.value || exportOpen.value,
  tableFeatures: { export: false },
  gridOptions: {
    columns: getExportColumns(),
    proxyConfig: { response: { list: "result" }, ajax: { query: () => manager.queryExports() } },
    height: "100%",
    pagerConfig: { enabled: false },
    rowConfig: { isHover: true, keyField: "id" },
    showHeaderOverflow: "ellipsis",
    showOverflow: "ellipsis",
    toolbarConfig: { custom: true },
  },
});

watch(desktopLocale, () => {
  auditGridApi.setGridOptions({ columns: auditColumns(lastVisibleFields) });
  exportGridApi.setGridOptions({ columns: getExportColumns() });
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
  internalTable,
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
    if (internalTable.value === "exports") setActiveTable("records");
  },
);

async function loadWhenReady(): Promise<void> {
  if (!props.ready || !manager.actions.read) return;
  await nextTick();
  if (auditGridApi.isMounted) await auditGridApi.reload();
}

async function refresh(): Promise<void> {
  if (internalTable.value === "records" && auditGridApi.isMounted) await auditGridApi.query();
  else if (internalTable.value === "exports" && exportGridApi.isMounted)
    await exportGridApi.query();
}

async function applyFilters(filters: AuditFilterDraft): Promise<void> {
  if (!manager.applyFilters(filters)) return;
  filterOpen.value = false;
  setActiveTable("records");
  await nextTick();
  if (auditGridApi.isMounted) await auditGridApi.reload();
}

async function openExport(): Promise<void> {
  if (await manager.refreshExportOptions()) exportOpen.value = true;
}

async function generateExport(fields: Parameters<typeof manager.createExport>[0]): Promise<void> {
  if (!manager.actions.export) return;
  if (await manager.createExport(fields)) {
    exportOpen.value = false;
    exportsLoaded = true;
    setActiveTable("exports");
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

defineExpose({
  activeTable: internalTable,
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
        {{ t("events.taskProgress", { progress: task.progress, id: task.id }) }}
      </span>
    </div>
    <section v-show="internalTable === 'records'" class="audit-grid-shell" :aria-label="title">
      <AuditGrid>
        <template #toolbar-actions>
          <button
            data-grid-action="filter"
            class="button"
            :class="{ active: hasFilters() }"
            type="button"
            data-testid="open-audit-filter"
            @click="filterOpen = true"
          >
            <Filter :size="14" />{{ t("common.filter") }}
          </button>
          <button
            v-if="hasFilters()"
            class="icon-button"
            type="button"
            :aria-label="t('common.clearFilter')"
            :title="t('common.clearFilter')"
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
            <RefreshCw :size="14" />{{ t("common.refresh") }}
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
            <ShieldCheck :size="14" />{{ t("events.selectAndExport") }}
          </button>
        </template>
        <template #occurredAtUtc="{ row }">{{ dateTime(row.occurredAtUtc) }}</template>
        <template #eventId="{ row }">
          <span class="mono-cell">{{ row.eventId }}</span>
        </template>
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
          <div
            v-if="row.eventId"
            role="group"
            :aria-label="t('common.rowActions')"
            class="table-row-actions"
          >
            <button
              type="button"
              class="table-row-action"
              :data-testid="`audit-detail-${row.eventId}`"
              :disabled="manager.detailLoading.value"
              @click="manager.showDetail(row.eventId)"
            >
              {{ t("events.viewDetail") }}
            </button>
          </div>
        </template>
      </AuditGrid>
    </section>
    <section
      v-show="internalTable === 'exports'"
      class="audit-grid-shell"
      :aria-label="t('toolbar.exportsAria')"
    >
      <ExportGrid>
        <template #toolbar-tools>
          <button
            data-grid-action="export"
            class="button primary"
            type="button"
            data-testid="create-audit-export"
            @click="openExport"
          >
            <ShieldCheck :size="14" />{{ t("events.newExport") }}
          </button>
        </template>
        <template #status="{ row }">
          <EnumTag
            :dictionaries="manager.client.enumDictionaries"
            dictionary="enum.audit-export-status"
            :value="row.status"
          />
          <span v-if="['queued', 'retrying', 'running'].includes(row.status)">
            {{ row.progress }}%
          </span>
        </template>
        <template #expiresAt="{ row }">{{ dateTime(row.expiresAt) }}</template>
        <template #actions="{ row }">
          <div role="group" :aria-label="t('common.rowActions')" class="table-row-actions">
            <button
              v-if="row.status === 'succeeded'"
              type="button"
              class="table-row-action"
              :data-testid="`audit-publish-${row.id}`"
              :disabled="manager.exporting.value"
              @click="manager.publishExport(row)"
            >
              {{ t("events.publish") }}
            </button>
            <button
              v-else
              type="button"
              class="table-row-action"
              :data-testid="`audit-download-${row.id}`"
              :disabled="manager.exporting.value || expired(row)"
              @click="manager.downloadExport(row)"
            >
              {{ t("events.download") }}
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
  <section v-else class="audit-empty-shell">
    <EmptyState
      v-if="ready"
      icon="lucide:shield-off"
      :title="t('empty.noKindRead', { title })"
      :description="t('empty.deniedDesc')"
    />
  </section>
</template>
