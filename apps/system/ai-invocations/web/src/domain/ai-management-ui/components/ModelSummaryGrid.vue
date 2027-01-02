<script setup lang="ts">
import { EmptyState, type DesktopAiModelUsageSummary } from "@mistyberry/desktop-sdk";
import EnumTag from "@mistyberry/desktop-sdk/ui/EnumTag.vue";
import { useVbenVxeGrid } from "@mistyberry/desktop-sdk/ui/grid";
import { nextTick, onMounted, ref, watch } from "vue";
import type { connectAi } from "../api";
import { modelSummaryColumns } from "../definitions/columns";
import { modelCostLines } from "../definitions/costPresentation";
import type { ModelSummaryRow } from "../definitions/types";
import { exactPercent, formatGroupedDecimal } from "../definitions/usageAnalytics";
import { desktopLocale, t } from "../i18n";

const props = defineProps<{
  dictionaries: ReturnType<typeof connectAi>["enumDictionaries"];
  rows?: DesktopAiModelUsageSummary[];
  readableFields: ReadonlySet<string>;
}>();
const emit = defineEmits<{ select: [model: string] }>();
const gridReady = ref(false);

const [Grid, gridApi] = useVbenVxeGrid<ModelSummaryRow>({
  dataResources: ["ai.usage"],
  gridOptions: {
    cellConfig: { height: 64, padding: false, verticalAlign: "center" },
    columns: modelSummaryColumns(props.readableFields),
    headerCellConfig: { height: 38, padding: false },
    maxHeight: 440,
    pagerConfig: { enabled: false },
    proxyConfig: {
      ajax: {
        query: async () => ({
          page: { total: props.rows?.length ?? 0 },
          result: (props.rows ?? []).map((row) => ({
            ...row,
            rowKey: `${row.source}:${row.model}`,
          })),
        }),
      },
      response: { list: "result" },
    },
    rowConfig: { isHover: true, keyField: "rowKey" },
    virtualXConfig: { enabled: false },
    virtualYConfig: { enabled: false },
  },
  persistenceKey: "ai-invocations-model-summary",
  tableFeatures: { export: false, refresh: false, settings: true, views: false },
  tableTitle: t("modelSummary.title"),
});

onMounted(mountGrid);

watch(
  () => [props.rows, props.readableFields, desktopLocale.value],
  () => {
    gridApi.setGridOptions({
      columns: modelSummaryColumns(props.readableFields),
    });
    if (gridReady.value) void gridApi.reload();
  },
  { deep: true, flush: "post" },
);

async function mountGrid(): Promise<void> {
  await nextTick();
  gridReady.value = true;
  await gridApi.reload();
}

function modelLabel(row: DesktopAiModelUsageSummary): string {
  return row.model || t("analytics.rank.unselectedModel");
}

