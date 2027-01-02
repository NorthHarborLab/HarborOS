<script setup lang="ts">
import { AppLoadingState, EmptyState } from "@mistyberry/desktop-sdk";
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { Clock3, Trash2 } from "lucide-vue-next";
import type { ConversationHistorySummary } from "../definitions/conversationHistory";
import { kindShortLabel, t } from "../i18n";

defineProps<{
  currentStorageId?: string;
  items: ConversationHistorySummary[];
  loading: boolean;
  running: boolean;
}>();

const emit = defineEmits<{
  load: [item: ConversationHistorySummary];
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
  <section class="history-pane" :aria-label="t('history.ariaLabel')">
    <p class="history-help">{{ t("history.help") }}</p>
    <div class="history-list" data-testid="chat-history-list">
      <AppLoadingState
        v-if="loading && !items.length"
        size="sm"
        :min-height="190"
        :text="t('history.loading')"
      />
      <EmptyState
        v-else-if="!items.length"
        compact
        icon="lucide:history"
        :title="t('history.emptyTitle')"
        :description="t('history.emptyDesc')"
      />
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
          <span>{{ kindShortLabel(item.kind) }}</span>
          <small><Clock3 :size="12" />{{ updatedAt(item.updatedAt) }}</small>
        </button>
        <button
          class="history-remove"
          type="button"
          :disabled="running || loading"
          :aria-label="t('history.deleteAria', { title: item.title })"
          :title="t('history.deleteAria', { title: item.title })"
          @click="emit('remove', item)"
        >
          <Trash2 :size="14" />
        </button>
      </article>
    </div>
  </section>
</template>
