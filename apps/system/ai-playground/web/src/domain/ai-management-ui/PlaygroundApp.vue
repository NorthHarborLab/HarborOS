<script setup lang="ts">
import { AppPageTransition, AppSidebarLayout, type AppNavItem } from "@mistyberry/desktop-sdk";
import { History, RefreshCw, SlidersHorizontal } from "lucide-vue-next";
import { computed, nextTick, onMounted, ref, watch } from "vue";
import ChatWorkspace from "./components/ChatWorkspace.vue";
import ConversationHistoryPane from "./components/ConversationHistoryPane.vue";
import RestoreMediaTestModal from "./components/RestoreMediaTestModal.vue";
import TestConfigurationPane from "./components/TestConfigurationPane.vue";
import type { ConversationHistorySummary } from "./definitions/conversationHistory";
import { selectedCatalogModel } from "./definitions/modelCatalog";
import {
  AI_TEST_DEFINITIONS,
  type AiTestConfiguration,
  type AiTestKind,
} from "./definitions/testTypes";
import { kindDescription, kindShortLabel, t } from "./i18n";
import { useAiTestRunner } from "./useAiTestRunner";
import "./style.css";

const runner = useAiTestRunner();
const rootRef = ref<HTMLElement>();
const sidebarCollapsed = ref(false);
const restoreOpen = ref(false);
const inspectorOpen = ref(true);
const sidebarView = ref<"configuration" | "history">("configuration");

const {
  canInvoke,
  canRun,
  canStop,
  candidateCounts,
  catalog,
  catalogLoading,
  composer,
  configuration,
  contextTurnCount,
  definition,
  feedback,
  issues,
  loadingCatalog,
  navigationLocked,
  ready,
  running,
  selectedEmbeddingProtocol,
  selectedKind,
  thinkingAvailable,
  turns,
} = runner;

const navIcons: Record<AiTestKind, string> = {
  "3d-generation": "lucide:box",
  embedding: "lucide:network",
  "image-generation": "lucide:images",
  text: "lucide:file-text",
  translation: "lucide:languages",
  "video-generation": "lucide:video",
  vision: "lucide:image",
};

const routingAvailable = ref(false);
const routingTarget = { appId: "builtin-ai-routing", intent: "ai.routing.open" };
async function discoverRouting() {
  try {
    const entries = await runner.client.intents.list(routingTarget.intent);
    routingAvailable.value = entries.some((entry) =>
      !entry.isPackage && entry.appId === routingTarget.appId && entry.intentId === routingTarget.intent,
    );
  } catch {
    routingAvailable.value = false;
  }
}
async function openRouting() {
  if (!routingAvailable.value) return;
  try {
    await runner.client.intents.send(routingTarget);
  } catch (error) {
    await runner.feedback.notifyError(error, t("routingUnavailable"));
    await discoverRouting();
  }
}

const activeKind = computed<string>({
  get: () => selectedKind.value,
  set: (value) => {
    if (value === "routing") return void openRouting();
    runner.selectKind(value as AiTestKind);
  },
});

const navItems = computed<readonly AppNavItem[]>(() =>
  [...AI_TEST_DEFINITIONS.map((item) => ({
    id: item.id,
    label: kindShortLabel(item.id),
    title: kindDescription(item.id),
    icon: navIcons[item.id],
    badge: !item.enabled
      ? t("app.notIntegrated")
      : ready.value
        ? candidateCounts.value[item.id]
        : undefined,
    disabled: navigationLocked.value || !item.enabled,
  })),
  ...(routingAvailable.value ? [{ id: "routing", label: t("navRouting"), icon: "lucide:route" }] : [])],
);

const activeModelLabel = computed(() => {
  const picked = selectedCatalogModel(catalog.value, configuration.value.model);
  if (!picked) return "";
  return configuration.value.model === "auto"
    ? t("app.autoModelPrefix", { id: picked.id })
    : picked.id;
});

const connectionStatusText = computed(() => {
  if (!ready.value) return t("app.statusConnecting");
  return canInvoke.value ? t("app.statusConnected") : t("app.statusReadOnly");
});

watch(thinkingAvailable, (available) => {
  if (!available && configuration.value.thinkingEnabled)
    runner.updateConfiguration({ ...configuration.value, thinkingEnabled: false });
});

function syncSidebarDomAttributes(): void {
  const rail = rootRef.value?.querySelector<HTMLElement>(".mistyberry-sidebar-layout__rail");
  rail?.classList.add("test-nav-rail");
  const buttons = rootRef.value?.querySelectorAll<HTMLButtonElement>(
    '.mistyberry-sidebar-layout__nav button[role="tab"]',
  );
  if (!buttons) return;
  AI_TEST_DEFINITIONS.forEach((item, index) => {
    buttons[index]?.setAttribute("data-testid", `test-type-${item.id}`);
  });
}

watch(
  [navItems, sidebarCollapsed],
  () => {
    void nextTick(syncSidebarDomAttributes);
  },
  { flush: "post" },
);

function updateConfiguration(value: AiTestConfiguration): void {
  runner.updateConfiguration(value);
}

function refreshCatalog(): void {
  void runner.refreshCatalog().catch(() => undefined);
}

function loadHistory(item: ConversationHistorySummary): void {
  void runner.loadConversation(item).catch(() => undefined);
}

