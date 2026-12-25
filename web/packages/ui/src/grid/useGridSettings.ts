import { nextTick, onBeforeUnmount, onMounted, ref, type Ref } from "vue";
import type { VxeGridInstance } from "vxe-table";
import type { DesktopVxeGridApi } from "./api";
import { loadGridPresentation, saveGridSettings } from "./persistence";
import {
  applyGridView,
  captureGridView,
  createGridView,
  gridPresentationOptions,
  loadGridViewPreferences,
  normalizeName,
  saveGridViews,
  type DesktopGridDensity,
  type DesktopGridSavedView,
  type DesktopGridViewState,
} from "./savedViews";
import {
  gridSettingsColumns,
  settingsColumnState,
  validSettingsDraft,
  type GridSettingsColumn,
  type GridSettingsDraft,
} from "./settingsColumns";

export function useGridSettings<Row extends object>(
  grid: Ref<VxeGridInstance<Row> | undefined>,
  api: DesktopVxeGridApi<Row>,
  gridId: string,
) {
  const open = ref(false);
  const busy = ref(false);
  const error = ref("");
  const views = ref<DesktopGridSavedView[]>([]);
  const selectedId = ref("");
  const columns = ref<GridSettingsColumn[]>([]);
  const density = ref<DesktopGridDensity>("standard");
  const stripe = ref(true);
  const border = ref(true);
  let disposed = false;
  onBeforeUnmount(() => {
    disposed = true;
  });

  function snapshot(): void {
    if (!grid.value) return;
    columns.value = gridSettingsColumns(grid.value);
    const state = captureGridView(grid.value, api.state.gridOptions);
    density.value = state.density;
    stripe.value = state.stripe;
    border.value = state.border;
  }

  async function applyState(state: DesktopGridViewState, restoreQuery = true): Promise<void> {
    if (!grid.value || !api.isMounted) return;
    api.setGridOptions(await applyGridView(grid.value, state, api.state.viewAdapter, restoreQuery));
    await nextTick();
    if (restoreQuery && api.state.gridOptions.proxyConfig) await api.reload();
    await saveGridSettings(gridId, state.columns, {
      border: state.border,
      density: state.density,
      stripe: state.stripe,
    });
    snapshot();
  }

  onMounted(async () => {
    if (api.state.tableFeatures?.settings === false && api.state.tableFeatures?.views === false)
      return;
    const preferences = await loadGridViewPreferences(gridId);
    if (disposed) return;
    views.value = preferences.views;
    selectedId.value = preferences.activeViewId;
    await nextTick();
    const active = views.value.find((view) => view.id === selectedId.value);
    if (active && grid.value && api.isMounted) {
      try {
        await applyState(active.state);
      } catch (caught) {
        error.value = caught instanceof Error ? caught.message : "恢复视图失败";
      }
    } else if (grid.value && api.isMounted) {
      try {
        const saved = await loadGridPresentation(gridId);
        if (
          !disposed &&
          (saved.density || saved.border !== undefined || saved.stripe !== undefined)
        ) {
          const current = captureGridView(grid.value, api.state.gridOptions);
          api.setGridOptions(
            gridPresentationOptions<Row>({
              border: saved.border ?? current.border,
              density: saved.density ?? current.density,
              stripe: saved.stripe ?? current.stripe,
            }),
          );
        }
      } catch (caught) {
        error.value = caught instanceof Error ? caught.message : "恢复表格外观失败";
      }
    }
  });

  function begin(): void {
    if (!grid.value || busy.value) return;
    error.value = "";
    snapshot();
    open.value = true;
  }

  function draftState(draft: GridSettingsDraft): DesktopGridViewState {
    if (!grid.value || !validSettingsDraft(draft))
      throw new Error("至少显示一列, 列宽应为 40 至 10000 的整数");
    return {
      ...captureGridView(grid.value, api.state.gridOptions, api.state.viewAdapter),
      columns: settingsColumnState(draft.columns),
      density: draft.density,
      stripe: draft.stripe,
      border: draft.border,
    };
  }

  async function apply(draft: GridSettingsDraft): Promise<void> {
    if (busy.value || !grid.value) return;
    busy.value = true;
    error.value = "";
    try {
      const state = draftState(draft);
      const changed =
        draft.density !== density.value ||
        draft.stripe !== stripe.value ||
        draft.border !== border.value ||
        JSON.stringify(settingsColumnState(draft.columns)) !==
          JSON.stringify(settingsColumnState(columns.value));
      if (changed) selectedId.value = "";
      await applyState(state, false);
      await saveGridViews(gridId, views.value, selectedId.value);
      open.value = false;
    } catch (caught) {
      error.value = caught instanceof Error ? caught.message : "应用设置失败, 请重试";
    } finally {
      busy.value = false;
    }
  }

  async function activate(id: string): Promise<void> {
    if (busy.value || !grid.value) return;
    const view = views.value.find((item) => item.id === id);
    if (!view) return;
    busy.value = true;
    error.value = "";
    try {
      await applyState(view.state);
      await saveGridViews(gridId, views.value, id);
      selectedId.value = id;
    } catch (caught) {
      error.value = caught instanceof Error ? caught.message : "启用视图失败, 请重试";
    } finally {
      busy.value = false;
    }
  }

  async function save(name: string, draft: GridSettingsDraft): Promise<void> {
    if (busy.value || !grid.value) return;
    busy.value = true;
    error.value = "";
    try {
      const normalized = normalizeName(name);
      if (views.value.some((view) => view.name === normalized)) throw new Error("已存在同名视图");
      if (views.value.length >= 20) throw new Error("每个表格最多保存 20 个视图");
      const view = createGridView(normalized, draftState(draft));
      const next = [...views.value, view];
      await applyState(view.state, false);
      await saveGridViews(gridId, next, view.id);
      views.value = next;
      selectedId.value = view.id;
    } catch (caught) {
      error.value = caught instanceof Error ? caught.message : "保存视图失败, 请重试";
    } finally {
      busy.value = false;
    }
  }

  async function update(id: string, draft: GridSettingsDraft): Promise<void> {
    if (busy.value || !grid.value) return;
    const view = views.value.find((item) => item.id === id);
    if (!view) return;
    busy.value = true;
    error.value = "";
    try {
      const updated = { ...view, state: draftState(draft), updatedAt: new Date().toISOString() };
      const next = views.value.map((item) => (item.id === id ? updated : item));
      if (selectedId.value === id) await applyState(updated.state, false);
      await saveGridViews(gridId, next, selectedId.value);
      views.value = next;
    } catch (caught) {
      error.value = caught instanceof Error ? caught.message : "更新视图失败, 请重试";
    } finally {
      busy.value = false;
    }
  }

  async function remove(id: string): Promise<void> {
    if (busy.value) return;
    busy.value = true;
    error.value = "";
    try {
      const next = views.value.filter((view) => view.id !== id);
      const active = selectedId.value === id ? "" : selectedId.value;
      await saveGridViews(gridId, next, active);
      views.value = next;
      selectedId.value = active;
    } catch (caught) {
      error.value = caught instanceof Error ? caught.message : "删除视图失败, 请重试";
    } finally {
      busy.value = false;
    }
  }

  return {
    open,
    busy,
    error,
    views,
    selectedId,
    columns,
    density,
    stripe,
    border,
    begin,
    apply,
    activate,
    save,
    update,
    remove,
  };
}
