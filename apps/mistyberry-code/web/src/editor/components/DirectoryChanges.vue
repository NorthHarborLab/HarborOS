<script setup lang="ts">
import type { DesktopDevEditor } from "@mistyberry/desktop-sdk";
import { FolderSearch, RefreshCw } from "lucide-vue-next";
import { computed, ref, watch, onBeforeUnmount } from "vue";
import { QUICK_OPEN_SCAN_LIMITS } from "../definitions/constants";
import GitChangeTree from "./GitChangeTree.vue";
import type { ChangedPath } from "../helpers/changeTree";
const props = defineProps<{
  reader: Pick<DesktopDevEditor, "tree">;
  root: string;
  revision: number;

  activePath?: string;
}>();
const emit = defineEmits<{
  compare: [path: string];
  edit: [path: string];
}>();
const selected = ref("");
const changes = ref<ChangedPath[]>([]);
function isNew(f: ChangedPath) {
  return ["?", "??", "U"].includes(f.badge);
}
const groups = computed(() => [
  { id: "tracked", label: "变更", files: changes.value.filter((f) => !isNew(f)) },
  { id: "new", label: "未跟踪", files: changes.value.filter(isNew) },
]);
const more = ref(false);
let queue: string[] = [];
const seen = new Set<string>();
const loading = ref(false);
const message = ref("");
let generation = 0;
async function refresh(append = false) {
  const token = ++generation;
  more.value = false;
  if (!append) {
    changes.value = [];
    queue = [""];
    seen.clear();
    message.value = "";
  }
  const rootPath = props.root;
  loading.value = !!rootPath;
  if (!rootPath) return;
  const start = seen.size;
  const batch: ChangedPath[] = [];
  let files = 0;
  try {
    while (
      queue.length &&
      seen.size - start < QUICK_OPEN_SCAN_LIMITS.maxDirectories &&
      files < QUICK_OPEN_SCAN_LIMITS.maxFiles
    ) {
      const relativePath = queue.shift()!;
      if (seen.has(relativePath)) continue;
      seen.add(relativePath);
      const result = await props.reader.tree({ rootPath, relativePath, includeIgnored: false });
      if (token !== generation) return;
      for (const entry of result.items) {
        if (entry.isIgnored) continue;
        if (entry.kind === "directory") {
          if (entry.hasChildren) queue.push(entry.relativePath);
        } else {
          files++;
          if (entry.gitStatus?.trim())
            batch.push({
              key: entry.relativePath,
              path: entry.relativePath,
              badge: entry.gitStatus.trim(),
            });
        }
      }
    }
  } catch {
    if (token === generation) message.value = "部分目录无法读取，请刷新重试。";
  } finally {
    if (token === generation) {
      changes.value.push(...batch);
      more.value = !!queue.length;
      loading.value = false;
    }
  }
}
watch([() => props.root, () => props.revision], () => refresh(), { immediate: true });
onBeforeUnmount(() => generation++);
</script>
<template>
  <section class="cs-changes">
    <GitChangeTree
      :key="root"
      :groups="groups"
      editable
      @edit="emit('edit', $event.path)"
      :selected="selected || activePath"
      :empty="
        !root
          ? '请先打开工作区'
          : loading
            ? '正在检查文件…'
            : more || message
              ? '已扫描的目录中没有变更'
              : '可见文件中没有变更'
      "
      @select="selected = $event.path"
      @preview="emit('compare', $event.path)"
    >
      <template #tools
        ><button
          class="hw-icon"
          type="button"
          title="刷新目录变更"
          aria-label="刷新目录变更"
          :disabled="loading"
          @click="refresh()"
        >
          <RefreshCw :size="14" /></button
      ></template>
    </GitChangeTree>
    <footer v-if="root" role="status">
      <span>{{
        loading
          ? "正在检查文件…"
          : message || (more ? "仅显示部分目录" : "目录预览 · 双击文件与 HEAD 对比")
      }}</span>
      <button
        v-if="more"
        class="hw-icon"
        type="button"
        aria-label="继续扫描目录"
        title="继续扫描目录"
        @click="refresh(true)"
      >
        <FolderSearch :size="16" />
      </button>
    </footer>
  </section>
</template>
<style scoped>
.cs-changes {
  display: flex;
  flex-direction: column;
  flex: 1;
  min-height: 128px;
  overflow: hidden;
}

.cs-changes footer {
  display: flex;
  align-items: center;
  gap: 5px;
  padding: 3px 6px 3px 10px;
  font-size: 12px;
  background: var(--surface-muted);
  border-bottom: 1px solid var(--border);
}

.cs-changes footer span {
  flex: 1;
  min-width: 0;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
.cs-changes footer {
  border: 0;
  border-top: 1px solid var(--border);
  color: var(--text-muted);
  min-height: 26px;
}
.cs-changes button:disabled {
  opacity: 0.45;
  cursor: default;
}
</style>
