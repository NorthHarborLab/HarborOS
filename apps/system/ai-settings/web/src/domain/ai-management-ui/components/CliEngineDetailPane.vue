<script setup lang="ts">
import { names } from "../runtime/profile";
import type {
  AppFeedbackController,
  DesktopAiCliCatalog,
  DesktopAiCliEngineCode,
  DesktopAiCliEngineSetting,
  DesktopAiCliEngineStatus,
  DesktopAiCliExtensionCatalog,
  DesktopAiCliExtensionItem,
  DesktopAiCliExtensionKind,
  DesktopAiClient,
} from "@mistyberry/desktop-sdk";
import AppLoadingState from "@mistyberry/desktop-sdk/ui/AppLoadingState.vue";
import EmptyState from "@mistyberry/desktop-sdk/ui/EmptyState.vue";
import EnumTag from "@mistyberry/desktop-sdk/ui/EnumTag.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import {
  Cpu,
  FolderCode,
  Gauge,
  Pencil,
  Plug,
  Puzzle,
  RefreshCw,
  ShieldCheck,
  Terminal,
  Webhook,
} from "lucide-vue-next";
import { computed, reactive, ref, watch } from "vue";
import type { connectAi } from "../api";
import { validateCliEngineSetting } from "../definitions/settingsPayload";
import { formatChinaTime } from "../definitions/time";
import { t } from "../i18n";

const props = defineProps<{
  aiAdmin: DesktopAiClient;
  busy: boolean;
  catalog?: DesktopAiCliCatalog;
  catalogLoading: boolean;
  dictionaries: ReturnType<typeof connectAi>["enumDictionaries"];
  editable: boolean;
  engine: DesktopAiCliEngineCode;
  feedback: AppFeedbackController;
  probeCapturedAt?: string;
  probeFromCache?: boolean;
  probeLoading: boolean;
  saveSetting: (next: DesktopAiCliEngineSetting) => Promise<boolean>;
  saving: boolean;
  setting: DesktopAiCliEngineSetting;
  status?: DesktopAiCliEngineStatus;
}>();

const emit = defineEmits<{
  refreshCatalog: [refresh: boolean];
  refreshProbe: [refresh: boolean, notifySuccess?: boolean];
}>();

const extensionTabs = computed<
  readonly {
    icon: typeof Plug;
    kind: DesktopAiCliExtensionKind;
    label: string;
  }[]
>(() => [
  { kind: "mcp", label: t("cliExtTabMcp"), icon: Plug },
  { kind: "plugin", label: t("cliExtTabPlugin"), icon: Puzzle },
  { kind: "hook", label: t("cliExtTabHook"), icon: Webhook },
]);

const activeExtensionKind = ref<DesktopAiCliExtensionKind>("mcp");
const extensionCatalog = ref<DesktopAiCliExtensionCatalog>();
const extensionLoading = ref(false);

const configOpen = ref(false);
const configSnapshot = ref<DesktopAiCliEngineSetting>({
  code: "agy",
  displayName: "",
  enabled: true,
  executablePath: null,
});
const configDraft = reactive({
  displayName: "",
  enabled: true,
  executablePath: "",
});

interface PendingExtensionAction {
  enabled?: boolean;
  kind: DesktopAiCliExtensionKind;
  mode: "change" | "lifecycle";
  name: string;
  operation?: "install" | "remove";
  reviewId: string;
}

const pendingAction = ref<PendingExtensionAction>();
const actionBusy = ref(false);

const engineIcon = computed(() => (props.engine === "agy" ? Terminal : Cpu));
const displayTitle = computed(
  () => props.setting.displayName?.trim() || props.status?.displayName || names[props.engine],
);
const availabilityBadge = computed(() => {
  if (!props.setting.enabled) {
    return { label: t("cliDisabled"), tone: "muted" };
  }
  if (!props.status?.available) {
    return { label: t("cliBinaryMissing"), tone: "warning" };
  }
  if (props.catalog?.loginRequired) {
    return { label: t("cliLoginRequiredBadge"), tone: "warning" };
  }
  return { label: t("cliReady"), tone: "positive" };
});
const capturedLabel = computed(() => {
  const timestamp = props.catalog?.capturedAt ?? props.probeCapturedAt;
  if (!timestamp) return t("cliNotSampled");
  const source =
    (props.catalog?.fromCache ?? props.probeFromCache) ? t("cliDailyCache") : t("cliLiveSample");
  return `${source} · ${formatChinaTime(timestamp)}`;
});
const extensionItems = computed(() => extensionCatalog.value?.items ?? []);

