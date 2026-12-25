<script setup lang="ts">
import { storeToRefs } from "pinia";
import { formatDesktopDateTime } from "@desktop/ui/dateTime";
import type { AppManifest } from "@desktop/core";
import AppIcon from "@desktop/ui/AppIcon.vue";
import { BellOff, ChevronDown, ChevronUp, Ellipsis, RefreshCw, X } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { useAuthStore } from "../../auth/store";
import { useDataUpdateStore } from "../../desktop/dataUpdateStore";
import { useInboxStore } from "../store";
import { useNotificationStore } from "../../notifications/store";
import type { InboxMessage } from "../types";

const props = defineProps<{ apps: readonly AppManifest[]; focusing: boolean }>();
const notifications = useNotificationStore();
const auth = useAuthStore();
const inbox = useInboxStore();
const updates = useDataUpdateStore();
const noticeWindow = "__desktop__";
const noticeGrid = "desktop-inbox";
const { error, items, loading, nextCursor, page, unread, pending, busy } = storeToRefs(inbox);
const selectedId = ref<string>();
const expandedGroups = ref(new Set<string>());
const hidden = ref(new Set<string>());
const optionsId = ref<string>();
const muted = computed(() => props.focusing || notifications.doNotDisturb);
const quietLabel = computed(() =>
  props.focusing ? "专注期间已开启勿扰" : muted.value ? "关闭勿扰" : "开启勿扰",
);
const canMarkRead = computed(() => auth.can("notification.inbox/mark-read"));
const confirming = ref(false);
const includeUnread = ref(false);
const confirmedCursor = ref("");
const canClear = computed(() => auth.can("notification.inbox/clear"));
const clearAll = computed(() => includeUnread.value && canMarkRead.value);
const clearLabel = computed(() => {
  if (inbox.clearing) return "清理中…";
  return clearAll.value ? "清空全部" : "清理已读";
});

function toggleClear() {
  if (confirming.value) {
    confirming.value = false;
    return;
  }
  selectedId.value = undefined;
  optionsId.value = undefined;
  includeUnread.value = false;
  confirmedCursor.value = inbox.listCursor;
  confirming.value = true;
}
async function confirmClear() {
  if (!canClear.value || busy.value) return;
  await inbox.clear(clearAll.value ? "all" : "read", confirmedCursor.value);
  confirming.value = false;
}
watch([pending, canClear, () => inbox.listCursor], () => {
  confirming.value = false;
});
function plainText(message: InboxMessage): string {
  const template = document.createElement("template");
  template.innerHTML = message.body ?? "";
  template.content.querySelectorAll("script, style").forEach((node) => node.remove());
  return template.content.textContent?.trim() ?? "";
}

const messages = computed(() =>
  items.value.map((item) => {
    const date = formatDesktopDateTime(item.createdAt);
    return { item, date, time: date.slice(11, 16), body: plainText(item) };
  }),
);
const groups = computed(() => {
  const bySource = new Map<string, typeof messages.value>();
  for (const message of messages.value) {
    if (hidden.value.has(message.item.id)) continue;
    const key = message.item.appId;
    const rows = bySource.get(key);
    if (rows) rows.push(message);
    else bySource.set(key, [message]);
  }
  return Array.from(bySource, ([id, rows]) => {
    const app = props.apps.find((value) => value.id === id);
    const expanded = expandedGroups.value.has(id);
    return {
      id,
      name: app?.name ?? (id || "系统通知"),
      icon: app?.icon ?? "Mail",
      iconUrl: app?.iconUrl,
      expanded,
      extra: rows.length - 1,
      visible: expanded ? rows : rows.slice(0, 1),
    };
  });
});

