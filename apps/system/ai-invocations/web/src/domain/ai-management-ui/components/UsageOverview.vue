<script setup lang="ts">
import {
  AppLoadingState,
  EmptyState,
  type DesktopAiCliEngineCode,
  type DesktopAiCliQuotasResponse,
  type DesktopAiUsageOverview,
  type DesktopAiUsageSummary,
} from "@mistyberry/desktop-sdk";
import { Activity, Coins, Cpu, Layers, ShieldCheck, Sparkles } from "lucide-vue-next";
import { computed, type Component } from "vue";
import type { connectAi } from "../api";
import {
  usageCostBreakdowns,
  usageFieldReadable,
  usageUnknownCostCount,
} from "../definitions/costPresentation";
import type { InvocationFilters } from "../definitions/types";
import {
  addExactDecimals,
  formatGroupedDecimal,
  usageOverviewCards,
  type UsageOverviewCard,
} from "../definitions/usageAnalytics";
import { t } from "../i18n";
import CliAndBillingStrip from "./CliAndBillingStrip.vue";
import CostTrendChart from "./CostTrendChart.vue";
import DailyTokenChart from "./DailyTokenChart.vue";
import DailyTrafficChart from "./DailyTrafficChart.vue";
import DimensionRankingChart from "./DimensionRankingChart.vue";
import ModelSummaryGrid from "./ModelSummaryGrid.vue";
import UsageDistributionChart from "./UsageDistributionChart.vue";

const props = defineProps<{
  canRead: boolean;
  cliQuotas?: DesktopAiCliQuotasResponse;
  cliQuotasDenied: boolean;
  dictionaries: ReturnType<typeof connectAi>["enumDictionaries"];
  filters: InvocationFilters;
  loading: boolean;
  loadingCliQuotas: boolean;
  loadingOverview: boolean;
  overview?: DesktopAiUsageOverview;
  overviewDenied: boolean;
  usage?: DesktopAiUsageSummary;
  widgetAdded: boolean;
}>();
const emit = defineEmits<{
  openCliSettings: [engine?: DesktopAiCliEngineCode];
  refreshBilling: [];
  refreshCliQuotas: [];
  selectModel: [model: string];
  toggleWidget: [];
}>();

const iconMap: Record<UsageOverviewCard["icon"], Component> = {
  activity: Activity,
  coins: Coins,
  cpu: Cpu,
  layers: Layers,
  shield: ShieldCheck,
  sparkles: Sparkles,
};

const overviewCards = computed(() =>
  usageOverviewCards(props.usage, props.filters.startDate, props.filters.endDate),
);
const breakdowns = computed(() => usageCostBreakdowns(props.usage));
const unknownCount = computed(() => usageUnknownCostCount(props.usage));
const canReadBreakdowns = computed(() => usageFieldReadable(props.usage, "costBreakdowns"));
const canReadDailyCosts = computed(() => usageFieldReadable(props.usage, "dailyCosts"));
const canReadDailyUsage = computed(() => usageFieldReadable(props.usage, "dailyUsage"));
const canReadRequests = computed(() => usageFieldReadable(props.usage, "requestCount"));
const canReadStatus = computed(
  () =>
    usageFieldReadable(props.usage, "succeededCount") &&
    usageFieldReadable(props.usage, "failedCount"),
);
const canReadUnknownStatus = computed(() => usageFieldReadable(props.usage, "unknownCount"));
const canReadTotalTokens = computed(() => usageFieldReadable(props.usage, "totalTokens"));
const canReadIoTokens = computed(
  () =>
    usageFieldReadable(props.usage, "inputTokens") &&
    usageFieldReadable(props.usage, "outputTokens"),
);
const canReadCacheTokens = computed(
  () =>
    usageFieldReadable(props.usage, "cacheHitInputTokens") ||
    usageFieldReadable(props.usage, "cacheMissInputTokens"),
);
const canReadModelSummaries = computed(() => usageFieldReadable(props.usage, "modelSummaries"));
const modelReadableFields = computed(
  () =>
    new Set(
      [
        "requestCount",
        "succeededCount",
        "failedCount",
        "inputTokens",
        "outputTokens",
        "totalTokens",
        "cacheHitInputTokens",
        "cacheMissInputTokens",
        "videoSeconds",
        "images",
        "characters",
        "costs",
        "costUnknownCount",
      ].filter((field) => usageFieldReadable(props.usage, field)),
    ),
);

function currencyTotalText(item: {
  aiAmount: string;
  videoConfirmedAmount: string;
  videoEstimatedAmount: string;
}): string {
  return formatGroupedDecimal(
    addExactDecimals([item.aiAmount, item.videoEstimatedAmount, item.videoConfirmedAmount]),
  );
}
</script>

