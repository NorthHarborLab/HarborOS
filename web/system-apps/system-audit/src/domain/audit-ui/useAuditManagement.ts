import type {
  createDesktopClient,
  DesktopAuditFieldName,
  DesktopAuditFilters,
  DesktopAuditKind,
  DesktopAuditRecord,
} from "@mistyberry/desktop-sdk";
import { observeTaskUpdates } from "@mistyberry/desktop-sdk";
import type { useToastFeedback } from "@mistyberry/desktop-sdk/ui/useToastFeedback";
import { onBeforeUnmount, reactive, ref, watch, type Ref } from "vue";
import { errorMessage, errorStatus } from "./api";
import { PAGE_SIZE } from "./definitions/constants";
import { retainCurrentExports } from "./definitions/exports";
import { cloneAuditFilters, emptyAuditFilters, toAuditFilters } from "./definitions/filters";
import type { AuditActions, AuditExportRow, AuditFilterDraft, AuditRow } from "./definitions/types";

export type AuditDesktopClient = ReturnType<typeof createDesktopClient>;

export interface UseAuditKindOptions {
  client: AuditDesktopClient;
  kind: DesktopAuditKind;
  ready: Ref<boolean>;
  canRead: Ref<boolean>;
  canExport: Ref<boolean>;
  toast: ReturnType<typeof useToastFeedback>;
  onRevokeRead: () => void;
  onRevokeExport: () => void;
}

