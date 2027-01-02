<script setup lang="ts">
import EnumTag from "@mistyberry/desktop-sdk/ui/EnumTag.vue";
import { Inbox, ChevronLeft, ChevronRight } from "lucide-vue-next";
import type { NotificationMessage } from "../definitions/types";
import { formatDate, plainText } from "../definitions/presentation";
defineProps<{
  items: NotificationMessage[];
  selectedId: string;
  loading: boolean;
  page: number;
  hasNext: boolean;
}>();
defineEmits<{ select: [string]; turn: [-1 | 1] }>();
</script>
<template>
  <section class="message-list" aria-label="通知列表" :aria-busy="loading">
    <div class="list-scroll">
      <p v-if="loading && !items.length" class="empty">正在加载通知…</p>
      <div v-else-if="!items.length" class="empty">
        <Inbox :size="36" /><strong>暂无通知</strong><span>新的通知将在这里显示</span>
      </div>
      <button
        v-for="item in items"
        :key="item.id"
        class="message-row"
        :class="{ selected: item.id === selectedId, unread: item.readAt === null }"
        :aria-pressed="item.id === selectedId"
        @click="$emit('select', item.id)"
      >
        <span class="message-subline"
          ><EnumTag dictionary="enum.notification-message-type" :value="item.type" /><span
            v-if="item.readAt === null"
            class="unread-dot"
            aria-label="未读"
        /></span>
        <strong>{{ item.title ?? "标题未授权展示" }}</strong>
        <span class="message-preview">{{ plainText(item.body) }}</span>
        <time>{{ formatDate(item.createdAt) }}</time>
      </button>
    </div>
    <footer class="pager">
      <button aria-label="上一页" :disabled="loading || page === 0" @click="$emit('turn', -1)">
        <ChevronLeft :size="16" /></button
      ><span>第 {{ page + 1 }} 页</span
      ><button aria-label="下一页" :disabled="loading || !hasNext" @click="$emit('turn', 1)">
        <ChevronRight :size="16" />
      </button>
    </footer>
  </section>
</template>
