<script setup lang="ts">
import type { DesktopDevBrowserPlan } from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { computed, ref, shallowRef, watch } from "vue";
import { Plus, ArrowUp, ArrowDown, Trash2 } from "lucide-vue-next";
import {
  preparePreview,
  validatePreview,
  stepLabels,
  type PreviewDraft,
  type StepDraft,
} from "../helpers/browserPreview";
import { copyPreview, exportSteps, importSteps } from "../helpers/browserSteps";
import { useValidationFeedback, agentFeedback } from "../agentFeedback";
import { saveDownload } from "../helpers/attachments";
const previewHost = location.hostname;
const props = defineProps<{
  busy: boolean;
  standalone?: boolean;
  preset?: PreviewDraft;
  failure?: string;
}>();
const emit = defineEmits<{
  cancel: [];
  confirm: [plan: DesktopDevBrowserPlan, draft: PreviewDraft, live: boolean];
}>();
const snapshot = props.preset ? copyPreview(props.preset) : undefined;
const initial = (): PreviewDraft =>
  snapshot
    ? copyPreview(snapshot)
    : {
        port: "",
        path: "/",
        screenshot: true,
        postPaths: "",
        steps: [],
      };
const draft = ref<PreviewDraft>(initial());
const plan = shallowRef<DesktopDevBrowserPlan>();
const error = ref(props.failure ?? "");
watch(
  error,
  (val) => {
    if (val) void agentFeedback.tip.error(val);
  },
  { immediate: true },
);
const reading = ref(false);
const live = ref(false);
const locked = computed(() => props.busy || reading.value);
const issue = computed(() => validatePreview(draft.value));
let sequence = Math.max(0, ...draft.value.steps.map((step) => step.id));
const revision = ref(0);
const templateHint = ref("");
watch(
  () => props.failure,
  (failure) => {
    if (failure) {
      error.value = failure;
      plan.value = undefined;
    }
  },
);
function saveSteps() {
  if (!plan.value || locked.value) return;
  saveDownload("browser-steps.json", exportSteps(plan.value));
}
async function loadSteps(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  input.value = "";
  if (!file || locked.value || plan.value) return;
  reading.value = true;
  error.value = "";
  try {
    const next = await importSteps(file);
    live.value = false;
    draft.value = next;
    sequence = next.steps.length;
    revision.value++;
    templateHint.value = "已加载步骤模板。请检查端口、路径和 POST 许可，补全所需文本与文件。";
  } catch {
    error.value = "模板无效或超过 64 KiB。请使用工作台导出的步骤模板。";
  } finally {
    reading.value = false;
  }
}
function reset() {
  live.value = false;
  draft.value = initial();
  templateHint.value = "";
  revision.value++;
  sequence = Math.max(0, ...draft.value.steps.map((step) => step.id));
  plan.value = undefined;
  error.value = "";
}
function add() {
  if (draft.value.steps.length < 24)
    draft.value.steps.push({ id: ++sequence, kind: "visible", target: "", value: "" });
}
function move(i: number, by: number) {
  const steps = draft.value.steps;
  const item = steps[i];
  if (item && steps[i + by]) {
    steps.splice(i, 1);
    steps.splice(i + by, 0, item);
  }
}
function change(step: StepDraft) {
  step.file = undefined;
  step.needsInput = false;
  step.value = "";
}
function choose(step: StepDraft, event: Event) {
  step.file = (event.target as HTMLInputElement).files?.[0];
}
async function submit() {
  if (locked.value || issue.value) return;
  if (plan.value) {
    emit(
      "confirm",
      plan.value,
      copyPreview(draft.value),
      Boolean(live.value && plan.value.screenshot),
    );
    return;
  }
  reading.value = true;
  error.value = "";
  try {
    plan.value = await preparePreview(draft.value);
  } catch {
    error.value = "无法准备预览，请重新选择文件并确认编码后任务不超过 2 MiB";
  } finally {
    reading.value = false;
  }
}
useValidationFeedback(issue);
</script>
<template>
  <FormModal
    :open="true"
    :title="plan ? '核对浏览器操作' : '配置本次浏览器预览'"
    :confirm-text="plan ? '批准本次预览' : '核对操作'"
    :busy="locked"
    :confirm-disabled="!!issue"
    :busy-text="reading ? '读取文件…' : '正在执行…'"
    @cancel="emit('cancel')"
    @reset="reset"
    @confirm="submit"
  >
    <div class="dw-single-form-stack preview" data-testid="browser-plan">
      <p class="dw-modal-lead">
        仅限受信任的本机开发服务。页面可以读取填写内容和上传文件。{{
          standalone
            ? "独立预览不会发起 AI 对话。关闭后清除本次输入和报告。"
            : "模型只收到执行统计。实时接管需要引擎保持连接，超时可能提前结束。"
        }}
      </p>
      <template v-if="plan">
        <strong class="dw-mono">{{ previewHost }}:{{ plan.port }}{{ plan.path }}</strong>
        <ol v-if="plan.steps.length">
          <li v-for="(step, i) in plan.steps" :key="i">
            {{ stepLabels[step.kind] }} <code class="dw-mono">{{ step.target }}</code>
            <span v-if="step.kind === 'upload'">
              · {{ step.fileName }}（{{ draft.steps[i]?.file?.size }} 字节）</span
            >
            <span v-else-if="step.kind === 'expect' || step.kind === 'fill'" class="value">
              · {{ JSON.stringify(step.value) }}</span
            >
          </li>
        </ol>
        <span v-else>仅打开页面</span>
        <strong v-if="plan.postPaths.length"
          >允许各提交一次 POST · {{ plan.postPaths.join("、") }}</strong
        >
        <span v-else>不允许 POST</span>
        <span
          >{{ plan.screenshot ? (live ? "传输实时画面与最终截图" : "返回一张截图") : "不截图" }} ·
          结果仅本次显示</span
        >
        <strong v-if="live && plan.screenshot"
          >实时查看与接管 · 画面将传到本窗口。手动点击也可能提交表单，每个 POST
          路径仍限一次。请勿输入密码或验证码。</strong
        >
        <div v-if="standalone" class="row">
          <span class="dw-modal-lead"
            >模板保留端口、页面路径、元素、动作和 POST
            许可。请核对路径和元素是否敏感。查询参数、文本和文件不会导出。</span
          >
          <button class="button" type="button" :disabled="locked" @click="saveSteps">
            导出步骤模板
          </button>
        </div>
        <button class="button" type="button" :disabled="locked" @click="plan = undefined">
          返回编辑
        </button>
      </template>
      <fieldset v-show="!plan" :disabled="locked || !!plan" class="dw-single-form-stack">
        <label v-if="standalone" class="dw-field"
          ><span>载入步骤模板 · 将替换本次编辑，最多 64 KiB</span
          ><input
            type="file"
            accept=".json,application/json"
            data-testid="load-browser-steps"
            @change="loadSteps"
        /></label>
        <span v-if="templateHint" role="status">{{ templateHint }}</span>
        <div class="preview-grid">
          <label class="dw-field"
            ><span>开发端口</span
            ><input
              v-model="draft.port"
              inputmode="numeric"
              placeholder="例如 5173"
              maxlength="5"
              autocomplete="off"
              required
          /></label>
          <label class="dw-field"
            ><span>页面路径</span
            ><input
              v-model="draft.path"
              class="dw-mono"
              maxlength="1024"
              autocomplete="off"
              required
          /></label>
        </div>
        <div class="row">
          <strong>页面操作 · {{ draft.steps.length }} / 24</strong
          ><button type="button" class="button" :disabled="draft.steps.length >= 24" @click="add">
            <Plus :size="14" />添加操作
          </button>
        </div>
        <p v-if="!draft.steps.length" class="dw-modal-lead">
          留空仅打开页面。可添加点击、填写、上传、下载和文本检查。
        </p>
        <section v-for="(step, i) in draft.steps" :key="`${revision}-${step.id}`" class="step">
          <div class="row">
            <strong>第 {{ i + 1 }} 步</strong>
            <div class="buttons">
              <button
                type="button"
                class="button"
                :disabled="!i"
                :aria-label="'上移第' + (i + 1) + '步'"
                @click="move(i, -1)"
              >
                <ArrowUp :size="14" />
              </button>
              <button
                type="button"
                class="button"
                :disabled="i + 1 === draft.steps.length"
                :aria-label="'下移第' + (i + 1) + '步'"
                @click="move(i, 1)"
              >
                <ArrowDown :size="14" />
              </button>
              <button
                type="button"
                class="button"
                :aria-label="'移除第' + (i + 1) + '步'"
                @click="draft.steps.splice(i, 1)"
              >
                <Trash2 :size="14" />
              </button>
            </div>
          </div>
          <div class="preview-grid">
            <label class="dw-field"
              ><span>动作</span
              ><select v-model="step.kind" @change="change(step)">
                <option v-for="(label, kind) in stepLabels" :key="kind" :value="kind">
                  {{ label }}
                </option>
              </select></label
            >
            <label class="dw-field"
              ><span>唯一可见元素</span
              ><input
                v-model="step.target"
                maxlength="128"
                class="dw-mono"
                placeholder="#save 或 [data-testid=save]"
                required
                autocomplete="off"
            /></label>
            <label v-if="step.kind === 'fill' || step.kind === 'expect'" class="dw-field wide"
              ><span>{{ step.kind === "fill" ? "填写内容" : "期望文本" }}</span
              ><textarea v-model="step.value" rows="2" maxlength="4096" autocomplete="off" />
            </label>
            <label v-if="step.kind === 'upload'" class="dw-field wide"
              ><span>上传文件 · 最多 1 MiB</span
              ><span v-if="step.file">已选择 {{ step.file.name }} · {{ step.file.size }} 字节</span>
              <input type="file" :required="!step.file" @change="choose(step, $event)"
            /></label>
            <span v-if="step.kind === 'download'" class="dw-modal-lead wide"
              >仅下载一份文件，最多 1 MiB。请在报告中另存。</span
            >
          </div>
        </section>
        <label class="dw-field"
          ><span>允许 POST 的路径 · 可选</span
          ><textarea
            v-model="draft.postPaths"
            rows="2"
            placeholder="每行一个路径，例如 /save"
            maxlength="4104"
            autocomplete="off"
          />
        </label>
        <span class="dw-modal-lead"
          >默认拒绝 POST。最多 8 个路径，各限一次。页面脚本也可能触发提交。</span
        >
        <label class="check"
          ><input
            v-model="draft.screenshot"
            type="checkbox"
            @change="live = false"
          />返回页面截图</label
        >
        <label class="check"
          ><input
            v-model="live"
            data-testid="live-browser-toggle"
            type="checkbox"
            :disabled="!draft.screenshot"
          />实时查看与接管（需开启截图）</label
        >
        <span v-if="live && draft.screenshot" class="dw-modal-lead"
          >打开页面后等待指令。最长 3
          分钟，约每秒刷新一次。输入控件会被遮挡，页面其他区域仍可能包含敏感信息。</span
        >
      </fieldset>
    </div>
  </FormModal>
</template>
<style scoped>
.preview {
  container-type: inline-size;
  overflow-wrap: anywhere;
  font-size: 13px;
  color: var(--text);
}
fieldset {
  margin: 0;
  padding: 0;
  border: none;
  min-width: 0;
}
.preview-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 14px 16px;
}
.wide {
  grid-column: 1/-1;
}
.row,
.buttons,
.check {
  display: flex;
  align-items: center;
  gap: 8px;
}
.row {
  justify-content: space-between;
  flex-wrap: wrap;
}
.buttons .button {
  padding: 0 8px;
}
.check input {
  width: 18px;
  height: 18px;
  flex: none;
  margin: 0;
}
.step {
  display: grid;
  gap: 12px;
  border: 1px solid var(--border);
  border-radius: 6px;
  padding: 12px;
  background: var(--surface-muted);
}
textarea {
  padding: 8px 10px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
  color: var(--text);
  resize: vertical;
  font: inherit;
}
.value {
  white-space: pre-wrap;
}
ol {
  margin: 0;
  padding-inline-start: 24px;
  line-height: 1.8;
}
@container (max-width:720px) {
  .preview-grid {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
