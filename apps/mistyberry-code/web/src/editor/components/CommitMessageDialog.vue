<script setup lang="ts">
import { useAppFeedback } from "@mistyberry/desktop-sdk";
import { useEditorText } from "../workspace/layout";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { RefreshCw } from "lucide-vue-next";
import type {
  DesktopDevEngineKind,
  DesktopDevEngineCatalog,
  createDesktopClient,
} from "@mistyberry/desktop-sdk";
import { ref, shallowRef, watch, onBeforeUnmount, computed } from "vue";
import {
  commitContext,
  commitMessageRequest,
  discoverCommitCatalog,
  engineLabels,
} from "../helpers/commitMessage";
import type { CommitPreferences } from "../workspace/layout";

const COMMIT_SELECTION_STORAGE_KEY = "mistyberry.devEditor.commitModelSelection.v1";

interface SavedCommitModelSelection {
  engine?: DesktopDevEngineKind;
  models?: Partial<Record<DesktopDevEngineKind, string>>;
}

const fallbackCommitSelection = new Map<string, SavedCommitModelSelection>();

function isValidEngineKind(value: unknown): value is DesktopDevEngineKind {
  return value === "codex" || value === "agy" || value === "custom";
}

function normalizeSavedSelection(raw: unknown): SavedCommitModelSelection {
  if (!raw || typeof raw !== "object" || Array.isArray(raw)) return {};
  const record = raw as Record<string, unknown>;
  const result: SavedCommitModelSelection = {};
  if (isValidEngineKind(record.engine)) {
    result.engine = record.engine;
  }
  if (record.models && typeof record.models === "object" && !Array.isArray(record.models)) {
    const models: Partial<Record<DesktopDevEngineKind, string>> = {};
    for (const key of ["codex", "agy", "custom"] as const) {
      const value = (record.models as Record<string, unknown>)[key];
      if (typeof value === "string" && value.trim()) {
        models[key] = value.trim();
      }
    }
    result.models = models;
  }
  return result;
}

const t = useEditorText();
const props = defineProps<{
  client: ReturnType<typeof createDesktopClient>;
  workspaceId: string;
  preferences: CommitPreferences;
  all: boolean;
  draft: string;
  disabled: boolean;
}>();
const emit = defineEmits<{ apply: [message: string]; close: [] }>();
const feedback = useAppFeedback(props.client);
const api = props.client.devWorkbench;
const savedSelection = ref<SavedCommitModelSelection>(
  fallbackCommitSelection.get(COMMIT_SELECTION_STORAGE_KEY) ?? {},
);
const engine = ref<DesktopDevEngineKind>(savedSelection.value.engine ?? props.preferences.engine);
const models = shallowRef<DesktopDevEngineCatalog["models"]>([]);
const model = ref("");
const capturedAt = ref("");
const capturedLabel = computed(() => {
  if (!capturedAt.value) return "";
  const parsed = new Date(capturedAt.value);
  if (Number.isNaN(parsed.getTime())) return "";
  return `${String(parsed.getHours()).padStart(2, "0")}:${String(parsed.getMinutes()).padStart(2, "0")}`;
});
const loading = ref(true);
const busy = ref(false);
const data = shallowRef<Awaited<ReturnType<typeof commitContext>>>();
const input = computed(() =>
  data.value && model.value
    ? commitMessageRequest(engine.value, model.value, props.preferences.prompt, data.value)
    : undefined,
);
let token = 0;
let hydrated = false;
let suppressPersist = false;
const initialDraft = props.draft;

async function persistSelection(nextEngine: DesktopDevEngineKind, nextModel: string) {
  const next: SavedCommitModelSelection = {
    engine: nextEngine,
    models: {
      ...(savedSelection.value.models ?? {}),
      ...(nextModel ? { [nextEngine]: nextModel } : {}),
    },
  };
  savedSelection.value = next;
  fallbackCommitSelection.set(COMMIT_SELECTION_STORAGE_KEY, next);
  try {
    await props.client.storage.set(COMMIT_SELECTION_STORAGE_KEY, next, { ttlMs: null });
  } catch {
    // 沙箱或预览环境存储不可用时保留当前内存记忆。
  }
}

