<script setup lang="ts">
import { formatDesktopDateTime } from "@mistyberry/desktop-sdk/ui/dateTime";
import { onMounted, onBeforeUnmount, ref, shallowRef } from "vue";
import type { DesktopNotification, DesktopNotificationPage } from "@mistyberry/desktop-sdk";
import type { TaskInboxApi } from "../helpers/taskNotifications";
import { agentFeedback, tFeedback } from "../agentFeedback";
import { formatErrorMessage } from "../helpers/validationAndState";
const props = defineProps<{
  api: TaskInboxApi;
  canMark: boolean;
  visit: (item: DesktopNotification) => Promise<void>;
}>();
const busy = defineModel<boolean>("busy", { required: true });
const page = shallowRef<DesktopNotificationPage>();
const unread = ref(false);
const issue = ref("");
const loading = ref(false);
let version = 0;

async function read(cursor?: string) {
  const request = ++version;
  loading.value = true;
  issue.value = "";
  try {
    const next = await props.api.list(cursor, 20, unread.value);
    if (request === version) page.value = next;
  } catch (error) {
    if (request === version) {
      page.value = undefined;
      issue.value = formatErrorMessage(error, tFeedback("inboxLoadFailed"));
      void agentFeedback.tip.error(issue.value);
    }
  } finally {
    if (request === version) loading.value = false;
  }
}
async function act(item: DesktopNotification, visit: boolean) {
  if (busy.value || loading.value || (!visit && !props.canMark)) return;
  busy.value = true;
  issue.value = "";
  try {
    if (visit) await props.visit(item);
    else {
      await props.api.markRead([item.id]);
      await read();
    }
  } catch (error) {
    issue.value = formatErrorMessage(error, tFeedback("inboxActFailed"));
    void agentFeedback.tip.error(issue.value);
  } finally {
    busy.value = false;
  }
}
onMounted(() => void read());
onBeforeUnmount(() => version++);
defineExpose({ refresh: () => read() });
</script>
<template>
  <section data-testid="task-inbox" class="inbox" aria-label="任务通知">
    <div class="filters">
      <label
        ><input type="checkbox" v-model="unread" :disabled="loading || busy" @change="read()" />
        仅未读</label
      >
      <button type="button" :disabled="loading || busy" @click="read()">最新消息</button>
      <button
        type="button"
        :disabled="loading || busy || !page?.nextCursor"
        @click="read(page?.nextCursor ?? undefined)"
      >
        更早消息
      </button>
    </div>
    <p v-if="loading" role="status">正在读取通知…</p>
    <ol v-else-if="page?.items.length" aria-label="会话消息">
      <li v-for="item in page.items" :key="item.id">
        <div class="content">
          <strong>{{ item.title || "研发任务" }}</strong>
          <span class="dw-muted"
            >{{ item.readAt ? "已读" : "未读" }} ·
            {{ formatDesktopDateTime(item.createdAt, { includeZoneLabel: false }) }}</span
          >
          <span>{{ item.body }}</span>
        </div>
        <div class="table-row-actions">
          <button
            class="table-row-action"
            type="button"
            :disabled="busy || !item.reference"
            @click="act(item, true)"
          >
            定位会话
          </button>
          <button
            v-if="canMark && !item.readAt"
            type="button"
            class="table-row-action"
            :disabled="busy"
            @click="act(item, false)"
          >
            标为已读
          </button>
        </div>
      </li>
    </ol>
    <p v-else-if="!issue" class="dw-muted">暂无{{ unread ? "未读" : "" }}通知</p>
  </section>
</template>
<style scoped>
.inbox {
  min-height: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
  overflow: auto;
}
.filters,
.filters label,
li {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}
.filters input {
  width: auto;
  margin: 0;
}
ol {
  list-style: none;
  padding: 0;
  margin: 0;
  overflow: auto;
}
li {
  justify-content: space-between;
  padding: 12px 4px;
  border-bottom: 1px solid var(--border);
}
.content {
  display: grid;
  gap: 4px;
  overflow-wrap: anywhere;
}
</style>
