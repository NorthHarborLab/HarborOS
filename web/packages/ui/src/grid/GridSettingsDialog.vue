<script setup lang="ts">
import { computed, nextTick, ref, useId, watch } from "vue";
import { Save } from "lucide-vue-next";
import FormModal from "../FormModal.vue";
import { formatDesktopDateTime } from "../dateTime";
import DataDensityControl from "./DataDensityControl.vue";
import { useVbenVxeGrid } from "./useVbenVxeGrid";
import type { DesktopGridDensity, DesktopGridSavedView } from "./savedViews";
import {
  moveSettingsColumn,
  validSettingsDraft,
  type GridSettingsColumn,
  type GridSettingsDraft,
} from "./settingsColumns";

const props = defineProps<{
  open: boolean;
  busy: boolean;
  error: string;
  allowViews: boolean;
  columns: readonly GridSettingsColumn[];
  density: DesktopGridDensity;
  stripe: boolean;
  border: boolean;
  selectedId: string;
  views: readonly DesktopGridSavedView[];
}>();
const emit = defineEmits<{
  cancel: [];
  apply: [draft: GridSettingsDraft];
  save: [name: string, draft: GridSettingsDraft];
  update: [id: string, draft: GridSettingsDraft];
  activate: [id: string];
  delete: [id: string];
}>();
const formId = useId();
const activeTab = ref<"columns" | "views">("columns");
const draftColumns = ref<GridSettingsColumn[]>([]);
const draftDensity = ref<DesktopGridDensity>("standard");
const draftStripe = ref(true);
const draftBorder = ref(true);
const name = ref("");
const deletingId = ref("");
const deletingView = computed(() => props.views.find((view) => view.id === deletingId.value));
const draft = computed<GridSettingsDraft>(() => ({
  border: draftBorder.value,
  columns: draftColumns.value,
  density: draftDensity.value,
  stripe: draftStripe.value,
}));
const invalid = computed(() => !validSettingsDraft(draft.value));
const disabledFeatures = { export: false, refresh: false, settings: false, views: false } as const;
const [ColumnGrid, columnGridApi] = useVbenVxeGrid<GridSettingsColumn>({
  tableFeatures: disabledFeatures,
  gridOptions: {
    data: draftColumns.value,
    columns: [
      {
        field: "visible",
        title: "显示",
        width: 56,
        align: "center",
        slots: { default: "visibility" },
      },
      { field: "title", title: "列名称", minWidth: 170, slots: { default: "title" } },
      { field: "width", title: "列宽", width: 110, slots: { default: "width" } },
      { field: "fixed", title: "固定位置", width: 110, slots: { default: "fixed" } },
      { field: "order", title: "顺序", width: 92, align: "center", slots: { default: "order" } },
    ],
    height: "100%",
    pagerConfig: { enabled: false },
    toolbarConfig: { enabled: false, custom: false },
    customConfig: { storage: false },
    rowConfig: { keyField: "key", isHover: true },
  },
});
const [ViewGrid, viewGridApi] = useVbenVxeGrid<DesktopGridSavedView>({
  tableFeatures: disabledFeatures,
  gridOptions: {
    data: [...props.views],
    columns: [
      {
        field: "enabled",
        title: "启用",
        width: 64,
        align: "center",
        slots: { default: "enabled" },
      },
      { field: "name", title: "视图名称", minWidth: 150 },
      { field: "density", title: "数据密度", width: 96, slots: { default: "density" } },
      { field: "updatedAt", title: "更新时间", minWidth: 160, slots: { default: "updated" } },
      {
        field: "actions",
        title: "操作",
        width: 132,
        align: "right",
        slots: { default: "actions" },
      },
    ],
    height: "100%",
    pagerConfig: { enabled: false },
    toolbarConfig: { enabled: false, custom: false },
    customConfig: { storage: false },
    rowConfig: { keyField: "id", isHover: true },
  },
});

function reset(): void {
  draftColumns.value = props.columns.map((column) => ({ ...column }));
  draftDensity.value = props.density;
  draftStripe.value = props.stripe;
  draftBorder.value = props.border;
}
watch(() => props.columns, reset, { immediate: true });
watch(
  () => props.open,
  (open) => {
    if (open) {
      reset();
      activeTab.value = "columns";
      name.value = "";
      deletingId.value = "";
    }
  },
  { immediate: true },
);
watch(draftColumns, (value) => columnGridApi.setGridOptions({ data: value }), {
  deep: true,
  immediate: true,
});
watch(
  () => props.views,
  (value) => viewGridApi.setGridOptions({ data: [...value] }),
  { immediate: true },
);
watch(activeTab, async () => {
  await nextTick();
  await columnGridApi.grid?.recalculate(true);
  await viewGridApi.grid?.recalculate(true);
});
watch(
  () => props.busy,
  (busy) => {
    if (!busy && !deletingView.value) deletingId.value = "";
  },
);

