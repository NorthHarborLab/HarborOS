<script setup lang="ts">
import { createDesktopClient, type DesktopAuditKind } from "@mistyberry/desktop-sdk";
import { bindModuleTheme } from "@mistyberry/desktop-sdk/ui/theme";
import { useToastFeedback } from "@mistyberry/desktop-sdk/ui/useToastFeedback";
import { useWindowSettings } from "@mistyberry/desktop-sdk/ui/useWindowSettings";
import { BarChart3, PanelLeftClose, PanelLeftOpen, ServerCog, UserSearch } from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, reactive, ref, watch } from "vue";
import { errorMessage } from "./api";
import AuditAnalyticsPane from "./components/AuditAnalyticsPane.vue";
import type { AuditFilterDraft } from "./definitions/types";
import AuditEventsPane from "./components/AuditEventsPane.vue";
import AuditRetentionPane from "./components/AuditRetentionPane.vue";
import AuditToast from "./components/AuditToast.vue";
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

const client = createDesktopClient();
const theme = bindModuleTheme(client);
const toast = useToastFeedback();
const error = toast.feedback("error");
const ready = ref(false);
const grants = reactive<AuditPermissionGrants>(emptyAuditPermissionGrants());
const activeTab = ref<AuditCenterTabId>();
const preferredKind = ref<DesktopAuditKind>("person");
const lastRailTab = ref<AuditRailTabId>("analytics");
const initialFilters = ref<AuditFilterDraft>();
const lastRevoked = ref<DesktopAuditKind | "settings">("person");
const navCollapsed = ref(false);
const tabIcons = {
  person: UserSearch,
  system: ServerCog,
  analytics: BarChart3,
};
const navToggleLabel = computed(() => (navCollapsed.value ? "展开左侧导航栏" : "收起左侧导航栏"));
const eventsPaneRef = ref<InstanceType<typeof AuditEventsPane> | null>(null);
let disposed = false;

const visibleTabs = computed(() => resolveVisibleAuditTabs(grants));
const currentTab = computed(() =>
  activeTab.value === "settings"
    ? AUDIT_SETTINGS_STAGE
    : visibleTabs.value.find((tab) => tab.id === activeTab.value),
);
const focusableTab = computed(() =>
  activeTab.value === "settings" ? visibleTabs.value[0]?.id : activeTab.value,
);
const analyticsKind = computed<DesktopAuditKind>(() => {
  if (grants.personRead && grants.systemRead) return preferredKind.value;
  return grants.systemRead ? "system" : "person";
});

const { enabled: settingsAllowed } = useWindowSettings(client, {
  enabled: () => ready.value && canAccessAuditSettings(grants),
  active: () => activeTab.value === "settings",
  label: AUDIT_SETTINGS_STAGE.label,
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
    if (current !== next) initialFilters.value = undefined;
    activeTab.value = next;
  },
  { immediate: true },
);

watch(activeTab, (tab) => {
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
      error.value = errorMessage(caught);
    }
  }
});

onBeforeUnmount(() => {
  disposed = true;
  stopPermissions();
  theme.stop();
  void client.window.setDirty(false).catch(() => undefined);
  client.destroy();
});

function selectTab(id: AuditCenterTabId): void {
  toast.dismiss();
  initialFilters.value = undefined;
  activeTab.value = id;
}

function drillDown(kind: DesktopAuditKind, filters: AuditFilterDraft): void {
  if (!visibleTabs.value.some((tab) => tab.id === kind)) return;
  selectTab(kind);
  initialFilters.value = filters;
}