function toggleGroup(id: string) {
  if (expandedGroups.value.has(id)) expandedGroups.value.delete(id);
  else expandedGroups.value.add(id);
}
function toggleQuiet() {
  notifications.doNotDisturb = !notifications.doNotDisturb;
  if (notifications.doNotDisturb) notifications.toast = undefined;
}
async function reload() {
  hidden.value.clear();
  optionsId.value = undefined;
  await inbox.load();
}
function hide(id: string) {
  if (selectedId.value === id) selectedId.value = undefined;
  if (optionsId.value === id) optionsId.value = undefined;
  hidden.value.add(id);
}
function select(message: InboxMessage) {
  optionsId.value = undefined;
  if (selectedId.value === message.id) {
    selectedId.value = undefined;
    return;
  }
  selectedId.value = message.id;
  if (canMarkRead.value) void inbox.markRead(message);
}

onMounted(() => {
  updates.register(
    noticeWindow,
    { gridId: noticeGrid, title: "站内信", resources: ["notification.inbox"] },
    async () => {
      if (inbox.busy) throw new Error("请先完成或取消当前操作");
      await reload();
    },
  );
  void inbox.load();
});
watch(pending, (changed) => updates.pending(noticeWindow, noticeGrid, changed));
watch(page, () => {
  expandedGroups.value.clear();
  hidden.value.clear();
  optionsId.value = undefined;
  selectedId.value = undefined;
});
onBeforeUnmount(() => {
  updates.unregister(noticeWindow, noticeGrid);
  inbox.reset();
});
</script>

<template>
  <section class="inbox-panel" aria-label="站内信">
    <header>
      <h2>通知</h2>
      <span v-if="unread" class="inbox-count">未读 {{ unread }} 条</span>
      <button
        type="button"
        class="reload"
        :class="{ pending }"
        aria-label="重新加载"
        :disabled="busy"
        @click="reload"
      >
        <span v-if="pending" role="status">有新数据</span>
        <RefreshCw v-else :size="14" />
      </button>
      <button
        type="button"
        class="clock-button"
        :aria-label="quietLabel"
        :aria-pressed="muted"
        :disabled="focusing"
        @click="toggleQuiet"
      >
        <BellOff :size="16" />
      </button>
      <button
        v-if="canClear"
        class="clock-button"
        type="button"
        aria-label="清理站内信"
        :aria-expanded="confirming"
        :disabled="busy || !items.length || pending"
        @click="toggleClear"
      >
        {{ canMarkRead ? "全部清除" : "清理已读" }}
      </button>
    </header>
    <div
      v-if="confirming && canClear"
      class="inbox-confirm"
      role="group"
      aria-label="确认清理站内信"
      @keydown.esc.stop.prevent="confirming = false"
    >
      <p>
        {{
          clearAll
            ? "将所有页的站内信标为已读并移出收件箱。"
            : "移出所有页的已读站内信，保留未读消息。"
        }}
      </p>
      <div>
        <label v-if="canMarkRead"
          ><input type="checkbox" v-model="includeUnread" :disabled="busy" />包括未读</label
        >
        <button type="button" class="button secondary" :disabled="busy" @click="confirming = false">
          取消
        </button>
        <button
          type="button"
          class="button primary"
          :disabled="busy || pending"
          @click="confirmClear"
        >
          {{ clearLabel }}
        </button>
      </div>
    </div>
    <p v-if="inbox.resultMessage" role="status" class="inbox-result">{{ inbox.resultMessage }}</p>
    <p v-if="error" class="inbox-error" role="alert">{{ error }}</p>
    <ol v-if="!confirming && groups.length" :key="page" class="inbox-list" aria-label="消息列表">
      <li v-for="group in groups" :key="group.id">
        <div class="source">
          <AppIcon :app-id="group.id" :name="group.icon" :src="group.iconUrl" :size="16" /><span>{{
            group.name
          }}</span>
        </div>
        <div
          v-for="{ item, body, date, time } in group.visible"
          :key="item.id"
          class="notification"
        >
          <button
            type="button"
            class="message"
            :aria-expanded="selectedId === item.id"
            @click="select(item)"
          >
            <span class="message-time">
              <time :datetime="item.createdAt" :aria-label="date">{{ time || date }}</time>
              <ChevronUp v-if="selectedId === item.id" :size="16" />
              <ChevronDown v-else :size="16" />
              <span v-if="item.readAt === null" class="unread-dot" aria-label="未读" />
            </span>
            <strong>{{ item.title ?? "无主题" }}</strong>
            <span v-if="body && selectedId !== item.id" class="preview">{{ body }}</span>
          </button>
          <div class="message-actions">
            <button
              type="button"
              aria-label="更多操作"
              :aria-expanded="optionsId === item.id"
              @click="optionsId = optionsId === item.id ? undefined : item.id"
            >
              <Ellipsis :size="16" />
            </button>
            <button
              type="button"
              aria-label="隐藏本条通知"
              aria-description="本次查看时隐藏，重新加载可恢复"
              @click="hide(item.id)"
            >
              <X :size="16" />
            </button>
          </div>
          <div v-if="optionsId === item.id" class="options">
            <span>{{ date }}</span>
            <button
              v-if="canMarkRead && !item.readAt"
              class="clock-button"
              type="button"
              :disabled="busy"
              @click="inbox.markRead(item)"
            >
              标为已读
            </button>
            <button class="clock-button" type="button" @click="toggleQuiet" :disabled="focusing">
              {{ quietLabel }}
            </button>
          </div>
          <article v-if="selectedId === item.id">
            <p>{{ body || "暂无正文" }}</p>
            <small v-if="item.readAt === null && !canMarkRead">无标记已读权限</small>
          </article>
        </div>
        <div v-if="group.extra" class="group-toggle">
          <button
            type="button"
            class="clock-button"
            :aria-expanded="group.expanded"
            @click="toggleGroup(group.id)"
          >
            {{ group.expanded ? "收起通知" : `+${group.extra} 个通知` }}
          </button>
        </div>
      </li>
    </ol>
    <p v-else-if="!error && !confirming && !inbox.resultMessage" class="inbox-empty" role="status">
      {{ loading ? "正在加载…" : hidden.size ? "通知已隐藏，重新加载可恢复" : "暂无站内信" }}
    </p>
    <footer v-if="!confirming && (page || nextCursor)">
      <button
        type="button"
        class="button secondary"
        :disabled="!page || busy"
        @click="inbox.previous()"
      >
        上一页
      </button>
      <span>第 {{ page + 1 }} 页</span>
      <button
        type="button"
        class="button secondary"
        :disabled="!nextCursor || busy"
        @click="inbox.next()"
      >
        下一页
      </button>
    </footer>
  </section>
