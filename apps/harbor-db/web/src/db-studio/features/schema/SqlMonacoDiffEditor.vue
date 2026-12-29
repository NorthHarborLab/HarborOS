<script setup lang="ts">
import type * as Monaco from "monaco-editor/esm/vs/editor/editor.api";
import { onBeforeUnmount, onMounted, ref, watch } from "vue";
import { ensureSqlMonacoSetup } from "../../helpers/monacoSetup";

const props = withDefaults(
  defineProps<{
    originalValue: string;
    modifiedValue: string;
    language: "sql" | "pgsql" | "mysql";
    sideBySide?: boolean;
  }>(),
  {
    sideBySide: true,
  },
);

const hostRef = ref<HTMLElement>();
let diffEditor: Monaco.editor.IStandaloneDiffEditor | undefined;
let originalModel: Monaco.editor.ITextModel | undefined;
let modifiedModel: Monaco.editor.ITextModel | undefined;
let resizeObserver: ResizeObserver | undefined;

onMounted(() => {
  if (!hostRef.value) return;
  const monaco = ensureSqlMonacoSetup();

  originalModel = monaco.editor.createModel(props.originalValue, props.language);
  modifiedModel = monaco.editor.createModel(props.modifiedValue, props.language);

  diffEditor = monaco.editor.createDiffEditor(hostRef.value, {
    readOnly: true,
    originalEditable: false,
    renderSideBySide: props.sideBySide,
    automaticLayout: false,
    minimap: { enabled: false },
    fontSize: 12,
    lineHeight: 19,
    fontFamily:
      '"Cascadia Code", "JetBrains Mono", Consolas, "SFMono-Regular", ui-monospace, monospace',
    scrollBeyondLastLine: false,
    wordWrap: "on",
    padding: { top: 8, bottom: 8 },
  });

  diffEditor.setModel({
    original: originalModel,
    modified: modifiedModel,
  });

  if (typeof ResizeObserver !== "undefined") {
    resizeObserver = new ResizeObserver(() => {
      diffEditor?.layout();
    });
    resizeObserver.observe(hostRef.value);
  }
});

watch(
  () => props.originalValue,
  (next) => {
    if (originalModel && originalModel.getValue() !== next) {
      originalModel.setValue(next);
    }
  },
);

watch(
  () => props.modifiedValue,
  (next) => {
    if (modifiedModel && modifiedModel.getValue() !== next) {
      modifiedModel.setValue(next);
    }
  },
);

watch(
  () => props.language,
  (nextLang) => {
    const monaco = ensureSqlMonacoSetup();
    if (originalModel) monaco.editor.setModelLanguage(originalModel, nextLang);
    if (modifiedModel) monaco.editor.setModelLanguage(modifiedModel, nextLang);
  },
);

watch(
  () => props.sideBySide,
  (nextSideBySide) => {
    diffEditor?.updateOptions({ renderSideBySide: nextSideBySide });
  },
);

onBeforeUnmount(() => {
  resizeObserver?.disconnect();
  resizeObserver = undefined;
  diffEditor?.dispose();
  diffEditor = undefined;
  originalModel?.dispose();
  originalModel = undefined;
  modifiedModel?.dispose();
  modifiedModel = undefined;
});
</script>

<template>
  <div ref="hostRef" class="ns-diff-host" data-testid="sql-monaco-diff-editor" />
</template>
