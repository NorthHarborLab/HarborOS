<script setup lang="ts">
import {
  AppPageTransition,
  AppSidebarLayout,
  AppSinglePageLayout,
  EmptyState,
  bindModuleTheme,
  createDesktopClient,
  useAppFeedback,
  useAppLoading,
  useWindowSettings,
  type AppNavItem,
  type DesktopAuditKind,
} from "@mistyberry/desktop-sdk";
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from "vue";
import { errorMessage } from "./api";
import AuditAnalyticsPane from "./components/AuditAnalyticsPane.vue";
import AuditEventsPane from "./components/AuditEventsPane.vue";
import AuditRetentionPane from "./components/AuditRetentionPane.vue";
import {
  AUDIT_SETTINGS_STAGE,
  canAccessAuditSettings,
  emptyAuditPermissionGrants,
  resolveActiveAuditTab,
  resolveVisibleAuditTabs,
  type AuditCenterTabId,
  type AuditPermissionGrants,
  type AuditRailTabId,
} from "./definitions/tabs";
import type { AuditFilterDraft } from "./definitions/types";
import { t } from "./i18n";

const client = createDesktopClient();
const theme = bindModuleTheme(client);
const feedback = useAppFeedback(client);
const appLoading = useAppLoading({ delayMs: 100 });

const ready = ref(false);
const grants = reactive<AuditPermissionGrants>(emptyAuditPermissionGrants());
const activeTab = ref<AuditCenterTabId>();
const preferredKind = ref<DesktopAuditKind>("person");
const lastRailTab = ref<AuditRailTabId>("analytics");
const initialFilters = ref<AuditFilterDraft>();
const lastRevoked = ref<DesktopAuditKind | "settings">("person");
const navCollapsed = ref(false);
const activeSubview = ref<"exports" | "records">("records");
const exportsCount = ref(0);
let disposed = false;

const visibleTabs = computed(() => resolveVisibleAuditTabs(grants));
const navItems = computed<readonly AppNavItem[]>(() =>
  visibleTabs.value.map((tab) => ({
    id: tab.id,
    label: tab.label,
    icon: tab.icon,
    title: tab.label,
  })),
);

const currentTab = computed(() =>
  activeTab.value === "settings"
    ? AUDIT_SETTINGS_STAGE
    : visibleTabs.value.find((tab) => tab.id === activeTab.value),
);

const analyticsKind = computed<DesktopAuditKind>(() => {
  if (grants.personRead && grants.systemRead) return preferredKind.value;
  return grants.systemRead ? "system" : "person";
});

const isEventsTab = computed(() => activeTab.value === "person" || activeTab.value === "system");
const currentCanRead = computed(() =>
  activeTab.value === "person"
    ? grants.personRead
    : activeTab.value === "system"
      ? grants.systemRead
      : false,
);
const currentCanExport = computed(() =>
  activeTab.value === "person"
    ? grants.personExport
    : activeTab.value === "system"
      ? grants.systemExport
      : false,
);

const { enabled: settingsAllowed } = useWindowSettings(client, {
  enabled: () => ready.value && canAccessAuditSettings(grants),
  active: () => activeTab.value === "settings",
  label: () => t("tabs.settingsLabel"),
  onTrigger: () => {
    if (activeTab.value !== "settings") {
      selectTab("settings");
    } else if (visibleTabs.value.length) {
      const target = resolveActiveAuditTab(lastRailTab.value, visibleTabs.value, true);
      if (target) selectTab(target);
    }
  },
});

watch(
  [visibleTabs, settingsAllowed],
  ([tabs, allowed]) => {
    const current = activeTab.value;
    const next = resolveActiveAuditTab(current, tabs, allowed, lastRailTab.value);
    if (current !== next) {
      initialFilters.value = undefined;
      activeSubview.value = "records";
      exportsCount.value = 0;
    }
    activeTab.value = next;
  },
  { immediate: true },
);

