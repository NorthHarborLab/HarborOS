<script setup lang="ts">
import { computed, onMounted, ref, shallowRef, defineAsyncComponent, onBeforeUnmount } from "vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type {
  DesktopDevCheckpoint,
  DesktopDevCheckpointPreview,
  DesktopDevGitFileStatus,
  DesktopDevRestoreScope,
  DesktopDevWorkbench,
} from "@mistyberry/desktop-sdk";
import {
  changedPaths,
  checkpointGroups,
  checkpointPaths,
  reviewLayers,
  versionLabel,
} from "../helpers/checkpoints";
import { agentFeedback, tFeedback } from "../agentFeedback";
import { formatErrorMessage, isConflictError } from "../helpers/validationAndState";

const props = defineProps<{
  api: Pick<
    DesktopDevWorkbench,
    | "gitCheckpoints"
    | "createCheckpoint"
    | "previewCheckpoint"
    | "restoreCheckpoint"
    | "deleteCheckpoint"
  >;
  workspaceId: string;
  root: string;
  files: DesktopDevGitFileStatus[];
  execute: boolean;
  writable: boolean;
  dirty: boolean;
}>();
const emit = defineEmits<{ close: []; restored: [disk: boolean] }>();
const Diff = defineAsyncComponent(() => import("@mistyberry/dev-editor/preview"));
const items = shallowRef<DesktopDevCheckpoint[]>([]);
const groupId = ref(""),
  fileId = ref("");
const groups = computed(() => checkpointGroups(items.value));
const group = computed(() => groups.value.find((item) => item.id === groupId.value));
const file = computed(() => group.value?.files.find((item) => item.id === fileId.value));
const mode = ref<"save" | "review" | "delete">("review");
const preview = shallowRef<DesktopDevCheckpointPreview>();
const scope = ref<DesktopDevRestoreScope>("disk");
const layers = computed(() => (preview.value ? reviewLayers(preview.value, scope.value) : []));
const title = ref(""),
  paths = ref("");
const busy = ref(false),
  confirmed = ref(false);
let alive = true;
onBeforeUnmount(() => {
  alive = false;
});
const dirtyBlocked = computed(() => scope.value !== "index" && props.dirty);
const changes = computed(() => layers.value.some((item) => item.changed));
const disabled = computed(() => {
  if (mode.value === "review" && !preview.value) return !file.value;
  if (!props.execute) return true;
  if (mode.value === "save") return !title.value.trim() || !paths.value.trim();
  if (mode.value === "delete") return !group.value || !confirmed.value;
  if (!preview.value) return !file.value;
  return !props.writable || dirtyBlocked.value || !confirmed.value || !changes.value;
});
const confirmText = computed(() =>
  mode.value === "save"
    ? "保存检查点"
    : mode.value === "delete"
      ? "删除整组"
      : preview.value
        ? "备份并恢复"
        : "核对差异",
);
function clear() {
  preview.value = undefined;
  confirmed.value = false;
  scope.value = "disk";
}
function selectGroup() {
  clear();
  fileId.value = group.value?.files[0]?.id ?? "";
}
function switchTo(next: typeof mode.value) {
  clear();
  mode.value = next;
}
function reset() {
  title.value = "";
  paths.value = "";
  groupId.value = groups.value[0]?.id ?? "";
  selectGroup();
  mode.value = group.value ? "review" : props.execute ? "save" : "review";
}
function includeChanges() {
  try {
    const current = paths.value.split(/\r?\n/u).filter(Boolean);
    const merged = [...new Set([...current, ...changedPaths(props.files).split("\n")])];
    paths.value = checkpointPaths(merged.join("\n")).join("\n");
  } catch (reason) {
    void agentFeedback.tip.error(
      formatErrorMessage(reason, tFeedback("checkpointChangedFilesFailed")),
    );
  }
}
async function action(op: "refresh" | "preview" | "save" | "restore" | "delete") {
  if (busy.value || !alive) return;
  busy.value = true;
  try {
    let rows: DesktopDevCheckpoint[];
    if (op === "preview") {
      const selected = file.value;
      if (!selected) return;
      const detail = await props.api.previewCheckpoint(props.workspaceId, selected.id);
      if (!alive) return;
      if (detail.id !== selected.id || detail.path !== selected.path)
        throw Error(tFeedback("checkpointChangedError"));
      preview.value = detail;
      confirmed.value = false;
      return;
    }
    if (op !== "refresh" && !props.execute) return;
    if (op === "save")
      rows = await props.api.createCheckpoint(
        props.workspaceId,
        title.value.trim(),
        checkpointPaths(paths.value),
      );
    else if (op === "delete") {
      if (!confirmed.value || !group.value) return;
      rows = await props.api.deleteCheckpoint(props.workspaceId, group.value.id);
    } else if (op === "restore") {
      if (disabled.value || !preview.value || preview.value.id !== file.value?.id) return;
      const disk = layers.value.some((part) => part.kind === "disk" && part.changed);
      rows = await props.api.restoreCheckpoint(
        props.workspaceId,
        preview.value.id,
        preview.value.revision,
        scope.value,
      );
      if (alive) emit("restored", disk);
    } else rows = await props.api.gitCheckpoints(props.workspaceId);
    if (!alive) return;
    items.value = rows;
    reset();
    if (op === "save") void agentFeedback.tip.success(tFeedback("checkpointSaved"));
    else if (op === "restore") void agentFeedback.tip.success(tFeedback("checkpointRestored"));
    else if (op === "delete") void agentFeedback.tip.success(tFeedback("checkpointDeleted"));
  } catch (reason) {
    if (!alive) return;
    preview.value = undefined;
    confirmed.value = false;
    let msg = formatErrorMessage(reason, tFeedback("checkpointOperationFailed"));
    if (isConflictError(reason)) msg = tFeedback("checkpointConflictSuffix", { base: msg });
    if (op === "restore") msg = tFeedback("checkpointRestoreSuffix", { base: msg });
    void agentFeedback.tip.error(msg);
  } finally {
    busy.value = false;
  }
}
function confirm() {
  if (mode.value === "review" && !preview.value) {
    void action("preview");
    return;
  }
  if (!disabled.value) void action(mode.value === "review" ? "restore" : mode.value);
}
onMounted(() => void action("refresh"));
</script>

