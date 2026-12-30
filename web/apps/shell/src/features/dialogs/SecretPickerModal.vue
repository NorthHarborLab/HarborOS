<script setup lang="ts">
import { computed, onMounted, ref, watch } from "vue";
import { KeyRound, Plus, Search, Server, User, X } from "lucide-vue-next";
import type { SecretDialogSession, SecretScope, SecretSummaryRow } from "./secretDialogs";

const { dialog } = defineProps<{ dialog: SecretDialogSession }>();
const en = document.documentElement.lang.startsWith("en");
const text = {
  title: dialog.options.title || (en ? "Select or Create Secret" : "选择或新建密钥引用"),
  subtitle: en
    ? `Only the reference key is shared with ${dialog.appName}. Plaintext stays in the OS Vault.`
    : `仅向 ${dialog.appName} 授权密钥引用键名，明文始终加密托管于系统密钥库。`,
  close: en ? "Close" : "关闭",
  search: en ? "Search key or name…" : "搜索键名或名称…",
  tabPick: en ? "Existing Secrets" : "已有密钥",
  tabCreate: en ? "Create New" : "新建密钥",
  filterAll: en ? "All" : "全部",
  filterPersonal: en ? "Personal Secrets" : "个人密钥",
  filterService: en ? "Service Secrets" : "服务密钥",
  scopeLabel: en ? "Vault Scope" : "存储分区",
  scopeBadgePersonal: en ? "Personal" : "个人",
  scopeBadgeService: en ? "Service" : "服务",
  key: en ? "Secret Key" : "密钥键名",
  keyPlaceholder: en ? "e.g. db/prod-password" : "例如：db/prod-password",
  name: en ? "Display Name" : "显示名称",
  category: en ? "Category" : "分类",
  description: en ? "Description" : "说明",
  value: en ? "Secret Value" : "密钥明文",
  referencePreview: en ? "Reference returned to app:" : "授权后返回给应用的引用键：",
  use: en ? "Authorize & Use" : "授权并使用",
  create: en ? "Create & Use" : "创建并授权",
  cancel: en ? "Cancel" : "取消",
  empty: en ? "No matching secrets found" : "未找到匹配的密钥",
  granted: en ? "Authorized" : "已授权",
  loading: en ? "Loading…" : "正在加载…",
};

const mode = ref<"pick" | "create">("pick");
const scopeFilter = ref<"all" | SecretScope>("all");
const query = ref("");
const rows = ref<SecretSummaryRow[]>([]);
const loading = ref(false);
const busy = ref(false);
const error = ref("");
const selectedId = ref("");

const draftScope = ref<SecretScope>("personal");
const draftKey = ref("");
const draftName = ref("");
const draftCategory = ref(dialog.options.category || "app");
const draftDescription = ref("");
const draftPlaintext = ref("");

function normalizeRowScope(row: SecretSummaryRow): SecretScope {
  return row.scope === "personal" ? "personal" : "service";
}

function displayReferenceKey(row: SecretSummaryRow): string {
  const clean = row.secretKey.trim();
  if (normalizeRowScope(row) === "personal") {
    return clean.startsWith("personal:") ? clean : `personal:${clean}`;
  }
  return clean;
}

const categoryFilteredRows = computed(() => {
  const cat = dialog.options.category?.trim().toLowerCase() ?? "";
  if (!cat) return rows.value;
  return rows.value.filter((row) => row.category.toLowerCase() === cat);
});

const scopeCounts = computed(() => {
  let personal = 0;
  let service = 0;
  for (const row of categoryFilteredRows.value) {
    if (normalizeRowScope(row) === "personal") {
      personal += 1;
    } else {
      service += 1;
    }
  }
  return {
    all: personal + service,
    personal,
    service,
  };
});

const filtered = computed(() => {
  const q = query.value.trim().toLowerCase();
  return categoryFilteredRows.value.filter((row) => {
    const rowScope = normalizeRowScope(row);
    if (scopeFilter.value !== "all" && rowScope !== scopeFilter.value) return false;
    if (!q) return true;
    const refKey = displayReferenceKey(row).toLowerCase();
    return (
      refKey.includes(q) ||
      row.secretKey.toLowerCase().includes(q) ||
      row.name.toLowerCase().includes(q) ||
      row.description.toLowerCase().includes(q)
    );
  });
});

watch(filtered, (list) => {
  if (!list.some((item) => item.id === selectedId.value)) {
    selectedId.value = list[0]?.id ?? "";
  }
});

const selectedRow = computed(() => filtered.value.find((row) => row.id === selectedId.value));
const canCreate = computed(() => dialog.options.allowCreate !== false);

const createdReferencePreview = computed(() => {
  const key = draftKey.value.trim() || "my-secret";
  if (draftScope.value === "personal") {
    return key.startsWith("personal:") ? key : `personal:${key}`;
  }
  return key;
});

