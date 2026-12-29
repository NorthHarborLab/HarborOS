import type {
  DesktopHostLogs,
  DesktopHostLogQueryResult,
  DesktopHostLogSources,
} from "@harbor/desktop-sdk";
import { computed, onScopeDispose, ref, shallowRef, watch, type Ref } from "vue";
import { errorMessage } from "./api";
import { pollInterval } from "./definitions/constants";
import type { LogFilters } from "./definitions/types";
import { t } from "./i18n";
import { buildQuery } from "./journal";

export interface UseJournalOptions {
  onError?: (error: unknown, fallbackMessage: string) => void;
  onNotice?: (message: string) => void;
}

export function useJournal(
  logs: Pick<DesktopHostLogs, "sources" | "query">,
  filters: Ref<LogFilters>,
  options: UseJournalOptions = {},
) {
  const sources = shallowRef<DesktopHostLogSources>();
  const result = shallowRef<DesktopHostLogQueryResult>();
  const sourceError = ref("");
  const queryError = ref("");
  const busy = ref(false);
  const live = ref(false);
  const units = computed(() => {
    const names = new Set(sources.value?.units);
    if (filters.value.unit) names.add(filters.value.unit);
    return [...names];
  });

  let request = 0;
  let sourceRequest = 0;
  let lastNotifiedNotice = "";

  function emitNoticeIfChanged(nextNotice: string) {
    if (!nextNotice) {
      lastNotifiedNotice = "";
      return;
    }
    if (nextNotice === lastNotifiedNotice) return;
    lastNotifiedNotice = nextNotice;
    options.onNotice?.(nextNotice);
  }

  async function loadSources() {
    const id = ++sourceRequest;
    try {
      const data = await logs.sources();
      if (id !== sourceRequest) return;
      sources.value = data;
      sourceError.value = "";
      if (data.journaldAvailable === false) {
        emitNoticeIfChanged(t("journaldUnavailable"));
      }
    } catch (error) {
      if (id !== sourceRequest) return;
      sources.value = undefined;
      const fallback = t("loadUnitsFailed");
      sourceError.value = errorMessage(error, fallback);
      options.onError?.(error, fallback);
    }
  }

  // 桥接请求不能取消，筛选变化后只接受最新请求的结果。
  async function query() {
    const id = ++request;
    busy.value = true;
    try {
      const data = await logs.query(buildQuery(filters.value));
      if (id !== request) return;
      // 日志从顶部追踪，查看历史记录时不强制滚动。
      const items = [...data.items].sort(
        (a, b) => Date.parse(b.timestamp) - Date.parse(a.timestamp),
      );
      result.value = { ...data, items };
      queryError.value = "";
      const noticeText =
        data.notice || (data.journaldAvailable === false ? t("journaldUnavailable") : "");
      emitNoticeIfChanged(noticeText);
    } catch (error) {
      if (id !== request) return;
      result.value = undefined;
      const fallback = t("queryLogsFailed");
      queryError.value = errorMessage(error, fallback);
      live.value = false;
      options.onError?.(error, fallback);
    } finally {
      if (id === request) busy.value = false;
    }
  }

  function refresh() {
    void loadSources();
    void query();
  }

  watch(
    filters,
    () => {
      result.value = undefined;
      queryError.value = "";
      void query();
    },
    { deep: true },
  );

  watch(live, (running, _, cleanup) => {
    if (!running) return;
    const timer = setInterval(() => {
      if (!busy.value) void query();
    }, pollInterval);
    cleanup(() => clearInterval(timer));
  });

  onScopeDispose(() => {
    request++;
    sourceRequest++;
  });

  return { sources, units, result, busy, live, sourceError, queryError, refresh, query };
}
