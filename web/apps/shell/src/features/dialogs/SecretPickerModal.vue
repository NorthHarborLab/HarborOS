<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import { KeyRound, Plus, Search, X } from "lucide-vue-next";
import type { SecretDialogSession, SecretSummaryRow } from "./secretDialogs";

const { dialog } = defineProps<{ dialog: SecretDialogSession }>();
const en = document.documentElement.lang.startsWith("en");
const text = {
  title: dialog.options.title || (en ? "Select or Create Secret" : "选择或新建密钥引用"),
  subtitle: en
    ? `Only the reference key is shared with ${dialog.appName}. Plaintext stays in the OS Vault.`
    : `仅向 ${dialog.appName} 授权密钥引用键名，明文始终加密托管于系统密钥库。`,
  search: en ? "Search key or name…" : "搜索键名或名称…",
  tabPick: en ? "Existing Secrets" : "已有密钥",
  tabCreate: en ? "Create New" : "新建密钥",
  key: en ? "Secret Key" : "密钥键名",
  name: en ? "Display Name" : "显示名称",
  category: en ? "Category" : "分类",
  description: en ? "Description" : "说明",
  value: en ? "Secret Value" : "密钥明文",
  use: en ? "Authorize & Use" : "授权并使用",
  create: en ? "Create & Use" : "创建并授权",
  cancel: en ? "Cancel" : "取消",
  empty: en ? "No matching secrets found" : "未找到匹配的密钥",
  granted: en ? "Authorized" : "已授权",
  loading: en ? "Loading…" : "正在加载…",
};

const mode = ref<"pick" | "create">("pick");
const query = ref("");
const rows = ref<SecretSummaryRow[]>([]);
const loading = ref(false);
const busy = ref(false);
const error = ref("");
const selectedId = ref("");

const draftKey = ref("");
const draftName = ref("");
const draftCategory = ref(dialog.options.category || "app");
const draftDescription = ref("");
const draftPlaintext = ref("");

const filtered = computed(() => {
  const q = query.value.trim().toLowerCase();
  const cat = dialog.options.category?.trim().toLowerCase() ?? "";
  return rows.value.filter((row) => {
    if (cat && row.category.toLowerCase() !== cat) return false;
    if (!q) return true;
    return (
      row.secretKey.toLowerCase().includes(q) ||
      row.name.toLowerCase().includes(q) ||
      row.description.toLowerCase().includes(q)
    );
  });
});

const selectedRow = computed(() => filtered.value.find((row) => row.id === selectedId.value));
const canCreate = computed(() => dialog.options.allowCreate !== false);

