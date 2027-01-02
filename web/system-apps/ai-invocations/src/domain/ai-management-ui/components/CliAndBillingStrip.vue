<script setup lang="ts">
import type {
  DesktopAiCliEngineCode,
  DesktopAiCliEngineQuotaSummary,
  DesktopAiCliQuotasResponse,
  DesktopAiUsageOverview,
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
import QuotaGaugeDial from "./QuotaGaugeDial.vue";

const props = withDefaults(
  defineProps<{
    cliQuotas?: DesktopAiCliQuotasResponse;
    cliQuotasError: string;
    loadingCliQuotas: boolean;
    loadingOverview: boolean;
    mode?: "billing-only" | "full";
    overview?: DesktopAiUsageOverview;
    overviewError: string;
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
  if (!item.enabled) return "已在 AI 配置中停用该 CLI 引擎";
  if (!item.available) return item.warnings[0] || "本机未检测到可用 CLI 可执行文件";
  if (item.loginRequired) return "当前宿主机账号尚未完成 CLI 登录";
  return item.warnings[0] || "该引擎当前未返回细分额度窗口";
}
</script>

<template>
  <section
    class="cli-billing-strip"
    data-testid="cli-and-billing-strip"
    :aria-label="mode === 'full' ? 'API 账单与 CLI 订阅用量指南' : 'API 账单'"
  >
    <div class="billing-cards-row">
      <article class="billing-summary-card" data-testid="today-billing-card">
        <header class="billing-card-head">
          <span class="billing-card-label">
            <CalendarClock :size="16" />
            <span>今日 API 账单</span>
            <small v-if="overview?.todayDate" class="billing-date-tag tabular-nums">
              {{ overview.todayDate }}
            </small>
          </span>
          <button
            type="button"
            class="link-action-btn"
            :disabled="loadingOverview"
            aria-label="刷新今日与累计账单"
            @click="emit('refreshBilling')"
          >
            <RefreshCw :size="14" :class="{ spinning: loadingOverview }" />
          </button>
        </header>

        <div v-if="overviewError" class="billing-inline-note danger">{{ overviewError }}</div>
        <div v-else-if="loadingOverview && !overview" class="billing-inline-note">
          正在汇总今日金额…
        </div>
        <div v-else-if="!canReadCosts" class="billing-inline-note">无查看成本字段权限</div>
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
          <span>今日调用 {{ formatGroupedDecimal(overview.today.requestCount ?? "0") }} 笔</span>
          <span v-if="overview.today.costUnknownCount && overview.today.costUnknownCount !== '0'">
            · {{ formatGroupedDecimal(overview.today.costUnknownCount) }} 笔待计价
          </span>
        </footer>
      </article>

      <article class="billing-summary-card" data-testid="alltime-billing-card">
        <header class="billing-card-head">
          <span class="billing-card-label">
            <Wallet :size="16" />
            <span>历史累计 API 总额</span>
          </span>
          <Coins :size="16" class="billing-muted-icon" />
        </header>

        <div v-if="overviewError" class="billing-inline-note danger">{{ overviewError }}</div>
        <div v-else-if="loadingOverview && !overview" class="billing-inline-note">
          正在汇总历史总额…
        </div>
        <div v-else-if="!canReadCosts" class="billing-inline-note">无查看成本字段权限</div>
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
          <span>累计调用 {{ formatGroupedDecimal(overview.allTime.requestCount ?? "0") }} 笔</span>
          <span
            v-if="overview.allTime.costUnknownCount && overview.allTime.costUnknownCount !== '0'"
          >
            · {{ formatGroupedDecimal(overview.allTime.costUnknownCount) }} 笔成本未知
          </span>
        </footer>
      </article>
    </div>

    <div v-if="mode === 'full'" class="cli-quotas-panel" data-testid="cli-quotas-panel">
      <header class="cli-quotas-header">
        <div class="cli-quotas-title">
          <Gauge :size="16" />
          <div>
            <h2>CLI 订阅用量指南</h2>
            <p>选择额度池，查看剩余配额与重置前的建议用量节奏。默认使用当日缓存，可手动刷新。</p>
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
            <span>{{ widgetAdded ? "移出桌面小部件" : "添加到桌面小部件" }}</span>
          </button>
          <button
            type="button"
            class="button compact-btn"
            data-testid="open-cli-settings"
            @click="emit('openCliSettings')"
          >
            <Settings2 :size="14" />
            <span>管理 CLI 配置</span>
          </button>
          <button
            type="button"
            class="button primary compact-btn"
            data-testid="refresh-cli-quotas"
            :disabled="loadingCliQuotas || !canReadCliQuotasField"
            @click="emit('refreshCliQuotas')"
          >
            <RefreshCw :size="14" :class="{ spinning: loadingCliQuotas }" />
            <span>刷新余量</span>
          </button>
        </div>
      </header>

      <div v-if="!canReadCliQuotasField || cliQuotasError" class="section-state">
        {{ cliQuotasError || "当前账号无权查看 CLI 订阅用量指南" }}
      </div>
      <div v-else-if="loadingCliQuotas && !cliQuotas" class="section-state">
        正在读取本机 CLI 订阅配额…
      </div>
      <div v-else-if="engineCards" class="cli-engine-quota-grid">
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
                {{ item.fromCache ? "当日缓存" : "实时刷新" }} ·
                {{ formatChinaTimeCompact(item.capturedAt) }}
              </small>
              <button
                type="button"
                class="table-row-action"
                @click="emit('openCliSettings', item.engine)"
              >
                配置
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
                sublabel="实际剩余"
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
                    <span v-if="quota.countdownFull && quota.coverageText"
                      >距重置 {{ quota.countdownFull }}</span
                    >
                    <span>重置 {{ formatChinaTimeCompact(quota.resetsAt) }}</span>
                  </span>
                  <span v-if="quota.coverageText" class="cli-window-budget">
                    <span>应留 {{ quota.targetReserveText }}</span>
                    <span>覆盖率 {{ quota.coverageText }}</span>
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
    </div>
  </section>
</template>