<template>
  <FormModal
    open
    title="工作区检查点"
    :busy="busy"
    busy-text="正在核对…"
    :confirm-text="confirmText"
    :confirm-disabled="disabled"
    @reset="reset"
    @cancel="emit('close')"
    @confirm="confirm"
  >
    <div class="dw-single-form-stack dw-checkpoint" data-testid="checkpoints">
      <strong class="dw-mono">{{ root }}</strong>
      <div class="cp-tools">
        <button
          type="button"
          class="button"
          :aria-pressed="mode === 'review'"
          :disabled="busy"
          @click="switchTo('review')"
        >
          查看与恢复
        </button>
        <button
          v-if="execute"
          type="button"
          class="button"
          :aria-pressed="mode === 'save'"
          :disabled="busy"
          @click="switchTo('save')"
        >
          新建检查点
        </button>
        <button type="button" class="button" :disabled="busy" @click="action('refresh')">
          刷新列表
        </button>
        <span>{{ items.length }} / 160 份文件</span>
      </div>
      <template v-if="mode === 'save'">
        <label class="dw-field"
          ><span class="dw-field-label">名称</span>
          <input
            v-model="title"
            :disabled="busy"
            maxlength="80"
            placeholder="例如 重构前"
            data-testid="checkpoint-title"
          />
        </label>
        <label class="dw-field"
          ><span class="dw-field-label">文件相对路径 · 每行一个，最多 32 个</span>
          <textarea
            v-model="paths"
            :disabled="busy"
            class="dw-mono dw-textarea"
            rows="5"
            spellcheck="false"
            placeholder="src/main.ts"
            data-testid="checkpoint-paths"
          />
        </label>
        <div class="cp-tools">
          <button
            type="button"
            class="button"
            :disabled="busy || !files.length"
            @click="includeChanges"
          >
            加入 Git 变更文件
          </button>
          <span>也可记录尚未创建的文件，父目录需存在。</span>
        </div>
        <p class="dw-modal-lead">
          仅保存列出的磁盘文件和对应的暂存版本，单份最多 1 MiB。内容会写入 DevAgent
          数据库，请排除秘密。未保存的编辑器内容不会记录。
        </p>
      </template>
      <template v-else-if="group">
        <label class="dw-field"
          ><span class="dw-field-label">检查点 · {{ group.head }}</span>
          <select
            v-model="groupId"
            data-testid="checkpoint-group"
            :disabled="busy || mode === 'delete'"
            @change="selectGroup"
          >
            <option v-for="item in groups" :key="item.id" :value="item.id">
              {{ item.label }} · {{ item.at }} · {{ item.files.length }} 个文件
            </option>
          </select></label
        >
        <template v-if="mode === 'delete'">
          <p class="dw-modal-lead">将永久删除该组所有文件的快照，磁盘和暂存内容保持原样。</p>
          <label class="cp-check"
            ><input type="checkbox" v-model="confirmed" :disabled="busy" />确认删除「{{
              group.label
            }}」的 {{ group.files.length }} 份文件</label
          >
        </template>
        <template v-else>
          <label class="dw-field"
            ><span class="dw-field-label">要核对的文件</span>
            <select v-model="fileId" data-testid="checkpoint-file" :disabled="busy" @change="clear">
              <option v-for="item in group.files" :value="item.id" :key="item.id">
                {{ item.path }} · {{ item.size }} B
              </option>
            </select>
          </label>
          <template v-if="preview">
            <label class="dw-field"
              ><span class="dw-field-label">恢复范围</span>
              <select
                v-model="scope"
                :disabled="busy"
                @change="confirmed = false"
                data-testid="checkpoint-scope"
              >
                <option value="disk">仅工作区磁盘</option>
                <option value="index">仅暂存区</option>
                <option value="both">磁盘和暂存区</option>
              </select></label
            >
            <div v-for="layer in layers" :key="preview.revision + layer.kind" class="cp-layer">
              <strong>{{ layer.label }} · {{ layer.action }}</strong>
              <div class="cp-versions dw-mono">
                <span>当前 {{ versionLabel(layer.current, layer.kind === "index") }}</span>
                <span>恢复后 {{ versionLabel(layer.saved, layer.kind === "index") }}</span>
              </div>
              <Diff
                v-if="layer.canCompare"
                :before="layer.current.text ?? ''"
                :after="layer.saved.text ?? ''"
                language="plaintext"
              />
              <p v-else-if="layer.changed" class="dw-modal-lead">
                二进制或较大文件仅展示摘要与大小，恢复会写入完整内容。
              </p>
            </div>
            <p v-if="dirtyBlocked" class="dw-field-hint">
              {{ tFeedback("checkpointDirtyBlocked") }}
            </p>
            <p v-else-if="!execute || !writable" role="status">当前权限仅允许核对。</p>
            <label v-else-if="changes" class="cp-check">
              <input
                type="checkbox"
                v-model="confirmed"
                :disabled="busy"
                data-testid="checkpoint-approve"
              />
              确认按上方范围恢复此文件。将先保存副本，磁盘变更会重新加载内嵌编辑器。对话保持原样。
            </label>
          </template>
          <p v-else class="dw-modal-lead">
            先核对当前文件和保存版本，选定恢复范围后再确认。恢复只作用于选中的文件。
          </p>
        </template>
      </template>
      <p v-else-if="!busy" class="dw-modal-lead">当前工作区还没有检查点。</p>
    </div>
    <template #footer-actions>
      <button
        v-if="execute && mode === 'review' && group"
        type="button"
        class="button"
        :disabled="busy"
        @click="switchTo('delete')"
      >
        删除检查点
      </button>
    </template>
  </FormModal>
</template>
<style scoped>
.dw-checkpoint {
  overflow-wrap: anywhere;
  font-size: 13px;
}
.cp-tools,
.cp-check,
.cp-versions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}
.cp-check {
  flex-wrap: nowrap;
  cursor: pointer;
}
.cp-check input {
  width: 18px;
  height: 18px;
  flex: none;
  accent-color: var(--accent);
}
.cp-tools span,
.cp-versions {
  font-size: 12px;
  color: var(--text-muted);
}
.cp-tools .button[aria-pressed="true"] {
  color: var(--accent-text);
  background: var(--accent-subtle);
}
.cp-layer {
  display: flex;
  flex-direction: column;
  min-width: 0;
  gap: 6px;
}
.cp-versions span {
  flex: 1;
  min-width: 0;
}
.dw-checkpoint textarea {
  resize: vertical;
}
</style>
