<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { Pencil, X, Folder, ArrowUpRight } from "lucide-vue-next";
import { useMotion } from "@desktop/ui/useMotion";
import { vInteractive } from "@desktop/ui/interaction";
import { appIconStyle } from "@desktop/ui/appAppearance";
import { isGraphicAppIcon } from "@desktop/ui/appIcons";
import { createSnowflakeId, type AppManifest } from "@desktop/core";
import AppIcon from "@desktop/ui/AppIcon.vue";
import FormModal from "@desktop/ui/FormModal.vue";
import TextInput from "@desktop/ui/TextInput.vue";
import { useDesktopFeedbackStore } from "../../feedback/store";
import {
  cloneLayout,
  fitEntries,
  freeCell,
  type DesktopEntry,
  type DesktopLayout,
  type GridCell,
} from "../layout";
import { defaultGrid, gridColumns } from "../gridSettings";
import DesktopWidget from "./DesktopWidget.vue";
import { widgetLayout, type WidgetServices } from "../widgets";
import { moveEntries, collectEntries, deleteEntries } from "../bulkLayout";
import { useDesktopSelection } from "../useDesktopSelection";
const props = defineProps<{
  apps: AppManifest[];
  widgetApps?: AppManifest[];
  services?: WidgetServices;
  layout: DesktopLayout;
  badges: Record<string, number>;
}>();
const emit = defineEmits<{
  change: [DesktopLayout];
  open: [AppManifest];
  unpin: [string];
  edit: [layout: DesktopLayout, unpinIds: string[]];
  selection: [count: number, canCollect: boolean];
  undo: [];
  redo: [];
}>();
const feedback = useDesktopFeedbackStore();
const width = ref(innerWidth);
const height = ref(innerHeight);
const availableWidth = ref(innerWidth);
const gridContainer = ref<HTMLElement>();
const dimensions = computed(() => props.layout.grid ?? defaultGrid);
const columns = computed(() => gridColumns(width.value, dimensions.value));
const glyphSize = computed(() => Math.round(dimensions.value.iconSize / 4) * 2);
const previewSize = computed(() => Math.floor(dimensions.value.iconSize / 6) * 2);
const grid = computed(() => widgetLayout(props.layout, props.widgetApps ?? [], columns.value));
const fitted = computed(() => grid.value.entries);
const byId = computed(() => new Map(props.apps.map((app) => [app.id, app])));
const items = computed(() =>
  fitted.value.filter((entry) => entry.kind === "folder" || byId.value.has(entry.appId)),
);
const selection = useDesktopSelection(() => items.value);
const { selected, area: selectionArea, style: selectionStyle } = selection;
const canCollect = computed(
  () =>
    selected.value.length > 0 &&
    items.value
      .filter((entry) => selected.value.includes(entry.id))
      .every((entry) => entry.kind === "app"),
);
watch([selected, canCollect], () => emit("selection", selected.value.length, canCollect.value), {
  immediate: true,
});
async function selectionAction(action: "open" | "delete" | "collect") {
  const entries = items.value.filter((entry) => selected.value.includes(entry.id));
  if (!entries.length) return;
  if (action === "open") {
    // Only one folder dialog can be open; apps open independently.
    for (const entry of entries.filter((item) => item.kind === "app")) void openEntry(entry);
    const folder = entries.find((entry) => entry.kind === "folder");
    if (folder) void openEntry(folder);
  } else if (action === "collect" && canCollect.value) {
    emit("change", collectEntries({ ...props.layout, entries: fitted.value }, selected.value));
  } else if (
    action === "delete" &&
    (await feedback.question(
      `删除选中的 ${entries.length} 个桌面图标？应用仍可从开始菜单打开；文件夹内的快捷方式将移回桌面。`,
      "删除桌面图标",
      "删除",
    ))
  ) {
    const result = deleteEntries(
      { ...props.layout, entries: fitted.value },
      selected.value,
      columns.value,
    );
    emit("edit", result.layout, result.unpinIds);
  }
}
function keyboard(event: KeyboardEvent) {
  if (
    !(event.target instanceof Element) ||
    event.target.closest("input, textarea, dialog, [contenteditable]")
  )
    return;
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "a") {
    event.preventDefault();
    selection.all();
  } else if (event.key === "Delete") {
    event.preventDefault();
    selectionAction("delete");
  } else if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "z") {
    event.preventDefault();
    if (event.shiftKey) emit("redo");
    else emit("undo");
  }
}
const rows = computed(() =>
  Math.max(
    Math.floor(height.value / dimensions.value.cellHeight),
    ...items.value.map((item) => item.cell.row + 1),
    ...grid.value.items
      .filter((item) => item.definition.snapToGrid !== false)
      .map((item) => item.placement.row + item.placement.rows),
    1,
  ),
);
const cells = computed(() =>
  Array.from({ length: rows.value * columns.value }, (_, index) => ({
    col: index % columns.value,
    row: Math.floor(index / columns.value),
  })),
);
const gridStyle = computed(() => ({
  "--icon-size": `${dimensions.value.iconSize}px`,
  "--cell-width": `${dimensions.value.cellWidth}px`,
  gridTemplateColumns: `repeat(${columns.value}, ${dimensions.value.cellWidth}px)`,
  gridTemplateRows: `repeat(${rows.value}, ${dimensions.value.cellHeight}px)`,
}));
const dragged = ref("");
const activeFolderId = ref("");
const folder = computed(() =>
  props.layout.entries.find(
    (entry) => entry.kind === "folder" && entry.id === activeFolderId.value,
  ),
);
const folderApps = computed(() =>
  folder.value?.kind === "folder"
    ? folder.value.appIds.flatMap((id) => byId.value.get(id) ?? [])
    : [],
);
const folderDialog = ref<HTMLDialogElement>();
const folderMotion = useMotion();
const editOpen = ref(false);
const editId = ref("");
const draftName = ref("");
const originalName = ref("");
const editKind = ref<"app" | "folder">("folder");
const propertyId = ref("");
const propertyEntry = computed(() =>
  props.layout.entries.find((entry) => entry.id === propertyId.value),
);
const propertyApp = computed(() =>
  propertyEntry.value?.kind === "app" ? byId.value.get(propertyEntry.value.appId) : undefined,
);
const propertyContents = computed(() =>
  propertyEntry.value
    ? appsFor(propertyEntry.value)
        .map((app) => app.name)
        .join("、") || "空文件夹"
    : "",
);
const propertyTitle = computed(() => (propertyEntry.value ? title(propertyEntry.value) : ""));
const nameLabel = computed(() => (editKind.value === "app" ? "图标名称" : "文件夹名称"));
const editorTitle = computed(() =>
  !editId.value ? "新建文件夹" : editKind.value === "app" ? "重命名图标" : "重命名文件夹",
);
const validName = computed(
  () => Boolean(draftName.value.trim()) && draftName.value.trim().length <= 40,
);
const gridResize = new ResizeObserver(([entry]) => {
  if (entry) {
    height.value = entry.contentRect.height;
    availableWidth.value = entry.contentRect.width;
  }
  width.value = innerWidth;
});
onMounted(() => {
  if (gridContainer.value) gridResize.observe(gridContainer.value);
});
onBeforeUnmount(() => gridResize.disconnect());
const isGraphicAppIconFor = (app?: AppManifest) =>
  isGraphicAppIcon(app ? { name: app.icon, appId: app.id, src: app.iconUrl } : undefined);
