import { VxeUI } from "vxe-pc-ui";
import { desktopFrameworkDataLinks, desktopFrameworkTasks, runDesktopTask } from "@desktop/sdk";
import { desktopFrameworkPermissions } from "@desktop/sdk";
import type { SlotsType } from "vue";
import type { VxeGridInstance } from "vxe-table";
import { VxeGrid } from "vxe-table";
import { Download, ListFilter, LoaderCircle, RefreshCw, Settings2 } from "lucide-vue-next";
import {
  computed,
  defineComponent,
  h,
  onBeforeUnmount,
  onMounted,
  ref,
  toHandlers,
  useId,
  watch,
} from "vue";
import ActiveFilterBar from "./ActiveFilterBar.vue";
import GridSettingsDialog from "./GridSettingsDialog.vue";
import { useGridSettings } from "./useGridSettings";
import { gridToolbarNodes } from "./toolbar";
import { DesktopVxeGridApi } from "./api";
import { bindGridAccessibility } from "./accessibility";
import { bindRowActionWidths } from "./rowActions";
import { bindDesktopVxeTheme, initializeDesktopVxeGrid } from "./init";
import { persistentGridId, persistentGridOptions } from "./persistence";

import type { DesktopVxeGridSlots, VxeGridProps, VxeTableGridOptions } from "./types";
import "vxe-pc-ui/lib/style.css";
import "vxe-table/lib/style.css";
import "./vxe-grid.css";

const reservedSlots = new Set(["table-title", "toolbar-actions", "toolbar-tools"]);

