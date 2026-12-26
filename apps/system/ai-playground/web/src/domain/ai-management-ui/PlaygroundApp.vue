<script setup lang="ts">
import {
  Bot,
  Box,
  FileText,
  History,
  Image as ImageIcon,
  Images,
  Languages,
  Network,
  RefreshCw,
  SlidersHorizontal,
  Video,
} from "lucide-vue-next";
import { computed, onMounted, ref, watch } from "vue";
import ChatWorkspace from "./components/ChatWorkspace.vue";
import ConversationHistoryPane from "./components/ConversationHistoryPane.vue";
import RestoreMediaTestModal from "./components/RestoreMediaTestModal.vue";
import TestConfigurationPane from "./components/TestConfigurationPane.vue";
import { selectedCatalogModel } from "./definitions/modelCatalog";
import {
  AI_TEST_DEFINITIONS,
  type AiTestConfiguration,
  type AiTestDefinition,
  type AiTestKind,
} from "./definitions/testTypes";
import type { ConversationHistorySummary } from "./definitions/conversationHistory";
import { useAiTestRunner } from "./useAiTestRunner";
import "./style.css";

const runner = useAiTestRunner();
const restoreOpen = ref(false);
const inspectorOpen = ref(true);
const sidebarView = ref<"configuration" | "history">("configuration");
const {
  canInvoke,
  canRun,
  canStop,
  candidateCounts,
  catalog,
  composer,
  configuration,
  contextTurnCount,
  definition,
  error,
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

const activeModelLabel = computed(() => {
  const picked = selectedCatalogModel(catalog.value, configuration.value.model);
  if (!picked) return "";
  return configuration.value.model === "auto" ? `自动 · ${picked.id}` : picked.id;
});

const icons = {
  "3d-generation": Box,
  embedding: Network,
  "image-generation": Images,
  text: FileText,
  translation: Languages,
  "video-generation": Video,
  vision: ImageIcon,
} as const;

watch(thinkingAvailable, (available) => {
  if (!available && configuration.value.thinkingEnabled)
    runner.updateConfiguration({ ...configuration.value, thinkingEnabled: false });
});

function shortTabLabel(item: AiTestDefinition): string {
  return item.label.replace(" AI 测试", "");
}

function selectKind(kind: AiTestKind): void {
  runner.selectKind(kind);
}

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

onMounted(runner.initialize);
</script>

<template>
  <main class="ai-test-page" data-testid="ai-management-playground">
    <aside class="test-nav-rail" aria-label="AI 测试导航">
      <header class="test-nav-header">
        <Bot :size="16" />
        <strong>能力测试</strong>
      </header>

      <div
        class="test-type-tabs"
        role="tablist"
        aria-orientation="vertical"
        aria-label="AI 测试类型"
      >
        <button
          v-for="item in AI_TEST_DEFINITIONS"
          :key="item.id"
          type="button"
          role="tab"
          :data-testid="`test-type-${item.id}`"
          :class="{ active: selectedKind === item.id, unavailable: !item.enabled }"
          :disabled="navigationLocked || !item.enabled"
          :aria-selected="selectedKind === item.id"
          :aria-current="selectedKind === item.id ? 'page' : undefined"
          @click="selectKind(item.id)"
        >
          <component :is="icons[item.id]" :size="16" />
          <span class="nav-tab-label">{{ shortTabLabel(item) }}</span>
          <small v-if="!item.enabled" class="nav-tab-badge">未接入</small>
          <span
            v-else-if="ready"
            class="nav-tab-count tabular-nums"
            :class="{ empty: candidateCounts[item.id] === 0 }"
          >
            {{ candidateCounts[item.id] }}
          </span>
        </button>
      </div>

      <footer class="test-nav-footer">
        <span v-if="ready" class="connection-state" :class="{ unavailable: !canInvoke }">
          <i></i>{{ canInvoke ? "服务已连接" : "仅可浏览" }}
        </span>
        <span v-else class="connection-state pending"> <i></i>连接中… </span>
      </footer>
    </aside>

    <section v-if="!ready" class="page-loading" role="status">
      <span class="loading-mark"></span>
      正在加载模型目录…
    </section>

    <section
      v-else
      class="test-workspace"
      :class="{ 'inspector-collapsed': !inspectorOpen }"
      role="tabpanel"
      :aria-label="`${shortTabLabel(definition)}工作区`"
    >
      <ChatWorkspace
        :active-model-label="activeModelLabel"
        :can-run="canRun"
        :can-stop="canStop"
        :can-restore-media="runner.canRestoreMedia.value"
        :composer="composer"
        :definition="definition"
        :embedding-input-type="configuration.embeddingInputType"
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
          <nav class="sidebar-tabs" aria-label="测试检查器">
            <button
              type="button"
              data-testid="sidebar-config-tab"
              :class="{ active: sidebarView === 'configuration' }"
              :aria-current="sidebarView === 'configuration' ? 'page' : undefined"
              @click="sidebarView = 'configuration'"
            >
              <SlidersHorizontal :size="13" />
              <span>测试配置</span>
            </button>
            <button
              type="button"
              data-testid="sidebar-history-tab"
              :class="{ active: sidebarView === 'history' }"
              :aria-current="sidebarView === 'history' ? 'page' : undefined"
              @click="sidebarView = 'history'"
            >
              <History :size="13" />
              <span>会话历史</span>
            </button>
          </nav>
          <button
            v-if="sidebarView === 'configuration'"
            class="icon-button sidebar-refresh-btn"
            type="button"
            aria-label="刷新模型目录"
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
            aria-label="刷新会话历史"
            :disabled="running || runner.history.loading.value || runner.history.saving.value"
            @click="refreshHistory"
          >
            <RefreshCw
              :class="{ spinning: runner.history.loading.value || runner.history.saving.value }"
              :size="14"
            />
          </button>
        </div>
        <TestConfigurationPane
          v-if="sidebarView === 'configuration'"
          :can-invoke="canInvoke"
          :catalog="catalog"
          :configuration="configuration"
          :context-turn-count="contextTurnCount"
          :definition="definition"
          :disabled="running"
          :error="error"
          :issues="issues"
          :loading="loadingCatalog"
          :selected-embedding-protocol="selectedEmbeddingProtocol"
          :thinking-available="thinkingAvailable"
          @refresh="refreshCatalog"
          @reset="runner.resetConfiguration"
          @update="updateConfiguration"
        />
        <ConversationHistoryPane
          v-else
          :current-storage-id="runner.currentHistory.value?.storageId"
          :error="runner.history.error.value"
          :items="runner.history.items.value"
          :loading="runner.history.loading.value || runner.history.saving.value"
          :persistent="runner.history.status.value?.persistent"
          :persistence-reason="runner.history.status.value?.reason"
          :running="running"
          @load="loadHistory"
          @refresh="refreshHistory"
          @remove="removeHistory"
        />
      </div>
    </section>
  </main>
  <RestoreMediaTestModal
    :open="restoreOpen"
    :restore="runner.restoreMediaTest"
    @close="restoreOpen = false"
  />
</template>