</template>

<style scoped>
.inbox-panel {
  min-height: 148px;
  overflow: auto;
  font-size: 13px;
  line-height: 18px;
}
header,
footer,
.source,
.message-time,
.message-actions,
.options {
  display: flex;
  align-items: center;
  gap: 10px;
}
header,
footer {
  flex: none;
  min-height: 48px;
  padding: 6px var(--inset);
  color: var(--text-muted);
  font-size: 12px;
}
h2,
p {
  margin: 0;
}
h2 {
  font-size: 16px;
  font-weight: 600;
  line-height: 24px;
  color: var(--text-strong);
}
.reload {
  margin-left: auto;
}
.reload,
.message-actions button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 30px;
  height: 30px;
  padding: 0;
  line-height: 1;
  color: var(--text-muted);
  background: transparent;
  border: 0;
  border-radius: 4px;
}
.reload:hover,
.message-actions button:hover {
  background: var(--control-hover);
}
.inbox-confirm,
.inbox-result {
  padding: 4px 16px 12px;
  font-size: 12px;
}
.inbox-confirm > div,
.inbox-confirm label {
  display: flex;
  align-items: center;
  gap: 6px;
}
.inbox-confirm > div {
  margin-top: 10px;
  justify-content: flex-end;
  flex-wrap: wrap;
}
.inbox-confirm label {
  margin-right: auto;
  white-space: nowrap;
}
.inbox-confirm input {
  width: 18px;
  height: 18px;
  margin: 0;
  accent-color: var(--accent);
}
.inbox-result,
header [role="status"] {
  color: var(--accent-text);
}
.inbox-list {
  margin: 0;
  padding: 0 2px 10px 6px;
  list-style: none;
  overflow-y: auto;
  overscroll-behavior: contain;
  scrollbar-color: var(--scrollbar-thumb) transparent;
  scrollbar-width: thin;
}
@supports selector(::-webkit-scrollbar) {
  .inbox-list {
    scrollbar-width: auto;
    scrollbar-color: auto;
  }
  .inbox-list::-webkit-scrollbar {
    width: 4px;
  }
  .inbox-list::-webkit-scrollbar-track {
    background: transparent;
  }
  .inbox-list::-webkit-scrollbar-thumb {
    border: 0;
    background: var(--scrollbar-thumb);
  }
}
.source {
  height: 44px;
  padding: 0 14px 4px;
  font-weight: 500;
}
.source span {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.source :deep(svg) {
  flex: none;
}
.notification,
.group-toggle {
  background: var(--surface);
  border-radius: 6px;
  overflow-wrap: anywhere;
}
.notification {
  position: relative;
}
.notification + .notification {
  margin-top: 5px;
}
.notification:has(+ .group-toggle) {
  border-radius: 6px 6px 0 0;
}
.group-toggle {
  border-radius: 0 0 6px 6px;
  padding: 0 14px 14px;
}
.message {
  display: block;
  width: 100%;
  padding: 12px 14px 14px;
  border: 0;
  border-radius: inherit;
  background: transparent;
  color: var(--text);
  text-align: left;
  line-height: 20px;
}
.message:hover {
  background: color-mix(in srgb, var(--control-hover) 24%, transparent);
}
.message:active {
  background: var(--control-active);
}
.message[aria-expanded="true"] {
  padding-bottom: 0;
}
.message-time {
  font-size: 12px;
  line-height: 16px;
  color: var(--text-muted);
  margin: 0 0 12px;
}
.message strong {
  display: block;
  color: var(--text-strong);
  font-size: 14px;
  font-weight: 600;
}
.preview {
  margin-top: 2px;
  color: var(--text-muted);
}
.message[aria-expanded="false"] strong,
.preview {
  display: block;
  overflow: hidden;
  white-space: nowrap;
  text-overflow: ellipsis;
}
.message-actions {
  position: absolute;
  top: 5px;
  right: 8px;
  gap: 30px;
}
@media (hover: hover) {
  .notification:not(:hover):not(:focus-within) .message-actions {
    opacity: 0;
  }
}
.options {
  flex-wrap: wrap;
  padding: 10px 14px;
  font-size: 12px;
}
.options span {
  width: 100%;
  color: var(--text-muted);
}
.unread-dot {
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: var(--accent);
}
article {
  padding: 2px 14px 14px;
  white-space: pre-wrap;
  font-size: 14px;
  line-height: 20px;
}
@media (max-height: 950px) {
  header {
    min-height: 46px;
  }
  .source {
    height: 40px;
    padding-bottom: 0;
  }
  .message {
    padding: 10px 14px 12px;
  }
  .message-time {
    margin-bottom: 8px;
  }
  .group-toggle {
    padding-bottom: 10px;
  }
}
@media (max-width: 390px) {
  header {
    gap: 5px;
  }
  header:has(.pending) .inbox-count {
    display: none;
  }
}
.inbox-empty {
  margin: auto;
  padding: 12px 0 28px;
  color: var(--text-muted);
  text-align: center;
}
.inbox-error {
  padding: 6px 18px 12px;
  color: var(--danger);
  overflow-wrap: anywhere;
}
footer {
  justify-content: space-between;
  border-top: 1px solid var(--border);
}
</style>
