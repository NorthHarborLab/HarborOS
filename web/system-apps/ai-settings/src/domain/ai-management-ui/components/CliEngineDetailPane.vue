<script setup lang="ts">
import type {
  DesktopAiCliCatalog,
  DesktopAiCliEngineCode,
  DesktopAiCliEngineSetting,
  DesktopAiCliEngineStatus,
  DesktopAiCliExtensionCatalog,
  DesktopAiCliExtensionItem,
  DesktopAiCliExtensionKind,
  DesktopAiClient,
} from "@mistyberry/desktop-sdk";
import EnumTag from "@mistyberry/desktop-sdk/ui/EnumTag.vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type { connectAi } from "../api";
import {
  AlertTriangle,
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
import { errorMessage } from "../api";
import { validateCliEngineSetting } from "../definitions/settingsPayload";
import { formatChinaTime } from "../definitions/time";

const props = defineProps<{
  aiAdmin: DesktopAiClient;
  busy: boolean;
  catalog?: DesktopAiCliCatalog;
  catalogError?: string;
  catalogLoading: boolean;
  conflict: boolean;
  dictionaries: ReturnType<typeof connectAi>["enumDictionaries"];
  editable: boolean;
  engine: DesktopAiCliEngineCode;
  feedback: string;
  probeCapturedAt?: string;
  probeError?: string;
  probeFromCache?: boolean;
  probeLoading: boolean;
  saving: boolean;
  setting: DesktopAiCliEngineSetting;
  status?: DesktopAiCliEngineStatus;
}>();

const emit = defineEmits<{
  clearFeedback: [];
  refreshCatalog: [refresh: boolean];
  refreshConflict: [];
  refreshProbe: [refresh: boolean];
  saveSetting: [next: DesktopAiCliEngineSetting];
}>();

const extensionTabs: readonly {
  icon: typeof Plug;
  kind: DesktopAiCliExtensionKind;
  label: string;
}[] = [
  { kind: "mcp", label: "MCP 服务", icon: Plug },
  { kind: "plugin", label: "CLI 插件", icon: Puzzle },
  { kind: "hook", label: "生命周期钩子", icon: Webhook },
];

const activeExtensionKind = ref<DesktopAiCliExtensionKind>("mcp");
const extensionCatalog = ref<DesktopAiCliExtensionCatalog>();
const extensionLoading = ref(false);
const extensionError = ref("");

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
const configFormErrors = ref<string[]>([]);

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
const actionError = ref("");

const engineIcon = computed(() => (props.engine === "agy" ? Terminal : Cpu));
const displayTitle = computed(
  () =>
    props.setting.displayName?.trim() ||
    props.status?.displayName ||
    (props.engine === "agy" ? "Antigravity CLI" : "Codex CLI"),
);
const availabilityBadge = computed(() => {
  if (!props.setting.enabled) {
    return { label: "已停用", tone: "muted" };
  }
  if (!props.status?.available) {
    return { label: "未探测到二进制", tone: "warning" };
  }
  if (props.catalog?.loginRequired) {
    return { label: "需宿主机登录", tone: "warning" };
  }
  return { label: "已就绪", tone: "positive" };
});
const capturedLabel = computed(() => {
  const timestamp = props.catalog?.capturedAt ?? props.probeCapturedAt;
  if (!timestamp) return "尚未采样";
  const source = (props.catalog?.fromCache ?? props.probeFromCache) ? "当日缓存" : "实时采样";
  return `${source} · ${formatChinaTime(timestamp)}`;
});
const extensionItems = computed(() => extensionCatalog.value?.items ?? []);

async function loadExtensions(): Promise<void> {
  extensionLoading.value = true;
  extensionError.value = "";
  try {
    extensionCatalog.value = await props.aiAdmin.cliExtensions(
      props.engine,
      activeExtensionKind.value,
    );
  } catch (err) {
    extensionCatalog.value = undefined;
    extensionError.value = errorMessage(err);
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
  emit("clearFeedback");
  const snapshot: DesktopAiCliEngineSetting = {
    code: props.engine,
    displayName: displayTitle.value,
    enabled: props.setting.enabled,
    executablePath: props.setting.executablePath ?? null,
  };
  configSnapshot.value = snapshot;
  applyConfigSnapshot(snapshot);
  configFormErrors.value = [];
  configOpen.value = true;
}

function applyConfigSnapshot(snapshot: DesktopAiCliEngineSetting): void {
  configDraft.displayName = snapshot.displayName ?? "";
  configDraft.enabled = snapshot.enabled;
  configDraft.executablePath = snapshot.executablePath ?? "";
  configFormErrors.value = [];
}

function resetConfigModal(): void {
  applyConfigSnapshot(configSnapshot.value);
}

function closeConfigModal(): void {
  if (props.saving) return;
  configOpen.value = false;
  configFormErrors.value = [];
  emit("clearFeedback");
}

function submitConfigModal(): void {
  if (!props.editable || props.saving) return;
  const candidate: DesktopAiCliEngineSetting = {
    code: props.engine,
    displayName: configDraft.displayName.trim() || null,
    enabled: configDraft.enabled,
    executablePath: configDraft.executablePath.trim() || null,
  };
  const errors = validateCliEngineSetting(candidate);
  configFormErrors.value = errors;
  if (errors.length > 0) return;
  emit("saveSetting", candidate);
}

watch(
  () => props.saving,
  (isSaving, wasSaving) => {
    if (wasSaving && !isSaving && configOpen.value && !props.feedback && !props.conflict) {
      configOpen.value = false;
    }
  },
);

async function forceReprobe(): Promise<void> {
  emit("refreshProbe", true);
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
  actionError.value = "";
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
      throw new Error("未收到一次性预览确认码，请刷新后重试");
    }
    pendingAction.value = {
      mode: "change",
      kind: activeExtensionKind.value,
      name: preview.name,
      enabled: preview.enabled,
      reviewId: preview.reviewId,
    };
  } catch (err) {
    extensionError.value = errorMessage(err);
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
  actionError.value = "";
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
      throw new Error("未收到生命周期预览确认码，请刷新后重试");
    }
    pendingAction.value = {
      mode: "lifecycle",
      kind: activeExtensionKind.value,
      name: preview.name,
      operation: preview.operation,
      reviewId: preview.reviewId,
    };
  } catch (err) {
    extensionError.value = errorMessage(err);
  } finally {
    actionBusy.value = false;
  }
}

