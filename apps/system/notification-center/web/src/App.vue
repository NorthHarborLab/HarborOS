<script setup lang="ts">
import { computed } from "vue";
import { AppSidebarLayout, AppSplitPaneLayout, type AppNavItem } from "@mistyberry/desktop-sdk";
import { RefreshCw } from "lucide-vue-next";
import MessageList from "./components/MessageList.vue";
import MessageDetail from "./components/MessageDetail.vue";
import { t } from "./i18n";
import { useNotifications } from "./useNotifications";

const {
  items,
  selectedId,
  selected,
  ready,
  loading,
  appLoading,
  marking,
  canMarkRead,
  unreadOnly,
  unread,
  changed,
  page,
  nextCursor,
  filter,
  turn,
  markRead,
  reload,
} = useNotifications();

const activeNav = computed(() => (unreadOnly.value ? "unread" : "all"));

const navItems = computed<readonly AppNavItem[]>(() => [
  {
    id: "all",
    label: t("navAll"),
    icon: "lucide:inbox",
    disabled: loading.value || marking.value,
  },
  {
    id: "unread",
    label: t("navUnread"),
    icon: "lucide:bell-dot",
    badge: unread.value > 0 ? unread.value : undefined,
    disabled: loading.value || marking.value,
  },
]);

function handleSelectNav(item: AppNavItem) {
  const nextUnreadOnly = item.id === "unread";
  if (nextUnreadOnly !== unreadOnly.value) {
    void filter(nextUnreadOnly);
  }
}

declare const __APP_VERSION__: string;
const version = __APP_VERSION__;
</script>

<template>
  <main class="notification-center">
    <AppSidebarLayout
      :model-value="activeNav"
      :items="navItems"
      :aria-label="t('navAriaLabel')"
      :loading="appLoading.visible.value"
      :loading-text="appLoading.text.value"
      :content-padding="false"
      persistence-key="notification-center.sidebar"
      @select="handleSelectNav"
    >
      <template #toolbar>
        <div class="toolbar-leading">
          <span class="unread-count">{{ t("unreadCount", { count: unread }) }}</span>
          <span class="toolbar-hint">{{ t("toolbarHint") }}</span>
        </div>
        <div class="toolbar-trailing">
          <button
            v-if="changed && !loading"
            type="button"
            class="toolbar-btn is-pending"
            :disabled="loading || marking"
            @click="reload"
          >
            <RefreshCw :size="14" />
            <span>{{ t("newUpdatesRefresh") }}</span>
          </button>
          <button
            type="button"
            class="toolbar-btn"
            :aria-label="t('refreshAria')"
            :disabled="loading || marking"
            @click="reload"
          >
            <RefreshCw :size="14" />
            <span>{{ t("refresh") }}</span>
          </button>
        </div>
      </template>

      <div class="inbox-stage">
        <AppSplitPaneLayout
          class="inbox-split"
          :list-width="280"
          :min-list-width="220"
          :max-list-width="420"
          :collapse-breakpoint="600"
          :has-selection="Boolean(selected)"
          :back-label="t('backToList')"
          resizable
        >
          <template #list="{ openDetail }">
            <MessageList
              :items="items"
              :selected-id="selectedId"
              :loading="loading || marking"
              :page="page"
              :has-next="Boolean(nextCursor)"
              @select="
                (id) => {
                  selectedId = id;
                  openDetail();
                }
              "
              @turn="turn"
            />
          </template>
          <template #detail>
            <MessageDetail
              :message="selected"
              :can-mark-read="canMarkRead"
              :busy="marking || loading"
              @mark-read="markRead"
            />
          </template>
        </AppSplitPaneLayout>

        <footer class="app-footer">
          <span>{{ ready ? t("footerConnected") : t("footerConnecting") }}</span>
          <span>{{ t("footerVersion", { version }) }}</span>
        </footer>
      </div>
    </AppSidebarLayout>
  </main>
</template>
