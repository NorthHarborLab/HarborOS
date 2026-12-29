<script setup lang="ts">
import {
  AppLoadingState,
  EmptyState,
  useAppFeedback,
  type DesktopAiCliEngineQuotaSummary,
  type DesktopAiCliQuotasResponse,
  type DesktopAiUsageOverview,
} from "@harbor/desktop-sdk";
import {
  ChevronLeft,
  ChevronRight,
  Cpu,
  ExternalLink,
  RefreshCw,
  Repeat,
  Terminal,
} from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, reactive, ref } from "vue";
import type { connectAi } from "../api";
import {
  type ActiveCliEngineGaugeState,
  formatNumericBillingFigures,
  overviewFieldReadable,
  resolveActiveCliEngineGauge,
} from "../definitions/costPresentation";
import { formatChinaTimeCompact } from "../definitions/time";
import { formatGroupedDecimal } from "../definitions/usageAnalytics";
import {
  createUsageLiveSync,
  shouldAcceptIncomingQuotas,
  type UsageLiveSyncChannel,
} from "../definitions/usageLiveSync";
import { t } from "../i18n";
import QuotaGaugeDial from "./QuotaGaugeDial.vue";

const props = defineProps<{
  client: ReturnType<typeof connectAi>;
  detail: boolean;
}>();

const feedback = useAppFeedback(props.client);

const canReadUsage = ref(false);
const loading = ref(true);
const refreshing = ref(false);
const loadFailed = ref(false);
const overview = ref<DesktopAiUsageOverview>();
const quotas = ref<DesktopAiCliQuotasResponse>();
const selectedQuotaByEngine = reactive<Record<string, string | undefined>>({});
const nowMs = ref(Date.now());

let disposed = false;
let countdownTimer: ReturnType<typeof setInterval> | undefined;
let autoRefreshTimer: ReturnType<typeof setInterval> | undefined;
let liveSync: UsageLiveSyncChannel | undefined;
let stopVisibility: (() => void) | undefined;
let stopInvalidation: (() => void) | undefined;

const canReadCosts = computed(() => overviewFieldReadable(overview.value, "costs"));
const canReadCliQuotas = computed(
  () => !overview.value || overviewFieldReadable(overview.value, "cliQuotas"),
);
const todayFigures = computed(() =>
  formatNumericBillingFigures(overview.value?.today?.costs, overview.value?.allTime?.costs),
);
const allTimeFigures = computed(() =>
  formatNumericBillingFigures(overview.value?.allTime?.costs, overview.value?.today?.costs),
);

const engineCards = computed<
  Array<{
    engine: DesktopAiCliEngineQuotaSummary;
    gauge: ActiveCliEngineGaugeState;
  }>
>(() =>
  (quotas.value?.engines ?? []).map((engine) => ({
    engine,
    gauge: resolveActiveCliEngineGauge(engine, selectedQuotaByEngine[engine.engine], nowMs.value),
  })),
);

function selectEngineQuota(engineCode: string, fullLabel: string): void {
  selectedQuotaByEngine[engineCode] = fullLabel;
  liveSync?.publishPoolSelect(engineCode, fullLabel);
}

function stepEngineQuota(
  engine: DesktopAiCliEngineQuotaSummary,
  gauge: ActiveCliEngineGaugeState,
  delta: 1 | -1,
): void {
  if (!gauge.canSwitch || gauge.options.length === 0) return;
  const total = gauge.options.length;
  const nextIndex = (gauge.activeIndex + delta + total) % total;
  const nextLabel = gauge.options[nextIndex]!.fullLabel;
  selectedQuotaByEngine[engine.engine] = nextLabel;
  liveSync?.publishPoolSelect(engine.engine, nextLabel);
}

