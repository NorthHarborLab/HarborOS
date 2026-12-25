import { computed, ref, shallowRef } from "vue";
import { defineStore } from "pinia";
import type { DesktopTask } from "@desktop/contracts";
import type { DesktopTaskService } from "./service";
import { isTaskActive, localTask, type ServerTaskResource, type UnifiedTask } from "./models";
import type { ServerTaskService } from "./serverService";

export const useDesktopTaskStore = defineStore("desktop-tasks", () => {
  const service = shallowRef<DesktopTaskService>();
  const server = shallowRef<ServerTaskService>();
  const items = ref<DesktopTask[]>([]);
  const serverItems = ref<UnifiedTask[]>([]);
  const selected = ref<UnifiedTask>();
  const detailsLoading = ref(false);
  const serverHistoryTotal = ref(0);
  const hasMoreServerHistory = ref(false);
  const loading = ref(false);
  const error = ref("");
  const cleaning = ref(false);
  const cancellingIds = ref<ReadonlySet<string>>(new Set());
  let bindingVersion = 0;
  let generation = 0;
  let detailRequestVersion = 0;
  let unsubscribe: (() => void) | undefined;
  let unsubscribeServer: (() => void) | undefined;

  const allItems = computed(() =>
    [...items.value.map(localTask), ...serverItems.value].sort((left, right) =>
      (right.createdAt ?? "").localeCompare(left.createdAt ?? ""),
    ),
  );

  const runningCount = computed(() => allItems.value.filter(isTaskActive).length);

  function bind(next?: DesktopTaskService, nextServer?: ServerTaskService): void {
    bindingVersion += 1;
    generation += 1;
    detailRequestVersion += 1;
    unsubscribe?.();
    unsubscribeServer?.();
    unsubscribe = undefined;
    unsubscribeServer = undefined;
    service.value = next;
    server.value?.dispose();
    server.value = nextServer;
    items.value = [];
    serverItems.value = [];
    serverHistoryTotal.value = 0;
    hasMoreServerHistory.value = false;
    selected.value = undefined;
    detailsLoading.value = false;
    loading.value = false;
    cleaning.value = false;
    cancellingIds.value = new Set();
    error.value = "";
    if (next) unsubscribe = next.subscribe(() => void refreshLocal());
    if (nextServer) {
      unsubscribeServer = nextServer.subscribe(() => {
        serverItems.value = nextServer.items();
        serverHistoryTotal.value = nextServer.historyTotal();
        hasMoreServerHistory.value = nextServer.hasMoreHistory();
        if (selected.value?.resource !== "local")
          selected.value = serverItems.value.find((item) => item.id === selected.value?.id);
      });
    }
    if (!next && !nextServer) return;
    void refresh();
  }

  async function refresh(): Promise<void> {
    await Promise.allSettled([refreshLocal(), refreshServer()]);
  }

  async function refreshLocal(): Promise<void> {
    const current = service.value;
    const expected = ++generation;
    if (!current) return;
    loading.value = true;
    error.value = "";
    try {
      const rows: DesktopTask[] = [];
      let cursor: string | undefined;
      do {
        const page = await current.list({ cursor, limit: 100 });
        if (expected !== generation || current !== service.value) return;
        rows.push(...page.items);
        cursor = page.cursor ?? undefined;
      } while (cursor);
      items.value = rows;
    } catch (caught) {
      if (expected === generation && current === service.value)
        error.value = caught instanceof Error ? caught.message : "任务记录加载失败";
    } finally {
      if (expected === generation && current === service.value) loading.value = false;
    }
  }

  async function refreshServer(resource?: ServerTaskResource): Promise<void> {
    const current = server.value;
    const expected = generation;
    if (!current) return;
    loading.value = true;
    try {
      await current.refresh(resource);
      if (expected !== generation || current !== server.value) return;
      serverItems.value = current.items();
      serverHistoryTotal.value = current.historyTotal();
      hasMoreServerHistory.value = current.hasMoreHistory();
    } catch (caught) {
      if (expected === generation && current === server.value)
        error.value = caught instanceof Error ? caught.message : "服务器任务加载失败";
    } finally {
      if (expected === generation && current === server.value) loading.value = false;
    }
  }

  async function open(task: DesktopTask): Promise<void> {
    const current = service.value;
    if (!current) return;
    error.value = "";
    try {
      await current.open(task.id);
    } catch (caught) {
      error.value = caught instanceof Error ? caught.message : "任务无法打开";
    }
  }

  async function showDetails(task: UnifiedTask): Promise<void> {
    const expectedRequest = ++detailRequestVersion;
    const expectedBinding = bindingVersion;
    selected.value = task;
    if (task.resource === "local") return;
    const current = server.value;
    if (!current) return;
    detailsLoading.value = true;
    error.value = "";
    try {
      const detail = await current.detail(task);
      if (
        expectedRequest === detailRequestVersion &&
        expectedBinding === bindingVersion &&
        current === server.value &&
        selected.value?.id === task.id
      )
        selected.value = detail;
    } catch (caught) {
      if (
        expectedRequest === detailRequestVersion &&
        expectedBinding === bindingVersion &&
        current === server.value &&
        selected.value?.id === task.id
      )
        error.value = caught instanceof Error ? caught.message : "任务详情加载失败";
    } finally {
      if (
        expectedRequest === detailRequestVersion &&
        expectedBinding === bindingVersion &&
        current === server.value &&
        selected.value?.id === task.id
      )
        detailsLoading.value = false;
    }
  }

  function closeDetails(): void {
    detailRequestVersion += 1;
    selected.value = undefined;
    detailsLoading.value = false;
  }

  async function cancel(task: UnifiedTask): Promise<void> {
    const current = server.value;
    const local = service.value;
    const expectedBinding = bindingVersion;
    if (
      (task.resource === "local" ? !local || task.status !== "running" : !current) ||
      cancellingIds.value.has(task.id)
    )
      return;
    cancellingIds.value = new Set(cancellingIds.value).add(task.id);
    error.value = "";
    try {
      if (task.resource === "local") {
        await local!.cancel(task.businessId);
        if (expectedBinding === bindingVersion) await refreshLocal();
      } else await current!.cancel(task);
    } catch (caught) {
      if (expectedBinding === bindingVersion)
        error.value = caught instanceof Error ? caught.message : "任务取消失败";
    } finally {
      if (expectedBinding === bindingVersion) {
        const next = new Set(cancellingIds.value);
        next.delete(task.id);
        cancellingIds.value = next;
      }
    }
  }

  function isCancelling(id: string): boolean {
    return cancellingIds.value.has(id);
  }

  async function download(task: UnifiedTask, format?: string): Promise<void> {
    error.value = "";
    try {
      if (task.resource === "local") {
        if (task.localTask) await open(task.localTask);
      } else await server.value?.download(task, format);
    } catch (caught) {
      error.value = caught instanceof Error ? caught.message : "任务下载失败";
    }
  }

  async function permissionsChanged(): Promise<void> {
    const current = server.value;
    const expectedBinding = bindingVersion;
    if (!current) return;
    if (selected.value?.resource !== "local") closeDetails();
    try {
      await current.permissionsChanged();
      if (expectedBinding === bindingVersion && current === server.value)
        serverItems.value = current.items();
    } catch (caught) {
      if (expectedBinding === bindingVersion && current === server.value)
        error.value = caught instanceof Error ? caught.message : "服务器任务权限刷新失败";
    }
  }

  async function loadMoreServerHistory(): Promise<void> {
    const current = server.value;
    const expectedBinding = bindingVersion;
    if (!current || loading.value) return;
    loading.value = true;
    error.value = "";
    try {
      await current.loadMoreHistory();
      if (expectedBinding !== bindingVersion || current !== server.value) return;
      serverItems.value = current.items();
      serverHistoryTotal.value = current.historyTotal();
      hasMoreServerHistory.value = current.hasMoreHistory();
    } catch (caught) {
      if (expectedBinding === bindingVersion && current === server.value)
        error.value = caught instanceof Error ? caught.message : "服务器任务历史加载失败";
    } finally {
      if (expectedBinding === bindingVersion && current === server.value) loading.value = false;
    }
  }

  function reset(): void {
    bind(undefined);
  }

  async function clearHistory(id?: string): Promise<void> {
    const current = service.value;
    const expected = bindingVersion;
    if (!current || cleaning.value) return;
    cleaning.value = true;
    error.value = "";
    try {
      await current.clearHistory(id ? [id] : undefined);
      if (expected === bindingVersion && current === service.value) await refresh();
    } catch (caught) {
      if (expected === bindingVersion && current === service.value) {
        await refresh();
        if (expected === bindingVersion && current === service.value)
          error.value = caught instanceof Error ? caught.message : "任务记录清理失败";
      }
    } finally {
      if (expected === bindingVersion && current === service.value) cleaning.value = false;
    }
  }

  async function clearUnifiedHistory(task?: UnifiedTask): Promise<void> {
    const expected = bindingVersion;
    if (cleaning.value) return;
    cleaning.value = true;
    error.value = "";
    try {
      if (!task || task.resource === "local")
        await service.value?.clearHistory(task?.businessId ? [task.businessId] : undefined);
      if (!task || task.resource !== "local")
        await server.value?.hide(task ? [task.id] : undefined);
      if (expected === bindingVersion) {
        await refreshLocal();
        serverItems.value = server.value?.items() ?? [];
      }
    } catch (caught) {
      if (expected === bindingVersion)
        error.value = caught instanceof Error ? caught.message : "任务记录清理失败";
    } finally {
      if (expected === bindingVersion) cleaning.value = false;
    }
  }

  async function restoreServerHistory(): Promise<void> {
    const current = server.value;
    if (!current) return;
    error.value = "";
    try {
      await current.restoreHidden();
      serverItems.value = current.items();
    } catch (caught) {
      error.value = caught instanceof Error ? caught.message : "服务器任务历史恢复失败";
    }
  }

  return {
    items,
    allItems,
    selected,
    detailsLoading,
    serverHistoryTotal,
    hasMoreServerHistory,
    loading,
    cleaning,
    cancellingIds,
    error,
    runningCount,
    bind,
    refresh,
    refreshServer,
    permissionsChanged,
    loadMoreServerHistory,
    open,
    showDetails,
    closeDetails,
    cancel,
    isCancelling,
    download,
    clearHistory,
    clearUnifiedHistory,
    restoreServerHistory,
    reset,
  };
});
