<script setup lang="ts">
import {
  AppLoadingState,
  EmptyState,
  type DesktopAiCliEngineCode,
  type DesktopAiCliEngineQuotaSummary,
  type DesktopAiCliQuotasResponse,
  type DesktopAiUsageOverview,
} from "@mistyberry/desktop-sdk";
import {
  CalendarClock,
  Coins,
  Cpu,
  Gauge,
  LayoutGrid,
  RefreshCw,
  Settings2,
  Terminal,
  Wallet,
} from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, reactive, ref } from "vue";
import {
  formatNumericBillingFigures,
  overviewFieldReadable,
  resolveActiveCliEngineGauge,
} from "../definitions/costPresentation";
import { formatChinaTimeCompact } from "../definitions/time";
import { formatGroupedDecimal } from "../definitions/usageAnalytics";
import { t } from "../i18n";
import QuotaGaugeDial from "./QuotaGaugeDial.vue";

const props = withDefaults(
  defineProps<{
    cliQuotas?: DesktopAiCliQuotasResponse;
    cliQuotasDenied: boolean;
    loadingCliQuotas: boolean;
    loadingOverview: boolean;
    mode?: "billing-only" | "full";
    overview?: DesktopAiUsageOverview;
    overviewDenied: boolean;
    widgetAdded: boolean;
  }>(),
  {
    mode: "full",
  },
);

const emit = defineEmits<{
  openCliSettings: [engine?: DesktopAiCliEngineCode];
  refreshBilling: [];
  refreshCliQuotas: [];
  toggleWidget: [];
}>();

const canReadCosts = computed(() => overviewFieldReadable(props.overview, "costs"));
const canReadRequests = computed(() => overviewFieldReadable(props.overview, "requestCount"));
const canReadCliQuotasField = computed(
  () => !props.overview || overviewFieldReadable(props.overview, "cliQuotas"),
);
const todayCosts = computed(() =>
  formatNumericBillingFigures(props.overview?.today?.costs, props.overview?.allTime?.costs),
);
const allTimeCosts = computed(() =>
  formatNumericBillingFigures(props.overview?.allTime?.costs, props.overview?.today?.costs),
);
const selectedQuotaByEngine = reactive<Record<string, string | undefined>>({});
const nowMs = ref(Date.now());
let countdownTimer: ReturnType<typeof setInterval> | undefined;

onMounted(() => {
  countdownTimer = setInterval(() => {
    nowMs.value = Date.now();
  }, 1_000);
});

onBeforeUnmount(() => {
  if (countdownTimer !== undefined) {
    clearInterval(countdownTimer);
  }
});

const engineCards = computed(() =>
  props.cliQuotas?.engines.map((item) => ({
    item,
    gauge: resolveActiveCliEngineGauge(item, selectedQuotaByEngine[item.engine], nowMs.value),
  })),
);

function emptyQuotaNote(item: DesktopAiCliEngineQuotaSummary): string {
  if (!item.enabled) return t("cli.noteDisabled");
  if (!item.available) return item.warnings[0] || t("cli.noteUnavailable");
  if (item.loginRequired) return t("cli.noteLoginRequired");
  return item.warnings[0] || t("cli.noteNoWindows");
}
</script>

