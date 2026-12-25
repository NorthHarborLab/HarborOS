<script setup lang="ts">
import { formatDesktopDateTime } from "@desktop/ui/dateTime";
import { computed, onBeforeUnmount, ref, watch } from "vue";
import type { DesktopAttachment, DesktopNamedWorkspace } from "@desktop/contracts";
import EnumTag from "@desktop/ui/EnumTag.vue";
import type { createCommonServices } from "./service";
import { useDesktopFeedbackStore } from "../feedback/store";

const props = defineProps<{ service: ReturnType<typeof createCommonServices> }>();
const service = props.service;
const feedback = useDesktopFeedbackStore();
const {
  reminders,
  reminderCenterOpen,
  workspaceManagerOpen,
  feedbackOpen,
  feedbackDescription,
  picker,
  preview,
} = service;
const files = ref<File[]>([]);
const pickerError = ref("");
const workspaces = ref<DesktopNamedWorkspace[]>([]);
const workspaceName = ref("");
const workspaceError = ref("");
const busy = ref(false);
const editingWorkspaceId = ref("");
const editingWorkspaceName = ref("");
const reportText = ref("");
const fired = computed(() =>
  reminders.value
    .filter((item) => item.status === "fired")
    .sort((a, b) => b.dueAt.localeCompare(a.dueAt)),
);
const activeReminders = computed(() =>
  reminders.value
    .filter((item) => item.status !== "dismissed")
    .sort((a, b) => a.dueAt.localeCompare(b.dueAt)),
);
const accept = computed(() => picker.value?.options.accept?.join(",") ?? undefined);
let previewUrl = ref("");

watch(picker, () => {
  files.value = [];
  pickerError.value = "";
});
watch(workspaceManagerOpen, (open) => {
  if (open) void loadWorkspaces();
});
watch(feedbackOpen, (open) => {
  if (open)
    void props.service
      .report()
      .then((value) => (reportText.value = JSON.stringify(value, null, 2)));
});
watch(preview, (value) => {
  if (previewUrl.value) URL.revokeObjectURL(previewUrl.value);
  previewUrl.value = value ? URL.createObjectURL(value.blob) : "";
});
onBeforeUnmount(() => {
  if (previewUrl.value) URL.revokeObjectURL(previewUrl.value);
});

function selected(event: Event) {
  files.value = Array.from((event.target as HTMLInputElement).files ?? []);
  pickerError.value = "";
}
function choose() {
  try {
    props.service.completePicker(files.value);
  } catch (error) {
    pickerError.value = error instanceof Error ? error.message : "无法选择附件";
  }
}
async function loadWorkspaces() {
  try {
    workspaces.value = await props.service.workspaces.list();
  } catch (error) {
    workspaceError.value = error instanceof Error ? error.message : "无法读取工作区";
  }
}
async function createWorkspace() {
  if (busy.value) return;
  busy.value = true;
  workspaceError.value = "";
  try {
    await props.service.workspaces.save(workspaceName.value);
    workspaceName.value = "";
    await loadWorkspaces();
  } catch (error) {
    workspaceError.value = error instanceof Error ? error.message : "保存失败";
  } finally {
    busy.value = false;
  }
}
async function renameWorkspace(item: DesktopNamedWorkspace) {
  if (editingWorkspaceId.value !== item.id) {
    editingWorkspaceId.value = item.id;
    editingWorkspaceName.value = item.name;
    return;
  }
  if (busy.value) return;
  busy.value = true;
  try {
    await props.service.workspaces.rename(item.id, editingWorkspaceName.value);
    editingWorkspaceId.value = "";
    await loadWorkspaces();
  } catch (error) {
    workspaceError.value = error instanceof Error ? error.message : "重命名失败";
  } finally {
    busy.value = false;
  }
}
async function removeWorkspace(item: DesktopNamedWorkspace) {
  if (busy.value || !(await feedback.question(`删除工作区“${item.name}”？`, "删除工作区", "删除")))
    return;
  busy.value = true;
  try {
    await props.service.workspaces.remove(item.id);
    await loadWorkspaces();
  } finally {
    busy.value = false;
  }
}
const formatTime = (value: string) => formatDesktopDateTime(value, { includeZoneLabel: false });
const fileSize = (value: number) =>
  value < 1024 * 1024
    ? `${(value / 1024).toFixed(1)} KiB`
    : `${(value / 1024 / 1024).toFixed(1)} MiB`;