function refreshHistory(): void {
  void runner.history.refresh().catch(() => undefined);
}

function removeHistory(item: ConversationHistorySummary): void {
  void runner.removeConversation(item).catch(() => undefined);
}

onMounted(() => {
  syncSidebarDomAttributes();
  void runner.initialize().then(discoverRouting);
});
</script>

<template>
  <main ref="rootRef" class="ai-test-page" data-testid="ai-management-playground">
    <AppSidebarLayout
      v-model="activeKind"
      v-model:collapsed="sidebarCollapsed"
      :items="navItems"
      collapsible
      persistence-key="ai-playground.sidebar"
      :content-padding="false"
      :loading="catalogLoading.visible.value"
      :loading-text="catalogLoading.text.value || t('app.loadingCatalog')"
      :aria-label="t('app.navAriaLabel')"
    >
      <template #sidebar-footer="{ collapsed }">
        <div
          class="sidebar-connection-status"
          :class="{
            pending: !ready,
            unavailable: ready && !canInvoke,
            collapsed,
          }"
          :title="connectionStatusText"
          :aria-label="connectionStatusText"
        >
          <span class="connection-dot" aria-hidden="true"></span>
          <span v-if="!collapsed" class="connection-text">{{ connectionStatusText }}</span>
        </div>
      </template>

      <div
        class="test-workspace"
        :class="{ 'inspector-collapsed': !inspectorOpen }"
        role="region"
        :aria-label="t('app.workspaceAria', { name: kindShortLabel(definition.id) })"
      >
        <ChatWorkspace
          :active-model-label="activeModelLabel"
          :can-run="canRun"
          :can-stop="canStop"
          :can-restore-media="runner.canRestoreMedia.value"
          :composer="composer"
          :definition="definition"
          :embedding-input-type="configuration.embeddingInputType"
          :feedback="feedback"
          :inspector-open="inspectorOpen"
          :issues="issues"
          :load-media-content="runner.loadMediaContent"
          :running="running"
          :turns="turns"
          :uploaded-image="configuration.uploadedImage"
          @attach-image="runner.attachComposerImage"
          @new-chat="runner.newChat"
          @restore-media="restoreOpen = true"
          @run="runner.run"
          @stop="runner.stop"
          @toggle-inspector="inspectorOpen = !inspectorOpen"
          @update-composer="runner.updateComposer"
        />
        <div v-show="inspectorOpen" class="workspace-sidebar" data-testid="playground-inspector">
          <div class="sidebar-header">
            <nav class="sidebar-tabs" :aria-label="t('app.inspectorAria')">
              <button
                type="button"
                data-testid="sidebar-config-tab"
                :class="{ active: sidebarView === 'configuration' }"
                :aria-current="sidebarView === 'configuration' ? 'page' : undefined"
                @click="sidebarView = 'configuration'"
              >
                <SlidersHorizontal :size="14" />
                <span>{{ t("app.tabConfiguration") }}</span>
              </button>
              <button
                type="button"
                data-testid="sidebar-history-tab"
                :class="{ active: sidebarView === 'history' }"
                :aria-current="sidebarView === 'history' ? 'page' : undefined"
                @click="sidebarView = 'history'"
              >
                <History :size="14" />
                <span>{{ t("app.tabHistory") }}</span>
              </button>
            </nav>
            <button
              v-if="sidebarView === 'configuration'"
              class="icon-button sidebar-refresh-btn"
              type="button"
              :aria-label="t('app.refreshModels')"
              :title="t('app.refreshModels')"
              data-testid="refresh-models"
              :disabled="running || loadingCatalog"
              @click="refreshCatalog"
            >
              <RefreshCw :class="{ spinning: loadingCatalog }" :size="14" />
            </button>
            <button
              v-else
              class="icon-button sidebar-refresh-btn"
              type="button"
              :aria-label="t('app.refreshHistory')"
              :title="t('app.refreshHistory')"
              :disabled="running || runner.history.loading.value || runner.history.saving.value"
              @click="refreshHistory"
            >
              <RefreshCw
                :class="{ spinning: runner.history.loading.value || runner.history.saving.value }"
                :size="14"
              />
            </button>
          </div>
          <AppPageTransition :page-key="sidebarView" direction="fade">
            <TestConfigurationPane
              v-if="sidebarView === 'configuration'"
              :catalog="catalog"
              :configuration="configuration"
              :context-turn-count="contextTurnCount"
              :definition="definition"
              :disabled="running"
              :feedback="feedback"
              :selected-embedding-protocol="selectedEmbeddingProtocol"
              :thinking-available="thinkingAvailable"
              @reset="runner.resetConfiguration"
              @update="updateConfiguration"
            />
            <ConversationHistoryPane
              v-else
              :current-storage-id="runner.currentHistory.value?.storageId"
              :items="runner.history.items.value"
              :loading="runner.history.loading.value || runner.history.saving.value"
              :running="running"
              @load="loadHistory"
              @remove="removeHistory"
            />
          </AppPageTransition>
        </div>
      </div>
    </AppSidebarLayout>
  </main>
  <RestoreMediaTestModal
    :open="restoreOpen"
    :feedback="feedback"
    :restore="runner.restoreMediaTest"
    @close="restoreOpen = false"
  />
</template>