const cellStyle = (cell: GridCell) => ({ gridColumn: cell.col + 1, gridRow: cell.row + 1 });
const title = (entry: DesktopEntry) =>
  entry.kind === "folder"
    ? entry.name
    : (props.layout.names?.[entry.appId] ?? byId.value.get(entry.appId)?.name ?? "");
const appsFor = (entry: DesktopEntry) =>
  entry.kind === "folder" ? entry.appIds.flatMap((id) => byId.value.get(id) ?? []) : [];
const count = (entry: DesktopEntry) =>
  entry.kind === "app"
    ? (props.badges[entry.appId] ?? 0)
    : appsFor(entry).reduce((sum, app) => sum + (props.badges[app.id] ?? 0), 0);
const badgeText = (value: number) => (value > 99 ? "99+" : String(value));
function startDrag(event: DragEvent, id: string) {
  selection.prepare(id);
  dragged.value = id;
  event.dataTransfer?.setData("text/plain", id);
  if (event.dataTransfer) event.dataTransfer.effectAllowed = "move";
}
function dropCell(cell: GridCell) {
  if (!dragged.value) return;
  emit(
    "change",
    moveEntries(
      { ...props.layout, entries: fitted.value },
      selected.value,
      dragged.value,
      cell,
      columns.value,
    ),
  );
  dragged.value = "";
}
function dropEntry(entry: DesktopEntry) {
  if (!dragged.value) return;
  if (selected.value.includes(entry.id)) {
    dragged.value = "";
    return;
  }
  const next = collectEntries({ ...props.layout, entries: fitted.value }, selected.value, entry.id);
  emit("change", next);
  dragged.value = "";
}
function moveKey(event: KeyboardEvent, entry: DesktopEntry) {
  if (!event.altKey || !["ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight"].includes(event.key))
    return;
  event.preventDefault();
  selection.prepare(entry.id);
  const dx = event.key === "ArrowLeft" ? -1 : event.key === "ArrowRight" ? 1 : 0;
  const dy = event.key === "ArrowUp" ? -1 : event.key === "ArrowDown" ? 1 : 0;
  emit(
    "change",
    moveEntries(
      { ...props.layout, entries: fitted.value },
      selected.value,
      entry.id,
      {
        col: Math.min(columns.value - 1, Math.max(0, entry.cell.col + dx)),
        row: Math.min(255, Math.max(0, entry.cell.row + dy)),
      },
      columns.value,
    ),
  );
}
async function openEntry(entry: DesktopEntry) {
  if (entry.kind === "app") {
    const app = byId.value.get(entry.appId);
    if (app) emit("open", app);
  } else {
    activeFolderId.value = entry.id;
    await nextTick();
    folderDialog.value?.showModal();
    const panel = folderDialog.value?.querySelector<HTMLElement>(".folder-panel");
    if (panel) folderMotion.enter(panel, undefined, "dialog");
  }
}
function closeFolder() {
  const close = () => {
    folderDialog.value?.close();
    activeFolderId.value = "";
  };
  const panel = folderDialog.value?.querySelector<HTMLElement>(".folder-panel");
  if (panel) folderMotion.leave(panel, close, "dialog");
  else close();
}
function openApp(app: AppManifest) {
  closeFolder();
  emit("open", app);
}
function edit(entry?: DesktopEntry) {
  editId.value = entry?.id ?? "";
  editKind.value = entry?.kind ?? "folder";
  originalName.value = entry ? title(entry) : "新建文件夹";
  draftName.value = originalName.value;
  editOpen.value = true;
}
function saveName() {
  if (!validName.value) return;
  const next = cloneLayout(props.layout);
  const existing = next.entries.find((entry) => entry.id === editId.value);
  if (existing?.kind === "app")
    next.names = { ...next.names, [existing.appId]: draftName.value.trim() };
  else if (existing?.kind === "folder") existing.name = draftName.value.trim();
  else
    next.entries.push({
      id: createSnowflakeId(),
      kind: "folder",
      name: draftName.value.trim(),
      appIds: [],
      cell: freeCell(fitted.value, columns.value),
    });
  emit("change", next);
  editOpen.value = false;
}
function extract(appId: string) {
  const next = cloneLayout(props.layout);
  const entry = next.entries.find((item) => item.id === activeFolderId.value);
  if (entry?.kind !== "folder") return;
  entry.appIds = entry.appIds.filter((id) => id !== appId);
  next.entries.push({
    id: `app:${appId}`,
    kind: "app",
    appId,
    cell: freeCell(fitEntries(next.entries, columns.value), columns.value),
  });
  emit("change", next);
}
function dissolve() {
  if (folder.value?.kind !== "folder") return;
  const ids = [...folder.value.appIds];
  const next = cloneLayout(props.layout);
  next.entries = next.entries.filter((item) => item.id !== activeFolderId.value);
  for (const appId of ids)
    next.entries.push({
      id: `app:${appId}`,
      kind: "app",
      appId,
      cell: freeCell(fitEntries(next.entries, columns.value), columns.value),
    });
  emit("change", next);
  closeFolder();
}
async function entryAction(id: string, action: "open" | "rename" | "delete" | "properties") {
  const entry = props.layout.entries.find((item) => item.id === id);
  if (!entry || (entry.kind === "app" && !byId.value.has(entry.appId))) return;
  if (action === "open") void openEntry(entry);
  else if (action === "rename") edit(entry);
  else if (action === "properties") propertyId.value = id;
  else if (entry.kind === "app") {
    if (
      await feedback.question(
        `从桌面删除“${title(entry)}”快捷方式？应用仍可从开始菜单打开。`,
        "删除快捷方式",
        "删除",
      )
    )
      emit("unpin", entry.appId);
  } else if (
    await feedback.question(
      `删除文件夹“${entry.name}”？其中的应用快捷方式将移回桌面。`,
      "删除文件夹",
      "删除",
    )
  ) {
    const next = cloneLayout(props.layout);
    next.entries = next.entries.filter((item) => item.id !== id);
    for (const appId of entry.appIds)
      next.entries.push({
        id: `app:${appId}`,
        kind: "app",
        appId,
        cell: freeCell(fitEntries(next.entries, columns.value), columns.value),
      });
    emit("change", next);
  }
}
defineExpose({
  createFolder: () => edit(),
  entryAction,
  prepareSelection: selection.prepare,
  selectionAction,
  keyboard,
});
</script>
<template>
  <div
    ref="gridContainer"
    class="desktop-grid-scroll"
    tabindex="0"
    @pointerdown="selection.start"
    @keydown="keyboard"
  >
    <div
      class="desktop-grid"
      :class="{ arranging: dragged }"
      :style="gridStyle"
      aria-label="桌面图标网格"
    >
      <div
        v-for="cell in cells"
        :key="`${cell.col}:${cell.row}`"
        v-memo="[Boolean(dragged)]"
        class="desktop-grid-cell"
        :style="cellStyle(cell)"
        :data-cell="`${cell.col}:${cell.row}`"
        @dragover.prevent
        @drop.prevent="dropCell(cell)"
      />
      <template v-if="services">
        <DesktopWidget
          v-for="item in grid.items"
          :key="[item.app.id, item.app.version, item.definition.id].join(':')"
          :item="item"
          :services="services"
          :columns="columns"
          :grid="dimensions"
          :area-width="availableWidth"
          :area-height="Math.max(height, rows * dimensions.cellHeight)"
        />
      </template>
      <div
        v-for="entry in items"
        :key="entry.id"
        v-memo="[
          entry,
          byId,
          title(entry),
          count(entry),
          selected.includes(entry.id),
          dimensions.iconSize,
        ]"
        class="shortcut-group"
        :style="cellStyle(entry.cell)"
        :class="{ selected: selected.includes(entry.id) }"
        :data-entry-id="entry.id"
        :data-col="entry.cell.col"
        :data-row="entry.cell.row"
      >
        <button
          class="desktop-shortcut"
          v-interactive
          :aria-label="title(entry)"
          aria-keyshortcuts="Alt+ArrowLeft Alt+ArrowRight Alt+ArrowUp Alt+ArrowDown"
          :aria-pressed="selected.includes(entry.id)"
          @click="selection.select(entry.id, $event)"
          draggable="true"
          @dragstart="startDrag($event, entry.id)"
          @dragend="dragged = ''"
          @dragover.prevent
          @drop.prevent.stop="dropEntry(entry)"
          @dblclick="openEntry(entry)"
          @keydown.enter.prevent="openEntry(entry)"
          @keydown="moveKey($event, entry)"
        >
          <span v-if="entry.kind === 'folder'" class="shortcut-icon folder-preview"
            ><AppIcon
              v-for="app in appsFor(entry).slice(0, 4)"
              :key="app.id"
              :app-id="app.id"
              :name="app.icon"
              :src="app.iconUrl"
              :size="previewSize" /><Folder v-if="!appsFor(entry).length" :size="glyphSize"
          /></span>
          <span
            v-else
            class="shortcut-icon"
            :class="{
              'is-graphic': isGraphicAppIconFor(byId.get(entry.appId)),
              'has-custom-bg': Boolean(byId.get(entry.appId)?.iconBackground),
            }"
            :style="
              appIconStyle(byId.get(entry.appId)?.icon ?? '', byId.get(entry.appId)?.iconBackground)
            "
            ><AppIcon
              :app-id="entry.appId"
              :name="byId.get(entry.appId)?.icon ?? 'AppWindow'"
              :src="byId.get(entry.appId)?.iconUrl"
              :frameless="Boolean(byId.get(entry.appId)?.iconBackground)"
              :size="isGraphicAppIconFor(byId.get(entry.appId)) ? dimensions.iconSize : glyphSize"
          /></span>
          <span class="shortcut-name">{{ title(entry) }}</span
          ><span v-if="count(entry)" class="app-badge">{{ badgeText(count(entry)) }}</span>
        </button>
        <button
          v-if="entry.kind === 'app'"
          class="shortcut-remove"
          :aria-label="`移除 ${title(entry)} 快捷方式`"
          @click="emit('unpin', entry.appId)"
        >
          <X :size="12" />
        </button>
        <button
          v-else
          class="shortcut-remove"
          :aria-label="`重命名 ${entry.name}`"
          @click="edit(entry)"
        >
          <Pencil :size="12" />
        </button>
      </div>
    </div>
  </div>
  <div v-if="selectionArea" class="desktop-selection" :style="selectionStyle" aria-hidden="true" />
  <dialog
    ref="folderDialog"
    class="desktop-folder-dialog"
    aria-label="图标文件夹"
    @cancel.prevent="closeFolder"
    @click.self="closeFolder"
  >
    <section class="folder-panel" v-if="folder?.kind === 'folder'">
      <header>
        <div>
          <small>应用文件夹 · {{ folderApps.length }} 个应用</small>
          <h2>{{ folder.name }}</h2>
        </div>
        <button class="icon-button" aria-label="重命名文件夹" @click="edit(folder)">
          <Pencil :size="18" /></button
        ><button class="icon-button" aria-label="关闭文件夹" @click="closeFolder">
          <X :size="22" />
        </button>
      </header>
      <div class="folder-apps">
        <div v-for="app in folderApps" :key="app.id" class="folder-app">
          <button
            v-interactive
            class="desktop-shortcut"
            :aria-label="app.name"
            @click="openApp(app)"
          >
            <span
              class="shortcut-icon"
              :class="{
                'is-graphic': isGraphicAppIconFor(app),
                'has-custom-bg': Boolean(app.iconBackground),
              }"
              :style="appIconStyle(app.icon, app.iconBackground)"
              ><AppIcon
                :app-id="app.id"
                :name="app.icon"
                :src="app.iconUrl"
                :frameless="Boolean(app.iconBackground)"
                :size="isGraphicAppIconFor(app) ? 54 : 28" /></span
            ><span>{{ app.name }}</span
            ><span v-if="badges[app.id]" class="app-badge">{{ badgeText(badges[app.id]!) }}</span>
          </button>
          <button
            class="folder-extract"
            :aria-label="`将 ${app.name} 移出文件夹`"
            @click="extract(app.id)"
          >
            <ArrowUpRight :size="14" />移到桌面
          </button>
        </div>
        <p v-if="!folderApps.length" class="folder-empty">将桌面图标拖到文件夹上，即可收纳应用</p>
      </div>
      <footer>
        <span>点击应用打开 · 点击空白处收起</span><button @click="dissolve">解散文件夹</button>
      </footer>
    </section>
  </dialog>
  <FormModal
    :open="editOpen"
    :title="editorTitle"
    :confirm-disabled="!validName"
    @cancel="editOpen = false"
    @reset="draftName = originalName"
    @confirm="saveName"
  >
    <label class="field-label"
      >{{ nameLabel
      }}<TextInput
        v-model="draftName"
        name="folderName"
        :aria-label="nameLabel"
        required
        maxlength="40"
        autofocus
    /></label>
    <p class="settings-note">最多 40 个字符。名称仅用于当前账号在此浏览器的桌面显示。</p>
  </FormModal>
  <FormModal
    :open="Boolean(propertyEntry)"
    title="图标属性"
    :show-reset="false"
    confirm-text="关闭"
    @cancel="propertyId = ''"
    @confirm="propertyId = ''"
  >
    <dl class="shortcut-properties">
      <dt>名称</dt>
      <dd>{{ propertyTitle }}</dd>
      <dt>类型</dt>
      <dd>{{ propertyApp ? "应用快捷方式" : "图标文件夹" }}</dd>
      <template v-if="propertyApp">
        <dt>应用名称</dt>
        <dd>{{ propertyApp.name }}</dd>
        <dt>包名</dt>
        <dd class="mono">{{ propertyApp.packageName || propertyApp.id }}</dd>
        <dt>版本</dt>
        <dd class="mono">{{ propertyApp.version }}</dd>
        <dt>描述</dt>
        <dd>{{ propertyApp.description || "暂无描述" }}</dd>
      </template>
      <template v-else-if="propertyEntry?.kind === 'folder'">
        <dt>应用数量</dt>
        <dd>{{ appsFor(propertyEntry).length }}</dd>
        <dt>包含应用</dt>
        <dd>{{ propertyContents }}</dd>
      </template>
    </dl>
  </FormModal>
