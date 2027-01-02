<script setup lang="ts">
import {
  AppLoadingState,
  useAppFeedback,
  useAppLoading,
  type AppFeedbackController,
  type DesktopAuditFieldName,
  type DesktopAuditKind,
  type DesktopAuditStats,
} from "@mistyberry/desktop-sdk";
import { Filter, RefreshCw } from "lucide-vue-next";
import { computed, defineAsyncComponent, onBeforeUnmount, ref, shallowRef, watch } from "vue";
import { errorMessage, errorStatus } from "../api";
import {
  auditChart,
  auditDrillFilters,
  auditFilterChips,
  auditKpis,
  getDistributions,
  getRankings,
  type AuditChart,
  type AuditDimension,
} from "../definitions/analytics";
import { emptyAuditFilters, toAuditFilters } from "../definitions/filters";
import { auditKindTitle } from "../definitions/tabs";
import type { AuditFilterDraft } from "../definitions/types";
import { t } from "../i18n";
import type { AuditDesktopClient } from "../useAuditManagement";
import AuditFilterDialog from "./AuditFilterDialog.vue";

const AuditChartCanvas = defineAsyncComponent(() => import("./AuditChartCanvas.vue"));
const props = defineProps<{
  client: AuditDesktopClient;
  kind: DesktopAuditKind;
  canSwitch: boolean;
  feedback?: AppFeedbackController;
}>();
const emit = defineEmits<{
  "update:kind": [kind: DesktopAuditKind];
  drillDown: [kind: DesktopAuditKind, filters: AuditFilterDraft];
  revokeRead: [kind: DesktopAuditKind];
}>();

const feedback = props.feedback ?? useAppFeedback(props.client);
const statsLoading = useAppLoading({ delayMs: 100 });

const kinds = ["person", "system"] as const;
const readableFields = shallowRef<DesktopAuditFieldName[]>([]);
const stats = shallowRef<DesktopAuditStats>();
const loading = ref(false);
const filterOpen = ref(false);
const filters = ref(emptyAuditFilters());
const days = ref(30);
const distribution = ref<AuditDimension>("category");
const ranking = ref<AuditDimension>("operation");
const chips = computed(() => auditFilterChips(filters.value));
const preset = computed(() => (filters.value.from || filters.value.to ? undefined : days.value));
const kpis = computed(() => (stats.value ? auditKpis(stats.value, props.kind) : []));
const cards = computed(() => {
  const data = stats.value;
  if (!data) return [];
  const distributions = getDistributions();
  const rankings = getRankings();
  return [
    {
      id: "trend",
      title: t("analytics.trendTitle"),
      model: auditChart(data, "occurredAtUtc"),
      choices: [] as ReadonlyArray<{ field: AuditDimension; label: string }>,
      active: undefined,
    },
    {
      id: "distribution",
      title: t("analytics.distributionTitle"),
      model: auditChart(data, distribution.value),
      choices: distributions,
      active: distribution.value,
    },
    {
      id: "services",
      title: t("analytics.servicesTitle"),
      model: auditChart(data, "sourceService"),
      choices: [] as ReadonlyArray<{ field: AuditDimension; label: string }>,
      active: undefined,
    },
    {
      id: "ranking",
      title: t("analytics.rankingTitle"),
      model: auditChart(data, ranking.value),
      choices: rankings.filter((choice) => choice.field !== "actorId" || props.kind === "person"),
      active: ranking.value,
    },
  ];
});

let requestId = 0;
watch(
  () => props.kind,
  () => {
    filters.value = emptyAuditFilters();
    filterOpen.value = false;
    readableFields.value = [];
    distribution.value = "category";
    ranking.value = "operation";
    void refresh();
  },
  { immediate: true },
);
onBeforeUnmount(() => {
  requestId++;
});

