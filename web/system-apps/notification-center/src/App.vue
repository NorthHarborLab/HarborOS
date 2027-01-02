<script setup lang="ts">
import { computed } from "vue";
import { ActiveFilterBar, activeFilterItems } from "@mistyberry/desktop-sdk/ui/grid";
import { RefreshCw } from "lucide-vue-next";
import MessageList from "./components/MessageList.vue";
import MessageDetail from "./components/MessageDetail.vue";
import { useNotifications } from "./useNotifications";
const {
  items,
  selectedId,
  selected,
  ready,
  loading,
  marking,
  canMarkRead,
  unreadOnly,
  unread,
  changed,
  error,
  page,
  nextCursor,
  filter,
  turn,
  markRead,
  reload,
} = useNotifications();
const activeFilters = computed(() =>
  activeFilterItems([
    {
      key: "unread",
      label: "阅读状态",
      value: unreadOnly.value ? "未读" : "",
      clear: () => {
        unreadOnly.value = false;
      },
    },
  ]),
);
declare const __APP_VERSION__: string;
const version = __APP_VERSION__;
</script>
<template>
  <main class="notification-center">
    <div class="toolbar">
      <div class="toolbar-leading">
        <div class="filters" aria-label="通知筛选">
          <button :aria-pressed="!unreadOnly" :disabled="loading || marking" @click="filter(false)">
            全部通知</button
          ><button :aria-pressed="unreadOnly" :disabled="loading || marking" @click="filter(true)">
            未读通知
          </button>
        </div>
        <span class="unread-count">{{ unread }} 条未读</span>
      </div>
      <div class="toolbar-trailing">
        <span class="toolbar-hint">集中查看系统消息与业务通知</span>
        <button aria-label="刷新通知" :disabled="loading || marking" @click="reload">
          <RefreshCw :size="14" />刷新
        </button>
      </div>
    </div>
    <ActiveFilterBar
      :items="activeFilters"
      :disabled="loading || marking"
      :on-change="() => filter(false)"
    />
    <div v-if="error" role="alert" class="error-banner">
      {{ error }}<button :disabled="loading" @click="reload">重试</button>
    </div>
    <button v-if="changed && !loading" class="update-banner" @click="reload">
      通知有更新，点击刷新
    </button>
    <div class="inbox-layout">
      <MessageList
        :items="items"
        :selected-id="selectedId"
        :loading="loading || marking"
        :page="page"
        :has-next="Boolean(nextCursor)"
        @select="selectedId = $event"
        @turn="turn"
      /><MessageDetail
        :message="selected"
        :can-mark-read="canMarkRead"
        :busy="marking || loading"
        @mark-read="markRead"
      />
    </div>
    <footer class="app-footer">
      <span>{{ ready ? "消息与阅读状态由服务器保存" : "正在连接桌面…" }}</span
      ><span>通知中心 v{{ version }}</span>
    </footer>
  </main>
</template>
