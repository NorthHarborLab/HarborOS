<script setup lang="ts">
import type {
  AppNavItem,
  DesktopAiCliEngineCode,
  DesktopAiCliEngineSetting,
  DesktopAiModel,
  DesktopAiProvider,
  DesktopOpenParams,
} from "@harbor/desktop-sdk";
import AppLoadingState from "@harbor/desktop-sdk/ui/AppLoadingState.vue";
import AppPageTransition from "@harbor/desktop-sdk/ui/AppPageTransition.vue";
import EmptyState from "@harbor/desktop-sdk/ui/EmptyState.vue";
import EnumTag from "@harbor/desktop-sdk/ui/EnumTag.vue";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { AppSidebarLayout, AppSplitPaneLayout } from "@harbor/desktop-sdk/ui/layout";
import SearchBox from "@harbor/desktop-sdk/ui/SearchBox.vue";
import {
  AudioLines,
  Clock3,
  Cpu,
  KeyRound,
  Layers,
  Link2,
  Pencil,
  Plus,
  RefreshCw,
  ServerCog,
  Sparkles,
  Terminal,
  Trash2,
} from "lucide-vue-next";
import { computed, onBeforeUnmount, onMounted, ref, watch, type Component } from "vue";
import CliEngineDetailPane from "./components/CliEngineDetailPane.vue";
import SettingsEditor from "./components/SettingsEditor.vue";
import SettingsTable from "./components/SettingsTable.vue";
import {
  identity,
  protocolLabel,
  replaceSettingsRow,
  selectedProviderAfterFilter,
  withoutSettingsRow,
} from "./definitions/settingsRules";
import type { DeletingState, EditorState, SettingsRow } from "./definitions/types";
import { t } from "./i18n";
import { useAiSettingsManagement } from "./useAiSettingsManagement";
import "./style.css";
import RuntimeCenter from "./runtime/RuntimeCenter.vue";
import { isSection, type Section } from "./runtime/profile";
import { t as runtimeText } from "./runtime/labels";

interface ProviderDirectoryEntry {
  code: string;
  displayName: string;
  enabled?: boolean;
  modelCount: number;
  protocol?: DesktopAiProvider["protocol"];
  provider?: DesktopAiProvider;
}

const manager = useAiSettingsManagement();
const activeSection = ref<"providers" | "cli" | Section>("providers");
const sidebarCollapsed = ref(false);
const selectedProviderCode = ref("");
const selectedCliCode = ref<DesktopAiCliEngineCode>("agy");
const providerQuery = ref("");
const editor = ref<EditorState>();
const deleting = ref<DeletingState>();
const settingsTable = ref<{ reload(): void }>();

const providers = computed(() => (manager.snapshot.value?.providers ?? []) as DesktopAiProvider[]);
const models = computed(() => (manager.snapshot.value?.models ?? []) as DesktopAiModel[]);
const providersReadable = computed(() => manager.readable("providers"));
const modelsReadable = computed(() => manager.readable("models"));
const cliEnginesReadable = computed(() => manager.readable("cliEngines"));
const providersEditable = computed(() => manager.editable("providers"));
const modelsEditable = computed(() => manager.editable("models"));
const cliEnginesEditable = computed(() => manager.editable("cliEngines"));
const hasAnyReadAccess = computed(
  () => providersReadable.value || modelsReadable.value || cliEnginesReadable.value,
);

const cliStatusMap = computed(() => {
  const map = new Map<
    DesktopAiCliEngineCode,
    NonNullable<typeof manager.cliProbe.value>["engines"][number]
  >();
  for (const item of manager.cliProbe.value?.engines ?? []) {
    map.set(item.engine, item);
  }
  return map;
});

const selectedCliSetting = computed(
  () =>
    manager.cliEngineSettings.value.find((item) => item.code === selectedCliCode.value) ?? {
      code: selectedCliCode.value,
      displayName: selectedCliCode.value === "agy" ? "Antigravity CLI" : "Codex CLI",
      enabled: true,
      executablePath: null,
    },
);

const busy = computed(() => manager.loading.value || manager.saving.value);
const pricingReadable = computed(
  () => manager.snapshot.value?.readableFields.includes("pricing") === true,
);
const pricingEditable = computed(
  () => pricingReadable.value && manager.editableFields.value.includes("pricing"),
);
const dictionaries = computed(() => manager.client.enumDictionaries);

