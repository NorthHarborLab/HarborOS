<script setup lang="ts">
import {
  AppSidebarLayout,
  EmptyState,
  createDesktopClient,
  useAppFeedback,
  useAppLoading,
  type AppNavItem,
} from "@mistyberry/desktop-sdk";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { computed, onBeforeUnmount, onMounted, ref, watch } from "vue";
import { errorMessage, notifyAdminError } from "./api";
import ChannelsPane from "./channels/ChannelsPane.vue";
import { t } from "./i18n";
import PoliciesPane from "./policies/PoliciesPane.vue";

const client = createDesktopClient();
const theme = bindModuleTheme(client);
const feedback = useAppFeedback(client);
const appLoading = useAppLoading({ delayMs: 100 });

const active = ref<"channels" | "policies">("channels");
const grants = ref<string[]>([]);
const initializing = ref(true);
const loadErrorText = ref("");
const dirty = ref(false);
let disposed = false;
const permissionVersion = ref("");
let revision = 0;

const canRead = computed(() => grants.value.includes("read"));

const navItems = computed<readonly AppNavItem[]>(() => [
  {
    id: "channels",
    label: t("tabChannels"),
    icon: "lucide:radio",
    disabled: !canRead.value,
  },
  {
    id: "policies",
    label: t("tabPolicies"),
    icon: "lucide:list-filter",
    disabled: !canRead.value,
  },
]);

const emptyDescription = computed(() => loadErrorText.value || t("noReadPermissionDesc"));

watch(dirty, (value) => void client.window.setDirty(value).catch(() => undefined));

const stop = client.permissions.subscribe((snapshot) => {
  revision++;
  permissionVersion.value = snapshot.version;
  grants.value = snapshot.entries
    .filter((entry) => entry.resource === "notification.channel")
    .map((entry) => entry.action);
  loadErrorText.value = "";
  initializing.value = false;
});

onMounted(async () => {
  await appLoading.withLoading(async () => {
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
      loadErrorText.value = "";
    } catch (error) {
      if (disposed) return;
      loadErrorText.value = errorMessage(error);
      await notifyAdminError(feedback, error).catch(() => undefined);
    } finally {
      if (!disposed) initializing.value = false;
    }
  }, t("connectingDesktop"));
});

onBeforeUnmount(() => {
  disposed = true;
  appLoading.reset();
  stop();
  theme.stop();
  void client.window.setDirty(false).catch(() => undefined);
  client.destroy();
});
</script>

<template>
  <main class="notification-management" data-testid="notification-management" :data-kind="active">
    <AppSidebarLayout
      v-model="active"
      :items="navItems"
      :aria-label="t('navAriaLabel')"
      :loading="appLoading.visible.value"
      :loading-text="appLoading.text.value"
      :content-padding="false"
      persistence-key="notification-channels.sidebar"
    >
      <template v-if="canRead" #toolbar>
        <span class="toolbar-subtitle">
          {{ active === "channels" ? t("channelsToolbarSubtitle") : t("policiesToolbarSubtitle") }}
        </span>
      </template>

      <component
        :is="active === 'channels' ? ChannelsPane : PoliciesPane"
        v-if="canRead"
        :key="permissionVersion + ':' + grants.join(',')"
        :admin="client.notificationsAdmin"
        :feedback="feedback"
        :loading="appLoading"
        :can-edit="grants.includes('edit')"
        :can-test="grants.includes('test')"
        @dirty="dirty = $event"
      />
      <div v-else-if="!initializing" class="empty-stage">
        <EmptyState
          icon="lucide:shield-alert"
          :title="t('noReadPermissionTitle')"
          :description="emptyDescription"
        />
      </div>
    </AppSidebarLayout>
  </main>
</template>
