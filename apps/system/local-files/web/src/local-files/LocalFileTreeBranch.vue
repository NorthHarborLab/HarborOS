<script setup lang="ts">
import type { DesktopLocalFileTreeNode } from "@mistyberry/desktop-sdk";
import { ChevronDown, ChevronRight, FolderOpen, Link2 } from "lucide-vue-next";
import { resolveFileVisual } from "./fileIcons";

defineProps<{
  nodes: DesktopLocalFileTreeNode[];
  childrenMap: Record<string, DesktopLocalFileTreeNode[]>;
  expanded: Set<string>;
  loadingPaths: Set<string>;
  activePath: string;
  depth: number;
}>();

const emit = defineEmits<{
  toggle: [node: DesktopLocalFileTreeNode];
  select: [path: string];
}>();

function nodeVisual(node: DesktopLocalFileTreeNode) {
  return resolveFileVisual({
    name: node.name,
    entryKind: "directory",
  });
}
</script>

<template>
  <div v-for="node in nodes" :key="node.path" class="lf-tree-node">
    <div
      class="lf-tree-row"
      :class="{ active: activePath === node.path }"
      :style="{ paddingLeft: `${depth * 12 + 4}px` }"
      @click="emit('select', node.path)"
    >
      <button
        type="button"
        class="lf-tree-toggle"
        :aria-label="expanded.has(node.path) ? '折叠目录' : '展开目录'"
        :style="{ visibility: node.hasChildren ? 'visible' : 'hidden' }"
        @click.stop="emit('toggle', node)"
      >
        <ChevronDown v-if="expanded.has(node.path)" :size="13" />
        <ChevronRight v-else :size="13" />
      </button>
      <span class="lf-tree-label">
        <FolderOpen
          v-if="expanded.has(node.path) && nodeVisual(node).category === 'directory'"
          :size="14"
          class="lf-tree-icon"
          :style="{ color: nodeVisual(node).colorVar }"
        />
        <component
          :is="nodeVisual(node).icon"
          v-else
          :size="14"
          class="lf-tree-icon"
          :style="{ color: nodeVisual(node).colorVar }"
        />
        <span>{{ node.name }}</span>
        <Link2 v-if="node.isSymlink" :size="11" class="lf-muted" />
      </span>
    </div>
    <LocalFileTreeBranch
      v-if="expanded.has(node.path) && childrenMap[node.path]?.length"
      :nodes="childrenMap[node.path]!"
      :children-map="childrenMap"
      :expanded="expanded"
      :loading-paths="loadingPaths"
      :active-path="activePath"
      :depth="depth + 1"
      @toggle="emit('toggle', $event)"
      @select="emit('select', $event)"
    />
  </div>
</template>