const isImage = (value?: DesktopAttachment) => value?.type.startsWith("image/") === true;
const isPdf = (value?: DesktopAttachment) => value?.type === "application/pdf";
</script>

<template>
  <div class="reminder-stack" aria-live="polite">
    <article v-for="item in fired.slice(0, 3)" :key="item.id" class="reminder-toast">
      <div>
        <small>桌面提醒</small><strong>{{ item.title }}</strong>
        <p v-if="item.body">{{ item.body }}</p>
      </div>
      <div class="actions">
        <button type="button" @click="service.reminderApi(item.appId).snooze(item.id, 10)">
          10 分钟后</button
        ><button type="button" class="primary" @click="service.openReminder(item)">打开</button
        ><button
          type="button"
          aria-label="关闭"
          @click="service.reminderApi(item.appId).dismiss(item.id)"
        >
          ×
        </button>
      </div>
    </article>
  </div>

  <div v-if="reminderCenterOpen" class="overlay" @mousedown.self="reminderCenterOpen = false">
    <section class="dialog narrow" role="dialog" aria-modal="true" aria-label="提醒中心">
      <header>
        <div>
          <h2>提醒中心</h2>
          <p>所有应用的桌面提醒</p>
        </div>
        <button type="button" aria-label="关闭" @click="reminderCenterOpen = false">×</button>
      </header>
      <div class="list">
        <article v-for="item in activeReminders" :key="item.id" class="list-row">
          <div>
            <strong>{{ item.title }}</strong>
            <p>{{ item.body || "无补充内容" }}</p>
            <small>{{ formatTime(item.dueAt) }} · </small>
            <EnumTag dictionary="enum.reminder-status" :value="item.status" />
          </div>
          <div class="actions">
            <button type="button" @click="service.reminderApi(item.appId).dismiss(item.id)">
              忽略</button
            ><button type="button" class="primary" @click="service.openReminder(item)">打开</button>
          </div>
        </article>
        <p v-if="!activeReminders.length" class="empty">暂无提醒</p>
      </div>
    </section>
  </div>

  <div v-if="workspaceManagerOpen" class="overlay" @mousedown.self="workspaceManagerOpen = false">
    <section class="dialog" role="dialog" aria-modal="true" aria-label="命名工作区">
      <header>
        <div>
          <h2>命名工作区</h2>
          <p>保存并恢复桌面图标布局和应用窗口</p>
        </div>
        <button type="button" aria-label="关闭" @click="workspaceManagerOpen = false">×</button>
      </header>
      <form class="create-row" @submit.prevent="createWorkspace">
        <input
          v-model="workspaceName"
          maxlength="60"
          placeholder="例如：日常运营"
          aria-label="工作区名称"
        /><button type="submit" class="primary" :disabled="busy || !workspaceName.trim()">
          保存当前工作区
        </button>
      </form>
      <p v-if="workspaceError" class="error" role="alert">{{ workspaceError }}</p>
      <div class="list">
        <article v-for="item in workspaces" :key="item.id" class="list-row">
          <div>
            <input
              v-if="editingWorkspaceId === item.id"
              v-model="editingWorkspaceName"
              maxlength="60"
              aria-label="新工作区名称"
            /><strong v-else>{{ item.name }}</strong>
            <p>{{ item.windowCount }} 个窗口 · 更新于 {{ formatTime(item.updatedAt) }}</p>
          </div>
          <div class="actions">
            <button type="button" @click="renameWorkspace(item)">
              {{ editingWorkspaceId === item.id ? "保存名称" : "重命名" }}</button
            ><button
              v-if="editingWorkspaceId === item.id"
              type="button"
              @click="editingWorkspaceId = ''"
            >
              取消</button
            ><button type="button" @click="removeWorkspace(item)">删除</button
            ><button type="button" class="primary" @click="service.workspaces.apply(item.id)">
              切换
            </button>
          </div>
        </article>
        <p v-if="!workspaces.length" class="empty">尚未保存命名工作区</p>
      </div>
    </section>
  </div>

  <div v-if="picker" class="overlay">
    <section class="dialog narrow" role="dialog" aria-modal="true" aria-label="选择附件">
      <header>
        <div>
          <h2>{{ picker.options.title || "选择附件" }}</h2>
          <p>文件仅交给发起选择的应用</p>
        </div>
        <button type="button" aria-label="取消" @click="service.cancelPicker()">×</button>
      </header>
      <label class="drop-zone"
        ><span>从设备选择文件</span
        ><small
          >最多 {{ picker.options.maxFiles }} 个，单个不超过
          {{ fileSize(picker.options.maxFileBytes) }}</small
        ><input type="file" :accept="accept" :multiple="picker.options.multiple" @change="selected"
      /></label>
      <ul v-if="files.length" class="files">
        <li v-for="file in files" :key="`${file.name}:${file.lastModified}`">
          <span>{{ file.name }}</span
          ><small>{{ fileSize(file.size) }}</small>
        </li>
      </ul>
      <p v-if="pickerError" class="error" role="alert">{{ pickerError }}</p>
      <footer>
        <button type="button" @click="service.cancelPicker()">取消</button
        ><button type="button" class="primary" :disabled="!files.length" @click="choose">
          选择
        </button>
      </footer>
    </section>
  </div>

  <div v-if="preview" class="overlay" @mousedown.self="preview = undefined">
    <section class="dialog preview-dialog" role="dialog" aria-modal="true" aria-label="附件预览">
      <header>
        <div>
          <h2>{{ preview.name }}</h2>
          <p>{{ preview.type }} · {{ fileSize(preview.size) }}</p>
        </div>
        <button type="button" aria-label="关闭" @click="preview = undefined">×</button>
      </header>
      <div class="preview-body">
        <img v-if="isImage(preview)" :src="previewUrl" :alt="preview.name" /><iframe
          v-else-if="isPdf(preview)"
          :src="previewUrl"
          aria-label="PDF 附件预览"
        />
        <div v-else class="empty">此类型无法内嵌预览，可由业务模块继续处理该文件。</div>
      </div>
    </section>
  </div>

  <div v-if="feedbackOpen" class="overlay" @mousedown.self="feedbackOpen = false">
    <section class="dialog" role="dialog" aria-modal="true" aria-label="桌面诊断与问题反馈">
      <header>
        <div>
          <h2>桌面诊断与问题反馈</h2>
          <p>报告不包含令牌、密码、业务数据或配置值</p>
        </div>
        <button type="button" aria-label="关闭" @click="feedbackOpen = false">×</button>
      </header>
      <label class="field"
        ><span>问题描述</span
        ><textarea
          v-model="feedbackDescription"
          maxlength="2000"
          rows="4"
          placeholder="请描述发生了什么、预期结果和复现步骤"
        />
      </label>
      <details>
        <summary>预览诊断信息</summary>
        <pre>{{ reportText }}</pre>
      </details>
      <footer>
        <button type="button" @click="feedbackOpen = false">取消</button
        ><button type="button" class="primary" @click="service.downloadReport(feedbackDescription)">
          下载反馈包
        </button>
      </footer>
    </section>
  </div>