function switchToCreateMode(): void {
  if (scopeFilter.value === "personal" || scopeFilter.value === "service") {
    draftScope.value = scopeFilter.value;
  }
  mode.value = "create";
}

async function load() {
  loading.value = true;
  error.value = "";
  try {
    rows.value = await dialog.list();
    if (filtered.value.length && !selectedId.value) {
      selectedId.value = filtered.value[0]?.id ?? "";
    }
  } catch (err) {
    error.value = err instanceof Error ? err.message : en ? "Load failed" : "加载密钥列表失败";
  } finally {
    loading.value = false;
  }
}

async function confirmPick() {
  if (!selectedRow.value || busy.value) return;
  busy.value = true;
  error.value = "";
  try {
    await dialog.selectExisting(selectedRow.value);
  } catch (err) {
    error.value = err instanceof Error ? err.message : en ? "Grant failed" : "授权失败";
  } finally {
    busy.value = false;
  }
}

async function confirmCreate() {
  if (busy.value) return;
  const cleanKey = draftKey.value.trim().replace(/^personal:/, "");
  if (!cleanKey || !draftName.value.trim() || !draftPlaintext.value) {
    error.value = en ? "Key, name and value are required." : "请填写密钥键名、显示名称和密钥明文。";
    return;
  }
  busy.value = true;
  error.value = "";
  try {
    await dialog.createAndGrant({
      secretKey: cleanKey,
      name: draftName.value,
      category: draftCategory.value,
      description: draftDescription.value,
      plaintext: draftPlaintext.value,
      scope: draftScope.value,
    });
  } catch (err) {
    error.value = err instanceof Error ? err.message : en ? "Create failed" : "创建失败";
  } finally {
    busy.value = false;
  }
}

onMounted(() => void load());
</script>

