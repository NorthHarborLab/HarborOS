<script setup lang="ts">
import { ref, watch } from "vue";
import LocalFileStructuredTreeNodeItem from "./LocalFileStructuredTreeNodeItem.vue";
import type { StructuredTreeNode } from "./structuredTree";

const props = defineProps<{
  root: StructuredTreeNode;
}>();

const expandedIds = ref(new Set<string>());

function collectIdsToDepth(
  node: StructuredTreeNode,
  maxDepth: number,
  depth = 0,
  acc = new Set<string>(),
): Set<string> {
  if (node.children.length > 0 && depth < maxDepth) {
    acc.add(node.id);
    for (const child of node.children) {
      collectIdsToDepth(child, maxDepth, depth + 1, acc);
    }
  }
  return acc;
}

watch(
  () => props.root,
  (nextRoot) => {
    expandedIds.value = collectIdsToDepth(nextRoot, 2);
  },
  { immediate: true },
);

function toggleNode(id: string): void {
  const next = new Set(expandedIds.value);
  if (next.has(id)) next.delete(id);
  else next.add(id);
  expandedIds.value = next;
}

function expandAll(): void {
  expandedIds.value = collectIdsToDepth(props.root, 64);
}

function collapseDeep(): void {
  expandedIds.value = collectIdsToDepth(props.root, 1);
}
</script>

<template>
  <div class="lf-stree-wrap">
    <div class="lf-stree-toolbar">
      <span class="lf-muted">点击父节点可展开或折叠结构层级</span>
      <div class="lf-inline-row">
        <button type="button" class="lf-mini-btn" @click="expandAll">全部展开</button>
        <button type="button" class="lf-mini-btn" @click="collapseDeep">折叠深层</button>
      </div>
    </div>
    <div class="lf-stree-scroll">
      <LocalFileStructuredTreeNodeItem
        :node="root"
        :expanded-ids="expandedIds"
        :depth="0"
        @toggle="toggleNode"
      />
    </div>
  </div>
</template>
