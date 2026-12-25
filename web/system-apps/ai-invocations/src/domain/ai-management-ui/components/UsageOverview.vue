<script setup lang="ts">
import type {
  DesktopAiCliEngineCode,
  DesktopAiCliQuotasResponse,
  DesktopAiUsageOverview,
  DesktopAiUsageSummary,
} from "@harbor/desktop-sdk";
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
  cliQuotasError: string;
  dictionaries: ReturnType<typeof connectAi>["enumDictionaries"];
  filters: InvocationFilters;
  loading: boolean;
  loadingCliQuotas: boolean;
  loadingOverview: boolean;
  overview?: DesktopAiUsageOverview;
  overviewError: string;
  usage?: DesktopAiUsageSummary;
  widgetAdded: boolean;
}>();
const emit = defineEmits<{
  openCliSettings: [engine?: DesktopAiCliEngineCode];
  refreshBilling: [];
  refreshCliQuotas: [];
  selectModel: [model: string];
  selectScene: [scene: string];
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
    <div v-if="!canRead" class="empty-state">
      <strong>无查看用量统计的权限</strong>
      <span>您仍可在“调用记录”中查看获准访问的字段</span>
    </div>
    <template v-else>
      <CliAndBillingStrip
        :cli-quotas="cliQuotas"
        :cli-quotas-error="cliQuotasError"
        :loading-cli-quotas="loadingCliQuotas"
        :loading-overview="loadingOverview"
        mode="billing-only"
        :overview="overview"
        :overview-error="overviewError"
        :widget-added="widgetAdded"
        @open-cli-settings="emit('openCliSettings', $event)"
        @refresh-billing="emit('refreshBilling')"
        @refresh-cli-quotas="emit('refreshCliQuotas')"
        @toggle-widget="emit('toggleWidget')"
      />

      <div v-if="loading" class="usage-loading" aria-live="polite">
        <span v-for="index in 6" :key="index" class="skeleton-block" />
      </div>
      <template v-else-if="usage">
        <section class="kpi-card-grid" aria-label="调用与用量核心指标">
          <article
            v-for="card in overviewCards"
            :key="card.key"
            class="kpi-card"
            :data-accent="card.accent ?? 'neutral'"
            :data-testid="`usage-kpi-${card.key}`"
          >
            <header class="kpi-card-header">
              <span class="kpi-card-title">
                <component :is="iconMap[card.icon]" :size="15" aria-hidden="true" />
                <span>{{ card.label }}</span>
              </span>
              <span v-if="card.badge" class="kpi-badge">{{ card.badge }}</span>
            </header>
            <strong class="kpi-value">{{ card.value }}</strong>
            <small v-if="card.caption" class="kpi-caption">{{ card.caption }}</small>
          </article>
          <div v-if="overviewCards.length === 0" class="section-state kpi-empty-state">
            无查看汇总指标的权限
          </div>
        </section>

        <section class="cost-overview" aria-labelledby="cost-overview-title">
          <header class="section-heading">
            <div>
              <h2 id="cost-overview-title">成本估算</h2>
              <p>包含工作流实际模型调用，复用不重复计费；各币种与费用类型严格隔离汇总</p>
            </div>
            <div v-if="unknownCount !== undefined" class="unknown-total">
              <strong>{{ formatGroupedDecimal(unknownCount) }}</strong
              ><span>笔成本未知</span>
            </div>
          </header>
          <div v-if="!canReadBreakdowns" class="section-state">无查看成本分类汇总的权限</div>
          <div v-else-if="breakdowns.length === 0" class="section-state">
            当前筛选范围暂无已知成本
          </div>
          <div v-else class="currency-cost-grid">
            <article v-for="item in breakdowns" :key="item.currency" class="currency-cost-group">
              <header>
                <strong>{{ item.currency }}</strong>
                <span class="currency-total-chip">
                  已知合计 {{ currencyTotalText(item) }} {{ item.currency }}
                </span>
              </header>
              <dl>
                <div :class="{ 'zero-cost': item.aiCalculatedCount === '0' }">
                  <dt>AI 估算</dt>
                  <dd>
                    {{ item.aiAmount }} <small>{{ item.aiCalculatedCount }} 笔</small>
                  </dd>
                </div>
                <div :class="{ 'zero-cost': item.videoEstimatedCount === '0' }">
                  <dt>视频预估</dt>
                  <dd>
                    {{ item.videoEstimatedAmount }} <small>{{ item.videoEstimatedCount }} 笔</small>
                  </dd>
                </div>
                <div :class="{ 'zero-cost': item.videoConfirmedCount === '0' }">
                  <dt>视频确认</dt>
                  <dd>
                    {{ item.videoConfirmedAmount }} <small>{{ item.videoConfirmedCount }} 笔</small>
                  </dd>
                </div>
              </dl>
            </article>
          </div>
        </section>

        <div class="charts-two-col" aria-label="每日运行与 Token 趋势">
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

        <div class="charts-two-col" aria-label="多维分布与排行图表">
          <UsageDistributionChart :usage="usage" />
          <DimensionRankingChart
            :usage="usage"
            @select-model="emit('selectModel', $event)"
            @select-scene="emit('selectScene', $event)"
          />
        </div>

        <ModelSummaryGrid
          :dictionaries="dictionaries"
          :rows="canReadModelSummaries ? usage.modelSummaries : undefined"
          :readable-fields="modelReadableFields"
          @select="emit('selectModel', $event)"
        />
      </template>
      <div v-else class="empty-state">
        <strong>统计数据暂不可用</strong>
        <span>请检查筛选条件后重新查询</span>
      </div>
    </template>
  </div>
</template>
