<script setup lang="ts">
import type {
  DesktopAiCliEngineCode,
  DesktopAiCliEngineSetting,
  DesktopAiModel,
  DesktopAiProvider,
} from "@mistyberry/desktop-sdk";
import EnumTag from "@mistyberry/desktop-sdk/ui/EnumTag.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import {
  AudioLines,
  Bot,
  Clock3,
  Cpu,
  KeyRound,
  Layers,
  Link2,
  LockKeyhole,
  Pencil,
  Plus,
  RefreshCw,
  Search,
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
import { useAiSettingsManagement } from "./useAiSettingsManagement";
import "./style.css";

interface ProviderDirectoryEntry {
  code: string;
  displayName: string;
  enabled?: boolean;
  modelCount: number;
  protocol?: DesktopAiProvider["protocol"];
  provider?: DesktopAiProvider;
}

const manager = useAiSettingsManagement();
const selectionKind = ref<"provider" | "cli">("provider");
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

function protocolIcon(protocol?: DesktopAiProvider["protocol"]): Component {
  if (protocol === "ark") return Sparkles;
  if (protocol === "dashscope") return Layers;
  if (protocol === "volcengine-speech") return AudioLines;
  return Cpu;
}

function selectProvider(code: string): void {
  selectionKind.value = "provider";
  selectedProviderCode.value = code;
}

function selectCliEngine(code: DesktopAiCliEngineCode): void {
  selectionKind.value = "cli";
  selectedCliCode.value = code;
}

watch(
  () => manager.openParams.value,
  (params) => {
    if (!params) return;
    const requestedEngine = params.engine;
    if (
      (params.section === "cli" || requestedEngine === "agy" || requestedEngine === "codex") &&
      cliEnginesReadable.value
    ) {
      selectionKind.value = "cli";
      if (requestedEngine === "agy" || requestedEngine === "codex") {
        selectedCliCode.value = requestedEngine;
      }
    }
  },
);

async function saveCliEngineSetting(next: DesktopAiCliEngineSetting): Promise<void> {
  const rows = manager.cliEngineSettings.value.map((item) =>
    item.code === next.code ? next : item,
  );
  await manager.persistCliEngines(rows, next.code);
}

function beginCreateProvider(): void {
  clearOverlayFeedback();
  editor.value = { section: "providers" };
  void manager.loadProviderSecretRecords();
}

function beginEditProvider(row: DesktopAiProvider): void {
  clearOverlayFeedback();
  editor.value = {
    originalIdentity: row.code,
    row,
    section: "providers",
  };
  if (providersEditable.value) void manager.loadProviderSecretRecords();
}

function beginCreateModel(): void {
  clearOverlayFeedback();
  editor.value = {
    defaultProviderCode: selectedProvider.value?.code ?? providers.value[0]?.code,
    section: "models",
  };
}

function beginEditModel(row: DesktopAiModel): void {
  clearOverlayFeedback();
  editor.value = {
    originalIdentity: row.id,
    row,
    section: "models",
  };
}

function beginDeleteProvider(row: DesktopAiProvider): void {
  clearOverlayFeedback();
  deleting.value = { row, section: "providers" };
}

function beginDeleteModel(row: DesktopAiModel): void {
  clearOverlayFeedback();
  deleting.value = { row, section: "models" };
}

