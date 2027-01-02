import type {
  DesktopHostLogs,
  DesktopHostLogQueryResult,
  DesktopHostLogSources,
} from "@mistyberry/desktop-sdk";
import { computed, onScopeDispose, ref, shallowRef, watch, type Ref } from "vue";
import { errorMessage } from "./api";
import { pollInterval } from "./definitions/constants";
import type { LogFilters } from "./definitions/types";
import { buildQuery } from "./journal";

export function useJournal(
  logs: Pick<DesktopHostLogs, "sources" | "query">,
  filters: Ref<LogFilters>,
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
  async function loadSources() {
    const id = ++sourceRequest;
    try {
      const data = await logs.sources();
      if (id !== sourceRequest) return;
      sources.value = data;
      sourceError.value = "";
    } catch (error) {
      if (id !== sourceRequest) return;
      sources.value = undefined;
      sourceError.value = errorMessage(error, "无法加载服务单元");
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
    } catch (error) {
      if (id !== request) return;
      result.value = undefined;
      queryError.value = errorMessage(error, "日志查询失败");
      live.value = false;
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
  return { sources, units, result, busy, live, queryError, sourceError, refresh, query };
}
