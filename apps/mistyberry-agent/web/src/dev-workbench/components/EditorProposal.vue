<script setup lang="ts">
import { chatEngineName } from "../definitions/constants";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type { DesktopDevSession } from "@mistyberry/desktop-sdk";
import SelectionDiff from "@mistyberry/dev-editor/preview";
import { computed, ref, nextTick, onScopeDispose, watch } from "vue";
import { agentFeedback } from "../agentFeedback";
import { defaultNextInstruction } from "../helpers/nextEdit";
import { useInlineEdit, type EditContext } from "../useInlineEdit";

const props = defineProps<EditContext>();
const emit = defineEmits<{ close: []; applied: []; publish: [row: DesktopDevSession] }>();
const ready = ref(false);
const {
  instruction,
  patch,
  issue,
  busy,
  running,
  charge,
  replacement,
  generate,
  interrupt,
  resume,
  apply,
  revise,
} = useInlineEdit(
  props,
  (row) => emit("publish", row),
  () => emit("applied"),
);
const preview = computed(() => replacement.value !== undefined);
watch(issue, (val) => {
  if (val) void agentFeedback.tip.error(val);
});
const disabled = computed(
  () => running.value || (preview.value ? !ready.value : !instruction.value.trim()),
);
const engine = computed(() => chatEngineName(props.receiver.engine));
const staged = ref(false);
let binding: { dispose(): void } | undefined;
let closed = false;
function detach() {
  binding?.dispose();
  binding = undefined;
}
onScopeDispose(() => {
  closed = true;
  detach();
});
function dismiss() {
  if (busy.value) return;
  detach();
  emit("close");
}
async function accept() {
  if (busy.value || !staged.value || !binding) return;
  detach();
  await apply();
  if (!closed && issue.value) {
    ready.value = false;
    staged.value = false;
  }
}
async function locate() {
  if (staged.value || !patch.value) return;
  staged.value = true;
  await nextTick();
  if (closed) return;
  binding = props.file.stage?.(patch.value, () => void accept(), dismiss) ?? undefined;
  if (!binding) {
    issue.value = "当前代码或权限已变化，请关闭后重新请求建议";
    ready.value = false;
    staged.value = false;
  }
}
const title = computed(() =>
  props.file.cursor
    ? preview.value
      ? "核对下一处差异"
      : "AI 下一处编辑"
    : preview.value
      ? "核对选区差异"
      : "AI 编辑选区",
);
const confirmText = computed(() =>
  preview.value
    ? patch.value
      ? "定位建议"
      : "应用到编辑器"
    : running.value
      ? "正在生成…"
      : "发送并生成",
);
const changed = computed(() => props.file.cursor?.changedLines.join("、") || "无");
function reset() {
  if (preview.value) {
    ready.value = false;
    revise();
  }
  instruction.value = props.file.cursor ? defaultNextInstruction : "";
}
function confirm() {
  if (disabled.value || busy.value) return;
  if (patch.value) void locate();
  else if (preview.value) void apply();
  else void generate();
}
</script>
<template>
  <aside
    v-if="staged && patch"
    class="dw-next-bar"
    data-testid="next-edit-bar"
    aria-label="下一处建议"
  >
    <strong
      >第 {{ patch.range.startLineNumber }} 行 ·
      {{ busy ? "正在核对磁盘版本…" : "下一处建议" }}</strong
    >
    <pre v-if="patch.replacement.trim()">{{ patch.replacement }}</pre>
    <span v-else>删除或替换为空白</span>
    <div class="dw-next-actions">
      <button type="button" class="button" :disabled="busy" @click="dismiss">忽略 (Esc)</button>
      <button type="button" class="button primary" :disabled="busy" @click="accept">
        接受 (Tab)
      </button>
    </div>
  </aside>
  <FormModal
    v-else
    :open="true"
    :title="title"
    :busy="busy"
    busy-text="正在核对…"
    :confirm-disabled="disabled"
    :confirm-text="confirmText"
    :show-reset="!running && !preview"
    @reset="reset"
    @cancel="emit('close')"
    @confirm="confirm"
  >
    <div class="dw-single-form-stack dw-edit-form" data-testid="edit-selection">
      <strong
        >{{ file.path }} · 第 {{ file.start }}–{{ file.end }} 行{{
          file.dirty ? " · 包含未保存内容" : ""
        }}</strong
      >
      <p class="dw-modal-lead">
        {{ engine }} · {{ receiver.name }} · Plan {{ receiver.effort }} · {{ receiver.account }}
      </p>
      <template v-if="replacement === undefined">
        <label class="dw-edit-label"
          >编辑要求
          <textarea
            v-model="instruction"
            class="dw-textarea"
            rows="3"
            maxlength="2000"
            :disabled="running || busy"
            placeholder="例如，给这段代码加上空值检查"
          />
        </label>
        <p v-if="file.cursor" class="dw-modal-lead">
          光标在第 {{ file.cursor.line }} 行，第
          {{ file.cursor.column }} 列。与已保存版本逐行比较，变化行号为
          {{ changed }}。仅请求一处建议。
        </p>
        <pre class="dw-edit-original">{{ file.text }}</pre>
        <p v-if="running" role="status">正在独立会话中生成。取消只关闭预览，生成会在后台继续。</p>
        <p v-else class="dw-modal-lead">
          将相对路径、行号、{{
            file.cursor ? "以上光标信息、代码片段" : "选区"
          }}和要求发送到新会话，内容会保存在历史中。请先移除敏感信息。{{
            receiver.engine === "custom"
              ? "使用所选场景，可能计费，不启用工具。"
              : "使用本机配置，原生引擎可访问工作区。"
          }}每次重新生成都会新建会话。
        </p>
      </template>
      <template v-else>
        <p class="dw-modal-lead">{{ instruction }}</p>
        <strong v-if="patch"
          >建议位置 · 第 {{ patch.range.startLineNumber }} 行，第 {{ patch.range.startColumn }} 列{{
            patch.before ? "" : " · 在光标处插入"
          }}</strong
        >
        <strong v-if="!replacement.trim()">此次修改会删除内容或仅保留空白。</strong>
        <SelectionDiff
          :before="patch?.before ?? file.text"
          :after="replacement"
          :source-path="file.path"
          :language="file.language"
          @ready="ready = true"
        />
        <p class="dw-modal-lead">
          {{
            patch ? "定位后按 Tab 接受，按 Esc 或移动光标忽略。" : "确认后仅替换编辑器选区。"
          }}可用 Ctrl+Z 撤销，按 Ctrl+S 才保存到磁盘。
        </p>
      </template>
      <p v-if="charge" class="dw-modal-lead">最近调用 · {{ charge }}</p>
    </div>
    <template #footer-actions>
      <button
        v-if="preview"
        class="button"
        type="button"
        :disabled="busy"
        @click="
          ready = false;
          revise();
        "
      >
        调整要求
      </button>
      <button v-if="running && issue" type="button" class="button" :disabled="busy" @click="resume">
        继续检查
      </button>
      <button v-if="running" type="button" class="button" :disabled="busy" @click="interrupt">
        停止生成
      </button>
    </template>
  </FormModal>
