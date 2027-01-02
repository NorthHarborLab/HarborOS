<script setup lang="ts">
import type { DesktopDevGitFileStatus } from "@mistyberry/desktop-sdk";
import FileIcon from "../extensions/FileIcon.vue";
import { computed } from "vue";
import type { ExplorerPreferences } from "../workspace/layout";
import { explorerRows, type ExplorerRow } from "../helpers/explorer";
import "./explorer.css";
import { useGitMenu, type GitAction, type MenuEvent } from "../helpers/gitMenu";
import {
  ChevronDown,
  ChevronRight,
  FileCode2,
  FilePlus2,
  Folder,
  FolderOpen,
  FolderPlus,
  Pencil,
  RefreshCw,
  Trash2,
  Upload,
} from "lucide-vue-next";
import { gitStatusTone } from "../definitions/constants";
import type { DesktopDevEditorTreeEntry, FlattenedTreeRow } from "../definitions/types";

const props = defineProps<{
  currentRootPath: string;
  workspaceTitle: string;
  canWrite: boolean;
  preferences: ExplorerPreferences;
  changes: readonly DesktopDevGitFileStatus[];
  readOnly?: boolean;
  loadingRoot: boolean;
  rows: readonly FlattenedTreeRow[];
  selectedPath: string;
  activeFilePath: string | null;
}>();

const emit = defineEmits<{
  "update:preferences": [preferences: ExplorerPreferences];
  refresh: [];
  "create-file": [parentDir?: string];
  "create-directory": [parentDir?: string];
  "upload-files": [targetDir?: string];
  "toggle-dir": [entry: DesktopDevEditorTreeEntry];
  "open-file": [relativePath: string];
  rename: [entry: DesktopDevEditorTreeEntry];
  delete: [entry: DesktopDevEditorTreeEntry];
}>();

const menu = useGitMenu();
const items = computed(() => explorerRows(props.rows, props.changes));
function handleRowClick(row: ExplorerRow): void {
  if (row.missing) return;
  if (row.entry.kind === "directory") {
    emit("toggle-dir", row.entry);
  } else {
    emit("open-file", row.entry.relativePath);
  }
}

function openRowContextMenu(event: MenuEvent, row: ExplorerRow): void {
  if (row.missing || !menu.value) return;
  const actions: GitAction[] = [];
  if (row.entry.kind === "directory") {
    if (!props.readOnly && props.canWrite) {
      actions.push(
        {
          label: "上传或复制文件…",
          icon: Upload,
          run: () => emit("upload-files", row.entry.relativePath),
        },
        {
          label: "在此目录下新建文件…",
          icon: FilePlus2,
          run: () => emit("create-file", row.entry.relativePath),
        },
        {
          label: "在此目录下新建文件夹…",
          icon: FolderPlus,
          run: () => emit("create-directory", row.entry.relativePath),
        },
      );
    }
  } else {
    actions.push({
      label: "打开文件",
      icon: FileCode2,
      run: () => emit("open-file", row.entry.relativePath),
    });
  }
  if (!props.readOnly && props.canWrite) {
    actions.push(
      {
        label: "重命名…",
        icon: Pencil,
        divider: actions.length > 0,
        run: () => emit("rename", row.entry),
      },
      {
        label: "删除…",
        icon: Trash2,
        danger: true,
        run: () => emit("delete", row.entry),
      },
    );
  }
  if (actions.length > 0) {
    menu.value.open(event, row.entry.name, actions);
  }
}

function openRootContextMenu(event: MenuEvent): void {
  if (!props.currentRootPath || !menu.value) return;
  const actions: GitAction[] = [];
  if (!props.readOnly && props.canWrite) {
    actions.push(
      {
        label: "上传或复制文件…",
        icon: Upload,
        run: () => emit("upload-files", ""),
      },
      {
        label: "新建文件…",
        icon: FilePlus2,
        run: () => emit("create-file", ""),
      },
      {
        label: "新建文件夹…",
        icon: FolderPlus,
        run: () => emit("create-directory", ""),
      },
    );
  }
  actions.push({
    label: "刷新目录树",
    icon: RefreshCw,
    divider: actions.length > 0,
    run: () => emit("refresh"),
  });
  menu.value.open(event, props.workspaceTitle || "工作区根目录", actions);
}
</script>