<template>
  <div class="secret-picker-backdrop" @click.self="dialog.cancel()">
    <div class="secret-picker-modal" role="dialog" aria-modal="true" :aria-label="text.title">
      <header class="secret-picker-header">
        <div class="secret-picker-title">
          <KeyRound :size="16" />
          <span>{{ text.title }}</span>
        </div>
        <button
          type="button"
          class="secret-picker-close"
          :aria-label="text.close"
          @click="dialog.cancel()"
        >
          <X :size="16" />
        </button>
      </header>

      <p class="secret-picker-sub">{{ text.subtitle }}</p>

      <div v-if="canCreate" class="secret-picker-tabs">
        <button
          type="button"
          class="secret-picker-tab"
          :class="{ active: mode === 'pick' }"
          @click="mode = 'pick'"
        >
          {{ text.tabPick }}
        </button>
        <button
          type="button"
          class="secret-picker-tab"
          :class="{ active: mode === 'create' }"
          @click="switchToCreateMode"
        >
          <Plus :size="14" />
          <span>{{ text.tabCreate }}</span>
        </button>
      </div>

      <div v-if="mode === 'pick'" class="secret-picker-body">
        <div class="secret-picker-toolbar">
          <div class="secret-picker-scopes" role="tablist">
            <button
              type="button"
              role="tab"
              class="secret-scope-btn"
              :class="{ active: scopeFilter === 'all' }"
              :aria-selected="scopeFilter === 'all'"
              @click="scopeFilter = 'all'"
            >
              <span>{{ text.filterAll }}</span>
              <span class="secret-scope-count">{{ scopeCounts.all }}</span>
            </button>
            <button
              type="button"
              role="tab"
              class="secret-scope-btn"
              :class="{ active: scopeFilter === 'personal' }"
              :aria-selected="scopeFilter === 'personal'"
              @click="scopeFilter = 'personal'"
            >
              <User :size="14" />
              <span>{{ text.filterPersonal }}</span>
              <span class="secret-scope-count">{{ scopeCounts.personal }}</span>
            </button>
            <button
              type="button"
              role="tab"
              class="secret-scope-btn"
              :class="{ active: scopeFilter === 'service' }"
              :aria-selected="scopeFilter === 'service'"
              @click="scopeFilter = 'service'"
            >
              <Server :size="14" />
              <span>{{ text.filterService }}</span>
              <span class="secret-scope-count">{{ scopeCounts.service }}</span>
            </button>
          </div>

          <div class="secret-picker-search">
            <Search :size="14" />
            <input v-model="query" type="text" :placeholder="text.search" />
          </div>
        </div>

        <div class="secret-picker-list">
          <div v-if="loading" class="secret-picker-empty">{{ text.loading }}</div>
          <div v-else-if="!filtered.length" class="secret-picker-empty">{{ text.empty }}</div>
          <button
            v-for="row in filtered"
            :key="`${normalizeRowScope(row)}:${row.id}`"
            type="button"
            class="secret-picker-row"
            :class="{ selected: row.id === selectedId }"
            @click="selectedId = row.id"
            @dblclick="
              selectedId = row.id;
              void confirmPick();
            "
          >
            <div class="secret-picker-row-main">
              <div class="secret-picker-row-title">
                <strong>{{ row.name }}</strong>
                <span
                  class="secret-picker-tag"
                  :class="
                    normalizeRowScope(row) === 'personal' ? 'scope-personal' : 'scope-service'
                  "
                >
                  {{
                    normalizeRowScope(row) === "personal"
                      ? text.scopeBadgePersonal
                      : text.scopeBadgeService
                  }}
                </span>
              </div>
              <code>{{ displayReferenceKey(row) }}</code>
            </div>
            <div class="secret-picker-row-meta">
              <span class="secret-picker-tag">{{ row.category }}</span>
              <span
                v-if="row.allowedAppIds.includes(dialog.appId) || row.allowedAppIds.includes('*')"
                class="secret-picker-tag granted"
              >
                {{ text.granted }}
              </span>
            </div>
          </button>
        </div>
      </div>

      <div v-else class="secret-picker-body secret-picker-form">
        <div class="full secret-create-scope-field">
          <span>{{ text.scopeLabel }}</span>
          <div class="secret-picker-scopes">
            <button
              type="button"
              class="secret-scope-btn"
              :class="{ active: draftScope === 'personal' }"
              @click="draftScope = 'personal'"
            >
              <User :size="14" />
              <span>{{ text.filterPersonal }}</span>
            </button>
            <button
              type="button"
              class="secret-scope-btn"
              :class="{ active: draftScope === 'service' }"
              @click="draftScope = 'service'"
            >
              <Server :size="14" />
              <span>{{ text.filterService }}</span>
            </button>
          </div>
        </div>

        <label>
          <span>{{ text.key }}</span>
          <input v-model="draftKey" type="text" :placeholder="text.keyPlaceholder" />
        </label>
        <label>
          <span>{{ text.name }}</span>
          <input v-model="draftName" type="text" />
        </label>
        <label>
          <span>{{ text.category }}</span>
          <input v-model="draftCategory" type="text" />
        </label>
        <label>
          <span>{{ text.description }}</span>
          <input v-model="draftDescription" type="text" />
        </label>
        <label class="full">
          <span>{{ text.value }}</span>
          <input v-model="draftPlaintext" type="password" autocomplete="new-password" />
        </label>
        <div class="full secret-ref-preview">
          <span>{{ text.referencePreview }}</span>
          <code>{{ createdReferencePreview }}</code>
        </div>
      </div>

      <p v-if="error" class="secret-picker-error">{{ error }}</p>

      <footer class="secret-picker-footer">
        <button type="button" class="button" :disabled="busy" @click="dialog.cancel()">
          {{ text.cancel }}
        </button>
        <button
          v-if="mode === 'pick'"
          type="button"
          class="button primary"
          :disabled="busy || !selectedRow"
          @click="confirmPick"
        >
          {{ text.use }}
        </button>
        <button v-else type="button" class="button primary" :disabled="busy" @click="confirmCreate">
          {{ text.create }}
        </button>
      </footer>
    </div>
  </div>
</template>