function navigateTabs(event: KeyboardEvent): void {
  const tabs = visibleTabs.value;
  const index = tabs.findIndex((tab) => tab.id === activeTab.value);
  const targets: Record<string, number> = {
    ArrowUp: index <= 0 ? tabs.length - 1 : index - 1,
    ArrowDown: index < 0 || index === tabs.length - 1 ? 0 : index + 1,
    Home: 0,
    End: tabs.length - 1,
  };
  const target = targets[event.key];
  if (target === undefined) return;
  const tab = tabs[target];
  if (!tab) return;
  event.preventDefault();
  selectTab(tab.id);
  document.getElementById("audit-nav-" + tab.id)?.focus();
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

const deniedMessage = computed(() => {
  if (!ready.value) return "正在连接桌面…";
  if (lastRevoked.value === "settings") return "没有审计配置访问权限";
  if (lastRevoked.value === "system") return "没有系统操作审计查看权限";
  return "没有人员审计查看权限";
});
</script>

<template>
  <main class="audit-management" data-testid="audit-management" :data-kind="activeTab">
    <AuditToast :notice="toast.notice.value" @dismiss="toast.dismiss" />

    <template v-if="ready && currentTab">
      <aside
        v-if="visibleTabs.length"
        class="audit-nav-rail"
        :class="{ collapsed: navCollapsed }"
        aria-label="系统审计导航栏"
      >
        <nav
          class="audit-nav-list"
          role="tablist"
          aria-orientation="vertical"
          aria-label="系统审计功能页"
          @keydown="navigateTabs"
        >
          <button
            v-for="tab in visibleTabs"
            :id="'audit-nav-' + tab.id"
            :key="tab.id"
            role="tab"
            type="button"
            class="audit-nav-item"
            :class="{ active: activeTab === tab.id }"
            :aria-selected="activeTab === tab.id"
            :tabindex="focusableTab === tab.id ? 0 : -1"
            aria-controls="audit-stage"
            :aria-label="tab.label"
            :data-testid="'audit-center-tab-' + tab.id"
            @click="selectTab(tab.id)"
          >
            <component :is="tabIcons[tab.id]" :size="16" aria-hidden="true" />
            <span v-if="!navCollapsed">{{ tab.label }}</span>
          </button>
        </nav>
        <button
          type="button"
          class="audit-nav-item audit-nav-toggle"
          :aria-label="navToggleLabel"
          :aria-expanded="!navCollapsed"
          @click="navCollapsed = !navCollapsed"
        >
          <PanelLeftOpen v-if="navCollapsed" :size="16" aria-hidden="true" />
          <PanelLeftClose v-else :size="16" aria-hidden="true" />
          <span v-if="!navCollapsed">收起导航</span>
        </button>
      </aside>
      <div
        id="audit-stage"
        :role="activeTab === 'settings' ? 'region' : 'tabpanel'"
        :aria-label="activeTab === 'settings' ? currentTab.label : undefined"
        :aria-labelledby="activeTab === 'settings' ? undefined : 'audit-nav-' + currentTab.id"
        class="audit-main-stage"
      >
        <header class="audit-context-bar">
          <div class="audit-context-title">
            <strong>{{ currentTab.label }}</strong>
            <span>{{ currentTab.description }}</span>
          </div>
          <nav
            v-if="(activeTab === 'person' || activeTab === 'system') && eventsPaneRef?.canRead"
            class="audit-subview-switch"
            aria-label="审计数据视图"
          >
            <button
              type="button"
              class="audit-subview-button"
              :class="{ active: eventsPaneRef?.activeTable === 'records' }"
              :aria-pressed="eventsPaneRef?.activeTable === 'records'"
              data-testid="audit-tab-records"
              @click="eventsPaneRef?.setActiveTable('records')"
            >
              审计记录
            </button>
            <button
              v-if="eventsPaneRef?.canExport"
              type="button"
              class="audit-subview-button"
              :class="{ active: eventsPaneRef?.activeTable === 'exports' }"
              :aria-pressed="eventsPaneRef?.activeTable === 'exports'"
              data-testid="audit-tab-exports"
              @click="eventsPaneRef?.setActiveTable('exports')"
            >
              本次导出 ({{ eventsPaneRef?.exportsCount ?? 0 }})
            </button>
          </nav>
        </header>

        <AuditEventsPane
          v-if="activeTab === 'person' || activeTab === 'system'"
          :key="activeTab"
          ref="eventsPaneRef"
          :client="client"
          :kind="activeTab"
          :initial-filters="initialFilters"
          :ready="ready"
          :can-read="activeTab === 'person' ? grants.personRead : grants.systemRead"
          :can-export="activeTab === 'person' ? grants.personExport : grants.systemExport"
          :toast="toast"
          @revoke-read="handleRevokeRead"
          @revoke-export="handleRevokeExport"
        />

        <AuditAnalyticsPane
          v-else-if="activeTab === 'analytics'"
          :client="client"
          :kind="analyticsKind"
          :can-switch="grants.personRead && grants.systemRead"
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
          :toast="toast"
          @revoke-access="handleRevokeSettings"
        />
      </div>
    </template>
    <section v-else class="empty-state">
      {{ deniedMessage }}
    </section>
  </main>
</template>