function visibility(row: GridSettingsColumn, event: Event): void {
  const checked = (event.target as HTMLInputElement).checked;
  row.visible = checked;
  if (row.group) {
    const index = draftColumns.value.findIndex((column) => column.key === row.key);
    for (let position = index + 1; position < draftColumns.value.length; position++) {
      const child = draftColumns.value[position]!;
      if (child.depth <= row.depth) break;
      if (!child.locked) child.visible = checked;
    }
  }
}
function move(row: GridSettingsColumn, direction: -1 | 1): void {
  draftColumns.value = moveSettingsColumn(draftColumns.value, row.key, direction);
}
function canMove(row: GridSettingsColumn, direction: -1 | 1): boolean {
  const siblings = draftColumns.value.filter((column) => column.parentKey === row.parentKey);
  const index = siblings.findIndex((column) => column.key === row.key);
  return index + direction >= 0 && index + direction < siblings.length;
}
const densityLabels = { compact: "紧凑", standard: "标准", comfortable: "宽松" };
function updatedLabel(view: DesktopGridSavedView): string {
  return formatDesktopDateTime(view.updatedAt, { includeZoneLabel: false });
}
function switchTab(event: KeyboardEvent): void {
  if (!props.allowViews || !["ArrowLeft", "ArrowRight", "Home", "End"].includes(event.key)) return;
  event.preventDefault();
  activeTab.value =
    event.key === "Home"
      ? "columns"
      : event.key === "End"
        ? "views"
        : activeTab.value === "columns"
          ? "views"
          : "columns";
  void nextTick(() => document.getElementById(formId + "-" + activeTab.value + "-tab")?.focus());
}
</script>

