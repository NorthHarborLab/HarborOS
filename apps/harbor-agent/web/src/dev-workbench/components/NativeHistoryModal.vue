<script setup lang="ts">
import { formatDesktopDateTime } from "@harbor/desktop-sdk/ui/dateTime";
import type { DesktopDevEngineKind, DesktopDevSession } from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { computed, onMounted, watch } from "vue";
import { agentFeedback } from "../agentFeedback";
import { useNativeHistory, type NativeHistoryApi } from "../useNativeHistory";
const props = defineProps<{
  api: NativeHistoryApi;
  workspaceId: string;
  initial: DesktopDevEngineKind;
}>();
const emit = defineEmits<{ cancel: []; connected: [session: DesktopDevSession] }>();
const model = useNativeHistory(props.api, props.workspaceId, props.initial, (session) =>
  emit("connected", session),
);
const {
  engine,
  page,
  selected,
  preview,
  action,
  through,
  points,
  cursors,
  issue,
  loading,
  saving,
} = model;
const label = computed(() => (action.value === "fork" ? "创建分支" : "导入并打开"));
watch(issue, (val) => {
  if (val) void agentFeedback.tip.error(val);
});
const visibleMessages = computed(() => {
  const rows = preview.value?.messages ?? [];
  if (action.value !== "fork" || !through.value) return rows;
  const last = rows.map((row) => row.turnId).lastIndexOf(through.value);
  return rows.slice(0, last + 1);
});
function switchEngine(event: Event) {
  const value = (event.target as HTMLSelectElement).value;
  if (value === "codex" || value === "agy") void model.load(value);
}
onMounted(() => model.load());
</script>
<template>
  <FormModal
    class="dw-native-modal"
    :open="true"
    title="本机历史会话"
    initial-focus="cancel"
    :busy="saving"
    :confirm-disabled="!preview || loading"
    :confirm-text="label"
    @confirm="model.confirm"
    @cancel="emit('cancel')"
    @reset="model.reset"
  >
    <div class="dw-history">
      <div class="history-controls">
        <label
          >本机引擎
          <select :value="engine" :disabled="saving" @change="switchEngine" aria-label="历史引擎">
            <option value="agy">Antigravity</option>
            <option value="codex">Codex</option>
          </select>
        </label>
        <button class="button" type="button" :disabled="loading || saving" @click="model.load()">
          刷新列表
        </button>
      </div>
      <div class="history-panes">
        <section aria-label="当前工作区原生历史">
          <div class="history-scroll">
            <button
              v-for="item in page?.items"
              :key="item.externalId"
              class="history-entry"
              :aria-pressed="selected === item.externalId"
              type="button"
              :disabled="saving"
              @click="model.select(item.externalId)"
            >
              <strong>{{ item.title }}</strong>
              <small>{{
                item.updatedAt
                  ? formatDesktopDateTime(item.updatedAt, { includeZoneLabel: false })
                  : item.externalId
              }}</small>
            </button>
            <p v-if="!loading && !page?.items.length && !issue">当前页没有可用会话。</p>
          </div>
          <div class="history-pages">
            <button
              type="button"
              class="button"
              :disabled="!cursors.length || loading || saving"
              @click="model.move(-1)"
            >
              上一页
            </button>
            <span>第 {{ cursors.length + 1 }} 页</span>
            <button
              type="button"
              class="button"
              :disabled="!page?.nextCursor || loading || saving"
              @click="model.move(1)"
            >
              下一页
            </button>
          </div>
        </section>
        <section class="history-scroll" aria-label="历史文本预览" tabindex="0">
          <p v-if="loading" role="status">正在读取本机记录…</p>
          <p v-else-if="!preview">选择当前工作区的会话，先预览再导入。</p>
          <template v-else>
            <p v-if="!preview.canLoad">当前协议无法回放正文，只能关联原会话。</p>
            <p v-else-if="!preview.messages.length">没有可展示的对话文本。</p>
            <div v-for="(message, index) in visibleMessages" :key="index" class="history-message">
              <strong>{{ message.role === "user" ? "用户" : "助手" }}</strong>
              <p>{{ message.text }}</p>
            </div>
            <p v-if="action === 'fork' && through" role="status">
              分支到此为止，后续轮次保留在原会话中。
            </p>
            <p v-else-if="preview.truncated" role="status">
              只显示并保存部分文本，原生历史仍保留完整上下文。
            </p>
          </template>
        </section>
      </div>
      <div v-if="preview" class="history-controls">
        <label
          >打开方式
          <select v-model="action" aria-label="打开方式" :disabled="saving">
            <option value="import">接续原会话</option>
            <option v-if="preview.canFork" value="fork">新建独立分支</option>
          </select>
        </label>
        <label v-if="action === 'fork' && engine === 'codex'"
          >分支点
          <select v-model="through" aria-label="分支点" :disabled="saving">
            <option value="">最近一次会话状态</option>
            <option v-for="(point, index) in points" :key="point.id" :value="point.id">
              第 {{ index + 1 }} 轮 · {{ point.label }}
            </option>
          </select>
        </label>
      </div>
      <p class="history-note">
        工作台会保存所选范围内的对话文本，工具和附件不在预览中。继续对话时引擎仍可使用原生上下文。创建分支不会复制或回退工作区文件。
      </p>
    </div>
  </FormModal>
