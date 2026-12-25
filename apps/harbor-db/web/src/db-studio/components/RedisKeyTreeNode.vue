<script setup lang="ts">
import { ChevronDown, ChevronRight, Folder, KeyRound } from "lucide-vue-next";
import type { RedisTreeNode } from "../definitions/types";
import { formatRedisTtl } from "../helpers/redisTree";

defineOptions({
  name: "RedisKeyTreeNode",
});

const props = defineProps<{
  node: RedisTreeNode;
  depth: number;
  selectedKey: string | null;
  expandedFolders: Record<string, boolean>;
}>();

const emit = defineEmits<{
  "toggle-folder": [prefix: string];
  "select-key": [key: string];
}>();

function isExpanded(prefix: string): boolean {
  if (props.expandedFolders[prefix] !== undefined) {
    return Boolean(props.expandedFolders[prefix]);
  }
  return props.depth < 1;
}
</script>

<template>
  <div v-if="node.kind === 'folder'" class="db-redis-folder-group">
    <div
      class="db-redis-tree-row is-folder"
      :style="{ paddingLeft: `${8 + depth * 14}px` }"
      @click="emit('toggle-folder', node.prefix)"
    >
      <span class="db-chevron">
        <ChevronDown v-if="isExpanded(node.prefix)" :size="14" />
        <ChevronRight v-else :size="14" />
      </span>
      <Folder :size="14" class="db-node-icon" />
      <span class="db-redis-node-name db-mono">{{ node.name }}</span>
      <span class="db-count-pill db-tabular">{{ node.keyCount }}</span>
    </div>

    <template v-if="isExpanded(node.prefix)">
      <RedisKeyTreeNode
        v-for="child in node.children"
        :key="child.id"
        :node="child"
        :depth="depth + 1"
        :selected-key="selectedKey"
        :expanded-folders="expandedFolders"
        @toggle-folder="emit('toggle-folder', $event)"
        @select-key="emit('select-key', $event)"
      />
    </template>
  </div>

  <div
    v-else
    class="db-redis-tree-row is-leaf"
    :class="{ 'is-active': selectedKey === node.item.key }"
    :style="{ paddingLeft: `${12 + depth * 14}px` }"
    @click="emit('select-key', node.item.key)"
  >
    <KeyRound :size="14" class="db-node-icon" />
    <span class="db-redis-node-name db-mono">{{ node.label }}</span>
    <span class="db-tag" data-tone="info">{{ node.item.keyType }}</span>
    <small class="db-redis-ttl-tag db-tabular">{{ formatRedisTtl(node.item.ttlSeconds) }}</small>
  </div>
</template>
