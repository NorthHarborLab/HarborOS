import {
  useAppFeedback,
  type DesktopAiCliEngineCode,
  type DesktopAiInvocation,
  type DesktopAiInvocationQuery,
  type DesktopAiUsageQuery,
} from "@mistyberry/desktop-sdk";
import { computed, onBeforeUnmount, reactive } from "vue";
import { connectAi, safeTotal } from "./api";
import { presetDateRange, utcDateRange, type DatePreset } from "./definitions/dateRange";
import type { InvocationFilters, InvocationManagementState } from "./definitions/types";
import { createUsageLiveSync, mergeQuotaSnapshots } from "./definitions/usageLiveSync";
import { t } from "./i18n";

export const AI_USAGE_WIDGET_ID = "ai-usage-monitor";

export function useInvocationManagement(existingClient?: ReturnType<typeof connectAi>) {
  const ownsClient = !existingClient;
  const client = existingClient ?? connectAi();
  const feedback = useAppFeedback(client);

  const filters = reactive<InvocationFilters>({
    ...presetDateRange("last-7-days"),
    model: "",
    scene: "",
    status: "",
  });
  const appliedFilters = reactive<InvocationFilters>({ ...filters });
  const state = reactive<InvocationManagementState>({
    canReadUsage: false,
    cliQuotasDenied: false,
    loadingCliQuotas: false,
    loadingOverview: false,
    loadingRecords: false,
    loadingUsage: false,
    overviewDenied: false,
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
        state.overviewDenied = false;
      }
    },
    onQuotas: (nextQuotas) => {
      if (state.canReadUsage) {
        state.cliQuotas = mergeQuotaSnapshots(state.cliQuotas, nextQuotas);
        state.cliQuotasDenied = false;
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
    const wasAdded = state.widgetAdded;
    try {
      if (wasAdded) {
        await client.widgets.remove(AI_USAGE_WIDGET_ID);
      } else {
        await client.widgets.add(AI_USAGE_WIDGET_ID);
      }
      await refreshWidgetState();
      if (wasAdded && !state.widgetAdded) {
        await feedback.tip.success(t("feedback.widgetRemoved"));
      } else if (!wasAdded && state.widgetAdded) {
        await feedback.tip.success(t("feedback.widgetAdded"));
      }
    } catch (error) {
      await feedback.notifyError(
        error,
        wasAdded ? t("errors.removeWidgetFailed") : t("errors.addWidgetFailed"),
      );
    }
  }

  async function openCliSettings(engine?: DesktopAiCliEngineCode): Promise<void> {
    try {
      await client.window.open("ai-settings", {
        section: "cli",
        ...(engine ? { engine } : {}),
      });
    } catch (error) {
      await feedback.notifyError(error, t("errors.openSettingsFailed"));
    }
  }

  async function loadOverview(): Promise<void> {
    if (!state.canReadUsage) {
      state.overview = undefined;
      return;
    }
    state.loadingOverview = true;
    try {
      state.overview = await client.aiAdmin.usageOverview();
      state.overviewDenied = false;
      liveSync.publishOverview(state.overview);
    } catch (error) {
      if (Reflect.get(Object(error), "status") === 403) {
        state.overview = undefined;
        state.overviewDenied = true;
      } else {
        await feedback.notifyError(error, t("errors.loadOverviewFailed"));
      }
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
    const engineCodes: readonly DesktopAiCliEngineCode[] = ["agy", "codex"];
    try {
      const results = await Promise.allSettled(
        engineCodes.map(async (engine) => {
          const next = await client.aiAdmin.cliQuotas({ engine, refresh });
          state.cliQuotas = mergeQuotaSnapshots(state.cliQuotas, next);
          state.cliQuotasDenied = false;
          liveSync.publishQuotas(next);
        }),
      );
      const rejected = results.filter(
        (result): result is PromiseRejectedResult => result.status === "rejected",
      );
      if (rejected.length === 0) {
        return;
      }
      const forbidden = rejected.find(
        (result) => Reflect.get(Object(result.reason), "status") === 403,
      );
      if (forbidden) {
        state.cliQuotas = undefined;
        state.cliQuotasDenied = true;
        if (refresh) {
          await feedback.notifyError(forbidden.reason, t("cli.noPermission"));
        }
        return;
      }
      if (refresh || rejected.length === results.length) {
        await feedback.notifyError(rejected[0]!.reason, t("errors.loadCliQuotasFailed"));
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
        await feedback.notifyError(error, t("errors.loadRecordsFailed"));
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
        await feedback.notifyError(error, t("errors.loadUsageFailed"));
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
    feedback,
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
