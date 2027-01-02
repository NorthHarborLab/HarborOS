<script setup lang="ts">
import { EmptyState, EnumTag } from "@mistyberry/desktop-sdk";
import { ChevronLeft, ChevronRight } from "lucide-vue-next";
import type { NotificationMessage } from "../definitions/types";
import { formatDate, plainText } from "../definitions/presentation";
import { t } from "../i18n";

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
  <section class="message-list" :aria-label="t('listAria')" :aria-busy="loading">
    <div class="list-scroll">
      <div v-if="!loading && !items.length" class="empty-wrap">
        <EmptyState
          icon="lucide:inbox"
          :title="t('emptyListTitle')"
          :description="t('emptyListDesc')"
          compact
        />
      </div>
      <button
        v-for="item in items"
        :key="item.id"
        type="button"
        class="message-row"
        :class="{ selected: item.id === selectedId, unread: item.readAt === null }"
        :aria-pressed="item.id === selectedId"
        @click="$emit('select', item.id)"
      >
        <span class="message-subline">
          <EnumTag dictionary="enum.notification-message-type" :value="item.type" />
          <span v-if="item.readAt === null" class="unread-dot" :aria-label="t('unreadBadgeAria')" />
        </span>
        <strong>{{ item.title ?? t("unauthorizedTitle") }}</strong>
        <span class="message-preview">{{ plainText(item.body) }}</span>
        <time>{{ formatDate(item.createdAt) }}</time>
      </button>
    </div>
    <footer class="pager">
      <button
        type="button"
        :aria-label="t('prevPage')"
        :disabled="loading || page === 0"
        @click="$emit('turn', -1)"
      >
        <ChevronLeft :size="16" />
      </button>
      <span>{{ t("pageIndicator", { page: page + 1 }) }}</span>
      <button
        type="button"
        :aria-label="t('nextPage')"
        :disabled="loading || !hasNext"
        @click="$emit('turn', 1)"
      >
        <ChevronRight :size="16" />
      </button>
    </footer>
  </section>
</template>
