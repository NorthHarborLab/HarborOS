<script setup lang="ts">
import {
  ChevronDown,
  ChevronRight,
  ChevronsLeft,
  Folder,
  FolderOpen,
  FolderPlus,
  Pencil,
  Trash2,
  Search,
  X,
} from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { buildFolderTreeNodes } from "../definitions/folderTree";
const props = withDefaults(
  defineProps<{
    paths: string[];
    current: string;
    create: boolean;
    edit: boolean;
    remove: boolean;
    rootLabel?: string;
  }>(),
  { rootLabel: "全部密钥" },
);
const emit = defineEmits<{
  select: [path: string];
  collapse: [];
  add: [];
  rename: [];
  remove: [];
}>();
const query = ref("");
const rootFolded = ref(false);
const folded = ref(new Set<string>());
const hasFolders = computed(() => props.paths.length > 0);
const rootExpanded = computed(() => Boolean(query.value.trim()) || !rootFolded.value);
const nodes = computed(() =>
  buildFolderTreeNodes(props.paths, folded.value, query.value, rootFolded.value),
);
watch(
  () => props.current,
  (path) => {
    query.value = "";
    if (path) {
      rootFolded.value = false;
      for (const folder of folded.value) {
        if (path.startsWith(folder + "/")) folded.value.delete(folder);
      }
    }
  },
);
function toggleRoot() {
  if (!hasFolders.value || query.value.trim()) return;
  rootFolded.value = !rootFolded.value;
}
function toggle(path: string) {
  if (query.value.trim()) return;
  if (!folded.value.delete(path)) folded.value.add(path);
}
</script>
<template>
  <aside class="folders" aria-label="文件夹">
    <header>
      <strong>文件夹</strong>
      <button
        v-if="edit && current"
        class="icon"
        type="button"
        aria-label="编辑文件夹"
        @click="emit('rename')"
      >
        <Pencil :size="14" />
      </button>
      <button
        v-if="remove && current"
        class="icon"
        type="button"
        aria-label="删除文件夹"
        @click="emit('remove')"
      >
        <Trash2 :size="14" />
      </button>
      <button v-if="create" class="icon" type="button" aria-label="新建文件夹" @click="emit('add')">
        <FolderPlus :size="16" />
      </button>
      <button class="icon" type="button" aria-label="收起文件夹" @click="emit('collapse')">
        <ChevronsLeft :size="16" />
      </button>
    </header>
    <label class="secret-search-form folder-search">
      <Search :size="14" aria-hidden="true" />
      <input v-model="query" type="search" aria-label="搜索文件夹" placeholder="搜索文件夹" />
      <button
        v-if="query"
        type="button"
        class="secret-search-clear"
        aria-label="清空搜索"
        @click="query = ''"
      >
        <X :size="14" aria-hidden="true" />
      </button>
    </label>
    <nav class="folder-tree-list" role="tree" aria-label="密钥文件夹">
      <div
        class="tree-row tree-row-root"
        role="treeitem"
        :aria-level="1"
        :aria-selected="!current"
        :aria-expanded="hasFolders ? rootExpanded : undefined"
        :class="{ selected: !current }"
      >
        <button
          v-if="hasFolders"
          type="button"
          class="twist"
          :disabled="Boolean(query.trim())"
          :aria-expanded="rootExpanded"
          :aria-label="(rootExpanded ? '折叠' : '展开') + rootLabel"
          @click="toggleRoot"
        >
          <ChevronDown v-if="rootExpanded" :size="14" /><ChevronRight v-else :size="14" />
        </button>
        <span v-else class="twist-spacer" aria-hidden="true" />
        <button
          class="folder-name"
          type="button"
          :aria-current="!current ? 'page' : undefined"
          @click="emit('select', '')"
          @dblclick="toggleRoot"
        >
          <FolderOpen v-if="hasFolders && rootExpanded" :size="16" /><Folder v-else :size="16" />
          <span>{{ rootLabel }}</span>
        </button>
      </div>
      <div
        v-for="node in nodes"
        :key="node.path"
        class="tree-row"
        role="treeitem"
        :aria-level="node.depth + 1"
        :aria-selected="node.path === current"
        :aria-expanded="node.branch ? node.expanded : undefined"
        :class="{ selected: node.path === current }"
      >
        <span
          v-for="(hasLine, levelIndex) in node.ancestorGuides"
          :key="levelIndex"
          class="tree-guide"
          :class="{ 'tree-guide-line': hasLine }"
          aria-hidden="true"
        />
        <span
          class="tree-guide tree-branch-connector"
          :class="{ 'tree-branch-last': node.isLast }"
          aria-hidden="true"
        />
        <button
          v-if="node.branch"
          type="button"
          class="twist"
          :disabled="Boolean(query.trim())"
          :aria-expanded="node.expanded"
          :aria-label="(node.expanded ? '折叠' : '展开') + node.name"
          @click="toggle(node.path)"
        >
          <ChevronDown v-if="node.expanded" :size="14" /><ChevronRight v-else :size="14" />
        </button>
        <span v-else class="twist-spacer" aria-hidden="true" />
        <button
          type="button"
          class="folder-name"
          :aria-description="node.path"
          :aria-current="node.path === current ? 'page' : undefined"
          @click="emit('select', node.path)"
          @dblclick="node.branch && toggle(node.path)"
        >
          <FolderOpen v-if="node.path === current || (node.branch && node.expanded)" :size="16" />
          <Folder v-else :size="16" />
          <span>{{ node.name }}</span>
        </button>
      </div>
      <p v-if="query && !nodes.length" class="form-help">没有匹配的文件夹</p>
    </nav>
  </aside>
</template>