<template>
  <FormModal
    :open="open"
    :busy="busy"
    title="表格设置"
    class="grid-settings-modal"
    confirm-text="应用设置"
    :confirm-disabled="invalid"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="emit('apply', draft)"
  >
    <div class="grid-settings-content">
      <p v-if="error" class="settings-error" role="alert">{{ error }}</p>
      <div class="settings-density-row">
        <span>数据密度</span>
        <DataDensityControl v-model="draftDensity" :disabled="busy" />
      </div>
      <div class="settings-appearance-row">
        <span>表格外观</span>
        <label class="settings-checkbox">
          <input v-model="draftStripe" type="checkbox" :disabled="busy" />
          <span>斑马纹</span>
        </label>
        <label class="settings-checkbox">
          <input v-model="draftBorder" type="checkbox" :disabled="busy" />
          <span>网格线</span>
        </label>
      </div>
      <div class="settings-tabs" role="tablist" aria-label="表格设置" @keydown="switchTab">
        <button
          :id="formId + '-columns-tab'"
          type="button"
          role="tab"
          :aria-selected="activeTab === 'columns'"
          :aria-controls="formId + '-columns-panel'"
          :tabindex="activeTab === 'columns' ? 0 : -1"
          @click="activeTab = 'columns'"
        >
          列设置
        </button>
        <button
          v-if="allowViews"
          :id="formId + '-views-tab'"
          type="button"
          role="tab"
          :aria-selected="activeTab === 'views'"
          :aria-controls="formId + '-views-panel'"
          :tabindex="activeTab === 'views' ? 0 : -1"
          @click="activeTab = 'views'"
        >
          已保存视图 <span>{{ views.length }}</span>
        </button>
      </div>
      <div
        v-show="activeTab === 'columns'"
        :id="formId + '-columns-panel'"
        class="settings-panel"
        role="tabpanel"
        :aria-labelledby="formId + '-columns-tab'"
      >
        <p class="settings-hint">选择显示的列，并设置顺序、列宽和固定位置。</p>
        <div class="settings-table">
          <ColumnGrid>
            <template #visibility="{ row }">
              <input
                type="checkbox"
                :aria-label="'显示 ' + row.title"
                :checked="row.visible"
                :disabled="busy || row.locked"
                @change="visibility(row, $event)"
              />
            </template>
            <template #title="{ row }"
              ><span :style="{ paddingLeft: row.depth * 16 + 'px' }">{{
                row.title
              }}</span></template
            >
            <template #width="{ row }">
              <span v-if="row.group">—</span>
              <input
                v-else
                v-model.number="row.width"
                class="column-width-input"
                type="number"
                :min="row.minWidth"
                max="10000"
                step="1"
                :aria-label="row.title + ' 列宽'"
                :disabled="busy"
              />
            </template>
            <template #fixed="{ row }">
              <select
                v-model="row.fixed"
                :aria-label="row.title + ' 固定位置'"
                :disabled="busy || Boolean(row.parentKey)"
              >
                <option value="">不固定</option>
                <option value="left">左侧</option>
                <option value="right">右侧</option>
              </select>
            </template>
            <template #order="{ row }">
              <div class="table-row-actions">
                <button
                  class="table-row-action"
                  type="button"
                  :aria-label="'上移 ' + row.title"
                  :disabled="busy || !canMove(row, -1)"
                  @click="move(row, -1)"
                >
                  上移
                </button>
                <button
                  class="table-row-action"
                  type="button"
                  :aria-label="'下移 ' + row.title"
                  :disabled="busy || !canMove(row, 1)"
                  @click="move(row, 1)"
                >
                  下移
                </button>
              </div>
            </template>
          </ColumnGrid>
        </div>
      </div>
      <div
        v-show="activeTab === 'views'"
        :id="formId + '-views-panel'"
        class="settings-panel"
        role="tabpanel"
        :aria-labelledby="formId + '-views-tab'"
      >
        <div class="settings-save-row">
          <label class="settings-field"
            ><span>视图名称</span
            ><input
              v-model.trim="name"
              maxlength="80"
              autocomplete="off"
              :disabled="busy"
              placeholder="为当前设置命名"
          /></label>
          <button
            class="settings-button primary"
            type="button"
            :disabled="busy || invalid || !name"
            @click="emit('save', name, draft)"
          >
            <Save :size="14" />保存为新视图
          </button>
        </div>
        <p class="settings-hint">
          保存列设置、数据密度和表格外观；已配置的筛选、排序及每页条数也会保留。
        </p>
        <div class="settings-table">
          <ViewGrid>
            <template #enabled="{ row }">
              <label class="saved-view-toggle" :class="{ enabled: selectedId === row.id }">
                <input
                  :name="formId + '-enabled-view'"
                  type="radio"
                  :aria-label="'启用 ' + row.name"
                  :checked="selectedId === row.id"
                  :disabled="busy"
                  @change="emit('activate', row.id)"
                />
                <span aria-hidden="true" />
              </label>
            </template>
            <template #density="{ row }">{{ densityLabels[row.state.density] }}</template>
            <template #updated="{ row }">{{ updatedLabel(row) }}</template>
            <template #actions="{ row }">
              <div class="table-row-actions">
                <button
                  class="table-row-action"
                  type="button"
                  :aria-label="'更新 ' + row.name"
                  :disabled="busy || invalid"
                  @click="emit('update', row.id, draft)"
                >
                  更新
                </button>
                <button
                  class="table-row-action danger"
                  type="button"
                  :aria-label="'删除 ' + row.name"
                  :disabled="busy"
                  @click="deletingId = row.id"
                >
                  删除
                </button>
              </div>
            </template>
          </ViewGrid>
        </div>
        <p class="settings-hint" role="status">
          {{ selectedId ? "已启用的视图会在下次打开表格时恢复。" : "当前使用未保存的表格设置。" }}
        </p>
      </div>
    </div>
  </FormModal>
  <FormModal
    :open="Boolean(deletingView)"
    :busy="busy"
    title="删除视图"
    confirm-text="删除"
    :show-reset="false"
    class="grid-view-delete-modal"
    @cancel="deletingId = ''"
    @confirm="emit('delete', deletingId)"
  >
    <p>确认删除视图「{{ deletingView?.name }}」？表格数据不会删除。</p>
  </FormModal>
</template>

