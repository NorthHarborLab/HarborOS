<script setup lang="ts">
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { Clock3, History, Trash2 } from "lucide-vue-next";
import type { ConversationHistorySummary } from "../definitions/conversationHistory";
import { testDefinition } from "../definitions/testTypes";

defineProps<{
  currentStorageId?: string;
  error: string;
  items: ConversationHistorySummary[];
  loading: boolean;
  persistent?: boolean;
  persistenceReason?: string;
  running: boolean;
}>();

const emit = defineEmits<{
  load: [item: ConversationHistorySummary];
  refresh: [];
  remove: [item: ConversationHistorySummary];
}>();

function updatedAt(value: string): string {
  const date = new Date(value);
  return Number.isFinite(date.valueOf())
    ? formatDesktopDateTime(date, { includeZoneLabel: false })
    : value;
}
</script>

<template>
  <section class="history-pane" aria-label="会话历史">
    <p class="history-help">保存在当前账号的本机模块数据中，可通过本地数据功能上传或下载。</p>
    <div v-if="persistent === false" class="inline-alert warning" role="status">
      当前使用临时内存存储，刷新后历史可能丢失{{
        persistenceReason ? `：${persistenceReason}` : ""
      }}
    </div>
    <div v-if="error" class="inline-alert danger" role="alert">{{ error }}</div>
    <div class="history-list" data-testid="chat-history-list">
      <div v-if="loading && !items.length" class="history-empty" role="status">
        正在加载会话历史…
      </div>
      <div v-else-if="!items.length" class="history-empty">
        <History :size="20" />
        <strong>暂无本机会话</strong>
        <span>完成一次测试后会自动保存</span>
      </div>
      <article
        v-for="item in items"
        :key="item.storageId"
        class="history-item"
        :class="{ active: currentStorageId === item.storageId }"
        data-testid="chat-history-item"
        :data-history-id="item.conversationId"
      >
        <button
          class="history-select"
          type="button"
          :disabled="running || loading"
          :aria-current="currentStorageId === item.storageId ? 'true' : undefined"
          @click="emit('load', item)"
        >
          <strong>{{ item.title }}</strong>
          <span>{{ testDefinition(item.kind).label.replace(" AI 测试", "") }}</span>
          <small><Clock3 :size="12" />{{ updatedAt(item.updatedAt) }}</small>
        </button>
        <button
          class="history-remove"
          type="button"
          :disabled="running || loading"
          :aria-label="`删除会话：${item.title}`"
          @click="emit('remove', item)"
        >
          <Trash2 :size="14" />
        </button>
      </article>
    </div>
  </section>
</template>