watch(activeTab, (tab, prev) => {
  if (tab !== prev) {
    activeSubview.value = "records";
    exportsCount.value = 0;
  }
  if (tab && tab !== "settings") lastRailTab.value = tab;
  if (tab === "person" || tab === "system") preferredKind.value = tab;
});

const stopPermissions = client.permissions.subscribe((snapshot) => {
  if (!ready.value || disposed) return;
  const has = (resource: string, action: string) =>
    snapshot.entries.some((entry) => entry.resource === resource && entry.action === action);
  if (activeTab.value) {
    lastRevoked.value = activeTab.value === "analytics" ? analyticsKind.value : activeTab.value;
  }
  grants.personRead = has("audit.event", "read");
  grants.personExport = grants.personRead && has("audit.event", "export");
  grants.systemRead = has("audit.system", "read");
  grants.systemExport = grants.systemRead && has("audit.system", "export");
  grants.settingsRead = has("audit.settings", "read");
  grants.settingsEdit = has("audit.settings", "edit");
  grants.settingsCleanup = has("audit.settings", "cleanup");
});

onMounted(async () => {
  await appLoading.withLoading(async () => {
    try {
      const context = await client.ready();
      if (disposed) return;
      theme.initialize(context);
      const [
        personRead,
        personExport,
        systemRead,
        systemExport,
        settingsRead,
        settingsEdit,
        settingsCleanup,
      ] = await Promise.all([
        client.permissions.can("audit.event", "read"),
        client.permissions.can("audit.event", "export"),
        client.permissions.can("audit.system", "read"),
        client.permissions.can("audit.system", "export"),
        client.permissions.can("audit.settings", "read"),
        client.permissions.can("audit.settings", "edit"),
        client.permissions.can("audit.settings", "cleanup"),
      ]);
      if (disposed) return;
      grants.personRead = personRead;
      grants.personExport = personRead && personExport;
      grants.systemRead = systemRead;
      grants.systemExport = systemRead && systemExport;
      grants.settingsRead = settingsRead;
      grants.settingsEdit = settingsEdit;
      grants.settingsCleanup = settingsCleanup;
      ready.value = true;
    } catch (caught) {
      if (!disposed) {
        ready.value = true;
        void feedback.tip.error(errorMessage(caught));
      }
    }
  }, t("loading.connecting"));
});

onBeforeUnmount(() => {
  disposed = true;
  stopPermissions();
  theme.stop();
  void client.window.setDirty(false).catch(() => undefined);
  client.destroy();
});

function selectTab(id: AuditCenterTabId): void {
  if (activeTab.value === id) return;
  initialFilters.value = undefined;
  activeTab.value = id;
}

function drillDown(kind: DesktopAuditKind, filters: AuditFilterDraft): void {
  if (!visibleTabs.value.some((tab) => tab.id === kind)) return;
  activeTab.value = kind;
  initialFilters.value = filters;
}

function handleRevokeRead(kind: DesktopAuditKind): void {
  lastRevoked.value = kind;
  if (kind === "person") {
    grants.personRead = false;
    grants.personExport = false;
  } else {
    grants.systemRead = false;
    grants.systemExport = false;
  }
}

function handleRevokeExport(kind: "person" | "system"): void {
  if (kind === "person") grants.personExport = false;
  else grants.systemExport = false;
}

function handleRevokeSettings(): void {
  lastRevoked.value = "settings";
  grants.settingsRead = false;
  grants.settingsEdit = false;
  grants.settingsCleanup = false;
}

const deniedTitle = computed(() => {
  if (lastRevoked.value === "settings") return t("empty.settingsDenied");
  if (lastRevoked.value === "system") return t("empty.systemDenied");
  return t("empty.personDenied");
});
</script>

