<script setup lang="ts">
import { attachmentLabel } from "../helpers/attachments";
import { quoteLabel } from "../helpers/messageQuotes";
import { sourceLabel } from "../helpers/composerSources";
import type { DesktopDevTurnQueue } from "@mistyberry/desktop-sdk";
import { ChevronDown, ChevronRight, ListOrdered } from "lucide-vue-next";
import { computed, ref, watch } from "vue";
import { tAgent } from "../agentLocale";
import { agentFeedback, tFeedback } from "../agentFeedback";
import type { QueueEdit } from "../useTurnQueue";
import { formatModeLabel } from "../definitions/constants";

const props = defineProps<{
  state?: DesktopDevTurnQueue;
  busy?: boolean;
  customModel?: string;
  automatic?: boolean;
  issue?: string;
}>();
const emit = defineEmits<{ edit: [action: QueueEdit, id?: string]; refresh: [] }>();
const expanded = ref(false);
const removing = ref("");
const stopped = computed(() => props.state?.paused || !props.automatic);
const failure = computed(
  () =>
    props.state?.paused &&
    (props.state.status === "failed" || props.state.status === "interrupted"),
);
watch(
  failure,
  (failed) => {
    if (failed)
      void agentFeedback.tip.warning(
        tAgent(
          "上一轮未正常完成，请先核对结果再继续。",
          "The previous turn did not finish. Check its result before continuing.",
        ),
      );
  },
  { immediate: true },
);
watch(
  () => props.state?.revision,
  () => {
    removing.value = "";
  },
);
watch(
  () => props.issue,
  (val) => {
    if (val) void agentFeedback.tip.error(val);
  },
  { immediate: true },
);
function cancel(id: string) {
  if (removing.value === id) {
    removing.value = "";
    emit("edit", "cancel", id);
  } else removing.value = id;
}
</script>
<template>
  <div v-if="issue" class="dw-queue-summary">
    <button type="button" class="button" :disabled="busy" @click="emit('refresh')">
      {{ tFeedback("retryLabel") }}
    </button>
  </div>
  <section v-else-if="state?.items.length" class="dw-queue" aria-label="待发指令">
    <div class="dw-queue-summary">
      <button type="button" class="button" :aria-expanded="expanded" @click="expanded = !expanded">
        <component :is="expanded ? ChevronDown : ChevronRight" :size="14" />
        <ListOrdered :size="14" /> 待发 {{ state.items.length }}
      </button>
      <span class="dw-truncate">{{
        state.paused ? "已暂停" : stopped ? "本窗口未续发" : state.items[0]?.prompt
      }}</span>
      <button
        type="button"
        class="button"
        :disabled="busy"
        data-testid="queue-toggle"
        @click="emit('edit', stopped ? 'resume' : 'pause')"
      >
        {{ stopped ? "继续发送" : "暂停续发" }}
      </button>
    </div>
    <div v-if="expanded" class="dw-queue-items">
      <p>切换会话后继续发送，关窗后保留待发指令。</p>
      <button
        v-if="!automatic && !state.paused"
        class="button"
        type="button"
        :disabled="busy"
        @click="emit('edit', 'pause')"
      >
        暂停所有窗口续发
      </button>
      <ol>
        <li v-for="(item, index) in state.items" :key="item.clientRequestId">
          <span class="dw-queue-prompt">{{ item.prompt }}</span>
          <div
            v-for="source in item.references"
            :key="source.revision"
            class="dw-source-path dw-mono"
          >
            {{ sourceLabel(source) }}
          </div>
          <div v-for="file in item.attachments" :key="file.revision" class="dw-source-path dw-mono">
            {{ attachmentLabel(file.attachmentId, file) }}
          </div>
          <div v-for="quote in item.quotes" :key="quote.revision" class="dw-source-path dw-mono">
            {{ quoteLabel(quote) }}
          </div>
          <div v-if="item.knowledge" class="dw-source-path">
            项目知识 {{ item.knowledge.ids.length }} 条 · 版本 {{ item.knowledge.revision }}
          </div>
          <div class="dw-queue-meta">
            <span v-if="customModel"
              >{{ customModel }} · 自定义 AI ·
              {{
                item.workspaceTools
                  ? item.mode === "sandbox"
                    ? "隔离执行与回传分别审批"
                    : item.mode === "accept-edits"
                      ? "文件编辑逐次审批"
                      : "只读工具逐次审批"
                  : "仅对话"
              }}
              · 可能计费</span
            >
            <span v-else
              >{{ item.model || "默认模型" }} · {{ item.effort }} ·
              {{ formatModeLabel(item.mode) }} · {{ item.native ? "本机 CLI" : "项目密钥" }}
              {{ item.serviceTier }}</span
            >
            <div class="table-row-actions">
              <button
                class="table-row-action"
                type="button"
                :disabled="busy || !index"
                @click="emit('edit', 'up', item.clientRequestId)"
              >
                上移
              </button>
              <button
                class="table-row-action"
                type="button"
                :disabled="busy || index === state.items.length - 1"
                @click="emit('edit', 'down', item.clientRequestId)"
              >
                下移
              </button>
              <button
                class="table-row-action"
                type="button"
                :disabled="busy"
                @click="cancel(item.clientRequestId)"
              >
                {{ removing === item.clientRequestId ? "确认移除" : "移除" }}
              </button>
              <button
                v-if="removing === item.clientRequestId"
                class="table-row-action"
                type="button"
                @click="removing = ''"
              >
                取消
              </button>
            </div>
          </div>
        </li>
      </ol>
    </div>
  </section>
</template>
<style scoped>
.dw-queue,
.dw-queue-summary,
.dw-queue-items {
  min-width: 0;
  font-size: 12px;
  color: var(--text-muted);
}
.dw-queue-summary,
.dw-queue-meta {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
}
.dw-queue-summary .button {
  flex: none;
  padding: 0 8px;
  min-height: 26px;
  font-size: 12px;
  gap: 4px;
}
.dw-queue-summary span {
  min-width: 0;
  flex: 1;
}
.dw-queue-meta {
  flex-wrap: wrap;
  overflow-wrap: anywhere;
}
.dw-queue-items {
  max-height: 162px;
  overflow: auto;
  overscroll-behavior: contain;
  scrollbar-gutter: stable;
}
.dw-queue p {
  margin: 4px 0;
  line-height: 1.5;
}
.dw-queue ol {
  margin: 0;
  padding-left: 22px;
}
.dw-queue li {
  padding: 6px 2px;
  border-top: 1px solid var(--border);
}
.dw-queue-prompt {
  display: block;
  white-space: pre-wrap;
  overflow-wrap: anywhere;
  color: var(--text-strong);
  line-height: 1.5;
  max-height: 72px;
  overflow: auto;
}
</style>
