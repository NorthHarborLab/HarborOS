<script setup lang="ts">
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { computed, defineAsyncComponent, onErrorCaptured } from "vue";
import { useIsolatedAgent, type IsolatedAgentAccess } from "../useIsolatedAgent";

const props = defineProps<IsolatedAgentAccess>();
const emit = defineEmits<{ close: []; applied: [] }>();
const Diff = defineAsyncComponent(() => import("@harbor/dev-editor/preview"));
const {
  engine,
  prompt,
  paths,
  review,
  result,
  selected,
  change,
  saved,
  confirmed,
  diffReady,
  issue,
  notice,
  busy,
  canWrite,
  preview,
  run,
  cancel,
  write,
  edit,
  reset,
} = useIsolatedAgent(props, () => emit("applied"));
const target = computed(() => review.value?.preview);
const engineName = computed(() => (target.value?.engine === "codex" ? "Codex" : "Antigravity"));
const size = computed(
  () => target.value?.files.reduce((total, file) => total + file.sizeBytes, 0) ?? 0,
);
const done = computed(
  () => !!result.value && (!props.writable || result.value.changes.length === saved.value.size),
);
const action = computed(() => {
  if (done.value) return "完成";
  if (result.value) return "写回所选文件";
  if (target.value) return "确认运行";
  return "预览";
});
const disabled = computed(() => {
  if (done.value) return false;
  if (result.value) return !canWrite.value || !confirmed.value;
  if (target.value) return !confirmed.value;
  return !paths.value.trim() || !prompt.value.trim();
});
const progress = { preview: "正在预览…", run: "运行中…", cancel: "正在停止…", write: "正在写回…" };
function submit() {
  if (busy.value || disabled.value) return;
  if (done.value) emit("close");
  else if (result.value) void write();
  else if (target.value) void run();
  else void preview();
}
onErrorCaptured(() => {
  issue.value = "无法加载差异预览，请关闭后重试。";
  diffReady.value = false;
  return false;
});
</script>