export function useVbenVxeGrid<Row extends object>(options: VxeGridProps<Row>) {
  initializeDesktopVxeGrid();
  const defaultGridId = persistentGridId(
    options.gridOptions,
    options.persistenceKey,
    window.location,
  );
  const api = new DesktopVxeGridApi<Row>(options);
  const Grid = defineComponent(
    (props: Partial<VxeGridProps<Row>>, { attrs, slots }) => {
      const grid = ref<VxeGridInstance<Row>>();
      const root = ref<HTMLElement>();
      const exporting = ref(false);
      const refreshing = ref(false);
      const settings = useGridSettings<Row>(grid, api, defaultGridId);
      const permissionRevision = ref(0);
      let stopPermissions: (() => void) | undefined;
      let stopAccessibility: (() => void) | undefined;
      let stopRowActions: (() => void) | undefined;
      let stopDataLinks: (() => void) | undefined;
      let stopRegistration: (() => void) | undefined;
      let stopPending: (() => void) | undefined;
      const gridId = `${defaultGridId}:${useId()}`;
      const seenEvents = new Set<string>();
      const links = desktopFrameworkDataLinks();
      const notify = (content: string, type: "warning" | "error") => {
        if (links?.notify) void links.notify(content, type).catch(() => undefined);
        else void VxeUI.modal.message({ content, status: type });
      };
      const permissionEntry = () => {
        const resource =
          typeof api.state.permissionResource === "function"
            ? api.state.permissionResource()
            : api.state.permissionResource;
        return desktopFrameworkPermissions()
          ?.snapshot()
          ?.entries.find(
            (entry) =>
              entry.resource === resource &&
              entry.action === (api.state.permissionAction ?? "read"),
          );
      };
      let previousPermission = JSON.stringify(permissionEntry());
      const refreshPending = async () => {
        if (!api.isMounted || refreshing.value || !api.dataPending.value) return;
        if (
          api.queryBusy.value ||
          exporting.value ||
          api.state.dataRefreshBlocked?.() ||
          links?.isBlocked?.()
        ) {
          notify("请先完成或取消当前操作", "warning");
          return;
        }
        refreshing.value = true;
        try {
          await api.refreshPending();
        } catch (error) {
          notify(error instanceof Error ? error.message : "重新加载失败，请重试", "error");
        } finally {
          refreshing.value = false;
        }
      };
      const readableColumns = computed<VxeTableGridOptions<Row>["columns"]>((previous) => {
        void permissionRevision.value;
        const state = api.state;
        const resource =
          typeof state.permissionResource === "function"
            ? state.permissionResource()
            : state.permissionResource;
        const permission = resource ? desktopFrameworkPermissions()?.snapshot() : undefined;
        const entry = permission?.entries.find(
          (item) =>
            item.resource === resource && item.action === (state.permissionAction ?? "read"),
        );
        const columns = !permission
          ? state.gridOptions.columns
          : state.gridOptions.columns?.filter((column) => {
              if (typeof column.field !== "string" || column.field === "actions") return true;
              const field = state.permissionFieldAliases?.[column.field] ?? column.field;
              return entry
                ? !entry.resourceFields.includes(field) || entry.visibleFields.includes(field)
                : false;
            });
        return columns?.length === previous?.length &&
          columns?.every((column, index) => column === previous?.[index])
          ? previous
          : columns;
      });
      const stopTheme = bindDesktopVxeTheme();
      api.setProps(props);
      onMounted(async () => {
        if (grid.value) api.mount(grid.value);
        if (root.value) stopAccessibility = bindGridAccessibility(root.value);
        if (root.value && grid.value) {
          stopRowActions = bindRowActionWidths(root.value, grid.value, () =>
            notify("操作列宽度调整失败，请刷新表格", "warning"),
          );
        }
        stopPermissions = desktopFrameworkPermissions()?.subscribe(() => {
          permissionRevision.value++;
          // Never load business rows from a permissions event. Drop protected data
          // immediately; normal user actions obtain an authorised current page.
          const nextPermission = JSON.stringify(permissionEntry());
          if (
            api.isMounted &&
            api.state.permissionResource &&
            nextPermission !== previousPermission
          ) {
            api.clearProtected();
            if (permissionEntry()) api.invalidate();
          }
          previousPermission = nextPermission;
        });
        const permissionResource =
          typeof api.state.permissionResource === "function"
            ? api.state.permissionResource()
            : api.state.permissionResource;
        const resources =
          api.state.dataResources ?? (permissionResource ? [permissionResource] : []);
        if (resources.length)
          stopRegistration = links?.registerGrid?.(
            {
              gridId,
              title: api.state.tableTitle || document.title || "业务表格",
              resources,
            },
            refreshPending,
          );
        stopPending = watch(api.dataPending, (pending) => {
          void links?.pendingGrid?.(gridId, pending).catch(() => undefined);
        });
        stopDataLinks = links?.subscribe((event) => {
          const resource =
            typeof api.state.permissionResource === "function"
              ? api.state.permissionResource()
              : api.state.permissionResource;
          const dependencies = api.state.dataResources ?? (resource ? [resource] : []);
          if (!dependencies.includes(event.resource)) return;
          if (event.eventId) {
            if (seenEvents.has(event.eventId)) return;
            seenEvents.add(event.eventId);
            if (seenEvents.size > 256) seenEvents.delete(seenEvents.values().next().value!);
          }
          api.invalidate();
        });
      });
      onBeforeUnmount(() => {
        stopTheme();
        stopAccessibility?.();
        stopRowActions?.();
        stopDataLinks?.();
        stopPermissions?.();
        stopRegistration?.();
        stopPending?.();
        api.unmount();
      });

      return () => {
        const state = api.state;
        void permissionRevision.value;
        const columns = readableColumns.value;
        const filterFeature = state.tableFeatures?.filter;
        const filterActive = !filterFeature
          ? false
          : typeof filterFeature.active === "function"
            ? filterFeature.active()
            : filterFeature.active;
        const showExport = state.tableFeatures?.export !== false;
        const customToolbar = gridToolbarNodes(
          slots["toolbar-actions"]?.(),
          slots["toolbar-tools"]?.(),
        );
        const showRefresh = state.tableFeatures?.refresh !== false;
        const showSettings = state.tableFeatures?.settings !== false;
        const hasStandardFeatures =
          Boolean(filterFeature) ||
          showExport ||
          showRefresh ||
          showSettings ||
          api.dataPending.value;
        const tableSlots: DesktopVxeGridSlots<Row> = Object.fromEntries(
          Object.entries(slots).filter(([name]) => !reservedSlots.has(name)),
        );
        if (state.activeFilters) {
          tableSlots.top = (params) => [
            ...(slots.top?.(params) ?? []),
            h(ActiveFilterBar, {
              items: state.gridOptions.proxyConfig
                ? api.appliedFilters.value
                : (state.activeFilters?.() ?? []),
              onChange: async () => {
                if (state.onFiltersChange) await state.onFiltersChange();
                else if (api.isMounted) await api.reload();
              },
            }),
          ];
        }
        const hasToolbar =
          state.gridOptions.toolbarConfig?.enabled !== false &&
          (Boolean(state.tableTitle) ||
            Boolean(slots["table-title"]) ||
            Boolean(slots["toolbar-actions"]) ||
            Boolean(slots["toolbar-tools"]) ||
            hasStandardFeatures);
        const toolbarConfig = { ...state.gridOptions.toolbarConfig };
        if (hasToolbar) {
          if (showExport) toolbarConfig.export = false;
          if (showRefresh) toolbarConfig.refresh = false;
          toolbarConfig.custom = false;
          toolbarConfig.slots = {
            ...toolbarConfig.slots,
            buttons: "desktopToolbarActions",
            tools: "desktopToolbarTools",
          };
          tableSlots.desktopToolbarActions = () => [
            h("div", { class: "desktop-vxe-grid__actions" }, [
              ...(slots["table-title"]?.() ?? (state.tableTitle ? [state.tableTitle] : [])),
              ...customToolbar.actions,
              ...(filterFeature && !customToolbar.hasFilter
                ? [
                    toolbarButton({
                      active: filterActive,
                      icon: ListFilter,
                      label: filterFeature.label ?? "筛选",
                      onClick: filterFeature.onClick,
                    }),
                  ]
                : []),
            ]),
          ];
          tableSlots.desktopToolbarTools = () => [
            h("div", { class: "desktop-vxe-grid__tools" }, [
              ...(api.dataPending.value
                ? [
                    toolbarButton({
                      active: true,
                      icon: RefreshCw,
                      label: "有新数据 · 重新加载",
                      busy: refreshing.value,
                      onClick: refreshPending,
                    }),
                  ]
                : []),
              ...customToolbar.tools,
              ...customToolbar.exports,
              ...(showExport && !customToolbar.exports.length
                ? [
                    toolbarButton({
                      busy: exporting.value,
                      disabled:
                        !api.exportReady.value ||
                        !state.gridOptions.columns?.some(
                          (column) =>
                            column.field &&
                            (column.title !== "操作" || column.field === "operation"),
                        ),
                      icon: Download,
                      label: "导出",
                      onClick: async () => {
                        if (!grid.value || exporting.value) return;
                        exporting.value = true;
                        try {
                          const execute = async () => {
                            const { data, exportableFields } = await api.exportRows();
                            const allowed = exportableFields
                              ? new Set(exportableFields)
                              : undefined;
                            const configuredFilter = exportConfig.columnFilterMethod;
                            // Vxe supports isAllExpand at runtime for CSV tree exports.
                            const exportOptions = {
                              data,
                              download: false,
                              message: false,
                              original: true,
                              isAllExpand: true,
                              columnFilterMethod: (
                                params: Parameters<NonNullable<typeof configuredFilter>>[0],
                              ) =>
                                (!configuredFilter || configuredFilter(params)) &&
                                (!allowed ||
                                  (!!params.column.field && allowed.has(params.column.field))),
                            };
                            const file = await grid.value!.exportData(exportOptions);
                            if (!file?.status || !(file.blob instanceof Blob))
                              throw new Error("导出文件生成失败，请重试");
                            if (!file.content?.replace(/\uFEFF/g, "").trim())
                              throw new Error("当前没有可导出的字段，请检查查看权限和表格设置");
                            const fileName = `${state.tableTitle || document.title || "导出"}-${new Date().toISOString().replace(/[:.]/g, "-")}.csv`;
                            downloadBlob(file.blob, fileName);
                            return { blob: file.blob, fileName };
                          };
                          const tasks = desktopFrameworkTasks();
                          if (tasks)
                            await runDesktopTask(
                              tasks,
                              {
                                title: `导出${state.tableTitle || document.title || "数据"}`,
                                retryable: true,
                              },
                              execute,
                              async ({ blob, fileName }) => ({
                                bytes: new Uint8Array(await blob.arrayBuffer()),
                                fileName,
                                mediaType: blob.type || "text/csv",
                              }),
                            );
                          else await execute();
                          void VxeUI.modal.message({
                            content: "已开始下载导出文件",
                            status: "success",
                          });
                        } catch (error) {
                          void VxeUI.modal.message({
                            content: error instanceof Error ? error.message : "导出失败，请重试",
                            status: "error",
                          });
                        } finally {
                          exporting.value = false;
                        }
                      },
                    }),
                  ]
                : []),
              ...customToolbar.refresh,
              ...(showRefresh && !customToolbar.refresh.length
                ? [
                    toolbarButton({
                      busy: refreshing.value,
                      icon: RefreshCw,
                      label: "刷新",
                      onClick: async () => {
                        if (api.dataPending.value) {
                          await refreshPending();
                          return;
                        }
                        if (refreshing.value) return;
                        refreshing.value = true;
                        try {
                          const refresh = api.state.tableFeatures?.refresh;
                          if (typeof refresh === "function") await refresh();
                          else await api.query();
                        } finally {
                          refreshing.value = false;
                        }
                      },
                    }),
                  ]
                : []),
              ...(showSettings
                ? [
                    toolbarButton({
                      icon: Settings2,
                      label: "表格设置",
                      busy: settings.busy.value,
                      onClick: settings.begin,
                    }),
                  ]
                : []),
            ]),
          ];
        }
        const exportConfig: NonNullable<VxeTableGridOptions<Row>["exportConfig"]> = {
          columnFilterMethod: ({ column }) =>
            column.title !== "操作" || column.field === "operation",
          isHeader: true,
          isTitle: true,
          mode: "current",
          modes: [{ label: "当前筛选的全部数据", value: "current" }],
          original: false,
          type: "csv",
          types: ["csv"],
          ...state.gridOptions.exportConfig,
        };
        return h(
          "section",
          { ...attrs, ref: root, class: ["desktop-vxe-grid", state.class, attrs.class] },
          [
            h(
              VxeGrid,
              {
                size: "mini",
                autoResize: true,
                cellConfig: { height: 36, padding: false },
                headerCellConfig: { height: 34, padding: false },
                ...state.gridOptions,
                columns,
                ...(state.gridOptions.proxyConfig
                  ? {
                      proxyConfig: {
                        ...state.gridOptions.proxyConfig,
                        showLoading: api.silentQuery.value
                          ? false
                          : (state.gridOptions.proxyConfig.showLoading ?? true),
                      },
                    }
                  : {}),
                exportConfig,
                ...persistentGridOptions(state.gridOptions, defaultGridId),
                ...(hasToolbar ? { toolbarConfig } : {}),
                ...toHandlers(state.gridEvents ?? {}),
                ref: grid,
                class: ["desktop-vxe-grid__table", state.gridClass],
              },
              tableSlots,
            ),
            ...(showSettings && settings.open.value
              ? [
                  h(GridSettingsDialog, {
                    busy: settings.busy.value,
                    error: settings.error.value,
                    allowViews: state.tableFeatures?.views !== false,
                    open: settings.open.value,
                    selectedId: settings.selectedId.value,
                    views: settings.views.value,
                    columns: settings.columns.value,
                    density: settings.density.value,
                    stripe: settings.stripe.value,
                    border: settings.border.value,
                    onApply: settings.apply,
                    onCancel: () => {
                      if (!settings.busy.value) settings.open.value = false;
                    },
                    onDelete: settings.remove,
                    onActivate: settings.activate,
                    onUpdate: settings.update,
                    onSave: settings.save,
                  }),
                ]
              : []),
          ],
        );
      };
    },
    {
      name: "DesktopVbenVxeGrid",
      inheritAttrs: false,
      props: [
        "class",
        "gridClass",
        "gridEvents",
        "gridOptions",
        "persistenceKey",
        "tableFeatures",
        "tableTitle",
        "viewAdapter",
      ],
      slots: Object as SlotsType<DesktopVxeGridSlots<Row>>,
    },
  );
  return [Grid, api] as const;
}

function downloadBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = url;
  link.download = fileName;
  document.body.append(link);
  try {
    link.click();
  } finally {
    link.remove();
    window.setTimeout(() => URL.revokeObjectURL(url), 60_000);
  }
}

function toolbarButton(options: {
  active?: boolean;
  busy?: boolean;
  disabled?: boolean;
  icon: typeof Download;
  label: string;
  onClick: () => Promise<unknown> | unknown;
}) {
  const Icon = options.busy ? LoaderCircle : options.icon;
  return h(
    "button",
    {
      "aria-busy": options.busy || undefined,
      "aria-pressed": options.active || undefined,
      class: ["desktop-vxe-grid__tool", { active: options.active, busy: options.busy }],
      disabled: options.busy || options.disabled,
      title: options.label,
      type: "button",
      onClick: options.onClick,
    },
    [
      h(Icon, {
        "aria-hidden": "true",
        "data-loading-indicator": options.busy || undefined,
        size: 15,
      }),
      options.label,
    ],
  );
}

export type UseVbenVxeGrid = typeof useVbenVxeGrid;
