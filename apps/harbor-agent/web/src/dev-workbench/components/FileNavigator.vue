<script setup lang="ts">
import type {
  DesktopDevEditor,
  DesktopDevEditorTreeEntry,
  DesktopDevGitFileStatus,
} from "@harbor/desktop-sdk";
import ExplorerSidebar from "@harbor/dev-editor/explorer";
import type { FlattenedTreeRow } from "@harbor/dev-editor/definitions/types";
import type { ExplorerPreferences } from "@harbor/dev-editor/layout";
import { ref, computed, watch } from "vue";
import { formatErrorMessage } from "../helpers/validationAndState";

const props = defineProps<{
  root: string;
  reader: Pick<DesktopDevEditor, "tree">;
  changes: DesktopDevGitFileStatus[];
}>();
const preferences = defineModel<ExplorerPreferences>("preferences", { required: true });
const emit = defineEmits<{ open: [path: string]; refresh: [] }>();
const nodes = ref(new Map<string, DesktopDevEditorTreeEntry[]>());
const expanded = ref(new Set<string>());
const loading = ref(false);
const error = ref("");
const rows = computed(() => {
  const result: FlattenedTreeRow[] = [];
  function walk(dir: string, depth: number) {
    for (const entry of nodes.value.get(dir) ?? []) {
      if (entry.isIgnored && !preferences.value.showIgnored) continue;
      const open = expanded.value.has(entry.relativePath);
      result.push({ entry, depth, expanded: open, loading: false });
      if (open) walk(entry.relativePath, depth + 1);
    }
  }
  walk("", 0);
  return result;
});
let generation = 0;
async function load(relativePath: string) {
  const token = ++generation;
  loading.value = true;
  error.value = "";
  try {
    const tree = await props.reader.tree({
      rootPath: props.root,
      relativePath,
      includeIgnored: preferences.value.showIgnored,
    });
    if (generation !== token) return;
    if (!relativePath) {
      nodes.value.clear();
      expanded.value.clear();
    }
    nodes.value.set(relativePath, tree.items);
    if (relativePath) expanded.value.add(relativePath);
  } catch (reason) {
    if (generation === token)
      error.value = formatErrorMessage(reason, "无法读取工作区目录，请重试");
  } finally {
    if (generation === token) loading.value = false;
  }
}
function toggle(entry: DesktopDevEditorTreeEntry) {
  if (loading.value) return;
  const path = entry.relativePath;
  if (!expanded.value.delete(path)) {
    if (nodes.value.has(path)) expanded.value.add(path);
    else void load(path);
  }
}
function refresh() {
  emit("refresh");
  void load("");
}
watch(
  () => preferences.value.showIgnored,
  () => load(""),
  { immediate: true },
);
</script>
<template>
  <p v-if="error" role="alert" class="dw-field-error">{{ error }}</p>
  <ExplorerSidebar
    :current-root-path="root"
    :workspace-title="root.split('/').pop() || root"
    :can-write="false"
    read-only
    v-model:preferences="preferences"
    :loading-root="loading"
    :rows="rows"
    :changes="changes"
    selected-path=""
    :active-file-path="null"
    @toggle-dir="toggle"
    @open-file="emit('open', $event)"
    @refresh="refresh"
  />
</template>