</template>
<style scoped>
.desktop-selection {
  position: fixed;
  pointer-events: none;
  z-index: 3;
  border: 1px solid var(--accent);
  background: color-mix(in srgb, var(--accent) 20%, transparent);
  border-radius: 4px;
}
.shortcut-group.selected .desktop-shortcut {
  background: rgb(255 255 255 / 20%);
  box-shadow: inset 0 0 0 1px rgb(255 255 255 / 55%);
}
.desktop-grid-scroll:focus {
  outline: none;
}

.shortcut-properties {
  display: grid;
  grid-template-columns: 80px 1fr;
  gap: 14px;
  font-size: 13px;
}
.shortcut-properties dt {
  color: var(--text-muted);
}
.shortcut-properties dd {
  margin: 0;
  overflow-wrap: anywhere;
  color: var(--text);
  font-variant-numeric: tabular-nums;
}
.shortcut-properties dd.mono {
  font-family: var(--font-mono);
}
.desktop-grid-scroll {
  position: absolute;
  inset: 20px 24px calc(var(--taskbar-height) + 12px);
  overflow: auto;
}
.desktop-grid {
  display: grid;
  width: fit-content;
}
.desktop-grid-cell {
  border: 1px solid transparent;
  border-radius: 6px;
  margin: 3px;
}
.arranging .desktop-grid-cell {
  border-color: rgb(255 255 255 / 14%);
}
.arranging .desktop-grid-cell:hover {
  background: rgb(255 255 255 / 5%);
}
.shortcut-group {
  align-self: start;
  justify-self: center;
  z-index: 1;
}
.shortcut-group .desktop-shortcut {
  width: calc(var(--cell-width) - 6px);
  min-height: 0;
  line-height: 18px;
}
.shortcut-group .shortcut-icon {
  width: var(--icon-size);
  height: var(--icon-size);
  border-radius: calc(var(--icon-size) * 0.22);
}
.shortcut-group .app-badge {
  right: calc(50% - var(--icon-size) / 2 - 8px);
}
.shortcut-name {
  max-width: 100%;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.folder-preview {
  grid-template-columns: repeat(2, 1fr);
  padding: calc(var(--icon-size) * 0.1);
  gap: 2px;
  background: rgb(255 255 255 / 20%);
  backdrop-filter: blur(12px) saturate(160%);
}
.folder-preview > :only-child {
  grid-column: 1 / -1;
  justify-self: center;
}
.desktop-folder-dialog {
  padding: 0;
  border: 0;
  background: transparent;
  width: 100vw;
  max-width: none;
  height: 100dvh;
  max-height: none;
  margin: 0;
  color: var(--text);
}
.desktop-folder-dialog[open] {
  display: grid;
  place-items: center;
}
.desktop-folder-dialog::backdrop {
  background: var(--backdrop);
  backdrop-filter: blur(12px);
}
.folder-panel {
  width: min(560px, calc(100vw - 48px));
  max-height: calc(100dvh - 120px);
  display: flex;
  flex-direction: column;
  color: var(--text);
  background: var(--surface-glass);
  backdrop-filter: blur(24px) saturate(180%);
  border: 1px solid var(--border);
  border-radius: 12px;
  box-shadow: var(--shadow-elevated);
  padding: 24px;
}
.folder-panel header {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 20px;
}
.folder-panel header > div {
  flex: 1;
  min-width: 0;
}
.folder-panel h2 {
  margin: 6px 0 0;
  color: var(--text-strong);
  font-size: 20px;
  font-weight: 600;
  overflow-wrap: anywhere;
}
.folder-panel small {
  font-size: 12px;
  color: var(--text-muted);
}
.folder-panel .icon-button {
  color: var(--text-muted);
}
.folder-panel .icon-button:hover {
  color: var(--text-strong);
  background: var(--control-hover);
}
.folder-apps {
  display: grid;
  grid-template-columns: repeat(4, 1fr);
  gap: 20px 10px;
  overflow: auto;
  padding: 6px 0 20px;
  min-height: 145px;
}
.folder-app {
  position: relative;
  display: flex;
  align-items: center;
  flex-direction: column;
}
.folder-app .desktop-shortcut {
  position: relative;
  color: var(--text);
  text-shadow: none;
}
.folder-app .desktop-shortcut:hover,
.folder-app .desktop-shortcut:focus-visible {
  background: var(--control-hover);
}
.folder-extract {
  background: none;
  border: 0;
  border-radius: 4px;
  padding: 4px 6px;
  color: var(--text-muted);
  font-size: 11px;
  line-height: 1;
  display: inline-flex;
  align-items: center;
  gap: 4px;
  white-space: nowrap;
}
.folder-extract > svg {
  display: block;
  flex: none;
}
.folder-extract:hover {
  color: var(--accent-text);
  background: var(--control-hover);
}
.folder-empty {
  grid-column: 1 / -1;
  font-size: 13px;
  color: var(--text-muted);
  text-align: center;
  margin: auto;
}
.folder-panel footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  border-top: 1px solid var(--border);
  padding-top: 16px;
  font-size: 12px;
  color: var(--text-muted);
}
.folder-panel footer button {
  border: 0;
  border-radius: 4px;
  padding: 4px 8px;
  background: transparent;
  color: var(--accent-text);
  font-size: 12px;
}
.folder-panel footer button:hover {
  background: var(--control-hover);
}
</style>