const modelCountByProvider = computed(() => {
  const counts = new Map<string, number>();
  for (const item of models.value) {
    counts.set(item.provider, (counts.get(item.provider) ?? 0) + 1);
  }
  return counts;
});

const directoryEntries = computed<ProviderDirectoryEntry[]>(() => {
  if (providersReadable.value) {
    const entries: ProviderDirectoryEntry[] = providers.value.map((item) => ({
      code: item.code,
      displayName: item.displayName || item.code,
      enabled: item.enabled,
      modelCount: modelCountByProvider.value.get(item.code) ?? 0,
      protocol: item.protocol,
      provider: item,
    }));
    const knownCodes = new Set(entries.map((entry) => entry.code));
    for (const [code, count] of modelCountByProvider.value.entries()) {
      if (!knownCodes.has(code)) {
        entries.push({ code, displayName: code, modelCount: count });
      }
    }
    return entries;
  }
  if (!modelsReadable.value) return [];
  return [...modelCountByProvider.value.entries()].map(([code, modelCount]) => ({
    code,
    displayName: code,
    modelCount,
  }));
});

const filteredProviders = computed(() => {
  const keyword = providerQuery.value.trim().toLowerCase();
  if (!keyword) return directoryEntries.value;
  return directoryEntries.value.filter((entry) => {
    const protocolText = entry.protocol ? protocolLabel(entry.protocol).toLowerCase() : "";
    const baseUrl = entry.provider?.baseUrl.toLowerCase() ?? "";
    return (
      entry.code.toLowerCase().includes(keyword) ||
      entry.displayName.toLowerCase().includes(keyword) ||
      protocolText.includes(keyword) ||
      baseUrl.includes(keyword)
    );
  });
});

const routingAvailable = ref(false);
const routingTarget = { appId: "builtin-ai-routing", intent: "ai.routing.open" };
async function discoverRouting() {
  try {
    const entries = await manager.client.intents.list(routingTarget.intent);
    routingAvailable.value = entries.some(
      (entry) =>
        !entry.isPackage &&
        entry.appId === routingTarget.appId &&
        entry.intentId === routingTarget.intent,
    );
  } catch {
    routingAvailable.value = false;
  }
}
async function openRouting() {
  if (!routingAvailable.value) return;
  try {
    await manager.client.intents.send(routingTarget);
  } catch (error) {
    await manager.feedback.notifyError(error, t("routingUnavailable"));
    await discoverRouting();
  }
}

const limitsAvailable = ref(false);
const limitsIntent = "ai.budgets.open";
const limitsHost = "builtin-ai-limits";

async function discoverLimits() {
  void discoverRouting();
  try {
    const handlers = await manager.client.intents.list(limitsIntent);
    limitsAvailable.value = handlers.some(
      (entry) => entry.appId === limitsHost && entry.intentId === limitsIntent && !entry.isPackage,
    );
  } catch {
    // Older desktop versions may not offer this action.
    limitsAvailable.value = false;
  }
}

async function selectSection(id: string) {
  if (id === "routing") return openRouting();
  if (id === "providers" || id === "cli" || isSection(id)) {
    activeSection.value = id;
    return;
  }
  if (id !== "limits" || !limitsAvailable.value) return;
  try {
    await manager.client.intents.send({ appId: limitsHost, intent: limitsIntent });
  } catch (error) {
    await manager.feedback.notifyError(error, t("limitsUnavailable"));
    await discoverLimits();
  }
}

const sidebarItems = computed<readonly AppNavItem[]>(() => {
  const items: AppNavItem[] = [];
  if (providersReadable.value || modelsReadable.value) {
    items.push({
      id: "providers",
      label: t("navProviders"),
      icon: "lucide:server-cog",
      badge: directoryEntries.value.length,
    });
  }
  if (cliEnginesReadable.value) {
    items.push(
      { id: "engines", label: runtimeText("engines"), icon: "lucide:cpu" },
      { id: "skills", label: runtimeText("skills"), icon: "lucide:book-open" },
      { id: "mcp", label: runtimeText("mcp"), icon: "lucide:plug" },
      { id: "sync", label: runtimeText("sync"), icon: "lucide:arrow-right-left" },
      { id: "auth", label: runtimeText("auth"), icon: "lucide:key-round" },
    );
  }
  if (routingAvailable.value)
    items.push({ id: "routing", label: t("navRouting"), icon: "lucide:route" });
  if (limitsAvailable.value)
    items.push({ id: "limits", label: t("navLimits"), icon: "lucide:sliders-horizontal" });
  return items;
});