async function fetchSnapshot(forceCliRefresh = false): Promise<void> {
  if (disposed) return;
  if (forceCliRefresh) {
    refreshing.value = true;
  }
  try {
    const permitted = await props.client.permissions.can("ai.usage", "read");
    canReadUsage.value = permitted;
    if (!permitted) {
      overview.value = undefined;
      quotas.value = undefined;
      loadFailed.value = false;
      return;
    }
    const [nextOverview, nextQuotas] = await Promise.all([
      props.client.aiAdmin.usageOverview(),
      props.client.aiAdmin.cliQuotas({ refresh: forceCliRefresh }).catch(() => undefined),
    ]);
    if (disposed) return;
    loadFailed.value = false;
    overview.value = nextOverview;
    liveSync?.publishOverview(nextOverview);
    if (nextQuotas && shouldAcceptIncomingQuotas(quotas.value, nextQuotas)) {
      quotas.value = nextQuotas;
      liveSync?.publishQuotas(nextQuotas);
    }
  } catch (err) {
    if (!disposed) {
      loadFailed.value = true;
      await feedback.notifyError(err, t("errors.syncWidgetFailed"));
    }
  } finally {
    if (!disposed) {
      loading.value = false;
      refreshing.value = false;
    }
  }
}

async function openMainApp(view: "cli" | "usage" = "usage"): Promise<void> {
  try {
    await props.client.widgets.openApp({ view });
    if (props.detail) {
      await props.client.widgets.closePopover();
    }
  } catch (err) {
    await feedback.notifyError(err, t("errors.openAppFailed"));
  }
}

async function handleCardActivate(view: "cli" | "usage" = "usage"): Promise<void> {
  if (props.detail) {
    await openMainApp(view);
    return;
  }
  void fetchSnapshot(false);
  try {
    await props.client.widgets.openPopover();
  } catch (err) {
    await feedback.notifyError(err, t("errors.openAppFailed"));
  }
}

function handleKeydown(event: KeyboardEvent): void {
  if (event.key === "Escape" && props.detail) {
    void props.client.widgets.closePopover();
  }
}

onMounted(async () => {
  window.addEventListener("keydown", handleKeydown);
  liveSync = createUsageLiveSync({
    onHello: () => {
      if (disposed) return;
      for (const [engineCode, label] of Object.entries(selectedQuotaByEngine)) {
        if (label) {
          liveSync?.publishPoolSelect(engineCode, label);
        }
      }
      if (overview.value) {
        liveSync?.publishOverview(overview.value);
      }
      if (quotas.value) {
        liveSync?.publishQuotas(quotas.value);
      }
    },
    onOverview: (nextOverview) => {
      if (!disposed && canReadUsage.value) {
        overview.value = nextOverview;
        loadFailed.value = false;
        loading.value = false;
      }
    },
    onQuotas: (nextQuotas) => {
      if (!disposed && canReadUsage.value && shouldAcceptIncomingQuotas(quotas.value, nextQuotas)) {
        quotas.value = nextQuotas;
        loadFailed.value = false;
        loading.value = false;
      }
    },
    onPoolSelect: (engineCode, fullLabel) => {
      if (!disposed) {
        selectedQuotaByEngine[engineCode] = fullLabel;
      }
    },
  });
  liveSync.announceHello();
  countdownTimer = setInterval(() => {
    nowMs.value = Date.now();
  }, 1_000);
  autoRefreshTimer = setInterval(() => {
    if (!document.hidden && !refreshing.value) {
      void fetchSnapshot(false);
    }
  }, 60_000);
  stopVisibility = props.client.widgets.onVisibilityChange((visible) => {
    if (visible) {
      void fetchSnapshot(false);
    }
  });
  stopInvalidation = props.client.on("data-invalidated", (rawEvent) => {
    const resource = Reflect.get(Object(rawEvent), "resource");
    if (typeof resource === "string" && resource.startsWith("ai.")) {
      void fetchSnapshot(false);
    }
  });
  await fetchSnapshot(false);
});

onBeforeUnmount(() => {
  disposed = true;
  if (countdownTimer !== undefined) {
    clearInterval(countdownTimer);
  }
  if (autoRefreshTimer !== undefined) {
    clearInterval(autoRefreshTimer);
  }
  liveSync?.close();
  liveSync = undefined;
  stopVisibility?.();
  stopInvalidation?.();
  window.removeEventListener("keydown", handleKeydown);
});
</script>

