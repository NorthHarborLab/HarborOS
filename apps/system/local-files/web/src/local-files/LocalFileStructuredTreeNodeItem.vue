<script setup lang="ts">
import { ChevronDown, ChevronRight } from "lucide-vue-next";
import { computed } from "vue";
import type { StructuredNodeKind, StructuredTreeNode } from "./structuredTree";

const props = defineProps<{
  node: StructuredTreeNode;
  expandedIds: Set<string>;
  depth: number;
}>();

const emit = defineEmits<{
  toggle: [id: string];
}>();

const hasChildren = computed(() => props.node.children.length > 0);
const isExpanded = computed(() => props.expandedIds.has(props.node.id));

const KIND_LABELS: Readonly<Record<StructuredNodeKind, string>> = {
  object: "Object",
  array: "Array",
  element: "Tag",
  string: "String",
  number: "Number",
  boolean: "Bool",
  null: "Null",
  text: "Text",
  comment: "Comment",
};

const childCountBadge = computed(() => {
  if (!hasChildren.value) return props.node.summary ?? "";
  if (props.node.summary) return props.node.summary;
  return `${props.node.children.length} 项`;
});
</script>

<template>
  <div class="lf-stree-node">
    <div
      class="lf-stree-row"
      :style="{ paddingLeft: `${depth * 16 + 6}px` }"
      @click="hasChildren ? emit('toggle', node.id) : undefined"
    >
      <button
        type="button"
        class="lf-stree-toggle"
        :style="{ visibility: hasChildren ? 'visible' : 'hidden' }"
        :aria-label="isExpanded ? '折叠节点' : '展开节点'"
        @click.stop="emit('toggle', node.id)"
      >
        <ChevronDown v-if="isExpanded" :size="13" />
        <ChevronRight v-else :size="13" />
      </button>

      <span class="lf-stree-key" :data-kind="node.kind">
        <template v-if="node.kind === 'element'">&lt;{{ node.key }}&gt;</template>
        <template v-else>{{ node.key }}</template>
      </span>

      <span class="lf-stree-kind" :data-kind="node.kind">
        {{ KIND_LABELS[node.kind] }}
      </span>

      <template v-if="node.attributes?.length">
        <span v-for="attr in node.attributes" :key="attr.name" class="lf-stree-attr">
          <span class="lf-stree-attr-name">{{ attr.name }}</span
          >=<span class="lf-stree-attr-val">"{{ attr.value }}"</span>
        </span>
      </template>

      <span v-if="node.valueText !== undefined" class="lf-stree-val" :data-kind="node.kind">
        {{ node.valueText }}
      </span>

      <span v-if="childCountBadge" class="lf-stree-count lf-num">
        {{ childCountBadge }}
      </span>
    </div>

    <template v-if="hasChildren && isExpanded">
      <LocalFileStructuredTreeNodeItem
        v-for="child in node.children"
        :key="child.id"
        :node="child"
        :expanded-ids="expandedIds"
        :depth="depth + 1"
        @toggle="emit('toggle', $event)"
      />
    </template>
  </div>
</template>