</template>
<style scoped>
.dw-history {
  display: grid;
  gap: 12px;
  font-size: 13px;
  color: var(--text-strong);
  min-width: 0;
  container-type: inline-size;
}
.dw-history p {
  margin: 0;
  line-height: 1.55;
  overflow-wrap: anywhere;
}
.history-controls,
.history-pages {
  display: flex;
  align-items: flex-end;
  gap: 8px;
  flex-wrap: wrap;
}
.history-controls label {
  display: grid;
  gap: 5px;
  flex: 1;
  min-width: 0;
}
.history-controls select {
  width: 100%;
  min-width: 0;
  background: var(--control);
  color: inherit;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  height: 30px;
}
.history-panes {
  display: grid;
  grid-template-columns: minmax(215px, 2fr) minmax(0, 3fr);
  gap: 10px;
  min-width: 0;
}
.history-panes section {
  min-width: 0;
  border: 1px solid var(--border);
  border-radius: 6px;
  overflow: hidden;
  display: flex;
  flex-direction: column;
  height: clamp(220px, 42vh, 480px);
}
.history-panes .history-scroll {
  overflow: auto;
  padding: 8px;
  flex: 1;
}
.history-entry {
  display: grid;
  gap: 5px;
  padding: 9px;
  text-align: start;
  background: transparent;
  border: 1px solid transparent;
  border-radius: 4px;
  width: 100%;
  font: inherit;
  color: inherit;
  cursor: pointer;
  overflow-wrap: anywhere;
}
.history-entry:hover {
  background: var(--control-hover);
}
.history-entry:active {
  background: var(--control-active);
}
.history-entry[aria-pressed="true"] {
  color: var(--accent-text);
  background: var(--accent-soft);
  border-color: var(--accent);
}
.history-entry:disabled {
  cursor: default;
  opacity: 0.65;
}
.history-entry small,
.history-note {
  font-size: 12px;
  color: var(--text-muted);
}
.history-pages {
  justify-content: space-between;
  align-items: center;
  border-top: 1px solid var(--border);
  padding: 6px;
  font-size: 12px;
}
.history-pages .button {
  padding: 0 7px;
  font-size: 12px;
}
.history-message {
  padding: 6px;
  overflow-wrap: anywhere;
}
.history-message strong {
  color: var(--accent-text);
  font-size: 12px;
}
.history-message p {
  white-space: pre-wrap;
}
@container (max-width:540px) {
  .history-panes {
    grid-template-columns: minmax(0, 1fr);
  }
  .history-panes section:first-child {
    height: 148px;
  }
  .history-controls {
    display: grid;
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