const selectedEntry = computed(() =>
  directoryEntries.value.find((entry) => entry.code === selectedProviderCode.value),
);
const selectedProvider = computed(() => selectedEntry.value?.provider);
const selectedProviderModels = computed(() =>
  models.value.filter((item) => item.provider === selectedProviderCode.value),
);
const modelCreatable = computed(
  () =>
    modelsEditable.value &&
    providersReadable.value &&
    providers.value.length > 0 &&
    Boolean(selectedProvider.value),
);

const deletingDependentModels = computed(() => {
  if (deleting.value?.section !== "providers") return [];
  const providerCode = (deleting.value.row as DesktopAiProvider).code;
  return models.value.filter((item) => item.provider === providerCode);
});
const deleteBlockedByModelPermission = computed(
  () => deletingDependentModels.value.length > 0 && !modelsEditable.value,
);

watch(
  filteredProviders,
  (entries) => {
    selectedProviderCode.value = selectedProviderAfterFilter(entries, selectedProviderCode.value);
  },
  { immediate: true },
);

watch(sidebarItems, (items) => {
  if (
    items.length > 0 &&
    !items.some(
      (item) => item.id === (activeSection.value === "cli" ? "engines" : activeSection.value),
    )
  ) {
    const first = items[0]?.id;
    if (first === "providers" || isSection(first)) {
      activeSection.value = first;
    }
  }
});

function protocolIcon(protocol?: DesktopAiProvider["protocol"]): Component {
  if (protocol === "ark") return Sparkles;
  if (protocol === "dashscope") return Layers;
  if (protocol === "volcengine-speech") return AudioLines;
  return Cpu;
}

function selectProvider(code: string, openDetail?: () => void): void {
  activeSection.value = "providers";
  selectedProviderCode.value = code;
  openDetail?.();
}

function selectCliEngine(code: DesktopAiCliEngineCode, openDetail?: () => void): void {
  activeSection.value = "cli";
  selectedCliCode.value = code;
  openDetail?.();
}

function applyOpenParams(params?: DesktopOpenParams): void {
  if (cliEnginesReadable.value && isSection(params?.section)) {
    activeSection.value = params.section;
    return;
  }
  const requestedEngine = params?.engine;
  if (
    cliEnginesReadable.value &&
    (params?.section === "cli" ||
      requestedEngine === "agy" ||
      requestedEngine === "codex" ||
      (!providersReadable.value && !modelsReadable.value))
  ) {
    activeSection.value = "cli";
    if (requestedEngine === "agy" || requestedEngine === "codex") {
      selectedCliCode.value = requestedEngine;
    }
    return;
  }
  if (providersReadable.value || modelsReadable.value) {
    activeSection.value = "providers";
  }
}

watch(
  () => manager.openParams.value,
  (params) => {
    if (!params || !manager.ready.value) return;
    applyOpenParams(params);
  },
);

async function saveCliEngineSetting(next: DesktopAiCliEngineSetting): Promise<boolean> {
  const rows = manager.cliEngineSettings.value.map((item) =>
    item.code === next.code ? next : item,
  );
  return manager.persistCliEngines(rows, next.code);
}

function beginCreateProvider(): void {
  editor.value = { section: "providers" };
  void manager.loadProviderSecretRecords();
}

function beginEditProvider(row: DesktopAiProvider): void {
  editor.value = {
    originalIdentity: row.code,
    row,
    section: "providers",
  };
  if (providersEditable.value) void manager.loadProviderSecretRecords();
}

function beginCreateModel(): void {
  editor.value = {
    defaultProviderCode: selectedProvider.value?.code ?? providers.value[0]?.code,
    section: "models",
  };
}

function beginEditModel(row: DesktopAiModel): void {
  editor.value = {
    originalIdentity: row.id,
    row,
    section: "models",
  };
}

function beginDeleteProvider(row: DesktopAiProvider): void {
  deleting.value = { row, section: "providers" };
}

function beginDeleteModel(row: DesktopAiModel): void {
  deleting.value = { row, section: "models" };
}