function formattedUsageHeadline(row: DesktopAiModelUsageSummary): string {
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

function rowSuccessRate(row: DesktopAiModelUsageSummary): string | undefined {
  if (!props.readableFields.has("succeededCount") || !props.readableFields.has("requestCount"))
    return undefined;
  return exactPercent(row.succeededCount, row.requestCount);
}

function rowCacheRate(row: DesktopAiModelUsageSummary): string | undefined {
  if (
    !props.readableFields.has("cacheHitInputTokens") ||
    typeof row.cacheHitInputTokens !== "string"
  )
    return undefined;
  const hit = row.cacheHitInputTokens;
  const miss =
    props.readableFields.has("cacheMissInputTokens") && typeof row.cacheMissInputTokens === "string"
      ? row.cacheMissInputTokens
      : "0";
  const rate = exactPercent(hit, `${BigInt(hit) + BigInt(miss)}`);
  return rate ? t("modelSummary.cacheHitRate", { rate }) : undefined;
}
</script>

<template>
  <section
    class="chart-card model-summary-section"
    aria-labelledby="model-summary-title"
    data-testid="model-summary-grid"
  >
    <template v-if="rows === undefined || rows.length === 0">
      <header class="section-heading">
        <div>
          <h2 id="model-summary-title">{{ t("modelSummary.title") }}</h2>
          <p>{{ t("modelSummary.subtitle") }}</p>
        </div>
      </header>
      <EmptyState
        compact
        :icon="rows === undefined ? 'lucide:shield-off' : 'lucide:inbox'"
        :title="rows === undefined ? t('modelSummary.noPerm') : t('modelSummary.empty')"
      />
    </template>
    <Grid v-show="rows !== undefined && rows.length > 0">
      <template #table-title>
        <div class="model-summary-heading">
          <div class="model-summary-title-row">
            <h2 id="model-summary-title">{{ t("modelSummary.title") }}</h2>
            <span v-if="rows?.length" class="chart-summary-pill">
              {{ t("modelSummary.countPill", { count: rows.length }) }}
            </span>
          </div>
          <p>{{ t("modelSummary.subtitle") }}</p>
        </div>
      </template>
      <template #identity="{ row }">
        <div class="cell-stack">
          <strong class="cell-primary-title" :title="modelLabel(row)">{{ modelLabel(row) }}</strong>
          <span v-if="row.source === 'speech'" class="cell-secondary">
            {{ t("common.speech") }}
          </span>
          <EnumTag
            v-else
            :dictionaries="dictionaries"
            dictionary="enum.ai-source"
            :value="row.source"
          />
        </div>
      </template>
      <template #requests="{ row }">
        <div class="cell-inline-metric">
          <strong class="numeric-value">{{ formatGroupedDecimal(row.requestCount) }}</strong>
          <span class="cell-secondary">{{ t("modelSummary.unitTimes") }}</span>
        </div>
      </template>
      <template #result="{ row }">
        <div class="cell-stack compact-stack">
          <div class="inline-values">
            <span class="success-text">{{ formatGroupedDecimal(row.succeededCount) }}</span>
            <span class="cell-secondary" aria-hidden="true">/</span>
            <span class="danger-text">{{ formatGroupedDecimal(row.failedCount) }}</span>
          </div>
          <span v-if="rowSuccessRate(row)" class="cell-secondary">
            {{ t("modelSummary.successRate", { rate: rowSuccessRate(row) }) }}
          </span>
        </div>
      </template>
      <template #usage="{ row }">
        <div class="cell-stack compact-stack">
          <strong class="numeric-value">{{ formattedUsageHeadline(row) }}</strong>
          <span
            v-if="
              (row.source === 'ai' || row.source === 'embedding') && row.inputTokens !== undefined
            "
            class="cell-secondary"
          >
            {{
              t("modelSummary.ioSplit", {
                input: formatGroupedDecimal(row.inputTokens),
                output: formatGroupedDecimal(row.outputTokens),
              })
            }}
          </span>
          <span v-if="rowCacheRate(row)" class="cell-secondary">{{ rowCacheRate(row) }}</span>
        </div>
      </template>
      <template #costs="{ row }">
        <div v-if="modelCostLines(row).length" class="cell-stack compact-stack">
          <span v-for="line in modelCostLines(row)" :key="line" class="numeric-value">
            {{ line }}
          </span>
        </div>
        <span v-else class="cell-secondary">{{ t("modelSummary.noKnownCost") }}</span>
      </template>
      <template #unknown="{ row }">
        <span
          class="numeric-value"
          :class="{
            'cell-secondary': !row.costUnknownCount || row.costUnknownCount === '0',
            'warning-text': Boolean(row.costUnknownCount && row.costUnknownCount !== '0'),
          }"
        >
          {{
            row.costUnknownCount !== undefined && row.costUnknownCount !== null
              ? t("usage.countRecords", { count: formatGroupedDecimal(row.costUnknownCount) })
              : "—"
          }}
        </span>
      </template>
      <template #actions="{ row }">
        <div class="table-row-actions">
          <button
            v-if="row.model"
            class="table-row-action link-button"
            type="button"
            @click="emit('select', row.model)"
          >
            {{ t("modelSummary.viewRecords") }}
          </button>
          <span v-else class="cell-secondary">{{ t("modelSummary.cannotFilter") }}</span>
        </div>
      </template>
    </Grid>
  </section>
</template>
