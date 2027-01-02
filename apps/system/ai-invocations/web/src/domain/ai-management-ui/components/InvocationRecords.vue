<script setup lang="ts">
import type { DesktopAiInvocation } from "@mistyberry/desktop-sdk";
import EnumTag from "@mistyberry/desktop-sdk/ui/EnumTag.vue";
import { useVbenVxeGrid, type VxeGridQueryResult } from "@mistyberry/desktop-sdk/ui/grid";
import { computed, nextTick, onMounted, watch } from "vue";
import type { connectAi } from "../api";
import { invocationColumns } from "../definitions/columns";
import {
  invocationCostHeadline,
  invocationPricingDetails,
  invocationUsageDetails,
} from "../definitions/costPresentation";
import { formatGroupedDecimal } from "../definitions/usageAnalytics";
import { desktopLocale, t } from "../i18n";

const props = defineProps<{
  dictionaries: ReturnType<typeof connectAi>["enumDictionaries"];
  queryPage: (page: number, pageSize: number) => Promise<VxeGridQueryResult<DesktopAiInvocation>>;
  readableFields: ReadonlySet<string>;
}>();
const emit = defineEmits<{ select: [row: DesktopAiInvocation] }>();

const columns = computed(() => invocationColumns(props.readableFields));
const [Grid, gridApi] = useVbenVxeGrid<DesktopAiInvocation>({
  dataResources: ["ai.invocation"],
  gridEvents: {
    cellClick({ column, row }) {
      if (column.type !== "expand") emit("select", row);
    },
  },
  gridOptions: {
    cellConfig: { height: 52, padding: false, verticalAlign: "center" },
    columns: [],
    headerCellConfig: { height: 38, padding: false },
    height: "100%",
    pagerConfig: { enabled: true, pageSize: 20 },
    proxyConfig: {
      ajax: {
        query: async ({ page }) => {
          const result = await props.queryPage(page.currentPage, page.pageSize);
          gridApi.setGridOptions({ columns: columns.value });
          return result;
        },
      },
    },
    rowConfig: { isHover: true, keyField: "id" },
    toolbarConfig: { custom: true },
    virtualXConfig: { enabled: false },
    virtualYConfig: { enabled: false },
  },
  persistenceKey: "ai-invocations-records",
  tableFeatures: { export: false, refresh: false, settings: true, views: false },
  tableTitle: t("records.tableTitle"),
});

watch(desktopLocale, () => {
  gridApi.setGridOptions({ columns: columns.value });
});

defineExpose({
  async query() {
    await gridApi.query();
  },
  async reload() {
    await gridApi.reload();
  },
});

onMounted(initialLoad);

async function initialLoad(): Promise<void> {
  await nextTick();
  await gridApi.reload();
}

function textValue(value: unknown): string {
  return typeof value === "string" && value ? value : "—";
}

function formattedUsageHeadline(row: DesktopAiInvocation): string {
  const measures = [
    ["images", t("cost.unitImages")],
    ["characters", t("cost.unitCharacters")],
    ["videoSeconds", t("cost.unitSeconds")],
    ["totalTokens", "Tokens"],
  ] as const;
  for (const [field, unit] of measures) {
    if (!props.readableFields.has(field)) continue;
    const value = row[field];
    if (typeof value === "string") return `${formatGroupedDecimal(value)} ${unit}`;
  }
  return t("cost.usageUnknown");
}

function formatOptionalCount(value: unknown): string {
  return typeof value === "string" && value ? formatGroupedDecimal(value) : t("common.unknown");
}
</script>

<template>
  <div class="records-grid-shell" data-testid="invocation-records-grid">
    <Grid>
      <template #table-title>
        <span class="records-table-title">{{ t("records.tableTitle") }}</span>
      </template>
      <template #business="{ row }">
        <div class="cell-stack">
          <strong>{{ textValue(row.scene) }}</strong>
          <span v-if="readableFields.has('callerId')" class="cell-secondary">
            {{ textValue(row.callerId) }}
          </span>
        </div>
      </template>
      <template #model="{ row }">
        <div class="cell-stack">
          <strong>{{ textValue(row.model) }}</strong>
          <span v-if="readableFields.has('provider')" class="cell-secondary">
            {{ textValue(row.provider) }}
          </span>
        </div>
      </template>
      <template #status="{ row }">
        <EnumTag
          :dictionaries="dictionaries"
          dictionary="enum.ai-execution-status"
          :value="row.status"
        />
      </template>
      <template #usage="{ row }">
        <span class="numeric-value">{{ formattedUsageHeadline(row) }}</span>
      </template>
      <template #cost="{ row }">
        <div class="cell-stack compact-stack" data-testid="invocation-cost">
          <strong>{{ invocationCostHeadline(row, readableFields) }}</strong>
          <span class="cell-secondary">{{ t("records.estimatedAtCall") }}</span>
        </div>
      </template>
      <template #expanded="{ row }">
        <div class="expanded-summary" data-testid="invocation-row-summary">
          <div v-if="row.source === 'ai'" class="expanded-group">
            <strong>{{ t("records.tokenUsage") }}</strong>
            <span v-if="readableFields.has('inputTokens')">
              {{ t("cost.detailInput", { value: formatOptionalCount(row.inputTokens) }) }}
            </span>
            <span v-if="readableFields.has('outputTokens')">
              {{ t("cost.detailOutput", { value: formatOptionalCount(row.outputTokens) }) }}
            </span>
            <span v-if="readableFields.has('cacheHitInputTokens')">
              {{ t("records.cacheHit", { count: formatOptionalCount(row.cacheHitInputTokens) }) }}
            </span>
            <span v-if="readableFields.has('cacheMissInputTokens')">
              {{ t("records.cacheMiss", { count: formatOptionalCount(row.cacheMissInputTokens) }) }}
            </span>
          </div>
          <div v-if="row.source !== 'ai'" class="expanded-group">
            <strong>{{ t("columns.usage") }}</strong>
            <span v-for="item in invocationUsageDetails(row, readableFields)" :key="item.label">
              {{ item.label }} {{ item.value }}
            </span>
            <span v-if="row.source === 'image'">{{ t("records.imageCountNote") }}</span>
          </div>
          <div v-if="invocationPricingDetails(row, readableFields).length" class="expanded-group">
            <strong>{{ t("records.pricingSummary") }}</strong>
            <span v-for="part in invocationPricingDetails(row, readableFields)" :key="part">
              {{ part }}
            </span>
          </div>
          <div
            v-if="row.source === 'video' && readableFields.has('videoSeconds')"
            class="expanded-group"
          >
            <strong>{{ t("records.videoUsage") }}</strong>
            <span>{{ row.videoSeconds ?? t("common.unknown") }} {{ t("cost.unitSeconds") }}</span>
          </div>
        </div>
      </template>
      <template #actions="{ row }">
        <div class="table-row-actions">
          <button
            class="table-row-action link-button"
            type="button"
            @click.stop="emit('select', row)"
          >
            {{ t("records.viewDetail") }}
          </button>
        </div>
      </template>
    </Grid>
  </div>
</template>
