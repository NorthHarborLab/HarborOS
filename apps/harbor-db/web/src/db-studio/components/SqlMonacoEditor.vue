<script setup lang="ts">
import type * as Monaco from "monaco-editor/esm/vs/editor/editor.api";
import { onBeforeUnmount, onMounted, ref, watch } from "vue";
import { ensureSqlMonacoSetup } from "../helpers/monacoSetup";

const props = withDefaults(
  defineProps<{
    modelValue: string;
    language: "sql" | "pgsql" | "mysql";
    readOnly?: boolean;
  }>(),
  {
    readOnly: false,
  },
);

const emit = defineEmits<{
  "update:modelValue": [value: string];
  "execute-shortcut": [selectedText: string];
  "selection-state": [hasSelection: boolean];
}>();

const containerRef = ref<HTMLElement>();
let editor: Monaco.editor.IStandaloneCodeEditor | undefined;
let model: Monaco.editor.ITextModel | undefined;
let resizeObserver: ResizeObserver | undefined;
let suppressModelSync = false;

function readSelectedText(): string {
  if (!editor || !model) return "";
  const selection = editor.getSelection();
  if (!selection || selection.isEmpty()) return "";
  return model.getValueInRange(selection);
}

defineExpose({
  getSelectedText: readSelectedText,
  focus: () => editor?.focus(),
});

onMounted(() => {
  if (!containerRef.value) return;
  const monaco = ensureSqlMonacoSetup();

  model = monaco.editor.createModel(props.modelValue, props.language);
  editor = monaco.editor.create(containerRef.value, {
    model,
    readOnly: props.readOnly,
    automaticLayout: false,
    minimap: { enabled: false },
    fontSize: 13,
    lineHeight: 20,
    fontFamily:
      '"Cascadia Code", "JetBrains Mono", Consolas, "SFMono-Regular", ui-monospace, monospace',
    scrollBeyondLastLine: false,
    wordWrap: "on",
    tabSize: 2,
    insertSpaces: true,
    renderLineHighlight: "line",
    padding: { top: 8, bottom: 8 },
  });

  editor.onDidChangeModelContent(() => {
    if (!model || suppressModelSync) return;
    emit("update:modelValue", model.getValue());
  });

  editor.onDidChangeCursorSelection(() => {
    const selected = readSelectedText().trim();
    emit("selection-state", selected.length > 0);
  });

  editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.Enter, () => {
    emit("execute-shortcut", readSelectedText());
  });

  if (typeof ResizeObserver !== "undefined") {
    resizeObserver = new ResizeObserver(() => {
      editor?.layout();
    });
    resizeObserver.observe(containerRef.value);
  }
});

watch(
  () => props.modelValue,
  (nextVal) => {
    if (!model || model.getValue() === nextVal) return;
    suppressModelSync = true;
    try {
      model.setValue(nextVal);
    } finally {
      suppressModelSync = false;
    }
  },
);

watch(
  () => props.language,
  (nextLang) => {
    if (!model) return;
    const monaco = ensureSqlMonacoSetup();
    monaco.editor.setModelLanguage(model, nextLang);
  },
);

watch(
  () => props.readOnly,
  (nextReadOnly) => {
    editor?.updateOptions({ readOnly: nextReadOnly });
  },
);

onBeforeUnmount(() => {
  resizeObserver?.disconnect();
  resizeObserver = undefined;
  editor?.dispose();
  editor = undefined;
  model?.dispose();
  model = undefined;
});
</script>

<template>
  <div ref="containerRef" class="db-monaco-host" data-testid="sql-monaco-editor" />
</template>
