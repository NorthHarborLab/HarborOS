<script setup lang="ts">
import type * as Monaco from "monaco-editor/esm/vs/editor/editor.api";
import { onBeforeUnmount, onMounted, ref, watch } from "vue";
import { ensureSqlMonacoSetup } from "../../helpers/monacoSetup";
import { registerSqlIntelliSense, type SqlCatalogSchemaContext } from "./sqlIntelliSense";

const props = withDefaults(
  defineProps<{
    modelValue: string;
    language: "sql" | "pgsql" | "mysql";
    schemaContext: SqlCatalogSchemaContext;
    readOnly?: boolean;
  }>(),
  {
    readOnly: false,
  },
);

const emit = defineEmits<{
  "update:modelValue": [value: string];
  "run-shortcut": [selectedText: string, cursorOffset: number];
  "run-all-shortcut": [];
  "save-shortcut": [];
  "cursor-change": [
    payload: { lineNumber: number; column: number; offset: number; hasSelection: boolean },
  ];
}>();

const containerRef = ref<HTMLElement>();
let editor: Monaco.editor.IStandaloneCodeEditor | undefined;
let model: Monaco.editor.ITextModel | undefined;
let intelliSenseDisposable: Monaco.IDisposable | undefined;
let resizeObserver: ResizeObserver | undefined;
let suppressModelSync = false;

function readSelectedText(): string {
  if (!editor || !model) return "";
  const selection = editor.getSelection();
  if (!selection || selection.isEmpty()) return "";
  return model.getValueInRange(selection);
}

function readCursorOffset(): number {
  if (!editor || !model) return 0;
  const pos = editor.getPosition();
  if (!pos) return 0;
  return model.getOffsetAt(pos);
}

function emitCursorSnapshot(): void {
  if (!editor || !model) return;
  const pos = editor.getPosition() ?? { lineNumber: 1, column: 1 };
  const offset = model.getOffsetAt(pos);
  const selected = readSelectedText().trim();
  emit("cursor-change", {
    lineNumber: pos.lineNumber,
    column: pos.column,
    offset,
    hasSelection: selected.length > 0,
  });
}

function setupCompletionProvider(monacoApi: typeof Monaco, lang: "sql" | "pgsql" | "mysql"): void {
  intelliSenseDisposable?.dispose();
  intelliSenseDisposable = registerSqlIntelliSense({
    monacoApi,
    language: lang,
    modelUri: model?.uri.toString(),
    getContext: () => props.schemaContext,
  });
}

defineExpose({
  getSelectedText: readSelectedText,
  getCursorOffset: readCursorOffset,
  focus: () => editor?.focus(),
});

onMounted(() => {
  if (!containerRef.value) return;
  const monacoApi = ensureSqlMonacoSetup();

  model = monacoApi.editor.createModel(props.modelValue, props.language);
  editor = monacoApi.editor.create(containerRef.value, {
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
    suggestOnTriggerCharacters: true,
    quickSuggestions: { other: true, comments: false, strings: false },
    padding: { top: 8, bottom: 8 },
  });

  setupCompletionProvider(monacoApi, props.language);

  editor.onDidChangeModelContent(() => {
    if (!model || suppressModelSync) return;
    emit("update:modelValue", model.getValue());
    emitCursorSnapshot();
  });

  editor.onDidChangeCursorSelection(() => {
    emitCursorSnapshot();
  });

  editor.onDidChangeCursorPosition(() => {
    emitCursorSnapshot();
  });

  editor.addCommand(monacoApi.KeyMod.CtrlCmd | monacoApi.KeyCode.Enter, () => {
    emit("run-shortcut", readSelectedText(), readCursorOffset());
  });

  editor.addCommand(
    monacoApi.KeyMod.CtrlCmd | monacoApi.KeyMod.Shift | monacoApi.KeyCode.Enter,
    () => {
      emit("run-all-shortcut");
    },
  );

  editor.addCommand(monacoApi.KeyMod.CtrlCmd | monacoApi.KeyCode.KeyS, () => {
    emit("save-shortcut");
  });

  emitCursorSnapshot();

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
    const monacoApi = ensureSqlMonacoSetup();
    monacoApi.editor.setModelLanguage(model, nextLang);
    setupCompletionProvider(monacoApi, nextLang);
  },
);

watch(
  () => props.readOnly,
  (nextReadOnly) => {
    editor?.updateOptions({ readOnly: nextReadOnly });
  },
);

onBeforeUnmount(() => {
  intelliSenseDisposable?.dispose();
  intelliSenseDisposable = undefined;
  resizeObserver?.disconnect();
  resizeObserver = undefined;
  editor?.dispose();
  editor = undefined;
  model?.dispose();
  model = undefined;
});
</script>

<template>
  <div ref="containerRef" class="db-monaco-host" data-testid="enhanced-sql-monaco-editor" />
</template>
