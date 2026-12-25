<script setup lang="ts">
import type { createDesktopClient, DesktopDevSession } from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import type CodeStudioApp from "@harbor/dev-editor";
import type { EditorSelection } from "@harbor/dev-editor/helpers/selection";
import type { InlineEdit } from "@harbor/dev-editor/helpers/inlineEdit";
import type { DebugSources, DebugReveal } from "../helpers/debugSources";
import type { EditingModel } from "../helpers/inlineEdit";
import { computed, defineAsyncComponent, onBeforeUnmount, ref, shallowRef, watch } from "vue";
import { appendEditorQuote, type EditorTarget } from "../helpers/editorQuote";
import { formatErrorMessage } from "../helpers/validationAndState";

const props = defineProps<{
  client: ReturnType<typeof createDesktopClient>;
  target: EditorTarget | null;
  visible: boolean;
  sessionId: string | null;
  writable: boolean;
  canQuote: boolean;
  debugEnabled: boolean;
  debugReveal?: DebugReveal;
  receiver?: EditingModel;
  draft: string;
}>();
const emit = defineEmits<{
  dirty: [value: boolean];
  debugSources: [value: DebugSources];
  saved: [];
  draft: [value: string];
  publish: [row: DesktopDevSession];
  applied: [];
}>();
const EditorProposal = defineAsyncComponent(() => import("./EditorProposal.vue"));
const proposal = shallowRef<InlineEdit>();
const hint = ref("");
function beginEdit(item: EditorTarget, file: InlineEdit) {
  if (proposal.value) return;
  if (
    !props.visible ||
    !props.writable ||
    !props.canQuote ||
    item.key !== props.target?.key ||
    !file.valid()
  )
    return;
  if (!props.receiver) {
    hint.value = "请先在对话栏选择可用的本机模型或自定义 AI。需要支持 Plan 且额度可用。";
    return;
  }
  hint.value = "";
  proposal.value = file;
}
function applied() {
  proposal.value = undefined;
  emit("applied");
}
const editor = shallowRef<typeof CodeStudioApp>();
const current = shallowRef<EditorTarget>();
const modified = ref(new Map<string, EditorTarget>());
const issue = ref("");
const selection = shallowRef<EditorSelection>();
const preview = computed(() =>
  selection.value ? appendEditorQuote(props.draft, selection.value) : null,
);
const instances = computed(() => {
  const scopes = new Map(modified.value);
  if (current.value) scopes.set(current.value.key, current.value);
  return [...scopes.values()];
});
async function load() {
  issue.value = "";
  try {
    editor.value = (await import("@harbor/dev-editor")).default;
  } catch (error) {
    issue.value = formatErrorMessage(error, "无法加载本地编辑器");
  }
}
watch(
  [() => props.visible, () => props.target?.key],
  () => {
    if (current.value?.key !== props.target?.key) current.value = undefined;
    if (props.visible && props.target) {
      current.value = props.target;
      if (!editor.value) void load();
    }
  },
  { immediate: true, flush: "sync" },
);
watch(
  [
    () => props.sessionId,
    () => props.target?.key,
    () => props.canQuote,
    () => props.visible,
    () => props.writable,
    () => props.receiver,
  ],
  () => {
    selection.value = undefined;
    proposal.value = undefined;
    hint.value = "";
  },
  { flush: "sync" },
);
function dirty(item: EditorTarget, value: boolean) {
  if (value) modified.value.set(item.key, item);
  else modified.value.delete(item.key);
}
watch(
  () => modified.value.size > 0,
  (value) => {
    emit("dirty", value);
    void props.client.window.setDirty(value).catch(() => undefined);
  },
  { flush: "sync" },
);
onBeforeUnmount(() => {
  if (modified.value.size) void props.client.window.setDirty(false).catch(() => undefined);
});
function updateDebugSources(item: EditorTarget, sources: DebugSources) {
  if (props.debugEnabled && item.key === props.target?.key && item.root === sources.root)
    emit("debugSources", sources);
}
function review(item: EditorTarget, quote: EditorSelection) {
  if (proposal.value) return;
  if (props.visible && props.canQuote && props.target?.key === item.key) selection.value = quote;
}
function addToDraft() {
  if (!props.canQuote || !preview.value) return;
  emit("draft", preview.value);
  selection.value = undefined;
}
</script>
<template>
  <section v-show="visible" class="dw-ide" aria-label="内嵌代码编辑器">
    <div v-if="issue" role="alert">
      {{ issue }} <button class="button" type="button" @click="load">重新加载</button>
    </div>
    <div v-else-if="!editor" role="status">正在加载 Harbor Code…</div>
    <template v-else>
      <component
        :is="editor"
        v-for="item in instances"
        :key="item.key"
        v-show="item.key === target?.key"
        :host="{
          client,
          rootPath: item.root,
          workspaceId: item.id,
          writable,
          active: item.key === target?.key,
          visible: visible && item.key === target?.key,
          allowSelection: canQuote,
        }"
        :debug-enabled="debugEnabled && item.key === target?.key"
        :debug-reveal="debugEnabled && item.key === target?.key ? debugReveal : undefined"
        @debug-sources="updateDebugSources(item, $event)"
        @dirty="dirty(item, $event)"
        @quote="review(item, $event)"
        @edit="beginEdit(item, $event)"
        @saved="item.key === target?.key && emit('saved')"
      />
    </template>
    <FormModal
      v-if="hint"
      :open="true"
      title="选择接收模型"
      confirm-text="知道了"
      :show-reset="false"
      :maximizable="false"
      @confirm="hint = ''"
      @cancel="hint = ''"
    >
      <p class="dw-modal-lead">{{ hint }}</p>
    </FormModal>
    <EditorProposal
      v-if="proposal && receiver && target && visible && writable && canQuote"
      :workspace="target"
      :file="proposal"
      :receiver="receiver"
      :client="client"
      @publish="emit('publish', $event)"
      @close="proposal = undefined"
      @applied="applied"
    />
    <FormModal
      v-if="selection"
      :open="true"
      title="引用编辑器选区"
      confirm-text="加入草稿"
      :confirm-disabled="!preview"
      @cancel="selection = undefined"
      @confirm="addToDraft"
    >
      <div class="dw-single-form-stack" data-testid="editor-quote-preview">
        <strong class="dw-mono"
          >{{ selection.path }} · 第 {{ selection.start }}–{{ selection.end }} 行</strong
        >
        <p class="dw-modal-lead">
          {{
            selection.dirty ? "包含未保存的编辑。" : "来自当前编辑缓冲区。"
          }}加入草稿后会作为普通文字保留，发送时交给当前模型。请核对敏感信息。
        </p>
        <pre class="dw-mono">{{ selection.text }}</pre>
        <p v-if="!preview" role="alert">加入后超过 64000 个字符，请缩短草稿或选区。</p>
      </div>
    </FormModal>
  </section>
</template>
<style scoped>
.dw-ide {
  position: relative;
  flex: 1 1 auto;
  min-width: 0;
  min-height: 0;
  overflow: hidden;
  border-right: 1px solid var(--border);
}
.dw-ide > [role] {
  display: grid;
  height: 100%;
  justify-items: center;
  align-content: center;
  gap: 10px;
  color: var(--text-muted);
}
pre,
strong {
  overflow-wrap: anywhere;
}
pre {
  white-space: pre-wrap;
  max-height: 40vh;
  overflow: auto;
  margin: 0;
  padding: 10px;
  border: 1px solid var(--border);
  border-radius: 4px;
  font-size: 12px;
}
</style>