</template>
<style scoped>
.dw-next-bar {
  position: absolute;
  inset: auto 12px 34px auto;
  width: min(380px, calc(100% - 24px));
  box-sizing: border-box;
  z-index: 8;
  display: grid;
  gap: 8px;
  background: var(--surface-elevated);
  color: var(--text);
  border: 1px solid var(--border-strong);
  border-radius: 8px;
  padding: 10px;
  font-size: 12px;
}
.dw-next-bar pre {
  margin: 0;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  max-height: 100px;
  overflow: auto;
  font: 12px/18px var(--font-mono);
}
.dw-next-actions {
  display: flex;
  gap: 8px;
  justify-content: flex-end;
  flex-wrap: wrap;
}
:deep(.modal-body) {
  min-width: 0;
}
.dw-edit-form {
  overflow-wrap: anywhere;
  min-width: 0;
}
.dw-edit-label {
  display: grid;
  gap: 4px;
}
.dw-edit-label textarea,
.dw-edit-original {
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
  color: var(--text);
  padding: 8px;
  font: inherit;
  min-width: 0;
}
.dw-edit-label textarea {
  resize: vertical;
}
.dw-edit-original {
  font: 13px/20px var(--font-mono);
  max-height: 26vh;
  white-space: pre-wrap;
  overflow: auto;
  margin: 0;
}
</style>