<style scoped>
.secret-picker-backdrop {
  position: fixed;
  inset: 0;
  z-index: 9500;
  display: flex;
  align-items: center;
  justify-content: center;
  background: var(--backdrop);
}
.secret-picker-modal {
  width: min(580px, 94vw);
  max-height: 84vh;
  display: flex;
  flex-direction: column;
  border-radius: 8px;
  border: 1px solid var(--border-strong);
  background: var(--surface-elevated);
  color: var(--text);
  box-shadow: var(--shadow-elevated);
  padding: 16px;
  gap: 12px;
}
.secret-picker-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}
.secret-picker-title {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  font-size: 16px;
  font-weight: 600;
  color: var(--text-strong);
}
.secret-picker-close {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 30px;
  height: 30px;
  border: none;
  border-radius: 4px;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
}
.secret-picker-close:hover {
  background: var(--control-hover);
  color: var(--text-strong);
}
.secret-picker-sub {
  margin: 0;
  font-size: 12px;
  color: var(--text-muted);
}
.secret-picker-tabs {
  display: flex;
  gap: 6px;
  border-bottom: 1px solid var(--border);
  padding-bottom: 8px;
}
.secret-picker-tab {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  height: 30px;
  padding: 0 12px;
  border: 1px solid transparent;
  border-radius: 6px;
  background: transparent;
  color: var(--text-muted);
  font-size: 12px;
  cursor: pointer;
}
.secret-picker-tab:hover {
  color: var(--text-strong);
  background: var(--control-hover);
}
.secret-picker-tab.active {
  background: var(--accent-soft);
  border-color: var(--accent-border);
  color: var(--accent-text);
  font-weight: 600;
}
.secret-picker-body {
  display: flex;
  flex-direction: column;
  gap: 10px;
  min-height: 240px;
  max-height: 410px;
  overflow: auto;
}
.secret-picker-toolbar {
  display: flex;
  flex-direction: column;
  gap: 8px;
}
.secret-picker-scopes {
  display: inline-flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 4px;
  padding: 2px;
  border: 1px solid var(--border);
  border-radius: 6px;
  background: var(--surface-subtle);
  width: fit-content;
}
.secret-scope-btn {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  height: 28px;
  padding: 0 10px;
  border: 1px solid transparent;
  border-radius: 4px;
  background: transparent;
  color: var(--text-muted);
  font-family: var(--font-sans);
  font-size: 12px;
  line-height: 1;
  cursor: pointer;
}
.secret-scope-btn:hover {
  color: var(--text-strong);
}
.secret-scope-btn.active {
  background: var(--surface);
  border-color: var(--accent-border);
  color: var(--accent-text);
  font-weight: 600;
}
.secret-scope-count {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: 18px;
  height: 16px;
  padding: 0 5px;
  border-radius: 999px;
  background: var(--surface-muted);
  color: var(--text-muted);
  font-size: 11px;
  font-variant-numeric: tabular-nums;
}
.secret-scope-btn.active .secret-scope-count {
  background: var(--accent-soft);
  color: var(--accent-text);
}
.secret-picker-search {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 0 10px;
  height: 32px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
}
.secret-picker-search:focus-within {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--focus-ring);
}
.secret-picker-search input {
  flex: 1;
  border: none;
  background: transparent;
  color: var(--text);
  font-size: 13px;
  outline: none;
  box-shadow: none;
}
.secret-picker-list {
  display: flex;
  flex-direction: column;
  gap: 6px;
  overflow: auto;
}
.secret-picker-empty {
  padding: 28px 0;
  text-align: center;
  font-size: 12px;
  color: var(--text-muted);
}
.secret-picker-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  padding: 10px 12px;
  border: 1px solid var(--border);
  border-radius: 6px;
  background: var(--surface);
  color: var(--text);
  text-align: left;
  cursor: pointer;
}
.secret-picker-row:hover {
  background: var(--control-hover);
}
.secret-picker-row.selected {
  border-color: var(--accent-border);
  background: var(--accent-soft);
}
.secret-picker-row-main {
  display: flex;
  flex-direction: column;
  gap: 3px;
  min-width: 0;
}
.secret-picker-row-title {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
}
.secret-picker-row-main strong {
  font-size: 13px;
  color: var(--text-strong);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}
.secret-picker-row-main code {
  font-family: var(--font-mono);
  font-size: 11px;
  color: var(--text-muted);
}
.secret-picker-row-meta {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  flex: none;
}
.secret-picker-tag {
  display: inline-flex;
  align-items: center;
  height: 20px;
  padding: 0 6px;
  border-radius: 4px;
  border: 1px solid var(--border);
  font-size: 11px;
  font-weight: 500;
  line-height: 1;
  color: var(--text-muted);
  background: var(--surface-subtle);
  white-space: nowrap;
}
.secret-picker-tag.scope-personal {
  color: var(--accent-text);
  background: var(--accent-soft);
  border-color: var(--accent-border);
  font-weight: 600;
}
.secret-picker-tag.scope-service {
  color: var(--text-muted);
  background: var(--surface-subtle);
}
.secret-picker-tag.granted {
  color: var(--success);
  background: var(--success-soft);
  border-color: color-mix(in srgb, var(--success) 35%, var(--border));
}
.secret-picker-form {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px 12px;
}
.secret-create-scope-field {
  display: flex;
  flex-direction: column;
  gap: 5px;
  font-size: 12px;
  font-weight: 500;
}
.secret-picker-form label {
  display: flex;
  flex-direction: column;
  gap: 4px;
  font-size: 12px;
  font-weight: 500;
}
.secret-picker-form .full {
  grid-column: 1 / -1;
}
.secret-picker-form input {
  height: 32px;
  padding: 0 10px;
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  background: var(--control);
  color: var(--text);
  font-family: var(--font-sans);
  font-size: 13px;
}
.secret-ref-preview {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 6px 10px;
  border: 1px solid var(--border);
  border-radius: 4px;
  background: var(--surface-muted);
  font-size: 12px;
  color: var(--text-muted);
}
.secret-ref-preview code {
  font-family: var(--font-mono);
  color: var(--accent-text);
  font-weight: 600;
}
.secret-picker-error {
  margin: 0;
  font-size: 12px;
  color: var(--danger);
}
.secret-picker-footer {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
}
</style>
