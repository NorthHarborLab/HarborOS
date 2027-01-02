<script setup lang="ts">
import { EmptyState, EnumTag } from "@mistyberry/desktop-sdk";
import { CheckCheck } from "lucide-vue-next";
import { computed } from "vue";
import type { NotificationMessage } from "../definitions/types";
import { formatDate, plainText } from "../definitions/presentation";
import { t } from "../i18n";

const props = defineProps<{
  message?: NotificationMessage;
  canMarkRead: boolean;
  busy: boolean;
}>();

defineEmits<{ markRead: [] }>();

const body = computed(() => (props.message ? plainText(props.message.body) : ""));
</script>

<template>
  <article class="message-detail" :aria-label="t('detailAria')">
    <div v-if="!message" class="empty-wrap">
      <EmptyState
        icon="lucide:mail-open"
        :title="t('selectPromptTitle')"
        :description="t('selectPromptDesc')"
      />
    </div>
    <template v-else>
      <header class="detail-header">
        <EnumTag dictionary="enum.notification-message-type" :value="message.type" />
        <h2 class="detail-title">{{ message.title ?? t("unauthorizedTitle") }}</h2>
        <p class="detail-meta">
          <span>{{ formatDate(message.createdAt) }}</span>
          <span class="read-status">
            {{ message.readAt === null ? t("statusUnread") : t("statusRead") }}
          </span>
        </p>
      </header>
      <div class="detail-scroll">
        <p class="message-body">{{ body }}</p>
      </div>
      <footer class="detail-footer">
        <span v-if="!canMarkRead" class="readonly-note">{{ t("readOnlyPermission") }}</span>
        <span v-else-if="message.readAt !== null" class="readonly-note">
          {{ t("readAtNote", { time: formatDate(message.readAt) }) }}
        </span>
        <button
          v-if="canMarkRead && message.readAt === null"
          type="button"
          class="primary"
          :disabled="busy"
          @click="$emit('markRead')"
        >
          <CheckCheck :size="16" />
          <span>{{ busy ? t("saving") : t("markRead") }}</span>
        </button>
      </footer>
    </template>
  </article>
</template>