<template>
  <main class="ai-usage-widget" :class="{ detail }" data-testid="ai-usage-widget">
    <div v-if="loading" class="widget-status">
      <AppLoadingState size="sm" :text="t('widget.syncing')" />
    </div>
    <div v-else-if="!canReadUsage" class="widget-status">
      <EmptyState compact icon="lucide:shield-off" :title="t('widget.noPermission')" />
    </div>
    <div v-else-if="loadFailed && !overview && !quotas" class="widget-status">
      <EmptyState compact icon="lucide:cloud-off" :title="t('widget.unavailable')" />
    </div>

    <template v-else>
      <section v-if="canReadCliQuotas && engineCards.length > 0" class="widget-gauges-grid">
        <article
          v-for="{ engine, gauge } in engineCards"
          :key="engine.engine"
          class="widget-gauge-card"
          :data-testid="`widget-cli-${engine.engine}`"
        >
          <header class="gauge-card-head">
            <span class="gauge-engine-name">
              <Terminal v-if="engine.engine === 'agy'" :size="12" />
              <Cpu v-else :size="12" />
              <strong>{{ gauge.shortEngineName }}</strong>
            </span>
            <button
              v-if="gauge.canSwitch"
              type="button"
              class="gauge-cycle-btn tabular-nums"
              :data-testid="`widget-cli-cycle-${engine.engine}`"
              :aria-description="
                t('widget.cyclePoolDesc', {
                  engine: gauge.shortEngineName,
                  current: gauge.activeIndex + 1,
                  total: gauge.options.length,
                })
              "
              @click.stop="stepEngineQuota(engine, gauge, 1)"
            >
              <span>{{ gauge.activeIndex + 1 }}/{{ gauge.options.length }}</span>
              <Repeat :size="10" />
            </button>
            <small v-else-if="gauge.normalizedAccountType" class="gauge-plan-tag">
              {{ gauge.normalizedAccountType }}
            </small>
          </header>

          <button
            type="button"
            class="gauge-dial-trigger"
            :aria-label="
              t('widget.viewEngineQuotaAria', {
                engine: engine.displayName,
                caption: gauge.caption,
              })
            "
            :aria-description="gauge.resetTooltip"
            @click="handleCardActivate('cli')"
          >
            <QuotaGaugeDial
              :aria-label="`${engine.displayName} ${gauge.caption}`"
              :compass-tone="gauge.compassTone"
              :fill-percent="gauge.ringFillPercent"
              :inactive="gauge.inactive"
              :percent="gauge.percent"
              :size="detail ? 'detail' : 'compact'"
              :sublabel="t('cli.actualRemaining')"
              :tone="gauge.tone"
              :value-text="gauge.valueText"
            />
          </button>

          <div
            class="gauge-reset-line tabular-nums"
            :data-tone="gauge.compassTone"
            :data-testid="`widget-cli-reset-${engine.engine}`"
          >
            <i class="pace-dot" aria-hidden="true" />
            <span>{{ gauge.resetSummaryLine }}</span>
          </div>

          <div
            v-if="gauge.canSwitch"
            class="gauge-stepper"
            role="group"
            :aria-label="t('widget.poolSwitchGroupAria', { engine: gauge.shortEngineName })"
            :data-testid="`widget-quota-stepper-${engine.engine}`"
          >
            <button
              type="button"
              class="gauge-step-arrow"
              :data-testid="`widget-cli-prev-${engine.engine}`"
              :aria-label="t('widget.prevPoolAria')"
              @click.stop="stepEngineQuota(engine, gauge, -1)"
            >
              <ChevronLeft :size="12" />
            </button>
            <button
              type="button"
              class="gauge-step-current"
              :data-tone="gauge.compassTone"
              :data-testid="`widget-cli-active-${engine.engine}`"
              :aria-description="t('widget.clickNextPoolDesc', { caption: gauge.caption })"
              @click.stop="stepEngineQuota(engine, gauge, 1)"
            >
              {{ gauge.options[gauge.activeIndex]?.shortLabel ?? gauge.caption }}
            </button>
            <button
              type="button"
              class="gauge-step-arrow"
              :data-testid="`widget-cli-next-${engine.engine}`"
              :aria-label="t('widget.nextPoolAria')"
              @click.stop="stepEngineQuota(engine, gauge, 1)"
            >
              <ChevronRight :size="12" />
            </button>
          </div>
          <div v-else class="gauge-single-caption">
            {{ gauge.caption }}
          </div>
        </article>
      </section>

      <section class="widget-numeric-bar" :aria-label="t('widget.billingBarAria')">
        <button
          type="button"
          class="numeric-kpi-group"
          :aria-description="t('widget.viewBillingDesc')"
          @click="handleCardActivate('usage')"
        >
          <div class="numeric-kpi-cell" data-testid="widget-today-amount">
            <span class="numeric-kpi-label">{{ t("widget.todayApi") }}</span>
            <span v-if="!canReadCosts" class="numeric-kpi-muted">{{
              t("common.noPermission")
            }}</span>
            <div v-else class="numeric-kpi-figures tabular-nums">
              <span
                v-for="item in todayFigures"
                :key="item.currency || 'zero'"
                class="numeric-figure"
              >
                <small v-if="item.currency">{{ item.currency }}</small>
                <strong>{{ item.amount }}</strong>
              </span>
            </div>
          </div>

          <div class="numeric-kpi-cell split-left" data-testid="widget-total-amount">
            <span class="numeric-kpi-label">{{ t("widget.totalApi") }}</span>
            <span v-if="!canReadCosts" class="numeric-kpi-muted">{{
              t("common.noPermission")
            }}</span>
            <div v-else class="numeric-kpi-figures tabular-nums">
              <span
                v-for="item in allTimeFigures"
                :key="item.currency || 'zero'"
                class="numeric-figure"
              >
                <small v-if="item.currency">{{ item.currency }}</small>
                <strong>{{ item.amount }}</strong>
              </span>
            </div>
          </div>
        </button>

        <div class="widget-inline-actions">
          <button
            type="button"
            class="widget-icon-btn"
            data-testid="widget-refresh"
            :disabled="loading || refreshing"
            :aria-label="t('widget.refreshAria')"
            @click.stop="fetchSnapshot(true)"
          >
            <RefreshCw :size="14" :class="{ spinning: refreshing }" />
          </button>
          <button
            type="button"
            class="widget-icon-btn"
            data-testid="widget-open-app"
            :aria-label="t('widget.openAppAria')"
            @click.stop="openMainApp('usage')"
          >
            <ExternalLink :size="14" />
          </button>
        </div>
      </section>

      <section v-if="detail && canReadCliQuotas && engineCards.length > 0" class="detail-breakdown">
        <article
          v-for="{ engine, gauge } in engineCards"
          :key="`detail-${engine.engine}`"
          class="detail-engine-block"
        >
          <header class="detail-engine-head">
            <strong>{{ engine.displayName }}</strong>
            <small class="tabular-nums">
              <template v-if="gauge.normalizedAccountType">
                {{ gauge.normalizedAccountType }} ·
              </template>
              {{ engine.version ?? t("cli.status.notReady") }}
            </small>
          </header>

          <div v-if="gauge.options.length > 0" class="detail-quota-rows">
            <button
              v-for="(opt, idx) in gauge.options"
              :key="opt.fullLabel"
              type="button"
              class="detail-quota-row"
              :class="{ selected: idx === gauge.activeIndex }"
              @click="selectEngineQuota(engine.engine, opt.fullLabel)"
            >
              <span class="detail-quota-name">
                <span>{{ opt.fullLabel }}</span>
                <small class="detail-pace-pill" :data-tone="opt.compassTone">
                  <i aria-hidden="true" />{{ opt.paceLabel }}
                </small>
              </span>
              <span class="detail-quota-meta tabular-nums">
                <strong :data-tone="opt.compassTone">{{ opt.percentText }}</strong>
                <small v-if="opt.countdownFull">
                  {{ t("cli.untilReset", { time: opt.countdownFull }) }}
                </small>
                <small v-else-if="opt.resetsAt">
                  {{ t("widget.resetAtTime", { time: formatChinaTimeCompact(opt.resetsAt) }) }}
                </small>
              </span>
            </button>
          </div>
          <p v-else class="detail-empty-note">{{ gauge.caption }}</p>
        </article>

        <footer v-if="overview" class="detail-footer tabular-nums">
          <span>
            {{
              t("widget.footerSummary", {
                datePrefix: overview.todayDate ? `${overview.todayDate} · ` : "",
                today: formatGroupedDecimal(overview.today?.requestCount ?? "0"),
                total: formatGroupedDecimal(overview.allTime?.requestCount ?? "0"),
              })
            }}
          </span>
        </footer>
      </section>
    </template>
  </main>
