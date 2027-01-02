<script setup lang="ts">
import { onBeforeUnmount, onMounted, ref } from "vue";
import { diffUri } from "../helpers/diffUri";
import { ensureMonacoSetup } from "../helpers/monacoSetup";

const props = defineProps<{
  before: string;
  after: string;
  language: string;
  sourcePath?: string;
}>();
const emit = defineEmits<{ ready: [] }>();
const host = ref<HTMLElement>();
let dispose: (() => void) | undefined;
onMounted(() => {
  if (!host.value) return;
  const api = ensureMonacoSetup();
  function preview(text: string) {
    const uri = diffUri(props.language, props.sourcePath);
    return api.editor.createModel(text, props.language, uri && api.Uri.from(uri));
  }
  const original = preview(props.before);
  const modified = preview(props.after);
  const diff = api.editor.createDiffEditor(host.value, {
    automaticLayout: true,
    originalEditable: false,
    readOnly: true,
    domReadOnly: true,
    renderSideBySide: true,
    renderSideBySideInlineBreakpoint: 630,
    ignoreTrimWhitespace: false,
    renderWhitespace: "all",
    renderControlCharacters: true,
    minimap: { enabled: false },
    scrollBeyondLastLine: false,
    fontSize: 13,
    ariaLabel: "选区差异预览",
    wordWrap: "on",
  });
  dispose = () => {
    diff.setModel(null);
    diff.dispose();
    original.dispose();
    modified.dispose();
  };
  diff.setModel({ original, modified });
  emit("ready");
});
onBeforeUnmount(() => dispose?.());
</script>
<template>
  <div ref="host" class="cs-selection-diff" data-testid="inline-diff" />
</template>
<style scoped>
.cs-selection-diff {
  height: clamp(170px, 35vh, 480px);
  min-width: 0;
  border: 1px solid var(--border);
}
</style>
