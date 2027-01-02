<script setup lang="ts">
import TextInput from "@mistyberry/desktop-sdk/ui/TextInput.vue";
import { useAppFeedback, type DesktopDevEditor } from "@mistyberry/desktop-sdk";
import { useEditorText } from "../workspace/layout";
import { ArrowUp, Folder, ArrowRight, ChevronRight } from "lucide-vue-next";
import { computed, ref, watch, onBeforeUnmount } from "vue";
import type { WorkspaceOption } from "../definitions/types";
import { normalizeRootPath, validateInspectRootInput } from "../helpers/pathAndIntent";
const feedback = useAppFeedback();
const t = useEditorText();
const props = defineProps<{
  path: string;
  busy: boolean;
  roots: readonly WorkspaceOption[];
  reader: Pick<DesktopDevEditor, "tree">;
}>();
const emit = defineEmits<{ change: [value: string] }>();
const folders = ref<string[]>([]),
  reading = ref(false),
  failed = ref(false);
const current = computed(() => normalizeRootPath(props.path));
const place = computed(() =>
  props.roots.some((r) => r.rootPath === current.value) ||
  current.value === "/home" ||
  current.value === "/srv"
    ? current.value
    : "",
);
const parent = computed(() => current.value?.slice(0, current.value.lastIndexOf("/")) || "");
let generation = 0;
async function load() {
  const rootPath = current.value,
    token = ++generation;
  folders.value = [];
  failed.value = false;
  reading.value = false;
  if (!rootPath || validateInspectRootInput(rootPath)) return;
  reading.value = true;
  try {
    const result = await props.reader.tree({ rootPath, relativePath: "", includeIgnored: false });
    if (token !== generation) return;
    if (result.rootPath !== rootPath) throw new Error(t("目录已变化", "The directory has changed"));
    folders.value = result.items
      .filter(
        (e) =>
          e.kind === "directory" &&
          e.name !== ".git" &&
          ![".", ".."].includes(e.name) &&
          !e.name.includes("/"),
      )
      .map((e) => e.name)
      .sort((a, b) => a.localeCompare(b, "zh-CN", { numeric: true }));
  } catch (error) {
    if (token === generation) {
      failed.value = true;
      void feedback.notifyError(error, t("读取目录失败", "Could not read the directory"));
    }
  } finally {
    if (token === generation) reading.value = false;
  }
}
watch(
  current,
  (_, __, cleanup) => {
    generation++;
    folders.value = [];
    failed.value = false;
    reading.value = !!current.value;
    const timer = setTimeout(load, 180);
    cleanup(() => clearTimeout(timer));
  },
  { immediate: true },
);
onBeforeUnmount(() => generation++);
</script>
<template>
  <div class="cs-picker">
    <div class="places">
      <label for="cs-root-select">工作区</label>
      <select
        id="cs-root-select"
        :disabled="busy"
        :value="place"
        @change="emit('change', ($event.target as HTMLSelectElement).value)"
      >
        <option disabled value="">选择目录</option>
        <option v-for="w in roots" :key="w.key" :value="w.rootPath">{{ w.label }}</option>
        <option value="/home">用户目录 /home</option>
        <option value="/srv">服务目录 /srv</option>
      </select>
    </div>
    <div class="path">
      <button
        type="button"
        class="hw-icon"
        :disabled="busy || !parent"
        title="上一级"
        aria-label="上一级"
        @click="emit('change', parent)"
      >
        <ArrowUp :size="16" />
      </button>
      <TextInput
        aria-label="宿主机目录绝对路径"
        placeholder="/srv/workspace/project"
        :disabled="busy"
        :model-value="path"
        @update:model-value="emit('change', $event)"
        @keydown.enter.stop.prevent="load"
      />
      <button
        type="button"
        class="hw-icon"
        :disabled="busy || !current"
        title="浏览目录"
        aria-label="浏览目录"
        @click="load"
      >
        <ArrowRight :size="16" />
      </button>
    </div>
    <div class="folders" aria-label="子目录">
      <button v-if="failed" type="button" :disabled="busy" @click="load">
        {{ t("重试", "Retry") }}
      </button>
      <p v-else-if="reading || !folders.length" role="status">
        {{
          reading
            ? t("正在读取目录…", "Reading directory…")
            : !current
              ? t("请选择起始目录", "Select a starting directory")
              : t("此目录没有可浏览的子目录", "No subdirectories to browse")
        }}
      </p>
      <button
        v-for="folder in folders"
        :key="folder"
        type="button"
        :disabled="busy"
        @click="emit('change', current + '/' + folder)"
      >
        <Folder :size="16" /><span>{{ folder }}</span
        ><ChevronRight :size="14" />
      </button>
    </div>
  </div>
</template>
<style scoped>
.cs-picker {
  display: grid;
  gap: 8px;
  min-width: 0;
}
.places,
.path,
.folders button {
  display: flex;
  align-items: center;
  gap: 8px;
  min-width: 0;
  font-size: 13px;
}
.places select,
.path :deep(input) {
  flex: 1;
  min-width: 0;
  background: var(--surface);
  border: 1px solid var(--border-strong);
  color: var(--text);
  padding: 5px 8px;
  border-radius: 4px;
}
.folders {
  border: 1px solid var(--border);
  border-radius: 4px;
  height: clamp(96px, 33vh, 280px);
  overflow: auto;
}
.folders button {
  width: 100%;
  background: transparent;
  border: 0;
  padding: 8px 10px;
  color: var(--text);
  cursor: pointer;
}
.folders button:hover,
.folders button:focus-visible {
  background: var(--control-hover);
}
.folders span {
  flex: 1;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  text-align: left;
}
.folders p {
  color: var(--text-muted);
  margin: 12px;
}
</style>
