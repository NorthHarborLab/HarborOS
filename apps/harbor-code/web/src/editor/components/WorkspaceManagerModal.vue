<script setup lang="ts">
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import {
  Folder,
  FolderOpen,
  GitBranch,
  Pin,
  PinOff,
  RefreshCw,
  Search,
  Trash2,
} from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import type { ManagedWorkspaceEntry } from "../definitions/types";

const props = defineProps<{
  open: boolean;
  startup: boolean;
  loading: boolean;
  busy: boolean;
  currentRootPath: string;
  lastRootPath: string;
  items: readonly ManagedWorkspaceEntry[];
}>();

const emit = defineEmits<{
  open: [rootPath: string];
  "add-directory": [];
  refresh: [];
  "toggle-pin": [rootPath: string];
  remove: [rootPath: string];
  close: [];
}>();

const query = ref("");
const selectedPath = ref("");

const filteredItems = computed(() => {
  const term = query.value.trim().toLowerCase();
  if (!term) return props.items;
  return props.items.filter((item) =>
    [item.name, item.projectName, item.workspaceName, item.rootPath, item.branch ?? ""]
      .join(" ")
      .toLowerCase()
      .includes(term),
  );
});

watch(
  () => props.open,
  (isOpen) => {
    if (!isOpen) return;
    query.value = "";
    const preferred =
      (props.currentRootPath &&
        props.items.find((item) => item.rootPath === props.currentRootPath)?.rootPath) ||
      (props.lastRootPath &&
        props.items.find((item) => item.rootPath === props.lastRootPath)?.rootPath) ||
      props.items[0]?.rootPath ||
      "";
    selectedPath.value = preferred;
  },
  { immediate: true },
);

watch(
  () => props.items,
  (next) => {
    if (!props.open) return;
    if (selectedPath.value && next.some((item) => item.rootPath === selectedPath.value)) return;
    selectedPath.value =
      (props.lastRootPath && next.find((item) => item.rootPath === props.lastRootPath)?.rootPath) ||
      next[0]?.rootPath ||
      "";
  },
);

function confirmOpen(): void {
  if (!selectedPath.value || props.busy) return;
  emit("open", selectedPath.value);
}

function handleDoubleClick(rootPath: string): void {
  if (props.busy) return;
  selectedPath.value = rootPath;
  emit("open", rootPath);
}
</script>

<template>
  <FormModal
    class="hw-compact-modal hw-workspace-modal"
    :open="props.open"
    :title="props.startup ? '选择工作空间' : '工作空间管理'"
    confirm-text="打开工作空间"
    busy-text="正在打开…"
    :busy="props.busy"
    :show-reset="false"
    :maximizable="false"
    :confirm-disabled="!selectedPath"
    @cancel="emit('close')"
    @confirm="confirmOpen"
  >
    <div class="wm-body">
      <div class="wm-toolbar">
        <label class="wm-search">
          <Search :size="14" />
          <input
            v-model="query"
            type="search"
            placeholder="搜索工作空间名称、分支或路径…"
            aria-label="搜索工作空间"
          />
        </label>
        <button
          type="button"
          class="button wm-btn"
          :disabled="props.busy"
          title="从宿主机选择并添加目录到工作空间列表"
          @click="emit('add-directory')"
        >
          <FolderOpen :size="14" />
          <span>添加目录…</span>
        </button>
        <button
          type="button"
          class="hw-icon"
          :disabled="props.loading || props.busy"
          title="刷新已登记工作区"
          aria-label="刷新已登记工作区"
          @click="emit('refresh')"
        >
          <RefreshCw :size="14" :class="{ 'cs-spin': props.loading }" />
        </button>
      </div>

      <div class="wm-list" role="listbox" aria-label="工作空间列表">
        <p v-if="props.loading && filteredItems.length === 0" class="wm-empty" role="status">
          正在加载工作空间列表…
        </p>
        <p v-else-if="filteredItems.length === 0" class="wm-empty">
          {{
            query ? "没有匹配的工作空间" : "暂无工作空间，请点击右上角“添加目录…”选择宿主机目录。"
          }}
        </p>
        <div
          v-for="item in filteredItems"
          :key="item.rootPath"
          role="option"
          tabindex="0"
          class="wm-item"
          :aria-selected="selectedPath === item.rootPath"
          :class="{ 'is-selected': selectedPath === item.rootPath }"
          @click="selectedPath = item.rootPath"
          @dblclick="handleDoubleClick(item.rootPath)"
          @keydown.enter.prevent="handleDoubleClick(item.rootPath)"
        >
          <span class="wm-icon">
            <Folder :size="16" />
          </span>
          <div class="wm-info">
            <div class="wm-title-row">
              <strong class="wm-name" :title="item.name">{{ item.name }}</strong>
              <span v-if="item.rootPath === props.currentRootPath" class="wm-badge is-accent">
                当前
              </span>
              <span v-else-if="item.rootPath === props.lastRootPath" class="wm-badge">
                上次打开
              </span>
              <span class="wm-badge">
                {{ item.isExternal ? "本地目录" : "已登记项目" }}
              </span>
              <span v-if="item.branch" class="wm-branch" :title="item.branch">
                <GitBranch :size="11" />
                <span>{{ item.branch }}</span>
              </span>
            </div>
            <span class="wm-path" :title="item.rootPath">{{ item.rootPath }}</span>
          </div>
          <div class="wm-actions" @click.stop @dblclick.stop @keydown.enter.stop>
            <button
              type="button"
              class="hw-icon"
              :title="item.pinned ? '取消置顶' : '置顶工作空间'"
              :aria-label="item.pinned ? '取消置顶' : '置顶工作空间'"
              :class="{ 'is-pinned': item.pinned }"
              @click="emit('toggle-pin', item.rootPath)"
            >
              <PinOff v-if="item.pinned" :size="14" />
              <Pin v-else :size="14" />
            </button>
            <button
              type="button"
              class="hw-icon"
              data-danger="true"
              title="从工作空间列表移除（不删除磁盘文件）"
              aria-label="从工作空间列表移除"
              @click="emit('remove', item.rootPath)"
            >
              <Trash2 :size="14" />
            </button>
          </div>
        </div>
      </div>

      <p class="wm-hint">
        双击列表项可直接打开工作空间；点击“添加目录…”可将宿主机任意受控目录加入工作空间管理。
      </p>
    </div>
  </FormModal>