async function refresh(): Promise<void> {
  const id = ++requestId;
  const kind = props.kind;
  stats.value = undefined;
  loading.value = true;
  const release = statsLoading.start(t("analytics.loading"));
  try {
    const data = await props.client.audit.stats({
      ...toAuditFilters(filters.value),
      kind,
      windowDays: days.value,
    });
    if (id !== requestId) return;
    readableFields.value = data.readableFields;
    const removed = chips.value.filter(
      ({ key }) =>
        !data.readableFields.includes(key === "from" || key === "to" ? "occurredAtUtc" : key),
    );
    if (removed.length) {
      for (const { key } of removed) filters.value[key] = "";
      return refresh();
    }
    stats.value = data;
  } catch (caught) {
    if (id !== requestId) return;
    if (errorStatus(caught) === 403) {
      readableFields.value = [];
      filters.value = emptyAuditFilters();
      emit("revokeRead", kind);
    } else {
      void feedback.tip.error(errorMessage(caught));
    }
  } finally {
    release();
    if (id === requestId) loading.value = false;
  }
}

function apply(value: AuditFilterDraft) {
  filters.value = value;
  filterOpen.value = false;
  void refresh();
}
function chooseDays(value: number) {
  days.value = value;
  apply({ ...filters.value, from: "", to: "" });
}
function chooseDimension(field: AuditDimension) {
  if (field === "category" || field === "outcome") distribution.value = field;
  else ranking.value = field;
}
function select(model: AuditChart | string, index: number) {
  if (!stats.value || typeof model === "string") return;
  const draft = auditDrillFilters(stats.value, filters.value, model, index);
  if (draft) emit("drillDown", props.kind, draft);
}
</script>

<template>
  <section class="audit-analytics" data-testid="audit-analytics-panel" :aria-busy="loading">
    <div class="stats-toolbar">
      <div
        v-if="canSwitch"
        class="stats-options"
        role="group"
        :aria-label="t('analytics.kindGroupAria')"
      >
        <button
          v-for="item in kinds"
          :key="item"
          type="button"
          class="button"
          :data-testid="'audit-stats-kind-' + item"
          :aria-pressed="kind === item"
          @click="emit('update:kind', item)"
        >
          {{ auditKindTitle(item) }}
        </button>
      </div>
      <strong v-else :data-testid="'audit-stats-kind-' + kind">{{ auditKindTitle(kind) }}</strong>
      <div class="stats-options" role="group" :aria-label="t('analytics.timeGroupAria')">
        <button
          v-for="day in [7, 30, 90]"
          :key="day"
          class="button"
          type="button"
          :aria-pressed="preset === day"
          :data-testid="'audit-stats-window-' + day"
          @click="chooseDays(day)"
        >
          {{ t("analytics.recentDays", { days: day }) }}
        </button>
      </div>
      <div class="stats-actions">
        <button
          type="button"
          class="button"
          data-testid="open-audit-stats-filter"
          :disabled="loading || !readableFields.length"
          :aria-pressed="chips.length > 0"
          @click="filterOpen = true"
        >
          <Filter :size="14" />{{ t("common.filter") }}
        </button>
        <button
          type="button"
          class="button"
          data-testid="refresh-audit-stats"
          :disabled="loading"
          @click="refresh"
        >
          <RefreshCw :size="14" />{{ t("common.refresh") }}
        </button>
      </div>
    </div>
    <div v-if="chips.length" class="stats-chips">
      <span v-for="chip in chips" :key="chip.key">{{ chip.label }} · {{ chip.value }}</span>
      <button type="button" class="button" @click="apply(emptyAuditFilters())">
        {{ t("common.clearFilter") }}
      </button>
    </div>
    <AppLoadingState
      v-if="statsLoading.visible.value && !stats"
      :text="t('analytics.loading')"
      :min-height="240"
    />
    <template v-else-if="stats">
      <div class="stats-kpis">
        <article
          v-for="kpi in kpis"
          :key="kpi.id"
          :data-testid="'audit-kpi-' + kpi.id"
          class="stats-kpi"
        >
          <span>{{ kpi.label }}</span>
          <strong>{{ kpi.value }}</strong>
          <small>{{ kpi.caption }}</small>
        </article>
      </div>
      <div class="stats-grid">
        <article
          v-for="card in cards"
          :key="card.id"
          class="stats-card"
          :data-testid="'audit-chart-' + card.id"
        >
          <header>
            <h2>{{ card.title }}</h2>
            <div
              v-if="card.choices.length"
              class="stats-options"
              role="group"
              :aria-label="card.title"
            >
              <button
                v-for="choice in card.choices"
                :key="choice.field"
                type="button"
                class="button"
                :aria-pressed="card.active === choice.field"
                @click="chooseDimension(choice.field)"
              >
                {{ choice.label }}
              </button>
            </div>
            <small v-else-if="card.id === 'trend'">{{ t("analytics.beijingTime") }}</small>
          </header>
          <div v-if="typeof card.model === 'string'" class="stats-placeholder">
            {{ card.model }}
          </div>
          <AuditChartCanvas
            v-else
            :title="card.title"
            :model="card.model"
            @select-index="select(card.model, $event)"
          />
        </article>
      </div>
    </template>
    <AuditFilterDialog
      :key="kind"
      :readable-fields="readableFields"
      :open="filterOpen"
      :value="filters"
      @cancel="filterOpen = false"
      @apply="apply"
    />
  </section>
