<script setup lang="ts">
import { EmptyState, type DesktopAiUsageSummary } from "@mistyberry/desktop-sdk";
import { computed, ref, watch } from "vue";
import {
  formatGroupedDecimal,
  usageDistributionViews,
  type DistributionMode,
  type DistributionSlice,
} from "../definitions/usageAnalytics";
import { t } from "../i18n";
import EChartCanvas, { type AnalyticsChartOption, type ChartThemeTokens } from "./EChartCanvas.vue";

const props = defineProps<{
  usage?: DesktopAiUsageSummary;
}>();

const selectedMode = ref<DistributionMode>("source-requests");
const views = computed(() => usageDistributionViews(props.usage));

watch(
  views,
  (available) => {
    if (!available.some((view) => view.mode === selectedMode.value)) {
      const firstNonEmpty = available.find((view) => view.items.length > 0);
      selectedMode.value = firstNonEmpty?.mode ?? available[0]?.mode ?? "source-requests";
    }
  },
  { immediate: true },
);

const activeView = computed(
  () => views.value.find((view) => view.mode === selectedMode.value) ?? views.value[0],
);

function resolveColor(key: DistributionSlice["colorKey"], tokens: ChartThemeTokens): string {
  switch (key) {
    case "success":
      return tokens.success;
    case "danger":
      return tokens.danger;
    case "warning":
      return tokens.warning;
    case "cyan":
      return tokens.cyan;
    case "purple":
      return tokens.purple;
    case "teal":
      return tokens.teal;
    default:
      return tokens.accent;
  }
}

function swatchStyle(colorKey: DistributionSlice["colorKey"]): Record<string, string> {
  const variableMap: Record<DistributionSlice["colorKey"], string> = {
    accent: "var(--accent)",
    cyan: "var(--chart-cyan)",
    danger: "var(--danger)",
    purple: "var(--chart-purple)",
    success: "var(--success)",
    teal: "var(--chart-teal)",
    warning: "var(--warning)",
  };
  return { background: variableMap[colorKey] };
}

function buildOption(tokens: ChartThemeTokens): AnalyticsChartOption | undefined {
  const view = activeView.value;
  if (!view || view.items.length === 0) return undefined;

  return {
    series: [
      {
        avoidLabelOverlap: true,
        center: ["50%", "50%"],
        data: view.items.map((item) => ({
          itemStyle: { color: resolveColor(item.colorKey, tokens) },
          name: item.label,
          value: item.value,
        })),
        emphasis: {
          scale: true,
          scaleSize: 4,
        },
        itemStyle: {
          borderColor: tokens.surfaceElevated,
          borderRadius: 4,
          borderWidth: 2,
        },
        label: { show: false },
        labelLine: { show: false },
        name: view.label,
        radius: ["54%", "80%"],
        type: "pie",
      },
    ],
    tooltip: {
      triggerOn: "mousemove|click|mousewheel",
      backgroundColor: tokens.surfaceElevated,
      borderColor: tokens.border,
      textStyle: { color: tokens.text, fontSize: 12 },
      trigger: "item",
      formatter(params) {
        const item = Array.isArray(params) ? params[0] : params;
        const slice = view.items[item?.dataIndex ?? 0];
        if (!slice) return "";
        return [
          `<strong>${slice.label}</strong>`,
          `${formatGroupedDecimal(slice.raw)} ${slice.unit} (${slice.percentText})`,
        ].join("<br/>");
      },
    },
  };
}
</script>

<template>
  <section
    class="chart-card"
    aria-labelledby="usage-distribution-title"
    data-testid="usage-distribution-chart"
  >
    <header class="section-heading section-heading--stacked">
      <div class="section-heading-copy">
        <h2 id="usage-distribution-title">{{ t("charts.distTitle") }}</h2>
        <p>{{ t("charts.distSubtitle") }}</p>
      </div>
      <div v-if="views.length > 1" class="chart-toolbar-row">
        <div class="segmented-tabs" :aria-label="t('charts.distModeAria')">
          <button
            v-for="view in views"
            :key="view.mode"
            type="button"
            :class="{ active: selectedMode === view.mode }"
            @click="selectedMode = view.mode"
          >
            {{ view.label }}
          </button>
        </div>
      </div>
    </header>

    <EmptyState
      v-if="views.length === 0"
      compact
      icon="lucide:shield-off"
      :title="t('charts.distNoPerm')"
    />
    <EmptyState
      v-else-if="!activeView || activeView.items.length === 0"
      compact
      icon="lucide:pie-chart"
      :title="activeView?.emptyMessage ?? t('charts.distEmpty')"
    />
    <div v-else class="distribution-body">
      <div class="distribution-donut-wrap">
        <EChartCanvas
          :aria-label="t('charts.distDonutAria', { label: activeView.label })"
          :build-option="buildOption"
          :height="214"
          :render-key="[activeView.mode, activeView.items]"
        />
        <div class="donut-center-label" aria-hidden="true">
          <strong>{{ activeView.totalText }}</strong>
          <span>{{ activeView.unit }}</span>
        </div>
      </div>

      <ul
        class="distribution-legend-list"
        :aria-label="t('charts.distLegendAria', { label: activeView.label })"
      >
        <li v-for="slice in activeView.items" :key="slice.key" class="distribution-legend-row">
          <span class="legend-dot" :style="swatchStyle(slice.colorKey)" aria-hidden="true" />
          <span class="legend-label">{{ slice.label }}</span>
          <strong class="legend-raw">{{ formatGroupedDecimal(slice.raw) }}</strong>
          <span class="legend-percent">{{ slice.percentText }}</span>
        </li>
      </ul>
    </div>
  </section>
</template>