<template>
  <section class="cs-sidebar-pane" aria-label="资源管理器">
    <header class="cs-sidebar-header">
      <div class="cs-sidebar-title-wrap">
        <span class="cs-sidebar-title" :title="props.currentRootPath || '资源管理器'">
          {{ props.workspaceTitle || "资源管理器" }}
        </span>
      </div>
      <div class="cs-sidebar-actions">
        <button
          type="button"
          class="hw-icon"
          v-if="!readOnly"
          :disabled="!props.canWrite || !props.currentRootPath"
          title="新建文件"
          aria-label="新建文件"
          @click="emit('create-file')"
        >
          <FilePlus2 :size="14" />
        </button>
        <button
          type="button"
          class="hw-icon"
          v-if="!readOnly"
          :disabled="!props.canWrite || !props.currentRootPath"
          title="新建文件夹"
          aria-label="新建文件夹"
          @click="emit('create-directory')"
        >
          <FolderPlus :size="14" />
        </button>
        <button
          type="button"
          class="hw-icon"
          v-if="!readOnly"
          :disabled="!props.canWrite || !props.currentRootPath"
          title="上传或复制文件到根目录"
          aria-label="上传或复制文件"
          @click="emit('upload-files', '')"
        >
          <Upload :size="14" />
        </button>
        <button
          type="button"
          class="hw-icon"
          :disabled="!props.currentRootPath || props.loadingRoot"
          title="刷新目录树"
          aria-label="刷新目录树"
          @click="emit('refresh')"
        >
          <RefreshCw :size="14" :class="{ 'cs-spin': props.loadingRoot }" />
        </button>
      </div>
    </header>

    <div v-if="!props.currentRootPath" class="cs-sidebar-empty">
      <p>请选择顶部已登记研发工作区，或点击“打开目录…”载入宿主机代码目录。</p>
    </div>

    <div v-else-if="props.loadingRoot && items.length === 0" class="cs-sidebar-empty">
      <p>正在加载目录结构…</p>
    </div>

    <div v-else-if="items.length === 0" class="cs-sidebar-empty">
      <p>当前目录为空{{ preferences.showIgnored ? "" : "（或仅含已忽略项）" }}。</p>
    </div>

    <div
      v-else
      class="cs-tree-list"
      role="tree"
      aria-label="工作区文件树"
      @contextmenu.self="openRootContextMenu($event)"
    >
      <div
        v-for="row in items"
        :key="row.entry.relativePath"
        role="treeitem"
        :tabindex="row.missing ? -1 : 0"
        :aria-disabled="row.missing"
        :data-tone="
          preferences.gitColors && !row.entry.isIgnored
            ? gitStatusTone(row.entry.gitStatus)
            : 'neutral'
        "
        :aria-expanded="row.entry.kind === 'directory' ? row.expanded : undefined"
        :aria-selected="
          props.activeFilePath === row.entry.relativePath ||
          props.selectedPath === row.entry.relativePath
        "
        class="cs-tree-row"
        :class="{
          'is-active': props.activeFilePath === row.entry.relativePath,
          'is-selected': props.selectedPath === row.entry.relativePath,
          'is-ignored': row.entry.isIgnored,
          'is-missing': row.missing,
        }"
        :style="{ paddingLeft: `${8 + row.depth * 14}px` }"
        @click="handleRowClick(row)"
        @contextmenu="openRowContextMenu($event, row)"
        @keydown.shift.f10="openRowContextMenu($event, row)"
        @keydown.enter.prevent="handleRowClick(row)"
      >
        <span class="cs-tree-chevron">
          <template v-if="row.entry.kind === 'directory'">
            <RefreshCw v-if="row.loading" :size="12" class="cs-spin" />
            <ChevronDown v-else-if="row.expanded" :size="14" />
            <ChevronRight v-else :size="14" />
          </template>
        </span>

        <span class="cs-tree-icon">
          <FileIcon
            :path="row.entry.relativePath"
            :folder="row.entry.kind === 'directory'"
            :expanded="row.expanded"
            ><template v-if="row.entry.kind === 'directory'">
              <FolderOpen v-if="row.expanded" :size="14" />
              <Folder v-else :size="14" />
            </template>
            <FileCode2 v-else :size="14"
          /></FileIcon>
        </span>

        <span
          class="cs-tree-name"
          :title="row.missing ? row.entry.relativePath + '（已删除）' : row.entry.relativePath"
        >
          {{ row.entry.name }}
        </span>

        <span
          v-if="row.entry.gitStatus"
          class="cs-git-badge"
          :title="`Git 状态: ${row.entry.gitStatus}`"
        >
          {{ row.entry.gitStatus }}
        </span>

        <span
          v-if="props.canWrite && !row.missing"
          class="cs-tree-row-actions"
          @click.stop
          @keydown.enter.stop
        >
          <button
            v-if="row.entry.kind === 'directory'"
            type="button"
            class="cs-tree-action-btn"
            title="上传或复制文件到此目录"
            aria-label="上传或复制文件到此目录"
            @click="emit('upload-files', row.entry.relativePath)"
          >
            <Upload :size="12" />
          </button>
          <button
            v-if="row.entry.kind === 'directory'"
            type="button"
            class="cs-tree-action-btn"
            title="在此目录下新建文件"
            aria-label="在此目录下新建文件"
            @click="emit('create-file', row.entry.relativePath)"
          >
            <FilePlus2 :size="12" />
          </button>
          <button
            type="button"
            class="cs-tree-action-btn"
            title="重命名"
            aria-label="重命名"
            @click="emit('rename', row.entry)"
          >
            <Pencil :size="12" />
          </button>
          <button
            type="button"
            class="cs-tree-action-btn is-danger"
            title="删除"
            aria-label="删除"
            @click="emit('delete', row.entry)"
          >
            <Trash2 :size="12" />
          </button>
        </span>
      </div>
    </div>
  </section>
</template>