const pendingModalTitle = computed(() => {
  if (pendingAction.value?.mode === "lifecycle") {
    return pendingAction.value.operation === "install"
      ? t("cliConfirmInstallTitle")
      : t("cliConfirmRemoveTitle");
  }
  return pendingAction.value?.enabled ? t("cliConfirmEnableTitle") : t("cliConfirmDisableTitle");
});

const pendingActionSummary = computed(() => {
  const current = pendingAction.value;
  if (!current) return "";
  const params = {
    engine: displayTitle.value,
    kind: current.kind.toUpperCase(),
    name: current.name,
  };
  if (current.mode === "lifecycle") {
    return current.operation === "install"
      ? t("cliPendingInstallSummary", params)
      : t("cliPendingRemoveSummary", params);
  }
  return current.enabled
    ? t("cliPendingEnableSummary", params)
    : t("cliPendingDisableSummary", params);
});

const canListExtensions = computed(() => props.engine === "agy" || props.engine === "codex");
async function loadExtensions(): Promise<void> {
  if (!canListExtensions.value) {
    extensionCatalog.value = undefined;
    return;
  }
  extensionLoading.value = true;
  try {
    extensionCatalog.value = await props.aiAdmin.cliExtensions(
      props.engine,
      activeExtensionKind.value,
    );
  } catch (err) {
    extensionCatalog.value = undefined;
    await props.feedback.notifyError(err, t("loadCliExtensionsFailed"));
  } finally {
    extensionLoading.value = false;
  }
}

watch(
  () => props.engine,
  () => {
    emit("refreshCatalog", false);
    void loadExtensions();
  },
  { immediate: true },
);

watch(activeExtensionKind, () => {
  void loadExtensions();
});

function openConfigModal(): void {
  const snapshot: DesktopAiCliEngineSetting = {
    code: props.engine,
    displayName: displayTitle.value,
    enabled: props.setting.enabled,
    executablePath: props.setting.executablePath ?? null,
  };
  configSnapshot.value = snapshot;
  applyConfigSnapshot(snapshot);
  configOpen.value = true;
}

function applyConfigSnapshot(snapshot: DesktopAiCliEngineSetting): void {
  configDraft.displayName = snapshot.displayName ?? "";
  configDraft.enabled = snapshot.enabled;
  configDraft.executablePath = snapshot.executablePath ?? "";
}

function resetConfigModal(): void {
  applyConfigSnapshot(configSnapshot.value);
}

function closeConfigModal(): void {
  if (props.saving) return;
  configOpen.value = false;
}

async function submitConfigModal(): Promise<void> {
  if (!props.editable || props.saving) return;
  const candidate: DesktopAiCliEngineSetting = {
    code: props.engine,
    displayName: configDraft.displayName.trim() || null,
    enabled: configDraft.enabled,
    executablePath: configDraft.executablePath.trim() || null,
  };
  const errors = validateCliEngineSetting(candidate);
  if (errors.length > 0) {
    await props.feedback.tip.error(errors[0]!);
    return;
  }
  const saved = await props.saveSetting(candidate);
  if (saved) {
    configOpen.value = false;
  }
}

async function forceReprobe(): Promise<void> {
  emit("refreshProbe", true, true);
  emit("refreshCatalog", true);
  await loadExtensions();
}

function quotaTone(percent: number): "danger" | "warning" | "positive" {
  if (percent <= 10) return "danger";
  if (percent <= 25) return "warning";
  return "positive";
}

function clampPercent(percent: number): number {
  if (!Number.isFinite(percent)) return 0;
  return Math.max(0, Math.min(100, percent));
}

async function beginToggleExtension(item: DesktopAiCliExtensionItem): Promise<void> {
  if (!props.editable || actionBusy.value) return;
  actionBusy.value = true;
  try {
    const preview = await props.aiAdmin.changeCliExtension(
      props.engine,
      activeExtensionKind.value,
      {
        name: item.name,
        enabled: !item.enabled,
        reviewId: null,
      },
    );
    if (!preview.reviewId) {
      throw new Error(t("missingExtensionReviewId"));
    }
    pendingAction.value = {
      mode: "change",
      kind: activeExtensionKind.value,
      name: preview.name,
      enabled: preview.enabled,
      reviewId: preview.reviewId,
    };
  } catch (err) {
    await props.feedback.notifyError(err, t("cliExtensionActionFailed"));
  } finally {
    actionBusy.value = false;
  }
}