</template>

<style scoped>
.audit-analytics {
  flex: 1 1 auto;
  min-height: 0;
  overflow: auto;
  padding: 12px;
  background: var(--canvas);
  font-size: 13px;
  font-variant-numeric: tabular-nums;
  container-type: inline-size;
}
.stats-toolbar,
.stats-actions,
.stats-options,
.stats-chips,
.stats-card header {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 8px;
}
.stats-toolbar {
  gap: 12px;
}
.stats-actions {
  margin-left: auto;
}
.stats-options {
  gap: 4px;
}
.stats-options .button {
  font-size: 12px;
  min-height: 30px;
}
.button[aria-pressed="true"] {
  color: var(--accent-text);
  background: var(--accent-soft);
  border-color: var(--accent-border);
  font-weight: 600;
}
.stats-chips {
  margin-top: 8px;
}
.stats-chips span {
  font-size: 12px;
  overflow-wrap: anywhere;
  color: var(--accent-text);
  background: var(--accent-soft);
  border-radius: 4px;
  padding: 4px 8px;
}
.stats-kpis,
.stats-grid {
  display: grid;
  gap: 12px;
  margin-top: 12px;
  grid-template-columns: repeat(5, minmax(0, 1fr));
}
.stats-grid {
  grid-template-columns: repeat(2, minmax(0, 1fr));
}
.stats-kpi,
.stats-card {
  background: var(--surface);
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 12px;
  min-width: 0;
}
.stats-kpi {
  display: grid;
  align-content: start;
  gap: 4px;
}
.stats-kpi strong {
  font-size: 20px;
  line-height: 26px;
  color: var(--text-strong);
  white-space: nowrap;
}
.stats-kpi[data-testid="audit-kpi-succeeded"] strong {
  color: var(--success);
}
.stats-kpi[data-testid="audit-kpi-failed"] strong {
  color: var(--danger);
}
.stats-kpi[data-testid="audit-kpi-denied"] strong {
  color: var(--warning);
}
small,
.stats-placeholder {
  font-size: 12px;
  color: var(--text-muted);
}
.stats-card {
  display: flex;
  flex-direction: column;
  gap: 8px;
}
.stats-card header {
  min-height: 32px;
  justify-content: space-between;
}
.stats-card h2 {
  margin: 0;
  font-size: 14px;
  font-weight: 600;
  color: var(--text-strong);
}
.audit-canvas,
.stats-placeholder {
  height: 224px;
  min-width: 0;
  width: 100%;
  margin-top: auto;
}
.stats-placeholder {
  display: grid;
  place-items: center;
}
@container (max-width: 880px) {
  .stats-grid {
    grid-template-columns: minmax(0, 1fr);
  }
}
@container (max-width: 660px) {
  .stats-kpis {
    grid-template-columns: repeat(auto-fit, minmax(128px, 1fr));
  }
}
</style>