async function hydrateSelection(): Promise<void> {
  if (hydrated) return;
  hydrated = true;
  try {
    const entry = await props.client.storage.get<SavedCommitModelSelection>(
      COMMIT_SELECTION_STORAGE_KEY,
    );
    const loaded = normalizeSavedSelection(entry?.value);
    if (loaded.engine || (loaded.models && Object.keys(loaded.models).length > 0)) {
      savedSelection.value = loaded;
      fallbackCommitSelection.set(COMMIT_SELECTION_STORAGE_KEY, loaded);
      if (loaded.engine && loaded.engine !== engine.value) {
        engine.value = loaded.engine;
      }
    }
  } catch {
    // 忽略存储读取失败，回退默认配置或内存记录。
  }
}

async function read(forceRefresh = false, preferDefault = false) {
  const seq = ++token;
  loading.value = true;
  data.value = undefined;
  suppressPersist = true;
  model.value = "";
  suppressPersist = false;
  models.value = [];
  if (forceRefresh) capturedAt.value = "";
  try {
    await hydrateSelection();
    if (token !== seq) return;
    const permissions = ["read", "execute", ...(engine.value === "custom" ? ["custom"] : [])];
    const allowed = await Promise.all(
      permissions.map((p) => props.client.permissions.can("dev.session", p)),
    );
    if (!allowed.every(Boolean))
      throw Error("需要会话读取和执行权限，自定义 AI 还需要自定义模型权限");
    if (token !== seq) return;
    const [catalog, context] = await Promise.all([
      discoverCommitCatalog(api, props.workspaceId, engine.value, forceRefresh),
      commitContext(api, props.workspaceId, props.all),
    ]);
    if (token !== seq) return;
    if (
      catalog.engine !== engine.value ||
      !catalog.modes.includes("plan") ||
      !catalog.models.length
    )
      throw Error("此引擎没有可用的只读模型，请切换引擎或检查账号");
    if (engine.value === "custom" && catalog.quotas.some((q) => q.remainingPercent === 0))
      throw Error("自定义 AI 额度已用完");
    data.value = context;
    capturedAt.value = catalog.capturedAt;
    models.value = catalog.models;
    const remembered = !preferDefault ? savedSelection.value.models?.[engine.value] : undefined;
    const matchedRemembered = remembered
      ? catalog.models.find((m) => m.id === remembered)?.id
      : undefined;
    suppressPersist = true;
    model.value =
      matchedRemembered ??
      catalog.models.find((m) => m.isDefault)?.id ??
      (engine.value !== "custom" ? catalog.models[0]!.id : "");
    suppressPersist = false;
  } catch (e) {
    if (seq === token)
      void feedback.notifyError(e, t("读取模型或变更失败", "Could not load models or changes"));
  } finally {
    if (seq === token) loading.value = false;
  }
}

watch(engine, () => void read(false), { immediate: true });
watch(model, (nextModel) => {
  if (suppressPersist || !nextModel || loading.value) return;
  void persistSelection(engine.value, nextModel);
});

function reset() {
  if (engine.value === props.preferences.engine) void read(false, true);
  else engine.value = props.preferences.engine;
}

async function generate() {
  const payload = input.value;
  if (!payload || busy.value || props.disabled || loading.value) return;
  const seq = ++token;
  busy.value = true;
  const workspace = props.workspaceId;
  try {
    const fresh = await commitContext(api, workspace, props.all);
    if (seq !== token) return;
    if (JSON.stringify(fresh) !== JSON.stringify(data.value)) {
      data.value = fresh;
      throw Error("变更已更新，请重新核对发送内容");
    }
    const result = await api.draftGitCommitMessage(workspace, payload);
    if (seq !== token) return;
    if (
      props.disabled ||
      props.draft !== initialDraft ||
      JSON.stringify(await commitContext(api, workspace, props.all)) !== JSON.stringify(fresh)
    ) {
      throw Error("变更或草稿已更新，未覆盖提交说明");
    }
    if (seq !== token) return;
    void persistSelection(engine.value, model.value);
    emit("apply", result.message);
  } catch (e) {
    if (seq === token) {
      void feedback.notifyError(
        e,
        t("生成提交消息失败，请稍后重试", "Could not generate a commit message. Try again."),
      );
    }
  } finally {
    if (seq === token) {
      busy.value = false;
    }
  }
}