</template>

<style scoped>
:global(html:has(.ai-usage-widget)),
:global(body:has(.ai-usage-widget)),
:global(#app:has(.ai-usage-widget)) {
  width: 100%;
  height: 100%;
  margin: 0;
  padding: 0;
  overflow: hidden;
  background: transparent;
}
.ai-usage-widget {
  container-type: inline-size;
  box-sizing: border-box;
  display: flex;
  flex-direction: column;
  gap: 5px;
  width: 100%;
  height: 100%;
  padding: 2px 8px 8px;
  color: var(--text);
  font: 12px/1.3 var(--font-sans);
  font-variant-numeric: tabular-nums;
}
.ai-usage-widget.detail {
  padding: 8px 12px 12px;
  gap: 10px;
  overflow-y: auto;
}
.widget-status {
  flex: 1;
  min-height: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  color: var(--text-muted);
  text-align: center;
}
.widget-gauges-grid {
  flex: 1;
  min-height: 0;
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 6px;
}
.ai-usage-widget.detail .widget-gauges-grid {
  flex: none;
  min-height: 176px;
}
.widget-gauge-card {
  min-width: 0;
  min-height: 0;
  overflow: hidden;
  display: grid;
  grid-template-rows: 16px minmax(0, 1fr) 15px 17px;
  align-items: center;
  gap: 2px;
  padding: 5px 6px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--control);
}
.gauge-card-head {
  width: 100%;
  min-width: 0;
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 3px;
  height: 16px;
}
.gauge-engine-name {
  flex: 1;
  min-width: 0;
  display: inline-flex;
  align-items: center;
  gap: 3px;
  color: var(--text-strong);
}
.gauge-engine-name > svg {
  color: var(--accent);
  flex: none;
}
.gauge-engine-name strong {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: 11px;
  font-weight: 600;
}
.gauge-plan-tag {
  flex: none;
  padding: 0 4px;
  height: 15px;
  display: inline-flex;
  align-items: center;
  border-radius: 999px;
  background: var(--surface-subtle, transparent);
  color: var(--text-muted);
  font-size: 10px;
  font-weight: 500;
  line-height: 1;
}
.gauge-cycle-btn {
  height: 16px;
  flex: none;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 2px;
  padding: 0 4px;
  border: 1px solid var(--border);
  border-radius: 999px;
  background: var(--surface, transparent);
  color: var(--text-muted);
  font: inherit;
  font-size: 10px;
  line-height: 1;
  cursor: pointer;
}
.gauge-cycle-btn:hover {
  background: var(--control-hover);
  color: var(--text-strong);
  border-color: var(--accent);
}
.gauge-cycle-btn > svg {
  display: block;
  flex: none;
}
.gauge-dial-trigger {
  container-type: size;
  width: 100%;
  height: 100%;
  min-height: 0;
  overflow: hidden;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 2px 0;
  border: 0;
  border-radius: 4px;
  background: transparent;
  color: inherit;
  cursor: pointer;
}
.gauge-dial-trigger:hover {
  background: var(--control-hover);
}
.gauge-dial-trigger:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: -2px;
}
.gauge-reset-line {
  --tone-color: var(--compass-green);
  width: 100%;
  height: 15px;
  min-width: 0;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 4px;
  padding: 0 3px;
  color: var(--text-muted);
  font-size: 10px;
  line-height: 1;
}
.gauge-reset-line > span {
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.pace-dot {
  width: 6px;
  height: 6px;
  flex: none;
  border-radius: 50%;
  background: var(--tone-color);
}
.gauge-reset-line[data-tone="cyan"],
.gauge-step-current[data-tone="cyan"],
.detail-pace-pill[data-tone="cyan"],
.detail-quota-meta strong[data-tone="cyan"] {
  --tone-color: var(--compass-cyan);
}
.gauge-reset-line[data-tone="green"],
.gauge-step-current[data-tone="green"],
.detail-pace-pill[data-tone="green"],
.detail-quota-meta strong[data-tone="green"] {
  --tone-color: var(--compass-green);
}
.gauge-reset-line[data-tone="blue"],
.gauge-step-current[data-tone="blue"],
.detail-pace-pill[data-tone="blue"],
.detail-quota-meta strong[data-tone="blue"] {
  --tone-color: var(--compass-blue);
}
.gauge-reset-line[data-tone="yellow"],
.gauge-step-current[data-tone="yellow"],
.detail-pace-pill[data-tone="yellow"],
.detail-quota-meta strong[data-tone="yellow"] {
  --tone-color: var(--compass-yellow);
}
.gauge-reset-line[data-tone="orange"],
.gauge-step-current[data-tone="orange"],
.detail-pace-pill[data-tone="orange"],
.detail-quota-meta strong[data-tone="orange"] {
  --tone-color: var(--compass-orange);
}
.gauge-reset-line[data-tone="red"],
.gauge-step-current[data-tone="red"],
.detail-pace-pill[data-tone="red"],
.detail-quota-meta strong[data-tone="red"] {
  --tone-color: var(--compass-red);
}
.gauge-reset-line[data-tone="neutral"],
.gauge-step-current[data-tone="neutral"],
.detail-pace-pill[data-tone="neutral"],
.detail-quota-meta strong[data-tone="neutral"] {
  --tone-color: var(--compass-neutral);
}
.gauge-stepper {
  width: 100%;
  height: 17px;
  min-width: 0;
  display: grid;
  grid-template-columns: 15px minmax(0, 1fr) 15px;
  align-items: center;
  gap: 1px;
}
.gauge-step-arrow {
  width: 15px;
  height: 16px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 0;
  border: 0;
  border-radius: 4px;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
}
.gauge-step-arrow:hover {
  background: var(--control-hover);
  color: var(--text-strong);
}
.gauge-step-arrow > svg {
  display: block;
  flex: none;
}
.gauge-step-current {
  --tone-color: var(--accent);
  width: 100%;
  height: 16px;
  min-width: 0;
  display: block;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  padding: 0 3px;
  border: 1px solid var(--border-strong);
  border-color: color-mix(in srgb, var(--tone-color) 38%, var(--border));
  border-radius: 4px;
  background: var(--surface-subtle);
  background: color-mix(in srgb, var(--tone-color) 12%, transparent);
  color: var(--text-strong);
  font: inherit;
  font-size: 10px;
  font-weight: 600;
  line-height: 14px;
  text-align: center;
  cursor: pointer;
}
.gauge-step-current:hover {
  background: var(--control-hover);
  background: color-mix(in srgb, var(--tone-color) 20%, transparent);
}
.gauge-single-caption {
  width: 100%;
  height: 17px;
  display: flex;
  align-items: center;
  justify-content: center;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: var(--text-muted);
  font-size: 10px;
  line-height: 1;
  text-align: center;
}

.widget-numeric-bar {
  flex: none;
  display: flex;
  align-items: center;
  gap: 4px;
  padding: 4px 7px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--control);
}
.numeric-kpi-group {
  flex: 1;
  min-width: 0;
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  align-items: center;
  gap: 0;
  padding: 1px 2px;
  border: 0;
  border-radius: 4px;
  background: transparent;
  color: inherit;
  font: inherit;
  text-align: left;
  cursor: pointer;
}
.numeric-kpi-group:hover {
  background: var(--control-hover);
}
.numeric-kpi-cell {
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 1px;
  padding-right: 6px;
}
.numeric-kpi-cell.split-left {
  border-left: 1px solid var(--border);
  padding-left: 8px;
  padding-right: 0;
}
.numeric-kpi-label {
  color: var(--text-muted);
  font-size: 10px;
  line-height: 1.15;
  white-space: nowrap;
}
.numeric-kpi-muted {
  color: var(--text-muted);
  font-size: 11px;
}
.numeric-kpi-figures {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  gap: 1px 5px;
  line-height: 1.15;
}
.numeric-figure {
  min-width: 0;
  display: inline-flex;
  align-items: baseline;
  gap: 2px;
  white-space: nowrap;
}
.numeric-figure small {
  color: var(--text-muted);
  font-size: 10px;
  font-weight: 600;
}
.numeric-figure strong {
  overflow: hidden;
  text-overflow: ellipsis;
  color: var(--text-strong);
  font-size: 12px;
  font-weight: 700;
  letter-spacing: -0.01em;
}
.ai-usage-widget.detail .numeric-figure strong {
  font-size: 15px;
}
.widget-inline-actions {
  flex: none;
  display: inline-flex;
  align-items: center;
  gap: 2px;
}
.widget-icon-btn {
  width: 24px;
  height: 24px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 0;
  border: 0;
  border-radius: 4px;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
}
.widget-icon-btn:hover:not(:disabled) {
  background: var(--control-hover);
  color: var(--text-strong);
}
.widget-icon-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}
.widget-icon-btn > svg {
  display: block;
  flex: none;
}