async function beginLifecycleExtension(item: DesktopAiCliExtensionItem): Promise<void> {
  if (
    !props.editable ||
    actionBusy.value ||
    !item.lifecycle ||
    activeExtensionKind.value === "hook"
  ) {
    return;
  }
  actionBusy.value = true;
  try {
    const preview = await props.aiAdmin.cliExtensionLifecycle(
      props.engine,
      activeExtensionKind.value,
      {
        name: item.name,
        operation: item.lifecycle,
        reviewId: null,
      },
    );
    if (!preview.reviewId) {
      throw new Error(t("missingLifecycleReviewId"));
    }
    pendingAction.value = {
      mode: "lifecycle",
      kind: activeExtensionKind.value,
      name: preview.name,
      operation: preview.operation,
      reviewId: preview.reviewId,
    };
  } catch (err) {
    await props.feedback.notifyError(err, t("cliExtensionActionFailed"));
  } finally {
    actionBusy.value = false;
  }
}

async function confirmExtensionAction(): Promise<void> {
  const current = pendingAction.value;
  if (!current || actionBusy.value) return;
  actionBusy.value = true;
  try {
    if (current.mode === "change") {
      await props.aiAdmin.changeCliExtension(props.engine, current.kind, {
        name: current.name,
        enabled: Boolean(current.enabled),
        reviewId: current.reviewId,
      });
    } else if (current.kind !== "hook" && current.operation) {
      await props.aiAdmin.cliExtensionLifecycle(props.engine, current.kind, {
        name: current.name,
        operation: current.operation,
        reviewId: current.reviewId,
      });
    }
    pendingAction.value = undefined;
    await props.feedback.tip.success(t("cliExtensionActionSucceeded"));
    await loadExtensions();
    emit("refreshCatalog", true);
  } catch (err) {
    await props.feedback.notifyError(err, t("cliExtensionActionFailed"));
  } finally {
    actionBusy.value = false;
  }
}

function closeExtensionModal(): void {
  if (actionBusy.value) return;
  pendingAction.value = undefined;
}
</script>