<template>
  <div class="usage-overview" data-testid="usage-overview">
    <EmptyState
      v-if="!canRead"
      icon="lucide:shield-off"
      :title="t('usage.noPermissionTitle')"
      :description="t('usage.noPermissionDesc')"
    />
    <template v-else>
      <CliAndBillingStrip
        :cli-quotas="cliQuotas"
        :cli-quotas-denied="cliQuotasDenied"
        :loading-cli-quotas="loadingCliQuotas"
        :loading-overview="loadingOverview"
        mode="billing-only"
        :overview="overview"
        :overview-denied="overviewDenied"
        :widget-added="widgetAdded"
        @open-cli-settings="emit('openCliSettings', $event)"
        @refresh-billing="emit('refreshBilling')"
        @refresh-cli-quotas="emit('refreshCliQuotas')"
        @toggle-widget="emit('toggleWidget')"
      />

      <AppLoadingState v-if="loading && !usage" :min-height="220" :text="t('usage.loading')" />
      <template v-else-if="usage">
        <section class="kpi-card-grid" :aria-label="t('usage.kpiAria')">
          <article
            v-for="card in overviewCards"
            :key="card.key"
            class="kpi-card"
            :data-accent="card.accent ?? 'neutral'"
            :data-testid="`usage-kpi-${card.key}`"
          >
            <header class="kpi-card-header">
              <span class="kpi-card-title">
                <component :is="iconMap[card.icon]" :size="16" aria-hidden="true" />
                <span>{{ card.label }}</span>
              </span>
              <span v-if="card.badge" class="kpi-badge">{{ card.badge }}</span>
            </header>
            <strong class="kpi-value">{{ card.value }}</strong>
            <small v-if="card.caption" class="kpi-caption">{{ card.caption }}</small>
          </article>
          <div v-if="overviewCards.length === 0" class="kpi-empty-state">
            <EmptyState compact icon="lucide:shield-off" :title="t('usage.noKpiPermission')" />
          </div>
        </section>

        <section class="cost-overview" aria-labelledby="cost-overview-title">
          <header class="section-heading">
            <div>
              <h2 id="cost-overview-title">{{ t("usage.costTitle") }}</h2>
              <p>{{ t("usage.costSubtitle") }}</p>
            </div>
            <div v-if="unknownCount !== undefined" class="unknown-total">
              <strong>{{ formatGroupedDecimal(unknownCount) }}</strong
              ><span>{{ t("usage.unknownCostSuffix") }}</span>
            </div>
          </header>
          <EmptyState
            v-if="!canReadBreakdowns"
            compact
            icon="lucide:shield-off"
            :title="t('usage.noCostBreakdownPerm')"
          />
          <EmptyState
            v-else-if="breakdowns.length === 0"
            compact
            icon="lucide:coins"
            :title="t('usage.noKnownCost')"
          />
          <div v-else class="currency-cost-grid">
            <article v-for="item in breakdowns" :key="item.currency" class="currency-cost-group">
              <header>
                <strong>{{ item.currency }}</strong>
                <span class="currency-total-chip">
                  {{
                    t("usage.currencyKnownTotal", {
                      amount: currencyTotalText(item),
                      currency: item.currency,
                    })
                  }}
                </span>
              </header>
              <dl>
                <div :class="{ 'zero-cost': item.aiCalculatedCount === '0' }">
                  <dt>{{ t("usage.aiEstimated") }}</dt>
                  <dd>
                    {{ item.aiAmount }}
                    <small>{{ t("usage.countRecords", { count: item.aiCalculatedCount }) }}</small>
                  </dd>
                </div>
                <div :class="{ 'zero-cost': item.videoEstimatedCount === '0' }">
                  <dt>{{ t("usage.videoEstimated") }}</dt>
                  <dd>
                    {{ item.videoEstimatedAmount }}
                    <small>
                      {{ t("usage.countRecords", { count: item.videoEstimatedCount }) }}
                    </small>
                  </dd>
                </div>
                <div :class="{ 'zero-cost': item.videoConfirmedCount === '0' }">
                  <dt>{{ t("usage.videoConfirmed") }}</dt>
                  <dd>
                    {{ item.videoConfirmedAmount }}
                    <small>
                      {{ t("usage.countRecords", { count: item.videoConfirmedCount }) }}
                    </small>
                  </dd>
                </div>
              </dl>
            </article>
          </div>
        </section>

        <div class="charts-two-col" :aria-label="t('usage.dailyChartsAria')">
          <DailyTrafficChart
            :accessible="canReadDailyUsage && (canReadRequests || canReadStatus)"
            :can-read-requests="canReadRequests"
            :can-read-status="canReadStatus"
            :can-read-unknown="canReadUnknownStatus"
            :daily-usage="usage.dailyUsage"
            :start-date="filters.startDate"
            :end-date="filters.endDate"
          />
          <DailyTokenChart
            :accessible="canReadDailyUsage && (canReadTotalTokens || canReadIoTokens)"
            :can-read-cache="canReadCacheTokens"
            :can-read-io="canReadIoTokens"
            :can-read-total="canReadTotalTokens"
            :daily-usage="usage.dailyUsage"
            :start-date="filters.startDate"
            :end-date="filters.endDate"
          />
        </div>

        <CostTrendChart
          :accessible="canReadDailyCosts"
          :daily-costs="usage.dailyCosts"
          :start-date="filters.startDate"
          :end-date="filters.endDate"
        />

        <div class="charts-two-col" :aria-label="t('usage.multiChartsAria')">
          <UsageDistributionChart :usage="usage" />
          <DimensionRankingChart :usage="usage" @select-model="emit('selectModel', $event)" />
        </div>

        <ModelSummaryGrid
          :dictionaries="dictionaries"
          :rows="canReadModelSummaries ? usage.modelSummaries : undefined"
          :readable-fields="modelReadableFields"
          @select="emit('selectModel', $event)"
        />
      </template>
      <EmptyState
        v-else
        icon="lucide:chart-column"
        :title="t('usage.unavailableTitle')"
        :description="t('usage.unavailableDesc')"
      />
    </template>
  </div>
</template>