</template>

<style scoped>
.overlay {
  position: fixed;
  inset: 0;
  z-index: 12000;
  display: grid;
  place-items: center;
  padding: 24px;
  background: var(--backdrop);
  backdrop-filter: blur(8px);
}
.dialog {
  width: min(720px, calc(100vw - 32px));
  max-height: min(760px, calc(100vh - 48px));
  display: flex;
  flex-direction: column;
  overflow: hidden;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface-elevated);
  color: var(--text);
  box-shadow: var(--shadow-elevated);
}
.dialog.narrow {
  width: min(560px, calc(100vw - 32px));
}
.dialog > header,
.dialog > footer {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 16px;
  padding: 14px 18px;
  border-bottom: 1px solid var(--border);
  background: var(--surface-muted);
}
.dialog > footer {
  justify-content: flex-end;
  border-top: 1px solid var(--border);
  border-bottom: 0;
}
.dialog h2 {
  margin: 0;
  color: var(--text-strong);
  font-size: 16px;
  font-weight: 600;
}
.dialog p {
  margin: 5px 0 0;
  color: var(--text-muted);
}
button,
input,
textarea {
  font: inherit;
}
button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  min-height: 32px;
  padding: 0 14px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
  color: var(--text);
  line-height: 1;
  text-align: center;
  vertical-align: middle;
  white-space: nowrap;
  cursor: pointer;
}
button > svg {
  display: block;
  flex: none;
}
button:hover:not(:disabled) {
  background: var(--control-hover);
}
button.primary {
  border-color: var(--accent);
  background: var(--accent);
  color: var(--on-accent);
}
button.primary:hover:not(:disabled) {
  border-color: var(--accent-hover);
  background: var(--accent-hover);
}
button:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}
button.primary:disabled {
  color: var(--on-accent);
}
.list {
  overflow: auto;
  padding: 8px 18px 18px;
}
.list-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 20px;
  padding: 14px 0;
  border-bottom: 1px solid var(--border);
}
.list-row strong {
  display: block;
  color: var(--text-strong);
}
.list-row p {
  font-size: 13px;
}
.list-row small {
  display: block;
  margin-top: 6px;
  color: var(--text-muted);
  font-variant-numeric: tabular-nums;
}
.actions {
  display: flex;
  align-items: center;
  gap: 8px;
  flex: none;
}
.empty {
  padding: 34px;
  color: var(--text-muted);
  text-align: center;
}
.create-row {
  display: flex;
  gap: 10px;
  padding: 18px;
}
.create-row input,
.field textarea {
  min-width: 0;
  flex: 1;
  padding: 8px 10px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
  color: var(--text);
}
.error {
  margin: 0 18px !important;
  color: var(--danger) !important;
}
.drop-zone {
  margin: 18px;
  padding: 32px;
  border: 1px dashed var(--accent-border);
  border-radius: 8px;
  text-align: center;
  background: var(--accent-subtle);
}
.drop-zone span,
.drop-zone small {
  display: block;
}
.drop-zone small {
  margin: 8px;
  color: var(--text-muted);
}
.drop-zone input {
  margin-top: 14px;
  max-width: 100%;
}
.files {
  margin: 0 18px 18px;
  padding: 0;
  list-style: none;
}
.files li {
  display: flex;
  justify-content: space-between;
  padding: 8px;
  border-bottom: 1px solid var(--border);
  font-variant-numeric: tabular-nums;
}
.preview-dialog {
  width: min(900px, calc(100vw - 32px));
  height: min(720px, calc(100vh - 48px));
}
.preview-body {
  display: grid;
  flex: 1;
  min-height: 0;
  place-items: center;
  padding: 18px;
  background: var(--canvas);
}
.preview-body img {
  max-width: 100%;
  max-height: 100%;
  object-fit: contain;
}
.preview-body iframe {
  width: 100%;
  height: 100%;
  border: 0;
  background: var(--surface);
}
.field {
  display: grid;
  gap: 8px;
  padding: 18px;
}
.field textarea {
  resize: vertical;
}
details {
  margin: 0 18px 18px;
}
details pre {
  max-height: 260px;
  overflow: auto;
  padding: 12px;
  border: 1px solid var(--border);
  border-radius: 6px;
  background: var(--surface-muted);
  color: var(--text);
  font-family: var(--font-mono);
  font-size: 12px;
  white-space: pre-wrap;
}
.reminder-stack {
  position: fixed;
  right: 16px;
  bottom: calc(var(--taskbar-height, 40px) + 16px);
  z-index: 11000;
  display: grid;
  width: min(390px, calc(100vw - 32px));
  gap: 10px;
}
.reminder-toast {
  padding: 14px 16px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface-glass);
  backdrop-filter: blur(24px) saturate(180%);
  color: var(--text);
  box-shadow: var(--shadow-elevated);
}
.reminder-toast small,
.reminder-toast strong {
  display: block;
}
.reminder-toast small {
  color: var(--accent-text);
  font-weight: 600;
}
.reminder-toast strong {
  margin-top: 4px;
  color: var(--text-strong);
}
.reminder-toast p {
  margin: 6px 0;
  color: var(--text-muted);
}
.reminder-toast .actions {
  justify-content: flex-end;
  margin-top: 12px;
}
@media (max-width: 640px) {
  .list-row {
    align-items: flex-start;
    flex-direction: column;
  }
  .actions {
    flex-wrap: wrap;
  }
  .create-row {
    flex-direction: column;
  }
  .overlay {
    padding: 12px;
  }
  .dialog {
    max-height: calc(100vh - 24px);
  }
}
</style>
