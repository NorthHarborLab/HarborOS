import type {
  DesktopHostLogs,
  DesktopHostLogQueryResult,
  DesktopHostLogSources,
} from "@mistyberry/desktop-sdk";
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

function canRetryQuery(error: unknown) {
  const { status, code, message } = (error ?? {}) as {
    status?: number;
    code?: string;
    message?: string;
  };
  if (status) return status === 408 || status === 429 || status >= 500;
  // 网络中断由桌面桥转为 DESKTOP_ERROR，超时由 SDK 在本地抛出。
  return (
    code === "DESKTOP_ERROR" ||
    code === "BUSY" ||
    error instanceof TypeError ||
    message?.startsWith("Desktop request timed out:") === true
  );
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
      const retry = live.value && canRetryQuery(error);
      const notify = !retry || !queryError.value;
      const fallback = t("queryLogsFailed");
      queryError.value = errorMessage(error, fallback);
      if (!retry) {
        result.value = undefined;
        live.value = false;
      }
      if (notify) options.onError?.(error, fallback);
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