async function save(row: SettingsRow): Promise<void> {
  if (!editor.value) return;
  const currentSection = editor.value.section;
  let rows: SettingsRow[];
  try {
    rows = replaceSettingsRow(manager.rows(currentSection), row, editor.value.originalIdentity);
  } catch (saveError) {
    manager.conflict.value = false;
    manager.error.value = `${saveError instanceof Error ? saveError.message : "配置已变化，请刷新后重试"}，当前草稿已保留`;
    return;
  }
  const saved = await manager.persist(currentSection, rows);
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
  if (!deleting.value || deleteBlockedByModelPermission.value) return;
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
    saved = await manager.persist("models", withoutSettingsRow(manager.rows("models"), target.row));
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

async function refreshConflict(): Promise<void> {
  if (await manager.refreshConflictVersion()) reloadCurrentView();
}

function reloadCurrentView(): void {
  settingsTable.value?.reload();
}

function closeEditor(): void {
  editor.value = undefined;
  clearOverlayFeedback();
}

function closeDelete(): void {
  deleting.value = undefined;
  clearOverlayFeedback();
}

function clearOverlayFeedback(): void {
  manager.error.value = "";
  manager.conflict.value = false;
}

onMounted(async () => {
  await manager.initialize();
  selectedProviderCode.value = selectedProviderAfterFilter(
    filteredProviders.value,
    selectedProviderCode.value,
  );
  const params = manager.openParams.value;
  if (
    cliEnginesReadable.value &&
    (params?.section === "cli" ||
      params?.engine === "agy" ||
      params?.engine === "codex" ||
      (!providersReadable.value && !modelsReadable.value))
  ) {
    selectionKind.value = "cli";
    if (params?.engine === "agy" || params?.engine === "codex") {
      selectedCliCode.value = params.engine;
    }
  }
});
onBeforeUnmount(manager.destroy);
</script>

<template>
  <main class="ai-settings" data-testid="ai-management-settings">
    <div v-if="manager.error.value && !editor && !deleting" class="page-error" role="alert">
      <span>{{ manager.error.value }}</span>
      <button v-if="manager.conflict.value" type="button" @click="refreshConflict">
        刷新最新版本
      </button>
      <button v-else type="button" @click="manager.error.value = ''">关闭</button>
    </div>

    <section v-if="!manager.ready.value" class="loading-state" role="status">
      <span class="loading-dot"></span>
      {{ manager.error.value ? "AI 配置加载失败" : "正在连接 AI 配置…" }}
      <button v-if="manager.error.value" class="button" type="button" @click="manager.initialize">
        重试
      </button>
    </section>

    <section v-else-if="!hasAnyReadAccess" class="empty-workspace" role="status">
      <LockKeyhole :size="32" />
      <h2>没有 AI 配置查看权限</h2>
      <p>请联系管理员为当前账号授权供应商或模型配置字段的读取权限</p>
    </section>

    <div v-else class="settings-split-workspace">
      <aside class="provider-sidebar" aria-label="AI 供应商列表">
        <header class="provider-sidebar-header">
          <div class="provider-sidebar-title">
            <ServerCog :size="16" />
            <strong>供应商</strong>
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
              <RefreshCw :size="14" />刷新
            </button>
            <button
              v-if="providersReadable"
              class="button primary compact-button"
              type="button"
              data-testid="create-provider"
              :disabled="!providersEditable || busy"
              @click="beginCreateProvider"
            >
              <Plus :size="14" />接入供应商
            </button>
          </div>
        </header>

        <label v-if="directoryEntries.length > 0" class="provider-search">
          <Search :size="14" />
          <input
            v-model.trim="providerQuery"
            type="search"
            name="providerQuery"
            placeholder="搜索供应商名称或代码…"
            aria-label="搜索供应商"
          />
        </label>

        <div v-if="directoryEntries.length === 0" class="provider-list-empty">
          <ServerCog :size="28" />
          <strong>尚未接入供应商</strong>
          <p>配置 API 协议、服务地址与受管密钥记录</p>
        </div>

        <div v-else-if="filteredProviders.length === 0" class="provider-list-empty">
          <Search :size="24" />
          <strong>未找到匹配供应商</strong>
          <p>尝试更换关键词或清空搜索条件</p>
        </div>

        <div v-else class="provider-list" role="listbox" aria-label="已接入供应商">
          <button
            v-for="entry in filteredProviders"
            :key="entry.code"
            type="button"
            role="option"
            class="provider-card"
            :class="{ active: selectionKind === 'provider' && entry.code === selectedProviderCode }"
            :aria-selected="selectionKind === 'provider' && entry.code === selectedProviderCode"
            :data-testid="`provider-item-${entry.code}`"
            @click="selectProvider(entry.code)"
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
                <span v-if="modelsReadable" class="model-count-tag tabular-nums"
                  >{{ entry.modelCount }} 模型</span
                >
              </div>
            </div>
          </button>
        </div>

        <section
          v-if="cliEnginesReadable"
          class="cli-sidebar-section"
          data-testid="cli-engine-list"
          aria-label="本机 CLI 引擎"
        >
          <header class="cli-sidebar-header">
            <div class="provider-sidebar-title">
              <Terminal :size="15" />
              <strong>本机 CLI 引擎</strong>
              <span class="count-pill tabular-nums">{{
                manager.cliEngineSettings.value.length
              }}</span>
            </div>
          </header>
          <div class="cli-sidebar-items" role="listbox" aria-label="本机 CLI 引擎列表">
            <button
              v-for="cli in manager.cliEngineSettings.value"
              :key="cli.code"
              type="button"
              role="option"
              class="provider-card"
              :class="{ active: selectionKind === 'cli' && selectedCliCode === cli.code }"
              :aria-selected="selectionKind === 'cli' && selectedCliCode === cli.code"
              :data-testid="`cli-engine-item-${cli.code}`"
              @click="selectCliEngine(cli.code)"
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
                  <span class="protocol-badge">
                    {{
                      !cli.enabled
                        ? "已停用"
                        : cliStatusMap.get(cli.code)?.available
                          ? cliStatusMap.get(cli.code)?.version || "已就绪"
                          : manager.cliProbeLoading.value
                            ? "探测中…"
                            : "未就绪"
                    }}
                  </span>
                </div>
              </div>
            </button>
          </div>
        </section>
      </aside>

      <section class="provider-detail-pane" aria-label="配置详情与模型">
        <CliEngineDetailPane
          v-if="selectionKind === 'cli' && cliEnginesReadable"
          :ai-admin="manager.client.aiAdmin"
          :busy="busy"
          :catalog="manager.cliCatalogs.value[selectedCliCode]"
          :catalog-error="manager.cliCatalogErrors.value[selectedCliCode]"
          :catalog-loading="Boolean(manager.cliCatalogLoading.value[selectedCliCode])"
          :conflict="manager.conflict.value"
          :dictionaries="dictionaries"
          :editable="cliEnginesEditable"
          :engine="selectedCliCode"
          :feedback="manager.error.value"
          :probe-captured-at="manager.cliProbe.value?.capturedAt"
          :probe-error="manager.cliProbeError.value"
          :probe-from-cache="manager.cliProbe.value?.fromCache"
          :probe-loading="manager.cliProbeLoading.value"
          :saving="manager.saving.value"
          :setting="selectedCliSetting"
          :status="cliStatusMap.get(selectedCliCode)"
          @clear-feedback="clearOverlayFeedback"
          @refresh-catalog="(force) => manager.loadCliCatalog(selectedCliCode, force)"
          @refresh-conflict="refreshConflict"
          @refresh-probe="(force) => manager.loadCliEngines(force)"
          @save-setting="saveCliEngineSetting"
        />

        <div v-else-if="!selectedEntry" class="empty-workspace" role="status">
          <Bot :size="32" />
          <h2>{{ directoryEntries.length === 0 ? "先接入一个 AI 供应商" : "选择左侧供应商" }}</h2>
          <p>
            {{
              directoryEntries.length === 0
                ? "接入供应商后，即可在此处集中管理该供应商下的逻辑模型、能力标签与计费规则"
                : "在左侧列表中点选供应商，查看并维护该供应商关联的模型"
            }}
          </p>
          <div class="empty-workspace-actions">
            <button class="button" type="button" :disabled="busy" @click="refresh">
              <RefreshCw :size="14" />刷新
            </button>
            <button
              v-if="providersReadable && directoryEntries.length === 0"
              class="button primary"
              type="button"
              :disabled="!providersEditable || busy"
              @click="beginCreateProvider"
            >
              <Plus :size="14" />接入供应商
            </button>
          </div>
        </div>

        <template v-else>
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
                  <span class="protocol-badge">{{ protocolLabel(selectedProvider.protocol) }}</span>
                  <span class="summary-meta-item">
                    <Link2 :size="14" />
                    <span class="summary-url">{{ selectedProvider.baseUrl }}</span>
                  </span>
                  <span
                    class="summary-meta-item"
                    :class="selectedProvider.secretReference ? 'status-positive' : 'status-muted'"
                  >
                    <KeyRound :size="14" />
                    <span>{{
                      selectedProvider.secretReference
                        ? `凭据：${selectedProvider.secretReference}`
                        : "未配置凭据"
                    }}</span>
                  </span>
                  <span class="summary-meta-item tabular-nums">
                    <Clock3 :size="14" />
                    <span>超时 {{ selectedProvider.timeoutSeconds }}s</span>
                  </span>
                </div>
                <div v-else class="provider-summary-meta">
                  <span class="status-muted">当前账号未授权查看供应商详情字段，仅展示归属模型</span>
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
                <Pencil :size="14" />{{ providersEditable ? "编辑供应商" : "查看供应商" }}
              </button>
              <button
                class="button danger-outline"
                type="button"
                data-testid="delete-selected-provider"
                :disabled="!providersEditable || busy"
                @click="beginDeleteProvider(selectedProvider)"
              >
                <Trash2 :size="14" />删除供应商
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

          <section v-else class="empty-workspace" role="status">
            <LockKeyhole :size="28" />
            <h2>没有模型目录查看权限</h2>
            <p>当前账号仅具备供应商查看权限，如需管理模型请联系管理员授权 models 字段</p>
          </section>
        </template>
      </section>
    </div>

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
      :conflict="manager.conflict.value"
      :feedback="manager.error.value"
      :provider-secret-records="manager.providerSecretRecords.value"
      :provider-secret-records-error="manager.providerSecretRecordsError.value"
      :provider-secret-records-loading="manager.providerSecretRecordsLoading.value"
      @cancel="closeEditor"
      @save="save"
      @refresh-conflict="refreshConflict"
      @refresh-provider-secret-records="manager.loadProviderSecretRecords"
    />

    <FormModal
      :open="Boolean(deleting)"
      :busy="manager.saving.value"
      :maximizable="false"
      :title="`删除${deleting?.section === 'models' ? '模型' : '供应商'}`"
      confirm-text="删除"
      :confirm-disabled="deleteBlockedByModelPermission"
      :show-reset="false"
      @cancel="closeDelete"
      @confirm="remove"
    >
      <div class="delete-confirmation">
        <div v-if="manager.error.value" class="save-feedback" role="alert">
          <span>{{ manager.error.value }}</span>
          <button
            v-if="manager.conflict.value"
            class="button"
            type="button"
            :disabled="manager.saving.value"
            @click="refreshConflict"
          >
            刷新最新版本
          </button>
        </div>
        <strong>确认删除“{{ deleting ? identity(deleting.row) : "" }}”吗？</strong>
        <p v-if="deleteBlockedByModelPermission" class="form-error">
          该供应商下仍登记有
          {{ deletingDependentModels.length }}
          个模型，且当前账号没有模型编辑权限，请先移除关联模型或申请权限。
        </p>
        <p v-else-if="deletingDependentModels.length > 0">
          该供应商下已登记
          {{ deletingDependentModels.length }}
          个模型，确认删除将一并移除这些模型并立即更新运行时配置。
        </p>
        <p v-else>保存后立即影响运行时配置，请先确认没有仍在使用的调用方引用。</p>
      </div>
    </FormModal>
  </main>
</template>