async function load() {
  loading.value = true;
  error.value = "";
  try {
    rows.value = await dialog.list();
    if (rows.value.length && !selectedId.value) {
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
  if (!draftKey.value.trim() || !draftName.value.trim() || !draftPlaintext.value) {
    error.value = en
      ? "Key, name and value are required."
      : "请填写密钥键名、显示名称和密钥明文。";
    return;
  }
  busy.value = true;
  error.value = "";
  try {
    await dialog.createAndGrant({
      secretKey: draftKey.value,
      name: draftName.value,
      category: draftCategory.value,
      description: draftDescription.value,
      plaintext: draftPlaintext.value,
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
    <div class="secret-picker-modal" role="dialog" aria-modal="true">
      <header class="secret-picker-header">
        <div class="secret-picker-title">
          <KeyRound :size="16" />
          <span>{{ text.title }}</span>
        </div>
        <button type="button" class="secret-picker-close" @click="dialog.cancel()">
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
          @click="mode = 'create'"
        >
          <Plus :size="14" />
          <span>{{ text.tabCreate }}</span>
        </button>
      </div>

      <div v-if="mode === 'pick'" class="secret-picker-body">
        <div class="secret-picker-search">
          <Search :size="14" />
          <input v-model="query" type="text" :placeholder="text.search" />
        </div>

        <div class="secret-picker-list">
          <div v-if="loading" class="secret-picker-empty">{{ text.loading }}</div>
          <div v-else-if="!filtered.length" class="secret-picker-empty">{{ text.empty }}</div>
          <button
            v-for="row in filtered"
            :key="row.id"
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
              <strong>{{ row.name }}</strong>
              <code>{{ row.secretKey }}</code>
            </div>
            <div class="secret-picker-row-meta">
              <span class="secret-picker-tag">{{ row.category }}</span>
              <span
                v-if="row.allowedAppIds.includes(dialog.appId)"
                class="secret-picker-tag granted"
              >
                {{ text.granted }}
              </span>
            </div>
          </button>
        </div>
      </div>

      <div v-else class="secret-picker-body secret-picker-form">
        <label>
          <span>{{ text.key }}</span>
          <input v-model="draftKey" type="text" placeholder="db.prod.password" />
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
        <button
          v-else
          type="button"
          class="button primary"
          :disabled="busy"
          @click="confirmCreate"
        >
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
  background: rgb(0 0 0 / 38%);
}
.secret-picker-modal {
  width: min(560px, 94vw);
  max-height: 82vh;
  display: flex;
  flex-direction: column;
  border-radius: 10px;
  border: 1px solid var(--border);
  background: var(--surface);
  color: var(--text);
  box-shadow: 0 20px 56px rgb(0 0 0 / 34%);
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
  font-size: 15px;
  font-weight: 600;
}
.secret-picker-close {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 28px;
  height: 28px;
  border: none;
  border-radius: 6px;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
}
.secret-picker-close:hover {
  background: var(--control-hover);
  color: var(--text);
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
.secret-picker-tab.active {
  background: var(--control-hover);
  border-color: var(--border);
  color: var(--text);
  font-weight: 600;
}
.secret-picker-body {
  display: flex;
  flex-direction: column;
  gap: 10px;
  min-height: 220px;
  max-height: 380px;
  overflow: auto;
}
.secret-picker-search {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 0 10px;
  height: 34px;
  border: 1px solid var(--border);
  border-radius: 6px;
  background: var(--surface-muted);
}
.secret-picker-search input {
  flex: 1;
  border: none;
  background: transparent;
  color: var(--text);
  font-size: 13px;
  outline: none;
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
  background: var(--surface-muted);
  color: var(--text);
  text-align: left;
  cursor: pointer;
}
.secret-picker-row:hover {
  background: var(--control-hover);
}
.secret-picker-row.selected {
  border-color: var(--accent);
  background: color-mix(in srgb, var(--accent) 12%, var(--surface));
}
.secret-picker-row-main {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}
.secret-picker-row-main strong {
  font-size: 13px;
}
.secret-picker-row-main code {
  font-size: 11px;
  color: var(--text-muted);
}
.secret-picker-row-meta {
  display: inline-flex;
  align-items: center;
  gap: 6px;
}
.secret-picker-tag {
  padding: 2px 6px;
  border-radius: 4px;
  border: 1px solid var(--border);
  font-size: 11px;
  color: var(--text-muted);
}
.secret-picker-tag.granted {
  color: var(--accent);
  border-color: color-mix(in srgb, var(--accent) 45%, transparent);
}
.secret-picker-form {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px;
}
.secret-picker-form label {
  display: flex;
  flex-direction: column;
  gap: 4px;
  font-size: 12px;
}
.secret-picker-form label.full {
  grid-column: 1 / -1;
}
.secret-picker-form input {
  height: 32px;
  padding: 0 10px;
  border: 1px solid var(--border);
  border-radius: 6px;
  background: var(--surface-muted);
  color: var(--text);
}
.secret-picker-error {
  margin: 0;
  font-size: 12px;
  color: #dc2626;
}
.secret-picker-footer {
  display: flex;
  justify-content: flex-end;
  gap: 8px;
}
</style>