async function save(row: SettingsRow): Promise<void> {
  if (!editor.value) return;
  const currentSection = editor.value.section;
  let rows: SettingsRow[];
  try {
    rows = replaceSettingsRow(manager.rows(currentSection), row, editor.value.originalIdentity);
  } catch (saveError) {
    await manager.feedback.notifyError(saveError, t("configChangedRetry"));
    return;
  }
  const saved = await manager.persist(currentSection, rows, "save");
  if (!saved) return;
  if (currentSection === "providers") {
    selectedProviderCode.value = (row as DesktopAiProvider).code;
  } else {
    selectedProviderCode.value = (row as DesktopAiModel).provider;
  }
  editor.value = undefined;
  reloadCurrentView();
}

async function remove(): Promise<void> {
  if (!deleting.value) return;
  if (deleteBlockedByModelPermission.value) {
    await manager.feedback.tip.error(
      t("deleteBlockedByModelPermission", { count: deletingDependentModels.value.length }),
    );
    return;
  }
  const target = deleting.value;
  let saved = false;
  if (target.section === "providers") {
    const providerRow = target.row as DesktopAiProvider;
    const nextProviders = withoutSettingsRow(
      manager.rows("providers"),
      providerRow,
    ) as DesktopAiProvider[];
    const dependentCount = deletingDependentModels.value.length;
    const nextModels =
      dependentCount > 0
        ? models.value.filter((item) => item.provider !== providerRow.code)
        : undefined;
    saved = await manager.persistProviderRemoval(nextProviders, nextModels);
  } else {
    saved = await manager.persist(
      "models",
      withoutSettingsRow(manager.rows("models"), target.row),
      "delete",
    );
  }
  if (!saved) return;
  deleting.value = undefined;
  selectedProviderCode.value = selectedProviderAfterFilter(
    filteredProviders.value,
    selectedProviderCode.value,
  );
  reloadCurrentView();
}

async function refresh(): Promise<void> {
  if (await manager.reload()) {
    selectedProviderCode.value = selectedProviderAfterFilter(
      filteredProviders.value,
      selectedProviderCode.value,
    );
    reloadCurrentView();
  }
}

function reloadCurrentView(): void {
  settingsTable.value?.reload();
}

function closeEditor(): void {
  editor.value = undefined;
}

function closeDelete(): void {
  deleting.value = undefined;
}

function cliEngineStatusText(cli: DesktopAiCliEngineSetting): string {
  if (!cli.enabled) return t("cliDisabled");
  const status = cliStatusMap.value.get(cli.code);
  if (status?.available) return status.version || t("cliReady");
  if (manager.cliProbeLoading.value) return t("cliProbing");
  return t("cliNotReady");
}

async function initializeWorkspace(): Promise<void> {
  await manager.initialize();
  if (manager.ready.value) void discoverLimits();
  selectedProviderCode.value = selectedProviderAfterFilter(
    filteredProviders.value,
    selectedProviderCode.value,
  );
  applyOpenParams(manager.openParams.value);
}

onMounted(() => {
  void initializeWorkspace();
});
onBeforeUnmount(manager.destroy);
</script>