export function useAuditManagement(options: UseAuditKindOptions) {
  const { client, kind, toast } = options;
  const error = toast.feedback("error");
  const success = toast.feedback("success");
  const actions = reactive<AuditActions>({
    export: options.canExport.value,
    read: options.canRead.value,
  });
  const filters = ref<AuditFilterDraft>(emptyAuditFilters());
  const exportFields = ref<{ label: string; name: DesktopAuditFieldName }[]>([]);
  const selectedFields = ref<DesktopAuditFieldName[]>([]);
  const exports = ref<AuditExportRow[]>([]);
  const exportRevision = ref(0);
  const detail = ref<DesktopAuditRecord>();
  const detailLoading = ref(false);
  const exporting = ref(false);
  let generation = 0;
  let exportGeneration = 0;
  let exportOptionsGeneration = 0;
  let disposed = false;
  let optionsInitialized = false;
  const exportMonitors = new Map<string, () => void>();

  const current = (expected: number) => !disposed && expected === generation;
  const currentExport = (expected: number, expectedExport: number) =>
    current(expected) && actions.export && expectedExport === exportGeneration;

  watch(
    [options.ready, options.canRead, options.canExport],
    ([isReady, read, canExp]) => {
      if (!isReady || disposed) return;
      if (!read && actions.read) {
        revokeRead(new Error("当前审计查看权限已撤销"), false);
      } else if (!canExp && actions.export) {
        revokeExport(new Error("当前审计导出权限已撤销"), false);
      }
      actions.read = read;
      actions.export = read && canExp;
      if (actions.export && !optionsInitialized) {
        optionsInitialized = true;
        void refreshExportOptions();
      }
    },
    { immediate: true },
  );

  onBeforeUnmount(() => {
    disposed = true;
    generation += 1;
    clearProtectedState();
  });

  function clearProtectedState(): void {
    for (const stop of exportMonitors.values()) stop();
    exportMonitors.clear();
    exportGeneration += 1;
    exportOptionsGeneration += 1;
    optionsInitialized = false;
    detail.value = undefined;
    exportFields.value = [];
    selectedFields.value = [];
    exports.value = [];
    filters.value = emptyAuditFilters();
    detailLoading.value = false;
    exporting.value = false;
  }

  function revokeRead(caught: unknown, notifyParent = true): void {
    generation += 1;
    actions.read = false;
    actions.export = false;
    clearProtectedState();
    error.value = errorMessage(caught);
    if (notifyParent) options.onRevokeRead();
  }

  function revokeExport(caught: unknown, notifyParent = true): void {
    for (const stop of exportMonitors.values()) stop();
    exportMonitors.clear();
    exportGeneration += 1;
    exportOptionsGeneration += 1;
    optionsInitialized = false;
    actions.export = false;
    exportFields.value = [];
    selectedFields.value = [];
    exports.value = [];
    exporting.value = false;
    error.value = errorMessage(caught);
    if (notifyParent) options.onRevokeExport();
  }

  function fail(caught: unknown, scope: "export" | "read" = "read"): void {
    if (errorStatus(caught) === 403) {
      if (scope === "export") revokeExport(caught);
      else revokeRead(caught);
      return;
    }
    error.value = errorMessage(caught);
  }

  function activeFilters(): DesktopAuditFilters {
    return toAuditFilters(filters.value);
  }

  async function queryRecords(input: {
    page?: { currentPage?: number; pageSize?: number };
  }): Promise<{ page: { total: number }; result: AuditRow[] }> {
    if (!actions.read) return { page: { total: 0 }, result: [] };
    const expected = generation;
    try {
      const currentPage = input.page?.currentPage ?? 1;
      const limit = input.page?.pageSize ?? PAGE_SIZE;
      const page = await client.audit.list({
        ...activeFilters(),
        kind,
        limit,
        offset: (currentPage - 1) * limit,
      });
      if (!current(expected)) return { page: { total: 0 }, result: [] };
      return {
        page: { total: page.total },
        result: page.items.map((item, index) => ({
          ...item,
          __rowKey: item.eventId ?? `${currentPage}-${index}`,
        })),
      };
    } catch (caught) {
      if (current(expected)) fail(caught);
      return { page: { total: 0 }, result: [] };
    }
  }

  async function showDetail(eventId: string): Promise<void> {
    if (!actions.read || detailLoading.value) return;
    const expected = generation;
    detailLoading.value = true;
    toast.dismiss();
    try {
      const result = await client.audit.detail(eventId, kind);
      if (current(expected)) detail.value = result;
    } catch (caught) {
      if (current(expected)) fail(caught);
    } finally {
      if (current(expected)) detailLoading.value = false;
    }
  }

  async function refreshExportOptions(): Promise<boolean> {
    if (!actions.export) return false;
    const expected = generation;
    const expectedExport = exportGeneration;
    const expectedOptions = ++exportOptionsGeneration;
    try {
      const result = await client.audit.exportOptions(kind);
      if (!currentExport(expected, expectedExport) || expectedOptions !== exportOptionsGeneration)
        return false;
      exports.value = retainCurrentExports(exports.value);
      exportFields.value = result.fields;
      const history = await client.audit.exportHistory(kind);
      if (!currentExport(expected, expectedExport) || expectedOptions !== exportOptionsGeneration)
        return false;
      exports.value = retainCurrentExports(history.items);
      for (const item of exports.value)
        if (["queued", "retrying", "running"].includes(item.status))
          monitorExport(item.id, expected, expectedExport);
      const allowed = new Set(result.fields.map((field) => field.name));
      selectedFields.value = selectedFields.value.filter((field) => allowed.has(field));
      if (!selectedFields.value.length)
        selectedFields.value = result.fields.map((field) => field.name);
      return result.fields.length > 0;
    } catch (caught) {
      if (currentExport(expected, expectedExport) && expectedOptions === exportOptionsGeneration)
        fail(caught, "export");
      return false;
    }
  }

  async function createExport(fields: DesktopAuditFieldName[]): Promise<boolean> {
    if (!actions.export || exporting.value || !fields.length) return false;
    const expected = generation;
    const expectedExport = exportGeneration;
    exporting.value = true;
    toast.dismiss();
    try {
      const item = await client.audit.createExport({ filters: activeFilters(), fields }, kind);
      if (!currentExport(expected, expectedExport)) return false;
      selectedFields.value = [...fields];
      exports.value = retainCurrentExports([item, ...exports.value]);
      success.value = "导出任务已提交，可在任务列表查看进度";
      monitorExport(item.id, expected, expectedExport);
      return true;
    } catch (caught) {
      if (currentExport(expected, expectedExport)) fail(caught, "export");
      return false;
    } finally {
      if (currentExport(expected, expectedExport)) exporting.value = false;
    }
  }

  async function queryExports(): Promise<{ result: AuditExportRow[]; page: { total: number } }> {
    if (!actions.export) return { result: [], page: { total: 0 } };
    const expected = generation;
    const expectedExport = exportGeneration;
    try {
      const history = await client.audit.exportHistory(kind);
      if (!currentExport(expected, expectedExport)) return { result: [], page: { total: 0 } };
      exports.value = retainCurrentExports(history.items);
      for (const item of exports.value)
        if (["queued", "retrying", "running"].includes(item.status))
          monitorExport(item.id, expected, expectedExport);
      const result = exports.value.map((item) => ({ ...item }));
      return { result, page: { total: result.length } };
    } catch (caught) {
      if (currentExport(expected, expectedExport)) fail(caught, "export");
      throw caught;
    }
  }

  function monitorExport(id: string, expected: number, expectedExport: number): void {
    if (exportMonitors.has(id)) return;
    exportMonitors.set(
      id,
      observeTaskUpdates({
        client,
        resource: "audit.export",
        taskId: id,
        legacyIntervalMs: 1000,
        active: () => currentExport(expected, expectedExport),
        refresh: async () => {
          try {
            const item = await client.audit.exportStatus(id, kind);
            if (!currentExport(expected, expectedExport)) return false;
            const currentItem = exports.value.find((value) => value.id === id);
            if (currentItem) {
              if (
                currentItem.status !== item.status ||
                currentItem.progress !== item.progress ||
                currentItem.rowCount !== item.rowCount ||
                currentItem.attemptCount !== item.attemptCount ||
                currentItem.cancellationRequested !== item.cancellationRequested ||
                currentItem.errorCode !== item.errorCode ||
                currentItem.errorMessage !== item.errorMessage
              )
                exportRevision.value++;
              Object.assign(currentItem, item);
            }
            const running = ![
              "cancelled",
              "failed",
              "succeeded",
              "timed-out",
              "published",
            ].includes(item.status);
            if (!running) exportMonitors.delete(id);
            return running;
          } catch (caught) {
            if (currentExport(expected, expectedExport)) fail(caught, "export");
            return currentExport(expected, expectedExport);
          }
        },
      }),
    );
  }

  async function publishExport(item: AuditExportRow): Promise<void> {
    if (!actions.export || exporting.value || item.status !== "succeeded") return;
    const expected = generation;
    const expectedExport = exportGeneration;
    exporting.value = true;
    toast.dismiss();
    try {
      const published = await client.audit.publishExport(item.id, kind);
      if (!currentExport(expected, expectedExport)) return;
      Object.assign(item, published);
      success.value = "导出已发布，可在有效期内下载";
    } catch (caught) {
      if (currentExport(expected, expectedExport)) fail(caught, "export");
    } finally {
      if (currentExport(expected, expectedExport)) exporting.value = false;
    }
  }

  async function downloadExport(item: AuditExportRow): Promise<void> {
    if (!actions.export || exporting.value || item.status !== "published") return;
    const expected = generation;
    const expectedExport = exportGeneration;
    exporting.value = true;
    toast.dismiss();
    try {
      await client.audit.downloadExport(item.id, kind);
      if (currentExport(expected, expectedExport)) success.value = "下载已开始";
    } catch (caught) {
      if (currentExport(expected, expectedExport)) fail(caught, "export");
    } finally {
      if (currentExport(expected, expectedExport)) exporting.value = false;
    }
  }

  function applyFilters(next: AuditFilterDraft): boolean {
    try {
      toAuditFilters(next);
      filters.value = cloneAuditFilters(next);
      return true;
    } catch (caught) {
      error.value = errorMessage(caught);
      return false;
    }
  }

  return {
    client,
    actions,
    applyFilters,
    createExport,
    detail,
    detailLoading,
    downloadExport,
    exporting,
    exportFields,
    exports,
    exportRevision,
    filters,
    publishExport,
    queryRecords,
    queryExports,
    ready: options.ready,
    refreshExportOptions,
    selectedFields,
    showDetail,
    toast,
  };
}