<template>
  <section
    class="cli-billing-strip"
    data-testid="cli-and-billing-strip"
    :aria-label="mode === 'full' ? t('cli.stripAriaFull') : t('cli.stripAriaBilling')"
  >
    <div class="billing-cards-row">
      <article class="billing-summary-card" data-testid="today-billing-card">
        <header class="billing-card-head">
          <span class="billing-card-label">
            <CalendarClock :size="16" />
            <span>{{ t("billing.todayTitle") }}</span>
            <small v-if="overview?.todayDate" class="billing-date-tag tabular-nums">
              {{ overview.todayDate }}
            </small>
          </span>
          <button
            type="button"
            class="link-action-btn"
            :disabled="loadingOverview"
            :aria-label="t('billing.refreshAria')"
            @click="emit('refreshBilling')"
          >
            <RefreshCw :size="14" :class="{ spinning: loadingOverview }" />
          </button>
        </header>

        <AppLoadingState
          v-if="loadingOverview && !overview"
          inline
          size="sm"
          :text="t('billing.loadingToday')"
        />
        <div v-else-if="overviewDenied || (overview && !canReadCosts)" class="billing-inline-note">
          {{ t("billing.noCostPermission") }}
        </div>
        <div v-else-if="!overview" class="billing-zero-value">—</div>
        <div v-else class="billing-currency-pills tabular-nums">
          <span
            v-for="item in todayCosts"
            :key="item.currency || 'zero'"
            class="billing-currency-pill"
          >
            <small v-if="item.currency">{{ item.currency }}</small>
            <strong>{{ item.amount }}</strong>
          </span>
        </div>

        <footer v-if="canReadRequests && overview?.today" class="billing-card-foot tabular-nums">
          <span>
            {{
              t("billing.todayRequests", {
                count: formatGroupedDecimal(overview.today.requestCount ?? "0"),
              })
            }}
          </span>
          <span v-if="overview.today.costUnknownCount && overview.today.costUnknownCount !== '0'">
            {{
              t("billing.pendingCostCount", {
                count: formatGroupedDecimal(overview.today.costUnknownCount),
              })
            }}
          </span>
        </footer>
      </article>

      <article class="billing-summary-card" data-testid="alltime-billing-card">
        <header class="billing-card-head">
          <span class="billing-card-label">
            <Wallet :size="16" />
            <span>{{ t("billing.allTimeTitle") }}</span>
          </span>
          <Coins :size="16" class="billing-muted-icon" />
        </header>

        <AppLoadingState
          v-if="loadingOverview && !overview"
          inline
          size="sm"
          :text="t('billing.loadingAllTime')"
        />
        <div v-else-if="overviewDenied || (overview && !canReadCosts)" class="billing-inline-note">
          {{ t("billing.noCostPermission") }}
        </div>
        <div v-else-if="!overview" class="billing-zero-value">—</div>
        <div v-else class="billing-currency-pills tabular-nums">
          <span
            v-for="item in allTimeCosts"
            :key="item.currency || 'zero'"
            class="billing-currency-pill"
          >
            <small v-if="item.currency">{{ item.currency }}</small>
            <strong>{{ item.amount }}</strong>
          </span>
        </div>

        <footer v-if="canReadRequests && overview?.allTime" class="billing-card-foot tabular-nums">
          <span>
            {{
              t("billing.allTimeRequests", {
                count: formatGroupedDecimal(overview.allTime.requestCount ?? "0"),
              })
            }}
          </span>
          <span
            v-if="overview.allTime.costUnknownCount && overview.allTime.costUnknownCount !== '0'"
          >
            {{
              t("billing.unknownCostCount", {
                count: formatGroupedDecimal(overview.allTime.costUnknownCount),
              })
            }}
          </span>
        </footer>
      </article>
    </div>

    <div v-if="mode === 'full'" class="cli-quotas-panel" data-testid="cli-quotas-panel">
      <header class="cli-quotas-header">
        <div class="cli-quotas-title">
          <Gauge :size="16" />
          <div>
            <h2>{{ t("cli.guideTitle") }}</h2>
            <p>{{ t("cli.guideSubtitle") }}</p>
          </div>
        </div>
        <div class="cli-quotas-actions">
          <button
            type="button"
            class="button compact-btn"
            data-testid="toggle-usage-widget"
            @click="emit('toggleWidget')"
          >
            <LayoutGrid :size="14" />
            <span>{{ widgetAdded ? t("cli.removeFromWidget") : t("cli.addToWidget") }}</span>
          </button>
          <button
            type="button"
            class="button compact-btn"
            data-testid="open-cli-settings"
            @click="emit('openCliSettings')"
          >
            <Settings2 :size="14" />
            <span>{{ t("cli.manageSettings") }}</span>
          </button>
          <button
            type="button"
            class="button primary compact-btn"
            data-testid="refresh-cli-quotas"
            :disabled="loadingCliQuotas || !canReadCliQuotasField"
            @click="emit('refreshCliQuotas')"
          >
            <RefreshCw :size="14" :class="{ spinning: loadingCliQuotas }" />
            <span>{{ t("cli.refreshQuotas") }}</span>
          </button>
        </div>
      </header>

      <EmptyState
        v-if="!canReadCliQuotasField || cliQuotasDenied"
        compact
        icon="lucide:shield-off"
        :title="t('cli.noPermission')"
      />
      <AppLoadingState
        v-else-if="loadingCliQuotas && !cliQuotas"
        size="sm"
        :min-height="120"
        :text="t('cli.loadingQuotas')"
      />
      <div v-else-if="engineCards && engineCards.length > 0" class="cli-engine-quota-grid">
        <article
          v-for="{ item, gauge } in engineCards"
          :key="item.engine"
          class="cli-engine-quota-card"
          :data-testid="`cli-quota-card-${item.engine}`"
        >
          <header class="cli-engine-card-head">
            <div class="cli-engine-name-group">
              <span class="cli-engine-icon" aria-hidden="true">
                <Terminal v-if="item.engine === 'agy'" :size="16" />
                <Cpu v-else :size="16" />
              </span>
              <strong>{{ item.displayName }}</strong>
              <code class="cli-engine-tag">{{ item.engine }}</code>
              <span v-if="gauge.normalizedAccountType" class="cli-engine-tag">
                {{ gauge.normalizedAccountType }}
              </span>
              <span v-if="item.version" class="cli-engine-tag tabular-nums">{{
                item.version
              }}</span>
            </div>

            <div class="cli-engine-head-right">
              <small class="cli-engine-submeta tabular-nums">
                {{ item.fromCache ? t("cli.fromCache") : t("cli.liveRefresh") }} ·
                {{ formatChinaTimeCompact(item.capturedAt) }}
              </small>
              <button
                type="button"
                class="table-row-action"
                @click="emit('openCliSettings', item.engine)"
              >
                {{ t("common.configure") }}
              </button>
            </div>
          </header>

          <div v-if="gauge.options.length" class="cli-card-body-split">
            <div class="cli-gauge-summary">
              <QuotaGaugeDial
                :aria-label="`${item.displayName} ${gauge.caption}`"
                :compass-tone="gauge.compassTone"
                :fill-percent="gauge.ringFillPercent"
                :percent="gauge.percent"
                size="detail"
                :sublabel="t('cli.actualRemaining')"
                :tone="gauge.tone"
                :value-text="gauge.valueText"
              />
              <div class="cli-gauge-details">
                <span class="cli-status-pill" :data-tone="gauge.compassTone">
                  <i class="cli-pace-dot" aria-hidden="true" />
                  {{ gauge.paceLabel }}
                </span>
                <strong>{{ gauge.caption }}</strong>
                <small v-if="gauge.countdownCompact" class="tabular-nums">
                  {{ gauge.countdownCompact }}
                </small>
              </div>
            </div>
            <div class="cli-window-bars">
              <button
                v-for="(quota, index) in gauge.options"
                :key="quota.fullLabel"
                type="button"
                class="cli-window-row"
                :aria-pressed="index === gauge.activeIndex"
                :data-tone="quota.compassTone"
                @click="selectedQuotaByEngine[item.engine] = quota.fullLabel"
              >
                <span class="cli-window-label-row">
                  <span class="cli-window-title">{{ quota.fullLabel }}</span>
                  <span class="cli-window-value">
                    <small class="cli-pace-chip">
                      <i class="cli-pace-dot" aria-hidden="true" />
                      {{ quota.paceLabel }}
                    </small>
                    <strong class="tabular-nums">{{ quota.percentText }}</strong>
                  </span>
                </span>
                <span class="cli-window-track" aria-hidden="true">
                  <span class="cli-window-fill" :style="{ width: `${quota.ringFillPercent}%` }" />
                </span>
                <small v-if="quota.resetsAt" class="cli-window-meta tabular-nums">
                  <span class="cli-window-times">
                    <span v-if="quota.countdownFull && quota.coverageText">
                      {{ t("cli.untilReset", { time: quota.countdownFull }) }}
                    </span>
                    <span>
                      {{ t("cli.resetAtLabel", { time: formatChinaTimeCompact(quota.resetsAt) }) }}
                    </span>
                  </span>
                  <span v-if="quota.coverageText" class="cli-window-budget">
                    <span>{{ t("cli.reserveShort", { value: quota.targetReserveText }) }}</span>
                    <span>{{ t("cli.coverageShort", { value: quota.coverageText }) }}</span>
                  </span>
                </small>
              </button>
            </div>
          </div>
          <div v-else class="cli-empty-quota-note">
            <span class="cli-status-pill" :data-tone="gauge.compassTone">
              <i class="cli-pace-dot" aria-hidden="true" />
              {{ gauge.paceLabel }}
            </span>
            <span>{{ emptyQuotaNote(item) }}</span>
          </div>
        </article>
      </div>
      <EmptyState v-else compact icon="lucide:gauge" :title="t('cli.noQuotaData')" />
    </div>
  </section>
</template>