onBeforeUnmount(() => {
  token++;
});
</script>
<template>
  <FormModal
    class="hw-compact-modal"
    open
    :maximizable="false"
    title="生成提交消息"
    confirm-text="生成草稿"
    busy-text="生成中…"
    :busy="busy"
    :confirm-disabled="!input || loading || disabled"
    @reset="reset"
    @confirm="generate"
    @cancel="emit('close')"
  >
    <div class="hw-ai-body">
      <div class="hw-engine-field">
        <div class="hw-field-head">
          <label for="hw-commit-engine">AI 引擎</label>
        </div>
        <select id="hw-commit-engine" v-model="engine" :disabled="busy">
          <option v-for="(name, key) in engineLabels" :key="key" :value="key">{{ name }}</option>
        </select>
      </div>
      <div class="hw-model-field">
        <div class="hw-model-head">
          <label for="hw-commit-model">模型</label>
          <span v-if="capturedLabel" class="hw-model-time">探测于 {{ capturedLabel }}</span>
          <button
            type="button"
            class="button hw-refresh-btn"
            data-testid="commit-refresh-models"
            aria-label="刷新模型目录"
            :title="
              engine === 'custom'
                ? '刷新自定义 AI 模型与额度'
                : '手动刷新 MistyBerry.AI 托管的本机 CLI 模型目录（默认按日缓存）'
            "
            :disabled="loading || busy"
            @click="read(true)"
          >
            <RefreshCw :size="14" />
            <span>刷新</span>
          </button>
        </div>
        <select id="hw-commit-model" v-model="model" :disabled="loading || busy">
          <option value="" disabled>{{ loading ? "加载中…" : "请选择模型" }}</option>
          <option v-for="m in models" :key="m.id" :value="m.id">{{ m.name }}</option>
        </select>
      </div>
      <div v-if="data" class="summary">
        {{ data.scope }} · {{ data.count }} 个文件{{ data.truncated ? " · 内容已截断" : "" }}
      </div>
      <details v-if="input">
        <summary>查看将发送的提示词与差异</summary>
        <pre>{{ input.prompt }}</pre>
      </details>
      <p>
        将通过 MistyBerry.AI
        无状态推理接口草拟纯文本提交说明（不创建持久化研发会话），可能消耗额度或产生费用。请先检查敏感内容。{{
          draft ? "生成后会替换现有草稿。" : ""
        }}提交仍需手动确认。
      </p>
    </div>
  </FormModal>
</template>
<style scoped>
.hw-ai-body {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1.4fr);
  align-items: end;
  gap: 12px;
  font: 13px/1.55 var(--font-sans);
}
.hw-engine-field,
.hw-model-field {
  display: grid;
  gap: 6px;
  min-width: 0;
}
.hw-field-head,
.hw-model-head {
  display: flex;
  align-items: center;
  gap: 6px;
  min-height: 24px;
  min-width: 0;
}
.hw-field-head label,
.hw-model-head label {
  display: inline;
  margin-right: auto;
  font-weight: 500;
}
.hw-model-time {
  color: var(--text-muted);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
  white-space: nowrap;
}
.hw-refresh-btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 4px;
  height: 24px;
  padding: 0 8px;
  line-height: 1;
  font-size: 12px;
  background: var(--control);
  color: var(--text);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
}
.hw-refresh-btn:hover:not(:disabled) {
  background: var(--control-hover);
}
.hw-refresh-btn:active:not(:disabled) {
  background: var(--control-active);
}
.hw-refresh-btn :deep(svg) {
  display: block;
  flex: none;
}
select {
  width: 100%;
  min-width: 0;
  height: 30px;
  padding: 0 8px;
  background: var(--control);
  color: var(--text);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
}
.hw-ai-body > :nth-child(n + 3) {
  grid-column: 1 / -1;
}
.summary {
  padding: 6px 10px;
  background: var(--surface-subtle);
  border-radius: 4px;
}
pre {
  max-height: 180px;
  overflow: auto;
  margin: 6px 0 0;
  padding: 8px;
  font: 12px/1.45 var(--font-mono);
  background: var(--surface-muted);
  border: 1px solid var(--border);
  border-radius: 4px;
  white-space: pre-wrap;
}
p {
  margin: 0;
  color: var(--text-muted);
}
@media (max-width: 720px) {
  .hw-ai-body {
    grid-template-columns: 1fr;
  }
}
</style>