<template>
  <div class="cli-detail-pane" data-testid="selected-cli-pane">
    <header class="provider-summary-bar" data-testid="selected-cli-header">
      <div class="provider-summary-main">
        <span class="provider-summary-icon" aria-hidden="true">
          <component :is="engineIcon" :size="16" />
        </span>
        <div class="provider-summary-copy">
          <div class="provider-summary-title-line">
            <h2>{{ displayTitle }}</h2>
            <code>{{ engine }}</code>
            <EnumTag
              :dictionaries="dictionaries"
              dictionary="enum.activation-state"
              :value="setting.enabled"
            />
            <span class="cli-state-pill" :data-tone="availabilityBadge.tone">
              {{ availabilityBadge.label }}
            </span>
          </div>
          <div class="provider-summary-meta">
            <span class="summary-meta-item">
              <FolderCode :size="14" />
              <code>{{
                status?.executablePath || setting.executablePath || t("cliAutoDetectPath")
              }}</code>
            </span>
            <span v-if="status?.version" class="summary-meta-item">
              <span>{{ t("cliVersionLabel", { version: status.version }) }}</span>
            </span>
            <span class="summary-meta-item tabular-nums">
              <span>{{ capturedLabel }}</span>
            </span>
          </div>
        </div>
      </div>

      <div class="provider-summary-actions">
        <button
          class="button"
          type="button"
          data-testid="cli-probe-refresh"
          :disabled="busy || probeLoading || catalogLoading"
          @click="forceReprobe"
        >
          <RefreshCw :size="14" :class="{ spinning: probeLoading || catalogLoading }" />{{
            t("cliReprobe")
          }}
        </button>
        <button
          class="button primary"
          type="button"
          data-testid="cli-edit-setting"
          :disabled="busy"
          @click="openConfigModal"
        >
          <Pencil :size="14" />{{ editable ? t("cliConfigureEngine") : t("cliViewConfig") }}
        </button>
      </div>
    </header>

    <div class="cli-detail-scroll">
      <section class="cli-card" aria-labelledby="cli-catalog-heading">
        <header class="cli-card-header">
          <div class="cli-card-title">
            <Gauge :size="16" />
            <h3 id="cli-catalog-heading">{{ t("cliCatalogHeading") }}</h3>
          </div>
          <div class="cli-meta-badges">
            <span v-if="catalog?.protocol" class="protocol-badge">{{
              t("cliProtocolBadge", { protocol: catalog.protocol.toUpperCase() })
            }}</span>
            <span v-if="catalog?.accountType" class="protocol-badge">{{
              t("cliSubscriptionBadge", { accountType: catalog.accountType })
            }}</span>
          </div>
        </header>

        <AppLoadingState
          v-if="catalogLoading && !catalog"
          size="sm"
          :text="t('loadingCliCatalog')"
        />

        <div v-else-if="catalog" class="cli-subgrid">
          <div class="cli-subpanel">
            <div class="cli-subpanel-title">
              <strong>{{ t("cliQuotaHeading") }}</strong>
              <span class="muted tabular-nums">{{
                t("itemCount", { count: catalog.quotas.length })
              }}</span>
            </div>
            <div v-if="catalog.quotas.length === 0" class="cli-muted-box">
              {{ catalog.loginRequired ? t("cliLoginRequiredHint") : t("cliNoQuotaReported") }}
            </div>
            <div v-else class="cli-quota-list" data-testid="cli-quota-list">
              <div v-for="quota in catalog.quotas" :key="quota.label" class="cli-quota-row">
                <div class="cli-quota-top">
                  <span class="cli-quota-label">{{ quota.label }}</span>
                  <strong class="tabular-nums"
                    >{{ clampPercent(quota.remainingPercent).toFixed(1) }}%</strong
                  >
                </div>
                <div class="cli-quota-track" role="progressbar">
                  <div
                    class="cli-quota-fill"
                    :data-tone="quotaTone(quota.remainingPercent)"
                    :style="{ width: `${clampPercent(quota.remainingPercent)}%` }"
                  />
                </div>
                <small v-if="quota.resetsAt" class="muted tabular-nums">{{
                  t("cliQuotaResetAt", { time: formatChinaTime(quota.resetsAt) })
                }}</small>
              </div>
            </div>
          </div>

          <div class="cli-subpanel">
            <div class="cli-subpanel-title">
              <strong>{{ t("cliDiscoveredModelsHeading") }}</strong>
              <span class="muted tabular-nums">{{
                t("cliModelCountLabel", { count: catalog.models.length })
              }}</span>
            </div>
            <div v-if="catalog.modes.length > 0" class="cli-chip-row">
              <span class="muted">{{ t("cliExecutionModesLabel") }}</span>
              <code v-for="mode in catalog.modes" :key="mode" class="cli-chip">{{ mode }}</code>
            </div>
            <div v-if="catalog.models.length === 0" class="cli-muted-box">
              {{ t("cliNoModelsDiscovered") }}
            </div>
            <div v-else class="cli-model-list" data-testid="cli-model-list">
              <article v-for="model in catalog.models" :key="model.id" class="cli-model-item">
                <div class="cli-model-head">
                  <strong>{{ model.displayName || model.id }}</strong>
                  <code>{{ model.id }}</code>
                  <span v-if="model.isDefault" class="protocol-badge">{{
                    t("cliDefaultBadge")
                  }}</span>
                </div>
                <div class="cli-chip-row">
                  <span v-for="effort in model.efforts" :key="effort" class="cli-mini-tag">
                    {{ effort }}
                  </span>
                  <span v-for="mod in model.inputModalities ?? []" :key="mod" class="cli-mini-tag">
                    {{ mod }}
                  </span>
                </div>
              </article>
            </div>
          </div>
        </div>
      </section>

      <section v-if="canListExtensions" class="cli-card" aria-labelledby="cli-extensions-heading">
        <header class="cli-card-header">
          <div class="cli-card-title">
            <ShieldCheck :size="16" />
            <h3 id="cli-extensions-heading">{{ t("cliExtensionsHeading") }}</h3>
          </div>
          <div class="cli-ext-tabs" role="tablist" :aria-label="t('cliExtensionTabsAria')">
            <button
              v-for="tab in extensionTabs"
              :key="tab.kind"
              type="button"
              role="tab"
              class="cli-ext-tab"
              :class="{ active: activeExtensionKind === tab.kind }"
              :aria-selected="activeExtensionKind === tab.kind"
              :data-testid="`cli-ext-tab-${tab.kind}`"
              @click="activeExtensionKind = tab.kind"
            >
              <component :is="tab.icon" :size="14" />
              <span>{{ tab.label }}</span>
            </button>
          </div>
        </header>

        <p class="cli-card-desc">{{ t("cliExtensionsDesc") }}</p>

        <AppLoadingState v-if="extensionLoading" size="sm" :text="t('loadingCliExtensions')" />
        <EmptyState
          v-else-if="extensionItems.length === 0"
          compact
          icon="lucide:puzzle"
          :title="t('noCliExtensionsTitle')"
        />
        <div v-else class="cli-ext-table-wrap" data-testid="cli-extensions-list">
          <table class="cli-ext-table">
            <thead>
              <tr>
                <th>{{ t("cliExtColName") }}</th>
                <th>{{ t("cliExtColType") }}</th>
                <th>{{ t("cliExtColStatus") }}</th>
                <th>{{ t("cliExtColActions") }}</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="item in extensionItems" :key="item.name">
                <td>
                  <code>{{ item.name }}</code>
                </td>
                <td>
                  <span>{{ item.transport }}</span>
                  <small v-if="item.hook" class="muted">
                    · {{ item.hook.eventName }} ({{ item.hook.source }} /
                    {{ item.hook.trustStatus }})
                  </small>
                </td>
                <td>
                  <EnumTag
                    :dictionaries="dictionaries"
                    dictionary="enum.activation-state"
                    :value="item.enabled"
                  />
                </td>
                <td>
                  <div class="table-row-actions">
                    <button
                      v-if="editable && item.manageable !== false"
                      type="button"
                      class="table-row-action"
                      :disabled="actionBusy"
                      @click="beginToggleExtension(item)"
                    >
                      {{ item.enabled ? t("cliDisableAction") : t("cliEnableAction") }}
                    </button>
                    <button
                      v-if="editable && activeExtensionKind !== 'hook' && item.lifecycle"
                      type="button"
                      class="table-row-action"
                      :class="{ danger: item.lifecycle === 'remove' }"
                      :disabled="actionBusy"
                      @click="beginLifecycleExtension(item)"
                    >
                      {{
                        item.lifecycle === "install" ? t("cliInstallAction") : t("cliRemoveAction")
                      }}
                    </button>
                    <span
                      v-if="!editable || (item.manageable === false && !item.lifecycle)"
                      class="muted"
                      >{{ t("readOnlyLabel") }}</span
                    >
                  </div>
                </td>
              </tr>
            </tbody>
          </table>
        </div>
      </section>
    </div>

    <FormModal
      :open="configOpen"
      :busy="saving"
      :busy-text="t('processingBusy')"
      :maximizable="false"
      :title="
        editable
          ? t('cliConfigModalEditTitle', { title: displayTitle })
          : t('cliConfigModalViewTitle', { title: displayTitle })
      "
      :confirm-text="editable ? t('cliSaveConfig') : t('closeAction')"
      :show-reset="editable"
      @cancel="closeConfigModal"
      @reset="resetConfigModal"
      @confirm="editable ? submitConfigModal() : closeConfigModal()"
    >
      <div class="cli-config-form">
        <label class="field">
          <span>{{ t("cliFieldCode") }}</span>
          <input :value="engine" name="code" type="text" disabled />
        </label>

        <label class="field">
          <span>{{ t("cliFieldDisplayName") }}</span>
          <input
            v-model="configDraft.displayName"
            name="displayName"
            type="text"
            maxlength="80"
            :disabled="!editable || saving"
            :placeholder="t('cliDisplayNamePlaceholder')"
          />
        </label>

        <label class="field">
          <span>{{ t("cliFieldExecutablePath") }}</span>
          <input
            v-model="configDraft.executablePath"
            name="executablePath"
            type="text"
            maxlength="1024"
            :disabled="!editable || saving"
            :placeholder="t('cliExecutablePathPlaceholder')"
          />
          <small class="muted">{{ t("cliExecutablePathHint") }}</small>
        </label>

        <label class="cli-switch-row">
          <input
            v-model="configDraft.enabled"
            class="switch"
            name="enabled"
            type="checkbox"
            :disabled="!editable || saving"
          />
          <span>{{ t("cliEnableSwitchLabel") }}</span>
        </label>
      </div>
    </FormModal>

    <FormModal
      :open="Boolean(pendingAction)"
      :busy="actionBusy"
      :busy-text="t('processingBusy')"
      :maximizable="false"
      :title="pendingModalTitle"
      :confirm-text="t('cliConfirmExecute')"
      :show-reset="false"
      @cancel="closeExtensionModal"
      @confirm="confirmExtensionAction"
    >
      <div v-if="pendingAction" class="delete-confirmation">
        <strong>{{ pendingActionSummary }}</strong>
        <p class="muted">
          {{ t("cliReviewTicketPrefix") }}<code>{{ pendingAction.reviewId }}</code
          >{{ t("cliReviewTicketSuffix") }}
        </p>
      </div>
    </FormModal>
  </div>
</template>