async function confirmExtensionAction(): Promise<void> {
  const current = pendingAction.value;
  if (!current || actionBusy.value) return;
  actionBusy.value = true;
  actionError.value = "";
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
    await loadExtensions();
    emit("refreshCatalog", true);
  } catch (err) {
    actionError.value = errorMessage(err);
  } finally {
    actionBusy.value = false;
  }
}

function closeExtensionModal(): void {
  if (actionBusy.value) return;
  pendingAction.value = undefined;
  actionError.value = "";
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
                status?.executablePath || setting.executablePath || "自动探测系统与用户路径"
              }}</code>
            </span>
            <span v-if="status?.version" class="summary-meta-item">
              <span>版本 {{ status.version }}</span>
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
          <RefreshCw :size="14" :class="{ spinning: probeLoading || catalogLoading }" />重新探测
        </button>
        <button
          class="button primary"
          type="button"
          data-testid="cli-edit-setting"
          :disabled="busy"
          @click="openConfigModal"
        >
          <Pencil :size="14" />{{ editable ? "配置引擎" : "查看配置" }}
        </button>
      </div>
    </header>

    <div class="cli-detail-scroll">
      <div v-if="probeError || catalogError" class="cli-alert-banner" role="alert">
        <AlertTriangle :size="16" />
        <span>{{ catalogError || probeError }}</span>
      </div>

      <section class="cli-card" aria-labelledby="cli-catalog-heading">
        <header class="cli-card-header">
          <div class="cli-card-title">
            <Gauge :size="16" />
            <h3 id="cli-catalog-heading">账号状态、订阅余量与模型目录</h3>
          </div>
          <div class="cli-meta-badges">
            <span v-if="catalog?.protocol" class="protocol-badge"
              >协议 {{ catalog.protocol.toUpperCase() }}</span
            >
            <span v-if="catalog?.accountType" class="protocol-badge"
              >订阅 {{ catalog.accountType }}</span
            >
          </div>
        </header>

        <div v-if="catalogLoading && !catalog" class="cli-card-empty" role="status">
          正在读取本机 CLI 模型目录与配额快照…
        </div>

        <template v-else-if="catalog">
          <div
            v-if="catalog.warnings.length > 0"
            class="cli-warning-list"
            role="status"
            data-testid="cli-catalog-warnings"
          >
            <p v-for="(warning, idx) in catalog.warnings" :key="idx">{{ warning }}</p>
          </div>

          <div class="cli-subgrid">
            <div class="cli-subpanel">
              <div class="cli-subpanel-title">
                <strong>订阅额度窗口</strong>
                <span class="muted tabular-nums">{{ catalog.quotas.length }} 项</span>
              </div>
              <div v-if="catalog.quotas.length === 0" class="cli-muted-box">
                {{
                  catalog.loginRequired
                    ? "当前宿主机账号尚未登录该 CLI，完成后点击“重新探测”即可同步额度"
                    : "当前引擎或订阅层级未上报额度窗口"
                }}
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
                  <small v-if="quota.resetsAt" class="muted tabular-nums"
                    >重置：{{ formatChinaTime(quota.resetsAt) }}</small
                  >
                </div>
              </div>
            </div>

            <div class="cli-subpanel">
              <div class="cli-subpanel-title">
                <strong>已发现模型与执行模式</strong>
                <span class="muted tabular-nums">{{ catalog.models.length }} 个模型</span>
              </div>
              <div v-if="catalog.modes.length > 0" class="cli-chip-row">
                <span class="muted">执行模式：</span>
                <code v-for="mode in catalog.modes" :key="mode" class="cli-chip">{{ mode }}</code>
              </div>
              <div v-if="catalog.models.length === 0" class="cli-muted-box">
                暂未发现可选模型，请确认本机已安装且已完成账号登录
              </div>
              <div v-else class="cli-model-list" data-testid="cli-model-list">
                <article v-for="model in catalog.models" :key="model.id" class="cli-model-item">
                  <div class="cli-model-head">
                    <strong>{{ model.displayName || model.id }}</strong>
                    <code>{{ model.id }}</code>
                    <span v-if="model.isDefault" class="protocol-badge">默认</span>
                  </div>
                  <div class="cli-chip-row">
                    <span v-for="effort in model.efforts" :key="effort" class="cli-mini-tag">
                      {{ effort }}
                    </span>
                    <span
                      v-for="mod in model.inputModalities ?? []"
                      :key="mod"
                      class="cli-mini-tag"
                    >
                      {{ mod }}
                    </span>
                  </div>
                </article>
              </div>
            </div>
          </div>
        </template>
      </section>

      <section class="cli-card" aria-labelledby="cli-extensions-heading">
        <header class="cli-card-header">
          <div class="cli-card-title">
            <ShieldCheck :size="16" />
            <h3 id="cli-extensions-heading">账号级 CLI 扩展管理</h3>
          </div>
          <div class="cli-ext-tabs" role="tablist" aria-label="CLI 扩展类别">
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

        <p class="cli-card-desc">
          管理当前宿主机账号下的全局 CLI MCP 服务、插件与钩子；MistyBerry Agent 与 MistyBerry Code
          通过内部协议共享此配置与当日缓存。
        </p>

        <div v-if="extensionError" class="cli-alert-banner" role="alert">
          <AlertTriangle :size="16" />
          <span>{{ extensionError }}</span>
        </div>

        <div v-if="extensionLoading" class="cli-card-empty" role="status">正在读取扩展目录…</div>
        <div v-else-if="extensionItems.length === 0" class="cli-card-empty">
          当前类别下暂无已登记的 CLI 扩展条目
        </div>
        <div v-else class="cli-ext-table-wrap" data-testid="cli-extensions-list">
          <table class="cli-ext-table">
            <thead>
              <tr>
                <th>扩展标识</th>
                <th>类型 / 来源</th>
                <th>状态</th>
                <th>操作</th>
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
                      {{ item.enabled ? "停用" : "启用" }}
                    </button>
                    <button
                      v-if="editable && activeExtensionKind !== 'hook' && item.lifecycle"
                      type="button"
                      class="table-row-action"
                      :class="{ danger: item.lifecycle === 'remove' }"
                      :disabled="actionBusy"
                      @click="beginLifecycleExtension(item)"
                    >
                      {{ item.lifecycle === "install" ? "安装" : "移除" }}
                    </button>
                    <span
                      v-if="!editable || (item.manageable === false && !item.lifecycle)"
                      class="muted"
                      >只读</span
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
      :maximizable="false"
      :title="`${editable ? '配置' : '查看'} ${displayTitle}`"
      :confirm-text="editable ? '保存配置' : '关闭'"
      :show-reset="editable"
      @cancel="closeConfigModal"
      @reset="resetConfigModal"
      @confirm="editable ? submitConfigModal() : closeConfigModal()"
    >
      <div class="cli-config-form">
        <div v-if="feedback" class="save-feedback" role="alert">
          <span>{{ feedback }}</span>
          <button
            v-if="conflict"
            class="button"
            type="button"
            :disabled="saving"
            @click="emit('refreshConflict')"
          >
            刷新最新版本
          </button>
        </div>
        <div v-if="configFormErrors.length > 0" class="save-feedback" role="alert">
          <span>{{ configFormErrors[0] }}</span>
        </div>

        <label class="field">
          <span>引擎代码</span>
          <input :value="engine" name="code" type="text" disabled />
        </label>

        <label class="field">
          <span>显示名称</span>
          <input
            v-model="configDraft.displayName"
            name="displayName"
            type="text"
            maxlength="80"
            :disabled="!editable || saving"
            placeholder="例如 Antigravity CLI"
          />
        </label>

        <label class="field">
          <span>可执行文件绝对路径覆盖（留空则自动探测）</span>
          <input
            v-model="configDraft.executablePath"
            name="executablePath"
            type="text"
            maxlength="1024"
            :disabled="!editable || saving"
            placeholder="例如 /usr/local/bin/agy"
          />
          <small class="muted"
            >留空时按宿主用户 PATH 与常见安装目录自动定位，并校验二进制归属权限</small
          >
        </label>

        <label class="cli-switch-row">
          <input
            v-model="configDraft.enabled"
            class="switch"
            name="enabled"
            type="checkbox"
            :disabled="!editable || saving"
          />
          <span>启用该本机 CLI 引擎（停用后 MistyBerry Agent 与 MistyBerry Code 将禁止调用）</span>
        </label>
      </div>
    </FormModal>

    <FormModal
      :open="Boolean(pendingAction)"
      :busy="actionBusy"
      :maximizable="false"
      :title="
        pendingAction?.mode === 'lifecycle'
          ? `确认${pendingAction.operation === 'install' ? '安装' : '移除'} CLI 扩展`
          : `确认${pendingAction?.enabled ? '启用' : '停用'} CLI 扩展`
      "
      confirm-text="确认执行"
      :show-reset="false"
      @cancel="closeExtensionModal"
      @confirm="confirmExtensionAction"
    >
      <div v-if="pendingAction" class="delete-confirmation">
        <div v-if="actionError" class="save-feedback" role="alert">
          <span>{{ actionError }}</span>
        </div>
        <strong>
          即将对 {{ displayTitle }} 的 {{ pendingAction.kind.toUpperCase() }} 扩展“{{
            pendingAction.name
          }}”执行{{
            pendingAction.mode === "lifecycle"
              ? pendingAction.operation === "install"
                ? "受控安装"
                : "移除"
              : pendingAction.enabled
                ? "启用"
                : "停用"
          }}
        </strong>
        <p class="muted">
          一次性复核凭据：<code>{{ pendingAction.reviewId }}</code
          >（5 分钟内有效，执行后自动写入审计并刷新当日 CLI 缓存）
        </p>
      </div>
    </FormModal>
  </div>
</template>
