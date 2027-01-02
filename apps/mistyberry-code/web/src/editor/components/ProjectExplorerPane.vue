<script setup lang="ts">
import { inject, ref, shallowRef, watch, watchEffect } from "vue";
import type { DesktopDevGitFileStatus } from "@mistyberry/desktop-sdk";
import type { DesktopDevEditorTreeEntry, FlattenedTreeRow } from "../definitions/types";
import { languageToolsKey } from "../extensions/languagePacks";
import type { LanguageTools } from "../extensions/languagePacks";
import { useEditorText } from "../workspace/layout";
import type { ExplorerPreferences } from "../workspace/layout";
import ExplorerSidebar from "./ExplorerSidebar.vue";
import SolutionExplorerPanel from "./SolutionExplorerPanel.vue";
import type { SolutionExplorerApi, SolutionInspectResult } from "./SolutionExplorerPanel.vue";

const props = defineProps<{
  api: SolutionExplorerApi & LanguageTools;
  currentRootPath: string;
  workspaceTitle: string;
  canWrite: boolean;
  preferences: ExplorerPreferences;
  changes: readonly DesktopDevGitFileStatus[];
  readOnly?: boolean;
  loadingRoot: boolean;
  rows: readonly FlattenedTreeRow[];
  selectedPath: string;
  activeFilePath: string | null;
  revision?: number;
}>();
const emit = defineEmits<{
  "update:preferences": [preferences: ExplorerPreferences];
  refresh: [];
  "refresh-explorer": [];
  "create-file": [parentDir?: string];
  "create-directory": [parentDir?: string];
  "upload-files": [targetDir?: string];
  "toggle-dir": [entry: DesktopDevEditorTreeEntry];
  "open-file": [relativePath: string, reveal?: { line: number; column: number }];
  rename: [entry: DesktopDevEditorTreeEntry];
  delete: [entry: DesktopDevEditorTreeEntry];
}>();
// 旧宿主只向资源管理器提供 devEditor，供同一工作区内的扩展面板按需探测。
const tools = inject(languageToolsKey, undefined);
if (tools)
  watchEffect((onCleanup) => {
    tools.api.value = props.api;
    onCleanup(() => {
      tools.api.value = undefined;
    });
  });
const t = useEditorText();
const tab = ref<"solution" | "files">("solution");
const inspection = shallowRef<SolutionInspectResult>();
const panelRevision = ref(0);
let pending: SolutionInspectResult | undefined;

// 子面板挂载或刷新时复用本次探测，手动刷新仍然请求最新数据。
const panelApi: SolutionExplorerApi = {
  async inspectSolution(root) {
    if (pending && root === props.currentRootPath) {
      const result = pending;
      pending = undefined;
      return result;
    }
    return props.api.inspectSolution(root);
  },
  tree: (query) => props.api.tree(query),
  buildSolution: (input) => props.api.buildSolution(input),
  testSolution: (input) => props.api.testSolution(input),
  manageSolutionPackage: (input) => props.api.manageSolutionPackage(input),
  manageSolutionReference: (input) => props.api.manageSolutionReference(input),
};
watch(
  [() => props.currentRootPath, () => props.revision, () => props.api],
  async ([root], [previous], onCleanup) => {
    let current = true;
    onCleanup(() => {
      current = false;
    });
    pending = undefined;
    if (previous !== root) {
      tab.value = "solution";
      inspection.value = undefined;
    }
    if (!root) return;
    try {
      const result = await props.api.inspectSolution(root);
      if (!current) return;
      if (result.solutions.length || result.projects.length) {
        pending = result;
        inspection.value = result;
        panelRevision.value++;
      } else inspection.value = undefined;
    } catch {
      // 无 SDK、未提供探测接口或暂时离线时仍可操作文件树。
      if (current) inspection.value = undefined;
    }
  },
  { immediate: true },
);
</script>

<template>
  <section class="project-explorer">
    <div
      v-if="inspection"
      class="project-tabs"
      role="group"
      :aria-label="t('资源管理器', 'Explorer')"
    >
      <button type="button" :aria-pressed="tab === 'solution'" @click="tab = 'solution'">
        {{ t("解决方案", "Solution") }} ({{ inspection.projects.length }})
      </button>
      <button type="button" :aria-pressed="tab === 'files'" @click="tab = 'files'">
        {{ t("文件", "Files") }}
      </button>
    </div>
    <SolutionExplorerPanel
      v-if="inspection"
      v-show="tab === 'solution'"
      :key="currentRootPath"
      :root-path="currentRootPath"
      :can-write="canWrite && !readOnly"
      :api="panelApi"
      :active-file-path="activeFilePath"
      :changes="changes"
      :git-colors="preferences.gitColors"
      :revision="panelRevision"
      @open-file="(path, reveal) => emit('open-file', path, reveal)"
      @refresh-explorer="emit('refresh-explorer')"
      @create-file="emit('create-file', $event)"
      @create-directory="emit('create-directory', $event)"
      @upload-files="emit('upload-files', $event)"
      @rename="emit('rename', $event)"
      @delete="emit('delete', $event)"
    />
    <ExplorerSidebar
      v-show="!inspection || tab === 'files'"
      :current-root-path="currentRootPath"
      :workspace-title="workspaceTitle"
      :can-write="canWrite"
      :read-only="readOnly"
      :preferences="preferences"
      :changes="changes"
      :loading-root="loadingRoot"
      :rows="rows"
      :selected-path="selectedPath"
      :active-file-path="activeFilePath"
      @update:preferences="emit('update:preferences', $event)"
      @refresh="emit('refresh')"
      @toggle-dir="emit('toggle-dir', $event)"
      @open-file="emit('open-file', $event)"
      @create-file="emit('create-file', $event)"
      @create-directory="emit('create-directory', $event)"
      @upload-files="emit('upload-files', $event)"
      @rename="emit('rename', $event)"
      @delete="emit('delete', $event)"
    />
  </section>
</template>

<style scoped>
.project-explorer {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
}
.project-explorer > :not(.project-tabs) {
  flex: 1;
  min-height: 0;
}
.project-tabs {
  display: flex;
  padding-inline: 8px;
  gap: 6px;
  border-bottom: 1px solid var(--border);
}
.project-tabs button {
  border: 0;
  border-bottom: 2px solid transparent;
  background: transparent;
  padding: 6px 8px;
  color: var(--text-muted);
  font: 12px/16px var(--font-sans);
  cursor: pointer;
}
.project-tabs button:hover {
  background: var(--surface-muted);
}
.project-tabs button[aria-pressed="true"] {
  color: var(--text-strong);
  border-bottom-color: var(--accent);
}
</style>
