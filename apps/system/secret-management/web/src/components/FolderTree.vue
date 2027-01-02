<script setup lang="ts">
import { SearchBox } from "@mistyberry/desktop-sdk";
import {
  ChevronDown,
  ChevronRight,
  ChevronsLeft,
  Folder,
  FolderOpen,
  FolderPlus,
  Pencil,
  Trash2,
} from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { buildFolderTreeNodes } from "../definitions/folderTree";
import { t } from "../i18n";

const props = defineProps<{
  paths: string[];
  current: string;
  create: boolean;
  edit: boolean;
  remove: boolean;
  rootLabel?: string;
}>();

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
const resolvedRootLabel = computed(() => props.rootLabel || t("toolbar.allSecrets"));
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
  <aside class="folders" :aria-label="t('folder.title')">
    <header>
      <strong>{{ t("folder.title") }}</strong>
      <button
        v-if="edit && current"
        class="icon"
        type="button"
        :aria-label="t('folder.editFolder')"
        :title="t('folder.editFolder')"
        @click="emit('rename')"
      >
        <Pencil :size="14" />
      </button>
      <button
        v-if="remove && current"
        class="icon"
        type="button"
        :aria-label="t('folder.deleteFolder')"
        :title="t('folder.deleteFolder')"
        @click="emit('remove')"
      >
        <Trash2 :size="14" />
      </button>
      <button
        v-if="create"
        class="icon"
        type="button"
        :aria-label="t('folder.newFolder')"
        :title="t('folder.newFolder')"
        @click="emit('add')"
      >
        <FolderPlus :size="16" />
      </button>
      <button
        class="icon"
        type="button"
        :aria-label="t('folder.collapseFolders')"
        :title="t('folder.collapseFolders')"
        @click="emit('collapse')"
      >
        <ChevronsLeft :size="16" />
      </button>
    </header>
    <SearchBox
      v-model="query"
      class="folder-search"
      compact
      :placeholder="t('folder.searchPlaceholder')"
      :aria-label="t('folder.searchPlaceholder')"
    />
    <nav class="folder-tree-list" role="tree" :aria-label="t('folder.treeAria')">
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
          :aria-label="
            rootExpanded
              ? t('folder.foldItem', { name: resolvedRootLabel })
              : t('folder.expandItem', { name: resolvedRootLabel })
          "
          @click="toggleRoot"
        >
          <ChevronDown v-if="rootExpanded" :size="14" />
          <ChevronRight v-else :size="14" />
        </button>
        <span v-else class="twist-spacer" aria-hidden="true" />
        <button
          class="folder-name"
          type="button"
          :aria-current="!current ? 'page' : undefined"
          @click="emit('select', '')"
          @dblclick="toggleRoot"
        >
          <FolderOpen v-if="hasFolders && rootExpanded" :size="16" />
          <Folder v-else :size="16" />
          <span>{{ resolvedRootLabel }}</span>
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
          :aria-label="
            node.expanded
              ? t('folder.foldItem', { name: node.name })
              : t('folder.expandItem', { name: node.name })
          "
          @click="toggle(node.path)"
        >
          <ChevronDown v-if="node.expanded" :size="14" />
          <ChevronRight v-else :size="14" />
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
      <p v-if="query && !nodes.length" class="form-help">{{ t("folder.noMatch") }}</p>
    </nav>
  </aside>
</template>