</template>

<style scoped>
.wm-body {
  display: grid;
  gap: 10px;
  min-width: 0;
  font: 13px/1.5 var(--font-sans);
}
.wm-toolbar {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
}
.wm-search {
  display: flex;
  align-items: center;
  gap: 6px;
  flex: 1;
  min-width: 0;
  height: 30px;
  padding: 0 8px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
  color: var(--text-muted);
}
.wm-search:focus-within {
  border-color: var(--accent);
}
.wm-search input {
  flex: 1;
  min-width: 0;
  border: 0;
  background: transparent;
  color: var(--text);
  font: inherit;
  outline: none;
  padding: 0;
}
.wm-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  height: 30px;
  padding: 0 10px;
  line-height: 1;
  font-size: 12px;
  white-space: nowrap;
}
.wm-btn :deep(svg) {
  display: block;
  flex: none;
}
.wm-list {
  display: flex;
  flex-direction: column;
  gap: 4px;
  height: clamp(200px, 42vh, 360px);
  overflow: auto;
  padding: 4px;
  border: 1px solid var(--border);
  border-radius: 6px;
  background: var(--surface-subtle);
}
.wm-empty {
  margin: auto;
  padding: 20px 12px;
  color: var(--text-muted);
  text-align: center;
}
.wm-item {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 8px 10px;
  border: 1px solid transparent;
  border-radius: 5px;
  cursor: pointer;
  min-width: 0;
  background: var(--surface);
}
.wm-item:hover {
  background: var(--control-hover);
}
.wm-item.is-selected {
  border-color: var(--accent);
  background: var(--accent-soft);
}
.wm-icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  color: var(--accent-text);
  flex: none;
}
.wm-info {
  display: grid;
  gap: 2px;
  flex: 1;
  min-width: 0;
}
.wm-title-row {
  display: flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
  flex-wrap: wrap;
}
.wm-name {
  font-weight: 600;
  color: var(--text);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.wm-badge {
  display: inline-flex;
  align-items: center;
  height: 18px;
  padding: 0 6px;
  border-radius: 3px;
  background: var(--surface-muted);
  color: var(--text-muted);
  font-size: 11px;
  white-space: nowrap;
}
.wm-badge.is-accent {
  background: var(--accent);
  color: var(--on-accent);
}
.wm-branch {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  color: var(--accent-text);
  font-family: var(--font-mono);
  font-size: 11px;
  white-space: nowrap;
}
.wm-path {
  color: var(--text-muted);
  font: 12px/1.4 var(--font-mono);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.wm-actions {
  display: flex;
  align-items: center;
  gap: 2px;
  flex: none;
}
.wm-actions .is-pinned {
  color: var(--accent-text);
}
.wm-hint {
  margin: 0;
  font-size: 12px;
  color: var(--text-muted);
}
</style>
