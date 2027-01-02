<script setup lang="ts">
import { Folder, ChevronRight } from "lucide-vue-next";
import { ref } from "vue";
import type { Group } from "./groups";
defineProps<{
  node: Group;
  children: Map<string, Group[]>;
  source?: string;
  expandLabel: string;
}>();
defineEmits<{ open: [group: Group] }>();
const expanded = ref(false);
</script>
<template>
  <li>
    <div class="branch">
      <button
        v-if="children.has(node.id)"
        :aria-label="expandLabel + ' ' + node.name"
        :aria-expanded="expanded"
        @click="expanded = !expanded"
      >
        <ChevronRight />
      </button>
      <button class="folder-link" @click="$emit('open', node)">
        <Folder /><strong>{{ node.name }}</strong
        ><small>{{ source }}</small
        ><span>{{ node.items.length }}</span>
      </button>
    </div>
    <ul v-if="expanded">
      <FolderBranch
        v-for="child in children.get(node.id)"
        :key="child.id"
        :node="child"
        :children="children"
        :expand-label="expandLabel"
        @open="$emit('open', $event)"
      />
    </ul>
  </li>
</template>
<style scoped>
ul {
  margin: 0;
  padding: 0 0 0 19px;
  list-style: none;
  border-inline-start: 1px solid var(--border);
}
.branch {
  display: flex;
  align-items: center;
}
.branch [aria-expanded="true"] svg {
  transform: rotate(90deg);
}
.folder-link {
  min-width: 0;
  flex: 1;
  text-align: left;
  padding-inline: 6px;
  border: 0;
  background: transparent;
  justify-content: start;
}
.folder-link small {
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
.folder-link span {
  margin-left: auto;
  color: var(--text-muted);
}
</style>
