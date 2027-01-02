<script setup lang="ts">
import { createDesktopClient } from "@mistyberry/desktop-sdk";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { useToastFeedback } from "@mistyberry/desktop-sdk/ui/useToastFeedback";
import { ListFilter, Radio } from "lucide-vue-next";
import { onBeforeUnmount, onMounted, ref, watch } from "vue";
import { errorMessage } from "./api";
import ChannelsPane from "./channels/ChannelsPane.vue";
import PoliciesPane from "./policies/PoliciesPane.vue";
import NotificationToast from "./shared/NotificationToast.vue";

const client = createDesktopClient();
const theme = bindModuleTheme(client);
const toast = useToastFeedback();
const tabs = [
  { id: "channels", label: "发送渠道", icon: Radio },
  { id: "policies", label: "级别投递策略", icon: ListFilter },
] as const;
const active = ref<(typeof tabs)[number]["id"]>("channels");
const grants = ref<string[]>([]);
const message = ref("正在连接桌面…");
const dirty = ref(false);
let disposed = false;
const permissionVersion = ref("");
let revision = 0;
watch(dirty, (value) => void client.window.setDirty(value).catch(() => undefined));
const stop = client.permissions.subscribe((snapshot) => {
  revision++;
  permissionVersion.value = snapshot.version;
  grants.value = snapshot.entries
    .filter((entry) => entry.resource === "notification.channel")
    .map((entry) => entry.action);
  message.value = "没有查看通知配置的权限";
});
onMounted(async () => {
  try {
    const context = await client.ready();
    if (disposed) return;
    theme.initialize(context);
    if (!revision) permissionVersion.value = context.permissionSnapshot?.version ?? "";
    const current = revision;
    const actions = ["read", "edit", "test"];
    const allowed = await Promise.all(
      actions.map((action) => client.permissions.can("notification.channel", action)),
    );
    if (disposed || current !== revision) return;
    grants.value = actions.filter((_, index) => allowed[index]);
    message.value = "没有查看通知配置的权限";
  } catch (error) {
    message.value = errorMessage(error);
  }
});
onBeforeUnmount(() => {
  disposed = true;
  stop();
  theme.stop();
  void client.window.setDirty(false).catch(() => undefined);
  client.destroy();
});
</script>
<template>
  <main class="notification-management" data-testid="notification-management" :data-kind="active">
    <NotificationToast :notice="toast.notice.value" @dismiss="toast.dismiss" />
    <template v-if="grants.includes('read')">
      <header class="notification-context-bar">
        <div class="fluent-tablist" role="tablist" aria-label="通知配置分区">
          <button
            v-for="tab in tabs"
            :key="tab.id"
            type="button"
            role="tab"
            class="fluent-tab"
            :class="{ active: active === tab.id }"
            :aria-selected="active === tab.id"
            @click="active = tab.id"
          >
            <component :is="tab.icon" :size="16" />{{ tab.label }}
          </button>
        </div>
      </header>
      <component
        :is="active === 'channels' ? ChannelsPane : PoliciesPane"
        :key="permissionVersion + ':' + grants.join(',')"
        :admin="client.notificationsAdmin"
        :toast="toast"
        :can-edit="grants.includes('edit')"
        :can-test="grants.includes('test')"
        @dirty="dirty = $event"
      />
    </template>
    <p v-else class="notice" role="status">{{ message }}</p>
  </main>
</template>