<template>
  <FormModal
    :open="true"
    title="隔离 Agent"
    :class="{ 'dw-diff-modal': !!result?.changes.length }"
    :busy="!!busy"
    :busy-text="busy ? progress[busy] : undefined"
    :show-reset="!review"
    :confirm-disabled="disabled"
    :confirm-text="action"
    @reset="reset"
    @confirm="submit"
    @cancel="emit('close')"
  >
    <div class="dw-single-form-stack isolated" data-testid="isolated-dialog">
      <template v-if="!target">
        <p class="dw-modal-lead">
          单轮任务只使用批准的文件副本。隔离环境无法访问宿主账号，结果需逐文件确认后写回。
        </p>
        <label class="dw-field">
          <span class="dw-field-label">引擎</span>
          <select v-model="engine" :disabled="!!busy" data-testid="isolated-engine">
            <option value="agy">Antigravity</option>
            <option value="codex">Codex</option>
          </select>
        </label>
        <label class="dw-field">
          <span class="dw-field-label">本轮指令</span>
          <textarea
            v-model="prompt"
            rows="4"
            :disabled="!!busy"
            maxlength="8000"
            data-testid="isolated-prompt"
            placeholder="说明希望检查或修改的内容"
          />
        </label>
        <label class="dw-field">
          <span class="dw-field-label">工作区相对路径 · 每行一个</span>
          <textarea
            v-model="paths"
            rows="4"
            class="dw-mono"
            :disabled="!!busy"
            data-testid="isolated-paths"
            spellcheck="false"
            placeholder="src/main.ts"
          />
          <span class="dw-field-hint"
            >选择 1 至 16 个已保存的 UTF-8 文件。单件最多 64 KiB，合计 256 KiB。请勿包含凭据。</span
          >
        </label>
      </template>
      <template v-else>
        <p class="isolation-context" data-testid="isolated-profile">
          <strong>{{ engineName }}</strong> · {{ target.profile }} ·
          {{ target.network === "offline" ? "离线" : "受控代理" }}
        </p>
        <template v-if="!result">
          <section class="dw-field">
            <strong class="dw-field-label">本轮指令</strong>
            <pre class="dw-source-preview">{{ review?.input.prompt }}</pre>
          </section>
          <section class="dw-field">
            <strong class="dw-field-label"
              >交给模型的文件 · {{ target.files.length }} 个，共 {{ size }} 字节</strong
            >
            <ul class="manifest dw-source-preview" data-testid="isolated-files">
              <li v-for="file in target.files" :key="file.path">
                <bdi>{{ file.path }}</bdi
                ><span>{{ file.sizeBytes }} 字节</span>
              </li>
            </ul>
          </section>
          <p class="dw-modal-lead">
            隔离环境无法访问宿主账号，仅处理以上磁盘副本。
            {{
              target.network === "proxy"
                ? "指令和文件内容可经受控代理发送给模型，可能产生费用。"
                : "离线配置不访问网络，运行仍可能产生费用。"
            }}
          </p>
          <p v-if="busy === 'run'" role="status">正在运行。停止后将丢弃本轮结果。</p>
          <label v-else class="approve">
            <input
              type="checkbox"
              v-model="confirmed"
              :disabled="!!busy"
              data-testid="isolated-approve"
            />
            我已核对指令、执行环境及交给模型的文件
          </label>
        </template>
        <template v-else>
          <section class="dw-field">
            <strong class="dw-field-label">运行输出</strong>
            <pre class="dw-source-preview" data-testid="isolated-output">{{
              result.output || "没有文本输出。"
            }}</pre>
          </section>
          <p v-if="!result.changes.length" class="dw-modal-lead">本次运行没有提出文件修改。</p>
          <template v-else>
            <label class="dw-field">
              <span class="dw-field-label"
                >文件差异 · 已写回 {{ saved.size }} / {{ result.changes.length }}</span
              >
              <select v-model="selected" :disabled="!!busy" data-testid="isolated-change">
                <option v-for="item in result.changes" :key="item.path" :value="item.path">
                  {{ item.path }}{{ saved.has(item.path) ? " · 已写回" : "" }}
                </option>
              </select>
            </label>
            <div v-if="change" :key="change.path">
              <Diff
                :before="change.before"
                :after="change.after"
                language="plaintext"
                @ready="diffReady = true"
              />
            </div>
            <p v-if="!writable" role="status" class="dw-modal-lead">当前权限仅允许查看差异。</p>
            <p v-else-if="saved.has(selected)" role="status" class="dw-modal-lead">
              当前文件已写回。
            </p>
            <label v-else class="approve">
              <input
                type="checkbox"
                v-model="confirmed"
                :disabled="!canWrite || !!busy"
                data-testid="isolated-approve-write"
              />
              我已核对差异，确认只写回 {{ selected }} 并重新加载内嵌编辑器
            </label>
          </template>
        </template>
      </template>
      <p v-if="dirty" class="dw-field-error" role="alert">
        {{
          result
            ? "请先保存内嵌编辑器中的草稿，再核对磁盘版本。"
            : "内嵌编辑器有未保存的修改。运行只使用已保存的磁盘版本。"
        }}
      </p>
      <p v-if="issue" role="alert" class="dw-field-error">{{ issue }}</p>
      <p v-if="notice" role="status" class="dw-modal-lead">{{ notice }}</p>
    </div>
    <template #footer-actions>
      <button
        v-if="busy === 'run'"
        type="button"
        class="button"
        data-testid="isolated-stop"
        @click="cancel"
      >
        停止运行
      </button>
      <button v-else-if="target && !busy" type="button" class="button" @click="edit">
        {{ result ? "返回填写" : "修改输入" }}
      </button>
    </template>
  </FormModal>
</template>

<style scoped>
.isolated {
  overflow-wrap: anywhere;
}
.isolated p {
  margin: 0;
}
.isolated textarea {
  padding: 8px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  color: var(--text-strong);
  background: var(--control);
  font-size: 13px;
  line-height: 1.5;
  resize: vertical;
}
.isolation-context {
  font-size: 13px;
}
.isolated .dw-source-preview {
  max-height: 20vh;
  white-space: pre-wrap;
}
.manifest li {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: 12px;
}
.manifest span {
  flex: none;
  color: var(--text-muted);
  font-variant-numeric: tabular-nums;
}
.approve {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 13px;
}
.approve input {
  flex: none;
}
</style>
