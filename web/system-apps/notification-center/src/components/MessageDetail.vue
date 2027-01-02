<script setup lang="ts">
import EnumTag from "@mistyberry/desktop-sdk/ui/EnumTag.vue";
import { MailOpen, CheckCheck } from "lucide-vue-next";
import { computed } from "vue";
import type { NotificationMessage } from "../definitions/types";
import { formatDate, plainText } from "../definitions/presentation";
const props = defineProps<{ message?: NotificationMessage; canMarkRead: boolean; busy: boolean }>();
defineEmits<{ markRead: [] }>();
const body = computed(() => (props.message ? plainText(props.message.body) : ""));
</script>
<template>
  <article class="message-detail" aria-label="通知详情">
    <div v-if="!message" class="empty">
      <MailOpen :size="44" /><strong>选择一条通知</strong><span>查看详情后，可手动标记为已读</span>
    </div>
    <template v-else>
      <header class="detail-header">
        <EnumTag dictionary="enum.notification-message-type" :value="message.type" />
        <h1>{{ message.title ?? "标题未授权展示" }}</h1>
        <p>
          {{ formatDate(message.createdAt)
          }}<span class="read-status">{{ message.readAt === null ? "未读" : "已读" }}</span>
        </p>
      </header>
      <div class="detail-scroll">
        <p class="message-body">{{ body }}</p>
      </div>
      <footer class="detail-footer">
        <span v-if="!canMarkRead" class="readonly-note">只读权限</span
        ><span v-else-if="message.readAt !== null" class="readonly-note"
          >已于 {{ formatDate(message.readAt) }} 阅读</span
        ><button
          v-if="canMarkRead && message.readAt === null"
          class="primary"
          :disabled="busy"
          @click="$emit('markRead')"
        >
          <CheckCheck :size="16" />{{ busy ? "正在保存…" : "标记已读" }}
        </button>
      </footer>
    </template>
  </article>
</template>
