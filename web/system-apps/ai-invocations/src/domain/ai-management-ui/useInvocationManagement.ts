import type {
  DesktopAiCliEngineCode,
  DesktopAiInvocation,
  DesktopAiInvocationQuery,
  DesktopAiUsageQuery,
} from "@mistyberry/desktop-sdk";
import { computed, onBeforeUnmount, reactive } from "vue";
import { connectAi, errorMessage, safeTotal } from "./api";
import { presetDateRange, utcDateRange, type DatePreset } from "./definitions/dateRange";
import type { InvocationFilters, InvocationManagementState } from "./definitions/types";
import { createUsageLiveSync } from "./definitions/usageLiveSync";

export const AI_USAGE_WIDGET_ID = "ai-usage-monitor";

export function useInvocationManagement(existingClient?: ReturnType<typeof connectAi>) {
  const ownsClient = !existingClient;
  const client = existingClient ?? connectAi();
  const filters = reactive<InvocationFilters>({
    ...presetDateRange("last-7-days"),
    model: "",
    scene: "",
    status: "",
  });
  const appliedFilters = reactive<InvocationFilters>({ ...filters });
  const state = reactive<InvocationManagementState>({
    canReadUsage: false,
    cliQuotasError: "",
    error: "",
    loadingCliQuotas: false,
    loadingOverview: false,
    loadingRecords: false,
    loadingUsage: false,
    overviewError: "",
    ready: false,
    widgetAdded: false,
  });
  const knownModels = reactive(new Set<string>());
  const knownScenes = reactive(new Set<string>());
  let usageRequestSeq = 0;
  let recordsRequestSeq = 0;
  const readableFields = computed(() => new Set(state.readableFields ?? []));
  const filtersDirty = computed(() => JSON.stringify(filters) !== JSON.stringify(appliedFilters));
  const modelOptions = computed(() =>
    [...knownModels].sort((left, right) => left.localeCompare(right)),
  );
  const sceneOptions = computed(() =>
    [...knownScenes].sort((left, right) => left.localeCompare(right)),
  );
  const liveSync = createUsageLiveSync({
    onOverview: (nextOverview) => {
      if (state.canReadUsage) {
        state.overview = nextOverview;
        state.overviewError = "";
      }
    },
    onQuotas: (nextQuotas) => {
      if (state.canReadUsage) {
        state.cliQuotas = nextQuotas;
        state.cliQuotasError = "";
      }
    },
  });

  async function refreshWidgetState(): Promise<void> {
    try {
      const list = await client.widgets.list();
      state.widgetAdded = list.some((item) => item.id === AI_USAGE_WIDGET_ID && item.added);
    } catch {
      state.widgetAdded = false;
    }
  }

  async function toggleWidget(): Promise<void> {
    try {
      if (state.widgetAdded) {
        await client.widgets.remove(AI_USAGE_WIDGET_ID);
      } else {
        await client.widgets.add(AI_USAGE_WIDGET_ID);
      }
      await refreshWidgetState();
    } catch (error) {
      state.error = errorMessage(error);
    }
  }

  async function openCliSettings(engine?: DesktopAiCliEngineCode): Promise<void> {
    try {
      await client.window.open("ai-settings", {
        section: "cli",
        ...(engine ? { engine } : {}),
      });
    } catch (error) {
      state.error = errorMessage(error);
    }
  }

  async function loadOverview(): Promise<void> {
    if (!state.canReadUsage) {
      state.overview = undefined;
      return;
    }
    state.loadingOverview = true;
    state.overviewError = "";
    try {
      state.overview = await client.aiAdmin.usageOverview();
      liveSync.publishOverview(state.overview);
    } catch (error) {
      state.overviewError = errorMessage(error);
    } finally {
      state.loadingOverview = false;
    }
  }

  async function loadCliQuotas(refresh = false): Promise<void> {
    if (!state.canReadUsage) {
      state.cliQuotas = undefined;
      return;
    }
    state.loadingCliQuotas = true;
    state.cliQuotasError = "";
    try {
      state.cliQuotas = await client.aiAdmin.cliQuotas({ refresh });
      liveSync.publishQuotas(state.cliQuotas);
    } catch (error) {
      if (Reflect.get(Object(error), "status") === 403) {
        state.cliQuotas = undefined;
        state.cliQuotasError = "当前账号无权查看用量指南中的 CLI 配额字段";
      } else {
        state.cliQuotasError = errorMessage(error);
      }
    } finally {
      state.loadingCliQuotas = false;
    }
  }

  async function initialize(): Promise<void> {
    if (ownsClient) {
      await client.initialize();
    }
    state.canReadUsage = await client.permissions.can("ai.usage", "read");
    await refreshWidgetState();
    state.ready = true;
  }

  async function queryInvocations(page: number, pageSize: number) {
    const requestSeq = ++recordsRequestSeq;
    state.loadingRecords = true;
    state.error = "";
    try {
      const range = utcDateRange(appliedFilters);
      const query: DesktopAiInvocationQuery = {
        ...range,
        model: appliedFilters.model || undefined,
        page,
        pageSize,
        scene: appliedFilters.scene || undefined,
        status: appliedFilters.status || undefined,
      };
      const result = await client.aiAdmin.invocations(query);
      if (requestSeq !== recordsRequestSeq) {
        return { result: [], page: { total: 0 } };
      }
      state.readableFields = result.readableFields ?? [];
      for (const row of result.items) rememberRowOptions(row);
      return { result: result.items, page: { total: safeTotal(result.total) } };
    } catch (error) {
      if (requestSeq === recordsRequestSeq) {
        state.error = errorMessage(error);
      }
      return { result: [], page: { total: 0 } };
    } finally {
      if (requestSeq === recordsRequestSeq) {
        state.loadingRecords = false;
      }
    }
  }

  async function loadUsage(): Promise<void> {
    if (!state.canReadUsage) {
      state.usage = undefined;
      return;
    }
    const requestSeq = ++usageRequestSeq;
    state.loadingUsage = true;
    state.error = "";
    try {
      const range = utcDateRange(appliedFilters);
      const query: DesktopAiUsageQuery = {
        ...range,
        model: appliedFilters.model || undefined,
        scene: appliedFilters.scene || undefined,
      };
      const nextUsage = await client.aiAdmin.usage(query);
      if (requestSeq !== usageRequestSeq) return;
      state.usage = nextUsage;
      for (const row of nextUsage.modelSummaries ?? []) if (row.model) knownModels.add(row.model);
      for (const row of nextUsage.sceneSummaries ?? []) if (row.scene) knownScenes.add(row.scene);
    } catch (error) {
      if (requestSeq === usageRequestSeq) {
        state.error = errorMessage(error);
      }
    } finally {
      if (requestSeq === usageRequestSeq) {
        state.loadingUsage = false;
      }
    }
  }

  function applyPreset(preset: Exclude<DatePreset, "custom">): void {
    Object.assign(filters, presetDateRange(preset));
  }

  function setDateRange(next: { startDate: string; endDate: string; preset: DatePreset }): void {
    filters.startDate = next.startDate;
    filters.endDate = next.endDate;
    filters.preset = next.preset;
  }

  function updateFilter(
    key: "endDate" | "model" | "scene" | "startDate" | "status",
    value: string,
  ): void {
    filters[key] = value;
    if (key === "startDate" || key === "endDate") filters.preset = "custom";
  }

  function resetFilters(): void {
    Object.assign(filters, presetDateRange("last-7-days"), {
      model: "",
      scene: "",
      status: "",
    });
  }

  function commitFilters(): void {
    utcDateRange(filters);
    Object.assign(appliedFilters, filters);
    state.selected = undefined;
  }

  function selectInvocation(row?: DesktopAiInvocation): void {
    state.selected = row;
  }

  function rememberRowOptions(row: DesktopAiInvocation): void {
    if (typeof row.model === "string" && row.model) knownModels.add(row.model);
    if (typeof row.scene === "string" && row.scene) knownScenes.add(row.scene);
  }

  onBeforeUnmount(() => {
    liveSync.close();
    if (ownsClient) {
      client.destroy();
    }
  });

  return {
    appliedFilters,
    applyPreset,
    client,
    commitFilters,
    filters,
    filtersDirty,
    initialize,
    loadCliQuotas,
    loadOverview,
    loadUsage,
    modelOptions,
    openCliSettings,
    queryInvocations,
    readableFields,
    refreshWidgetState,
    resetFilters,
    sceneOptions,
    selectInvocation,
    setDateRange,
    state,
    toggleWidget,
    updateFilter,
  };
}