.detail-breakdown {
  display: flex;
  flex-direction: column;
  gap: 8px;
}
.detail-engine-block {
  display: flex;
  flex-direction: column;
  gap: 5px;
  padding: 8px 10px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--control);
}
.detail-engine-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}
.detail-engine-head strong {
  color: var(--text-strong);
  font-size: 12px;
}
.detail-engine-head small {
  color: var(--text-muted);
  font-size: 11px;
}
.detail-quota-rows {
  display: flex;
  flex-direction: column;
  gap: 4px;
}
.detail-quota-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding: 5px 8px;
  border: 1px solid transparent;
  border-radius: 4px;
  background: transparent;
  color: inherit;
  font: inherit;
  text-align: left;
  cursor: pointer;
}
.detail-quota-row:hover {
  background: var(--control-hover);
}
.detail-quota-row.selected {
  border-color: color-mix(in srgb, var(--accent) 45%, var(--border));
  background: color-mix(in srgb, var(--accent) 10%, transparent);
}
.detail-quota-name {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  color: var(--text);
  font-size: 12px;
}
.detail-pace-pill {
  --tone-color: var(--compass-green);
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 1px 6px;
  border-radius: 999px;
  background: color-mix(in srgb, var(--tone-color) 14%, transparent);
  color: var(--tone-color);
  font-size: 11px;
  font-weight: 600;
}
.detail-pace-pill > i {
  width: 5px;
  height: 5px;
  border-radius: 50%;
  background: var(--tone-color);
}
.detail-quota-meta {
  display: inline-flex;
  align-items: baseline;
  gap: 6px;
}
.detail-quota-meta strong {
  --tone-color: var(--text-strong);
  color: var(--tone-color);
  font-size: 12px;
}
.detail-quota-meta small {
  color: var(--text-muted);
  font-size: 11px;
}
.detail-empty-note {
  margin: 0;
  color: var(--text-muted);
  font-size: 11px;
}
.detail-footer {
  padding-top: 4px;
  border-top: 1px solid var(--border);
  color: var(--text-muted);
  font-size: 11px;
  text-align: right;
}

@container (max-width: 235px) {
  .widget-gauge-card {
    padding: 4px 5px;
  }
  .gauge-plan-tag {
    display: none;
  }
  .numeric-figure strong {
    font-size: 12px;
  }
}

@keyframes widget-spin {
  to {
    transform: rotate(360deg);
  }
}
.spinning {
  animation: widget-spin 800ms linear infinite;
}
@media (prefers-reduced-motion: reduce) {
  .spinning {
    animation: none !important;
  }
}
</style>
