<script setup lang="ts">
import { handleEnter } from "../helpers/keyboard";
import { computed, onBeforeUnmount, ref, shallowRef } from "vue";
import { FileOutput, FileCode, Search } from "lucide-vue-next";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type { DesktopDevWorkspaceFile, DesktopDevWorkbench } from "@mistyberry/desktop-sdk";
import { downloadWorkspaceFile, saveDownload } from "../helpers/attachments";
import { agentFeedback } from "../agentFeedback";
import { formatErrorMessage } from "../helpers/validationAndState";

const props = defineProps<{
  workspaceId: string;
  api: Pick<
    DesktopDevWorkbench,
    "sourceCandidates" | "inspectWorkspaceFile" | "downloadWorkspacePart"
  >;
}>();
const emit = defineEmits<{ editor: [path: string] }>();
const visible = ref(false);
const query = ref("");
const changed = ref(false);
const paths = ref<string[]>([]);
const selected = ref("");
const file = shallowRef<DesktopDevWorkspaceFile>();
const busy = ref(false);
const hint = ref("");
const error = ref("");
const confirmed = computed(
  () => !!file.value && !busy.value && file.value.relativePath === selected.value,
);
let controller: AbortController | undefined;
function stop() {
  controller?.abort();
  controller = undefined;
  busy.value = false;
}
onBeforeUnmount(stop);
function clear() {
  file.value = undefined;
  hint.value = "";
  error.value = "";
}
function reset() {
  stop();
  clear();
  paths.value = [];
  selected.value = "";
}
function close() {
  reset();
  visible.value = false;
}
async function run(action: (signal: AbortSignal) => Promise<void>) {
  if (busy.value) return;
  const active = new AbortController();
  controller = active;
  busy.value = true;
  error.value = "";
  try {
    await action(active.signal);
  } catch (reason) {
    if (active.signal.aborted) return;
    clear();
    error.value = formatErrorMessage(reason, "读取失败，请重新检查工作区文件");
    void agentFeedback.tip.error(error.value);
  } finally {
    if (controller === active) stop();
  }
}
function search() {
  reset();
  void run(async (signal) => {
    const result = await props.api.sourceCandidates(
      props.workspaceId,
      query.value.trim(),
      changed.value,
    );
    signal.throwIfAborted();
    paths.value = result.items.filter((item) => item.kind === "file").map((item) => item.path);
    selected.value = paths.value[0] ?? "";
    hint.value = result.truncated
      ? "仅显示前 30 个匹配项中的文件，请输入更完整的路径缩小范围。"
      : paths.value.length
        ? ""
        : "未找到匹配文件";
  });
}
function show() {
  visible.value = true;
  query.value = "";
  changed.value = false;
  search();
}
function review() {
  const path = selected.value;
  if (!path) return;
  clear();
  void run(async (signal) => {
    const result = await props.api.inspectWorkspaceFile(props.workspaceId, path);
    signal.throwIfAborted();
    if (result.relativePath !== path) throw new Error("文件路径不一致");
    file.value = result;
  });
}
function deliver(editor: boolean) {
  const row = file.value;
  if (!row || !confirmed.value) return;
  void run(async (signal) => {
    if (editor) {
      const latest = await props.api.inspectWorkspaceFile(
        props.workspaceId,
        row.relativePath,
        row.sha256,
      );
      signal.throwIfAborted();
      if (latest.relativePath !== row.relativePath || latest.sha256 !== row.sha256)
        throw new Error("文件已变化，请重新检查");
      emit("editor", row.relativePath);
      close();
      return;
    }
    const raw = await downloadWorkspaceFile(row, props.api, props.workspaceId, signal, (i, n) => {
      hint.value = "已校验 " + i + " / " + n + " 片";
    });
    signal.throwIfAborted();
    saveDownload(row.relativePath, raw);
    hint.value = "已校验全部内容并请求浏览器下载";
  });
}
</script>
<template>
  <button class="button" type="button" @click="show"><FileOutput :size="16" />工作区文件</button>
  <FormModal
    v-if="visible"
    :open="true"
    title="下载或打开工作区文件"
    confirm-text="确认下载"
    :confirm-disabled="!confirmed"
    @cancel="close"
    @reset="show"
    @confirm="deliver(false)"
  >
    <div class="dw-single-form-stack">
      <p class="dw-modal-lead">
        这里列出当前工作区的文件，可能包含你和其他人所做的修改。请确认路径与版本，只打开可信内容。每个文件最多
        32 MiB。
      </p>
      <div class="dw-source-range">
        <label class="dw-field"
          ><span class="dw-field-label">文件名或相对路径</span
          ><input
            v-model="query"
            maxlength="256"
            :disabled="busy"
            @input="reset"
            @keydown.enter.stop="handleEnter($event, search)"
        /></label>
        <button class="button" type="button" :disabled="busy" @click="search">
          <Search :size="14" />查找文件
        </button>
      </div>
      <label class="dw-delivery-filter"
        ><input v-model="changed" type="checkbox" :disabled="busy" @change="search" />仅 Git
        变更</label
      >
      <label class="dw-field"
        ><span class="dw-field-label">候选文件</span
        ><select
          v-model="selected"
          aria-label="候选文件"
          :disabled="busy || !paths.length"
          @change="clear"
        >
          <option v-if="!paths.length" value="">暂无文件</option>
          <option v-for="path in paths" :key="path" :value="path">{{ path }}</option>
        </select></label
      >
      <div class="dw-source-range">
        <button type="button" class="button" :disabled="busy || !selected" @click="review">
          检查文件
        </button>
        <button class="button" type="button" :disabled="!confirmed" @click="deliver(true)">
          <FileCode :size="14" />在 MistyBerry Code 打开
        </button>
      </div>
      <div v-if="file" class="dw-source-path dw-delivery-version">
        <strong>{{ file.relativePath }}</strong> ·
        {{ file.size.toLocaleString("zh-CN") }} 字节<br />SHA-256 · {{ file.sha256 }}
      </div>
      <p v-if="busy || hint" role="status" class="dw-modal-lead">
        {{ hint || "正在读取文件信息…" }}
      </p>
    </div>
  </FormModal>
</template>
<style scoped>
.dw-delivery-filter {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  white-space: nowrap;
  align-self: flex-start;
}
.dw-delivery-filter input[type="checkbox"] {
  width: 18px;
  height: 18px;
  flex: none;
}
.dw-delivery-version {
  overflow-wrap: anywhere;
  white-space: normal;
  font-variant-numeric: tabular-nums;
}
</style>
