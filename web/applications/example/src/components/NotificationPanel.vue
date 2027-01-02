<script setup lang="ts">
import type { DesktopNotification, DesktopNotificationPage } from "@mistyberry/desktop-sdk";
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import type { DesktopClient, LabAction, RecordResult } from "../definitions/types";
import ActionPanel from "./ActionPanel.vue";
const props = defineProps<{
  client: DesktopClient;
  busy: boolean;
  record: RecordResult;
  run: (action: LabAction, values?: Record<string, string>) => Promise<boolean>;
}>();
const items = ref<DesktopNotification[]>([]);
const nextCursor = ref<string | null>(null);
const unread = ref(0);
const unreadOnly = ref(false);
const loaded = ref(false);
const subscriptions = ref(false);
let stops: (() => void)[] = [];
function accept(page: DesktopNotificationPage, append: boolean) {
  items.value = append
    ? [
        ...items.value,
        ...page.items.filter((item) => !items.value.some((existing) => existing.id === item.id)),
      ]
    : page.items;
  nextCursor.value = page.nextCursor;
  loaded.value = true;
}
async function list(append = false) {
  const page = await props.client.notifications.list(
    append ? (nextCursor.value ?? undefined) : undefined,
    10,
    unreadOnly.value,
  );
  accept(page, append);
  unread.value = (await props.client.badge.get()).unreadCount;
  return page;
}
function stop() {
  stops.forEach((unsubscribe) => unsubscribe());
  stops = [];
  subscriptions.value = false;
}
function start() {
  stop();
  stops = [
    props.client.badge.subscribe((value) => {
      unread.value = value.unreadCount;
      props.record("badge.subscribe", "event", value);
    }),
    props.client.notifications.subscribe((value) => {
      props.record("notifications.subscribe", "event", value);
    }),
    props.client.notifications.onOpen((value) =>
      props.record("notifications.onOpen", "event", value),
    ),
  ];
  subscriptions.value = true;
  return "通知、打开通知、角标订阅已开启";
}
onMounted(start);
onBeforeUnmount(stop);
const actions = computed<LabAction[]>(() => [
  {
    id: "notifications.list",
    label: "刷新通知第一页",
    description: "读取当前模块的服务端通知；支持未读过滤，每页 10 条。",
    apis: ["notifications.list"],
    run: () => list(),
  },
  {
    id: "badge.get",
    label: "读取未读角标",
    description: "读取宿主当前角标。",
    apis: ["badge.get"],
    run: async () => {
      const value = await props.client.badge.get();
      unread.value = value.unreadCount;
      return value;
    },
  },
  {
    id: "badge.refresh",
    label: "刷新未读角标",
    description: "从服务端刷新通知摘要。",
    apis: ["badge.refresh"],
    run: async () => {
      const value = await props.client.badge.refresh();
      unread.value = value.unreadCount;
      return value;
    },
  },
  {
    id: "notifications.subscribe",
    label: "开启通知订阅",
    description: "事件记录来自真实宿主；重复开启会先解除旧订阅。",
    apis: ["notifications.subscribe", "notifications.onOpen", "badge.subscribe"],
    run: start,
  },
  {
    id: "notifications.unsubscribe",
    label: "取消通知订阅",
    description: "停止本面板的通知与角标监听。",
    apis: ["unsubscribe"],
    run: () => {
      stop();
      return "已取消订阅";
    },
  },
]);
function mark(item: DesktopNotification) {
  return props.run({
    id: "notifications.markRead",
    label: "标记已读",
    description: "",
    apis: ["notifications.markRead"],
    run: async () => {
      const result = await props.client.notifications.markRead([item.id]);
      await list();
      return result;
    },
  });
}
function more() {
  return props.run({
    id: "notifications.next",
    label: "下一页",
    description: "",
    apis: ["notifications.list"],
    run: () => list(true),
  });
}
</script>
<template>
  <ActionPanel
    title="通知与角标"
    description="通知由服务端投递，SDK 提供读取、标记和订阅能力，没有客户端发送通知接口。轻提示和消息框请在“消息与提示”中测试。"
    :actions="actions"
    :busy="busy"
    :run="run"
  >
    <section class="sample-box">
      <h3>模块收件箱 · 未读 {{ unread }} · {{ subscriptions ? "订阅中" : "已停止订阅" }}</h3>
      <label class="check"
        ><input
          v-model="unreadOnly"
          type="checkbox"
          :disabled="busy"
          @change="run(actions[0]!)"
        />仅未读</label
      >
      <p v-if="!items.length" class="muted">
        {{
          loaded
            ? "当前没有通知；等待服务端向桌面实验室投递后可测试已读与打开事件。"
            : "点击“刷新通知第一页”读取真实通知。"
        }}
      </p>
      <article v-for="item in items" :key="item.id" class="notification-row">
        <div>
          <strong>{{ item.title ?? "无标题" }}</strong>
          <p>{{ item.body }}</p>
          <small>{{ item.id }}</small>
        </div>
        <button
          class="primary"
          type="button"
          :disabled="busy || Boolean(item.readAt)"
          @click="mark(item)"
        >
          {{ item.readAt ? "已读" : "标记已读" }}
        </button>
      </article>
      <button v-if="nextCursor" class="primary" type="button" :disabled="busy" @click="more">
        加载下一页
      </button>
    </section>
  </ActionPanel>
</template>