<template>
  <main class="audit-management" data-testid="audit-management" :data-kind="activeTab">
    <AppSidebarLayout
      v-if="ready && currentTab && visibleTabs.length > 0"
      v-model:collapsed="navCollapsed"
      :class="{ 'is-settings-view': activeTab === 'settings' }"
      :model-value="activeTab === 'settings' ? lastRailTab : activeTab"
      :items="navItems"
      :animated="false"
      :content-padding="false"
      :loading="appLoading.visible.value"
      :loading-text="appLoading.text.value"
      :aria-label="t('nav.ariaLabel')"
      persistence-key="system-audit.sidebar"
      @select="(item) => selectTab(item.id as AuditCenterTabId)"
    >
      <template #toolbar>
        <div class="audit-context-title">
          <strong>{{ currentTab.label }}</strong>
          <span>{{ currentTab.description }}</span>
        </div>
        <nav
          v-if="isEventsTab && currentCanRead"
          class="audit-subview-switch"
          :aria-label="t('toolbar.subviewAria')"
        >
          <button
            type="button"
            class="audit-subview-button"
            :class="{ active: activeSubview === 'records' }"
            :aria-pressed="activeSubview === 'records'"
            data-testid="audit-tab-records"
            @click="activeSubview = 'records'"
          >
            {{ t("toolbar.records") }}
          </button>
          <button
            v-if="currentCanExport"
            type="button"
            class="audit-subview-button"
            :class="{ active: activeSubview === 'exports' }"
            :aria-pressed="activeSubview === 'exports'"
            data-testid="audit-tab-exports"
            @click="activeSubview = 'exports'"
          >
            {{ t("toolbar.exports", { count: exportsCount }) }}
          </button>
        </nav>
      </template>

      <AppPageTransition :page-key="activeTab ?? 'empty'" direction="vertical">
        <AuditEventsPane
          v-if="activeTab === 'person' || activeTab === 'system'"
          :key="activeTab"
          v-model:active-table="activeSubview"
          :client="client"
          :kind="activeTab"
          :initial-filters="initialFilters"
          :ready="ready"
          :can-read="activeTab === 'person' ? grants.personRead : grants.systemRead"
          :can-export="activeTab === 'person' ? grants.personExport : grants.systemExport"
          :feedback="feedback"
          @update:exports-count="exportsCount = $event"
          @revoke-read="handleRevokeRead"
          @revoke-export="handleRevokeExport"
        />
        <AuditAnalyticsPane
          v-else-if="activeTab === 'analytics'"
          :client="client"
          :kind="analyticsKind"
          :can-switch="grants.personRead && grants.systemRead"
          :feedback="feedback"
          @update:kind="preferredKind = $event"
          @drill-down="drillDown"
          @revoke-read="handleRevokeRead"
        />
        <AuditRetentionPane
          v-else
          :client="client"
          :ready="ready"
          :can-read="grants.settingsRead"
          :can-edit="grants.settingsEdit"
          :can-cleanup="grants.settingsCleanup"
          :feedback="feedback"
          @revoke-access="handleRevokeSettings"
        />
      </AppPageTransition>
    </AppSidebarLayout>

    <AppSinglePageLayout
      v-else-if="ready && currentTab"
      :loading="appLoading.visible.value"
      :loading-text="appLoading.text.value"
      :padded="false"
      :scrollable="false"
    >
      <template #left>
        <div class="audit-context-title">
          <strong>{{ currentTab.label }}</strong>
          <span>{{ currentTab.description }}</span>
        </div>
      </template>
      <AuditRetentionPane
        :client="client"
        :ready="ready"
        :can-read="grants.settingsRead"
        :can-edit="grants.settingsEdit"
        :can-cleanup="grants.settingsCleanup"
        :feedback="feedback"
        @revoke-access="handleRevokeSettings"
      />
    </AppSinglePageLayout>

    <AppSinglePageLayout
      v-else
      :loading="appLoading.visible.value"
      :loading-text="appLoading.text.value"
    >
      <div class="audit-empty-shell">
        <EmptyState
          v-if="ready"
          icon="lucide:shield-off"
          :title="deniedTitle"
          :description="t('empty.deniedDesc')"
        />
      </div>
    </AppSinglePageLayout>
  </main>
</template>