<style scoped>
.grid-settings-modal {
  width: min(920px, calc(100vw - 32px));
  height: min(660px, calc(100dvh - 32px));
}
.grid-settings-modal.expanded {
  width: calc(100vw - 24px);
  height: calc(100dvh - 24px);
}
.grid-settings-modal :deep(.modal-body) {
  padding: 16px;
  display: flex;
  flex-direction: column;
}
.grid-settings-content {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-height: 0;
  gap: 12px;
  color: var(--text);
}
.settings-density-row {
  display: flex;
  align-items: center;
  gap: 16px;
  font-size: 13px;
}
.settings-appearance-row {
  display: flex;
  align-items: center;
  gap: 16px;
  font-size: 13px;
}
.settings-checkbox {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  cursor: pointer;
}
.settings-checkbox input {
  width: 16px;
  height: 16px;
  margin: 0;
  accent-color: var(--accent);
}
.settings-checkbox:has(input:disabled) {
  opacity: 0.55;
  cursor: default;
}
.settings-checkbox:has(input:focus-visible) {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}
.settings-tabs {
  display: flex;
  flex: none;
  gap: 20px;
  border-bottom: 1px solid var(--border);
}
.settings-tabs button {
  min-height: 38px;
  padding: 6px 4px;
  color: var(--text-muted);
  background: transparent;
  border: 0;
  border-bottom: 2px solid transparent;
  font: inherit;
  font-size: 13px;
  cursor: pointer;
}
.settings-tabs button[aria-selected="true"] {
  border-bottom-color: var(--accent);
  color: var(--accent-text);
  font-weight: 600;
}
.settings-tabs span {
  margin-left: 4px;
  font-size: 11px;
  font-variant-numeric: tabular-nums;
}
.settings-panel {
  display: flex;
  flex: 1;
  min-height: 0;
  flex-direction: column;
  gap: 10px;
}
.settings-table {
  flex: 1;
  min-height: 210px;
  overflow: hidden;
}
.settings-hint {
  flex: none;
  margin: 0;
  color: var(--text-muted);
  font-size: 12px;
  line-height: 1.5;
}
.settings-save-row {
  display: flex;
  gap: 10px;
  align-items: end;
  flex: none;
}
.settings-field {
  display: grid;
  flex: 1;
  gap: 5px;
  font-size: 12px;
}
.settings-field input,
.settings-table input[type="number"],
.settings-table select {
  min-width: 0;
  width: 100%;
  min-height: 28px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  padding: 4px 6px;
  color: var(--text);
  background: var(--control);
  font: inherit;
}
.settings-field input {
  min-height: 32px;
}
.settings-table input[type="checkbox"] {
  width: 16px;
  height: 16px;
  accent-color: var(--accent);
}
.settings-order,
.settings-view-actions {
  display: flex;
  justify-content: center;
  gap: 4px;
}
.settings-view-actions {
  justify-content: flex-end;
}
.settings-icon-button,
.settings-text-button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 3px;
  min-width: 26px;
  min-height: 26px;
  padding: 3px 5px;
  border: 0;
  border-radius: 4px;
  color: var(--accent-text);
  background: transparent;
  font: inherit;
  font-size: 12px;
  cursor: pointer;
  white-space: nowrap;
}
.settings-icon-button:hover:not(:disabled),
.settings-text-button:hover:not(:disabled) {
  background: var(--control-hover);
}
.settings-button {
  display: inline-flex;
  min-height: 32px;
  flex: none;
  align-items: center;
  gap: 6px;
  padding: 6px 10px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  font: inherit;
  font-size: 12px;
  cursor: pointer;
  white-space: nowrap;
}
.settings-button.primary {
  color: var(--on-accent);
  background: var(--accent);
  border-color: var(--accent);
}
.danger {
  color: var(--danger);
}
.settings-error {
  margin: 0;
  color: var(--danger);
  font-size: 12px;
  line-height: 1.5;
}
button:disabled {
  opacity: 0.55;
  cursor: default;
}
.settings-tabs button:focus-visible,
.settings-icon-button:focus-visible,
.settings-text-button:focus-visible,
.settings-button:focus-visible,
.settings-field input:focus-visible,
.settings-table select:focus-visible,
.column-width-input:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}
.saved-view-toggle {
  position: relative;
  display: inline-flex;
  width: 34px;
  height: 20px;
  vertical-align: middle;
  cursor: pointer;
}
.saved-view-toggle input {
  position: absolute;
  opacity: 0;
  inset: 0;
  width: 100%;
  height: 100%;
  margin: 0;
  z-index: 1;
  cursor: inherit;
}
.saved-view-toggle > span {
  position: absolute;
  inset: 0;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
}
.saved-view-toggle > span::after {
  position: absolute;
  content: "";
  left: 3px;
  top: 3px;
  width: 12px;
  height: 12px;
  border-radius: 2px;
  background: var(--text-muted);
  transition: transform var(--motion-fast, 120ms) var(--motion-ease-standard, ease);
}
.saved-view-toggle.enabled > span {
  background: var(--accent);
  border-color: var(--accent);
}
.saved-view-toggle.enabled > span::after {
  transform: translateX(14px);
  background: var(--on-accent);
}
.saved-view-toggle:has(input:focus-visible) {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
  border-radius: 4px;
}
.saved-view-toggle:has(input:disabled) {
  opacity: 0.55;
  cursor: default;
}
.grid-view-delete-modal {
  width: min(420px, calc(100vw - 32px));
}
@media (max-width: 720px) {
  .settings-density-row {
    justify-content: space-between;
    gap: 8px;
  }
  .settings-save-row {
    flex-wrap: wrap;
  }
  .settings-field {
    flex-basis: 100%;
  }
  .grid-settings-modal :deep(.modal-body) {
    padding: 12px;
  }
}
@media (prefers-reduced-motion: reduce) {
  .saved-view-toggle > span::after {
    transition: none;
  }
}
</style>