<template>
  <main class="ai-settings" data-testid="ai-management-settings">
    <AppLoadingState
      v-if="!manager.ready.value && !manager.initFailed.value"
      class="workspace-center-state"
      :text="t('connectingSettings')"
    />

    <EmptyState
      v-else-if="!manager.ready.value"
      class="workspace-center-state"
      icon="lucide:alert-circle"
      :title="t('loadFailedTitle')"
      :description="t('loadFailedDesc')"
    >
      <button class="button primary" type="button" :disabled="busy" @click="initializeWorkspace">
        <RefreshCw :size="14" />{{ t("retry") }}
      </button>
    </EmptyState>

    <EmptyState
      v-else-if="!hasAnyReadAccess"
      class="workspace-center-state"
      icon="lucide:lock-keyhole"
      :title="t('noReadAccessTitle')"
      :description="t('noReadAccessDesc')"
    />

    <AppSidebarLayout
      v-else
      :model-value="activeSection === 'cli' ? 'engines' : activeSection"
      @update:model-value="selectSection"
      v-model:collapsed="sidebarCollapsed"
      :items="sidebarItems"
      :collapsed-width="52"
      :content-padding="false"
      :loading="manager.appLoading.visible.value"
      :loading-text="manager.appLoading.text.value"
      :aria-label="t('sidebarNavAria')"
      persistence-key="ai-settings.sidebar"
    >
      <AppSplitPaneLayout
        v-if="activeSection === 'providers' && (providersReadable || modelsReadable)"
        :list-width="300"
        :min-list-width="240"
        :max-list-width="380"
        :collapse-breakpoint="640"
        :has-selection="Boolean(selectedEntry)"
        :back-label="t('backToProviders')"
      >
        <template #list-header>
          <div class="split-list-header">
            <div class="provider-sidebar-title">
              <ServerCog :size="16" />
              <strong>{{ t("providersHeader") }}</strong>
              <span class="count-pill tabular-nums">{{ directoryEntries.length }}</span>
            </div>
            <div class="provider-sidebar-actions">
              <button
                v-if="!selectedEntry || !modelsReadable"
                class="button compact-button"
                type="button"
                :disabled="busy"
                @click="refresh"
              >
                <RefreshCw :size="14" />{{ t("refresh") }}
              </button>
              <button
                v-if="providersReadable"
                class="button primary compact-button"
                type="button"
                data-testid="create-provider"
                :disabled="!providersEditable || busy"
                @click="beginCreateProvider"
              >
                <Plus :size="14" />{{ t("createProvider") }}
              </button>
            </div>
          </div>
        </template>

        <template #list="{ openDetail }">
          <div v-if="directoryEntries.length > 0" class="provider-search-wrap">
            <SearchBox
              v-model="providerQuery"
              compact
              :placeholder="t('searchProviderPlaceholder')"
              :aria-label="t('searchProviderAria')"
            />
          </div>

          <EmptyState
            v-if="directoryEntries.length === 0"
            compact
            class="list-empty-state"
            icon="lucide:server-cog"
            :title="t('noProvidersTitle')"
            :description="t('noProvidersDesc')"
          />

          <EmptyState
            v-else-if="filteredProviders.length === 0"
            compact
            class="list-empty-state"
            icon="lucide:search"
            :title="t('noMatchingProvidersTitle')"
            :description="t('noMatchingProvidersDesc')"
          />

          <div
            v-else
            class="provider-list"
            role="listbox"
            :aria-label="t('connectedProvidersAria')"
          >
            <button
              v-for="entry in filteredProviders"
              :key="entry.code"
              type="button"
              role="option"
              class="provider-card"
              :class="{ active: entry.code === selectedProviderCode }"
              :aria-selected="entry.code === selectedProviderCode"
              :data-testid="`provider-item-${entry.code}`"
              @click="selectProvider(entry.code, openDetail)"
            >
              <span class="provider-card-icon" aria-hidden="true">
                <component :is="protocolIcon(entry.protocol)" :size="16" />
              </span>
              <div class="provider-card-body">
                <div class="provider-card-title-row">
                  <strong>{{ entry.displayName }}</strong>
                  <EnumTag
                    v-if="entry.enabled !== undefined"
                    :dictionaries="dictionaries"
                    dictionary="enum.activation-state"
                    :value="entry.enabled"
                  />
                </div>
                <div class="provider-card-meta-row">
                  <code>{{ entry.code }}</code>
                  <span v-if="entry.protocol" class="protocol-badge">{{
                    protocolLabel(entry.protocol)
                  }}</span>
                  <span v-if="modelsReadable" class="model-count-tag tabular-nums">{{
                    t("modelCountBadge", { count: entry.modelCount })
                  }}</span>
                </div>
              </div>
            </button>
          </div>
        </template>

        <template #detail>
          <AppPageTransition :page-key="selectedEntry?.code || '__empty__'">
            <EmptyState
              v-if="!selectedEntry"
              class="workspace-center-state"
              icon="lucide:bot"
              :title="
                directoryEntries.length === 0
                  ? t('emptyWorkspaceNoProviderTitle')
                  : t('emptyWorkspaceSelectProviderTitle')
              "
              :description="
                directoryEntries.length === 0
                  ? t('emptyWorkspaceNoProviderDesc')
                  : t('emptyWorkspaceSelectProviderDesc')
              "
            >
              <button class="button" type="button" :disabled="busy" @click="refresh">
                <RefreshCw :size="14" />{{ t("refresh") }}
              </button>
              <button
                v-if="providersReadable && directoryEntries.length === 0"
                class="button primary"
                type="button"
                :disabled="!providersEditable || busy"
                @click="beginCreateProvider"
              >
                <Plus :size="14" />{{ t("createProvider") }}
              </button>
            </EmptyState>

            <section v-else class="provider-detail-pane" :aria-label="t('providerDetailAria')">
              <header class="provider-summary-bar" data-testid="selected-provider-header">
                <div class="provider-summary-main">
                  <span class="provider-summary-icon" aria-hidden="true">
                    <component :is="protocolIcon(selectedEntry.protocol)" :size="16" />
                  </span>
                  <div class="provider-summary-copy">
                    <div class="provider-summary-title-line">
                      <h2>{{ selectedEntry.displayName }}</h2>
                      <code>{{ selectedEntry.code }}</code>
                      <EnumTag
                        v-if="selectedEntry.enabled !== undefined"
                        :dictionaries="dictionaries"
                        dictionary="enum.activation-state"
                        :value="selectedEntry.enabled"
                      />
                    </div>
                    <div v-if="selectedProvider" class="provider-summary-meta">
                      <span class="protocol-badge">{{
                        protocolLabel(selectedProvider.protocol)
                      }}</span>
                      <span class="summary-meta-item">
                        <Link2 :size="14" />
                        <span class="summary-url">{{ selectedProvider.baseUrl }}</span>
                      </span>
                      <span
                        class="summary-meta-item"
                        :class="
                          selectedProvider.secretReference ? 'status-positive' : 'status-muted'
                        "
                      >
                        <KeyRound :size="14" />
                        <span>{{
                          selectedProvider.secretReference
                            ? t("credentialConfigured", { ref: selectedProvider.secretReference })
                            : t("credentialMissing")
                        }}</span>
                      </span>
                      <span class="summary-meta-item tabular-nums">
                        <Clock3 :size="14" />
                        <span>{{
                          t("timeoutSecondsMeta", { seconds: selectedProvider.timeoutSeconds })
                        }}</span>
                      </span>
                    </div>
                    <div v-else class="provider-summary-meta">
                      <span class="status-muted">{{ t("providerFieldRestricted") }}</span>
                    </div>
                  </div>
                </div>

                <div v-if="selectedProvider" class="provider-summary-actions">
                  <button
                    class="button"
                    type="button"
                    data-testid="edit-selected-provider"
                    :disabled="busy"
                    @click="beginEditProvider(selectedProvider)"
                  >
                    <Pencil :size="14" />{{
                      providersEditable ? t("editProvider") : t("viewProvider")
                    }}
                  </button>
                  <button
                    class="button danger-outline"
                    type="button"
                    data-testid="delete-selected-provider"
                    :disabled="!providersEditable || busy"
                    @click="beginDeleteProvider(selectedProvider)"
                  >
                    <Trash2 :size="14" />{{ t("deleteProvider") }}
                  </button>
                </div>
              </header>

              <SettingsTable
                v-if="modelsReadable"
                ref="settingsTable"
                :key="selectedEntry.code"
                :rows="selectedProviderModels"
                :provider-label="selectedEntry.displayName"
                :editable="modelsEditable"
                :creatable="modelCreatable"
                :pricing-readable="pricingReadable"
                :busy="busy"
                :dictionaries="dictionaries"
                @create="beginCreateModel"
                @edit="beginEditModel"
                @remove="beginDeleteModel"
                @refresh="refresh"
              />

              <EmptyState
                v-else
                class="workspace-center-state"
                icon="lucide:lock-keyhole"
                :title="t('noModelReadAccessTitle')"
                :description="t('noModelReadAccessDesc')"
              />
            </section>
          </AppPageTransition>
        </template>
      </AppSplitPaneLayout>

      <AppSplitPaneLayout
        v-else-if="activeSection === 'cli' && cliEnginesReadable"
        :list-width="268"
        :min-list-width="220"
        :max-list-width="340"
        :collapse-breakpoint="640"
        :has-selection="true"
        :back-label="t('backToCliEngines')"
      >
        <template #list-header>
          <div class="split-list-header">
            <div class="provider-sidebar-title">
              <Terminal :size="16" />
              <button type="button" class="table-row-action" @click="selectSection('engines')">
                ← {{ runtimeText("engines") }}
              </button>
              <span class="count-pill tabular-nums">{{
                manager.cliEngineSettings.value.length
              }}</span>
            </div>
          </div>
        </template>

        <template #list="{ openDetail }">
          <div
            class="provider-list"
            data-testid="cli-engine-list"
            role="listbox"
            :aria-label="t('cliEngineListAria')"
          >
            <button
              v-for="cli in manager.cliEngineSettings.value"
              :key="cli.code"
              type="button"
              role="option"
              class="provider-card"
              :class="{ active: selectedCliCode === cli.code }"
              :aria-selected="selectedCliCode === cli.code"
              :data-testid="`cli-engine-item-${cli.code}`"
              @click="selectCliEngine(cli.code, openDetail)"
            >
              <span class="provider-card-icon" aria-hidden="true">
                <Terminal v-if="cli.code === 'agy'" :size="16" />
                <Cpu v-else :size="16" />
              </span>
              <div class="provider-card-body">
                <div class="provider-card-title-row">
                  <strong>{{
                    cli.displayName || (cli.code === "agy" ? "Antigravity CLI" : "Codex CLI")
                  }}</strong>
                  <EnumTag
                    :dictionaries="dictionaries"
                    dictionary="enum.activation-state"
                    :value="cli.enabled"
                  />
                </div>
                <div class="provider-card-meta-row">
                  <code>{{ cli.code }}</code>
                  <span class="protocol-badge">{{ cliEngineStatusText(cli) }}</span>
                </div>
              </div>
            </button>
          </div>
        </template>

        <template #detail>
          <AppPageTransition :page-key="selectedCliCode">
            <CliEngineDetailPane
              :ai-admin="manager.client.aiAdmin"
              :busy="busy"
              :catalog="manager.cliCatalogs.value[selectedCliCode]"
              :catalog-loading="Boolean(manager.cliCatalogLoading.value[selectedCliCode])"
              :dictionaries="dictionaries"
              :editable="cliEnginesEditable"
              :engine="selectedCliCode"
              :feedback="manager.feedback"
              :probe-captured-at="manager.cliProbe.value?.capturedAt"
              :probe-from-cache="manager.cliProbe.value?.fromCache"
              :probe-loading="manager.cliProbeLoading.value"
              :save-setting="saveCliEngineSetting"
              :saving="manager.saving.value"
              :setting="selectedCliSetting"
              :status="cliStatusMap.get(selectedCliCode)"
              @refresh-catalog="(force) => manager.loadCliCatalog(selectedCliCode, force)"
              @refresh-probe="
                (force, notify) => manager.loadCliEngines(force, { notifySuccess: notify })
              "
            />
          </AppPageTransition>
        </template>
      </AppSplitPaneLayout>
      <RuntimeCenter
        v-else-if="isSection(activeSection) && cliEnginesReadable"
        :section="activeSection"
        :manager="manager"
        @section="selectSection"
        @engine="selectCliEngine"
        @provider="beginEditProvider"
      />
    </AppSidebarLayout>

    <SettingsEditor
      v-if="editor"
      :open="true"
      :section="editor.section"
      :row="editor.row"
      :default-provider-code="editor.defaultProviderCode"
      :providers="providers"
      :existing-identities="manager.rows(editor.section).map(identity)"
      :saving="manager.saving.value"
      :editable="manager.editable(editor.section)"
      :pricing-readable="pricingReadable"
      :pricing-editable="pricingEditable"
      :feedback="manager.feedback"
      :provider-secret-records="manager.providerSecretRecords.value"
      :provider-secret-records-loading="manager.providerSecretRecordsLoading.value"
      @cancel="closeEditor"
      @save="save"
      @refresh-provider-secret-records="manager.loadProviderSecretRecords({ notifySuccess: true })"
    />

    <FormModal
      :open="Boolean(deleting)"
      :busy="manager.saving.value"
      :busy-text="t('processingBusy')"
      :maximizable="false"
      :title="deleting?.section === 'models' ? t('deleteModelTitle') : t('deleteProviderTitle')"
      :confirm-text="t('deleteAction')"
      :confirm-disabled="deleteBlockedByModelPermission"
      :show-reset="false"
      @cancel="closeDelete"
      @confirm="remove"
    >
      <div class="delete-confirmation">
        <strong>{{
          t("confirmDeleteHeading", { id: deleting ? identity(deleting.row) : "" })
        }}</strong>
        <p v-if="deleteBlockedByModelPermission">
          {{ t("deleteBlockedByModelPermission", { count: deletingDependentModels.length }) }}
        </p>
        <p v-else-if="deletingDependentModels.length > 0">
          {{ t("deleteCascadeWarning", { count: deletingDependentModels.length }) }}
        </p>
        <p v-else>{{ t("deleteImmediateNotice") }}</p>
      </div>
    </FormModal>
  </main>
</template>
