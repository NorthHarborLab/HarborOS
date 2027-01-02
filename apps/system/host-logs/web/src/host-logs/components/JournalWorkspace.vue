<script setup lang="ts">
import { AppLoadingState, EmptyState, type AppFeedbackController } from "@mistyberry/desktop-sdk";
import { RefreshCw, Search } from "lucide-vue-next";
import { computed, onMounted, ref, watch } from "vue";
import type { LogsApi } from "../api";
import { getPriorities, getRanges } from "../definitions/constants";
import type { LogFilters } from "../definitions/types";
import { t } from "../i18n";
import { downloadLogs } from "../journal";
import { useJournal } from "../useJournal";
import JournalEntry from "./JournalEntry.vue";

const props = defineProps<{
  logs: LogsApi["logs"];
  feedback: AppFeedbackController;
}>();
const emit = defineEmits<{
  "update:canExport": [canExport: boolean];
  "update:connected": [connected: boolean];
}>();

const filters = defineModel<LogFilters>({ required: true });
const liveModel = defineModel<boolean>("live", { default: false });

const draft = ref(filters.value.search);
const stream = ref<HTMLElement>();
const { sources, units, result, busy, live, queryError, refresh, query } = useJournal(
  props.logs,
  filters,
  {
    onError: (error, fallback) => {
      void props.feedback.notifyError(error, fallback);
    },
    onNotice: (msg) => {
      void props.feedback.tip.warning(msg);
    },
  },
);

const priorities = computed(() => getPriorities());
const ranges = computed(() => getRanges());

watch(
  liveModel,
  (next) => {
    if (live.value !== next) live.value = next;
  },
  { immediate: true },
);
watch(live, (next) => {
  if (liveModel.value !== next) liveModel.value = next;
});
watch(
  () => Boolean(result.value?.items.length),
  (canExport) => emit("update:canExport", canExport),
  { immediate: true },
);
watch(
  () => sources.value?.hostAgentConnected === true,
  (connected) => emit("update:connected", connected),
  { immediate: true },
);

function search() {
  const value = draft.value.trim();
  if (filters.value.search === value) void query();
  else filters.value = { ...filters.value, search: value };
}

function exportLogs() {
  if (result.value?.items.length) {
    downloadLogs(result.value.items);
  }
}

watch(filters, () => {
  draft.value = filters.value.search;
  if (stream.value) stream.value.scrollTop = 0;
});

onMounted(refresh);

defineExpose({
  refresh,
  exportLogs,
});
</script>

<template>
  <section class="journal" :aria-label="t('journalAriaLabel')">
    <form class="filters" @submit.prevent="search">
      <select v-model="filters.unit" :aria-label="t('unitAriaLabel')">
        <option value="">{{ t("allUnits") }}</option>
        <option v-for="unit in units" :key="unit" :value="unit">{{ unit }}</option>
      </select>
      <select v-model="filters.priority" :aria-label="t('priorityAriaLabel')">
        <option v-for="(label, value) in priorities" :key="value" :value="value">
          {{ label }}
        </option>
      </select>
      <select v-model="filters.sinceMinutes" :aria-label="t('rangeAriaLabel')">
        <option v-for="[minutes, label] in ranges" :key="minutes" :value="minutes">
          {{ label }}
        </option>
      </select>
      <input
        v-model="draft"
        type="search"
        :aria-label="t('keywordPlaceholder')"
        :placeholder="t('keywordPlaceholder')"
        @search="!draft && filters.search && search()"
      />
      <button class="button primary" type="submit"><Search :size="14" />{{ t("queryBtn") }}</button>
      <button
        class="button"
        type="button"
        :disabled="busy"
        :aria-label="t('refreshLogsAria')"
        @click="refresh"
      >
        <RefreshCw :size="14" />
      </button>
    </form>

    <div ref="stream" class="stream" :aria-busy="busy">
      <AppLoadingState v-if="busy && !result?.items.length" :text="t('queryingLogs')" />
      <div v-else-if="!result?.items.length" class="empty">
        <EmptyState
          icon="lucide:scroll-text"
          :title="queryError ? t('retryFilterHint') : t('noMatchingLogs')"
        />
      </div>
      <template v-else>
        <div class="log-line log-head">
          <span></span>
          <span>{{ t("colTime") }}</span>
          <span class="level-title">{{ t("colPriority") }}</span>
          <span>{{ t("colUnit") }}</span>
          <span>{{ t("colProcess") }}</span>
          <span>{{ t("colMessage") }}</span>
        </div>
        <JournalEntry
          v-for="(item, index) in result.items"
          :key="item.cursor || index"
          :item="item"
        />
      </template>
    </div>

    <footer class="status">
      <span v-if="sources">{{
        sources.hostAgentConnected ? t("agentConnected") : t("agentOffline")
      }}</span>
      <span v-if="result">{{ t("returnedCount", { count: result.totalReturned }) }}</span>
      <span v-if="filters.search" class="applied">{{
        t("searchApplied", { search: filters.search })
      }}</span>
      <span class="tracking" :class="{ running: live && !queryError }">{{
        live && queryError
          ? t("trackingRetry")
          : live
            ? t("liveTrackingActive")
            : t("manualRefreshMode")
      }}</span>
    </footer>
  </section>
</template>
