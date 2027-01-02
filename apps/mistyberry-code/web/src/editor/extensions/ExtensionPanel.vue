<script setup lang="ts">
import { computed, inject, ref, shallowRef, watchEffect, onBeforeUnmount } from "vue";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { useAppFeedback } from "@mistyberry/desktop-sdk";
import {
  Blocks,
  Check,
  Download,
  PackageOpen,
  Power,
  Search,
  Trash2,
  Upload,
  FolderCheck,
  FolderX,
  LoaderCircle,
} from "lucide-vue-next";
import { useExtensions } from "./center";
import { capabilities, builtinIcons, type Extension } from "./types";
import { search, download, archiveLimit, type Listing } from "./registry";
import FileIcon from "./FileIcon.vue";
import type { DapAdapterItem } from "../helpers/dapClient";
import type { LspServerItem } from "../helpers/lspClient";
import { editorPrefsKey, editorThemeChoice, useEditorText } from "../workspace/layout";
import { languagePacks, languageToolsKey } from "./languagePacks";

const props = defineProps<{
  lspServers?: readonly LspServerItem[];
  dapAdapters?: readonly DapAdapterItem[];
}>();
const t = useEditorText();
const editor = inject(editorPrefsKey, undefined);
const list = ref<HTMLElement>();
const center = useExtensions()!;
const { library, active, workspace, available, busy, change } = center;
const appFeedback = useAppFeedback();
function pushExtTip(kind: "success" | "error", text: string): void {
  const trimmed = text.trim();
  if (trimmed) void appFeedback.tip[kind](trimmed);
}
const tools = inject(languageToolsKey, undefined);
const servers = shallowRef<readonly LspServerItem[]>();
const adapters = shallowRef<readonly DapAdapterItem[]>();
watchEffect((onCleanup) => {
  const api = tools?.api.value;
  const root = workspace.value;
  servers.value = props.lspServers;
  adapters.value = props.dapAdapters;
  if (!root || !api || !tools?.visible()) return;
  let current = true;
  onCleanup(() => {
    current = false;
  });
  if (!props.lspServers)
    void api
      .listLspServers?.(root)
      .then(({ items }) => {
        if (current) servers.value = items;
      })
      .catch(() => {
        /* 探测失败时保留未检测状态 */
      });
  if (!props.dapAdapters)
    void api
      .listDapAdapters?.(root)
      .then(({ items }) => {
        if (current) adapters.value = items;
      })
      .catch(() => {
        /* 探测失败时保留未检测状态 */
      });
});
const packs = computed(() =>
  languagePacks.map((pack) => ({
    ...pack,
    services: [
      {
        name: "LSP",
        id: pack.serverId,
        ready: servers.value?.some((s) => s.serverId === pack.serverId && s.available),
      },
      {
        name: "DAP",
        id: pack.adapterId,
        ready: adapters.value?.some((s) => s.adapterId === pack.adapterId && s.available),
      },
    ],
  })),
);
function searchPack(keyword: string) {
  query.value = keyword;
  results.value = [];
  if (list.value) list.value.scrollTop = 0;
  find();
}
const query = ref(""),
  searchedEmpty = ref(false),
  loading = ref(false);
const picker = ref<HTMLInputElement>();
const results = shallowRef<Listing[]>([]);
const pending = shallowRef<Extension>();
const remove = ref(false);
const themes = computed(() =>
  active.value.flatMap((x) => x.themes.map((t, i) => ({ id: x.id + "/" + i, label: t.label }))),
);
const selectedTheme = computed(() => {
  if (!editor) return library.value.theme;
  return editor.value.colorScheme === "extension"
    ? editor.value.extensionThemeId || library.value.theme
    : "";
});
function selectTheme(id: string) {
  if (editor) editor.value = { ...editor.value, ...editorThemeChoice(id || "rider-auto") };
}
const iconThemes = computed(() => active.value.filter((x) => x.icons && x.id !== builtinIcons));
let request: AbortController | undefined;
onBeforeUnmount(() => request?.abort());
async function run(action: (signal: AbortSignal) => Promise<void>) {
  if (loading.value || busy.value) return;
  request = new AbortController();
  loading.value = true;
  searchedEmpty.value = false;
  try {
    await action(request.signal);
  } catch (e) {
    pushExtTip(
      "error",
      e instanceof TypeError
        ? t(
            "无法访问 Open VSX，请检查网络或从本地 VSIX 安装",
            "Unable to reach Open VSX. Check network or install from local VSIX.",
          )
        : e instanceof Error
          ? e.message
          : t("读取扩展失败", "Failed to load extension"),
    );
  } finally {
    loading.value = false;
  }
}
function find() {
  if (!query.value.trim()) {
    results.value = [];
    searchedEmpty.value = false;
    return;
  }
  void run(async (signal) => {
    results.value = await search(query.value.trim(), signal);
    if (!results.value.length) searchedEmpty.value = true;
  });
}
async function inspect(file: File | Listing, signal: AbortSignal) {
  if (file instanceof File && file.size > archiveLimit) throw Error("扩展包超过 48 MiB");
  const bytes =
    file instanceof File ? new Uint8Array(await file.arrayBuffer()) : await download(file, signal);
  if (signal.aborted) return;
  const { parseVsix } = await import("./vsix");
  const next = parseVsix(
    bytes,
    file instanceof File ? undefined : file.namespace + "." + file.name,
  );
  if (!(file instanceof File) && file.version !== next.version)
    throw Error("扩展版本已变化，请重新搜索");
  remove.value = false;
  pending.value = next;
}
function selectFile(event: Event) {
  const target = event.target as HTMLInputElement,
    file = target.files?.[0];
  target.value = "";
  if (file) void run((signal) => inspect(file, signal));
}
function toggle(id: string, local = false) {
  void change((data) => {
    const item = data.installed.find((i) => i.id === id);
    if (!item) return;
    if (!local) item.disabled = !item.disabled;
    else if (workspace.value)
      item.excluded = item.excluded.includes(workspace.value)
        ? item.excluded.filter((w) => w !== workspace.value)
        : [...item.excluded, workspace.value];
  });
}
function choose(event: Event, key: "theme" | "icons") {
  const value = (event.target as HTMLSelectElement).value;
  void change((data) => {
    data[key] = value;
  }).then((ok) => {
    if (ok && key === "theme") selectTheme(value);
  });
}
async function confirm() {
  const item = pending.value;
  if (!item) return;
  if (
    await change((data) => {
      data.installed = data.installed.filter((x) => x.id !== item.id);
      if (data.icons === item.id) data.icons = builtinIcons;
      if (data.theme.startsWith(item.id + "/")) data.theme = "";
      if (!remove.value) {
        data.installed.unshift(item);
        if (item.icons) data.icons = item.id;
        if (item.themes.length) data.theme = item.id + "/0";
      }
    })
  ) {
    if (!remove.value && item.themes.length) selectTheme(item.id + "/0");
    else if (selectedTheme.value.startsWith(item.id + "/")) selectTheme("");
    pushExtTip(
      "success",
      remove.value
        ? t("已卸载 ", "Uninstalled ") + item.title
        : t("已安装 ", "Installed ") + item.title,
    );
    pending.value = undefined;
    results.value = [];
    searchedEmpty.value = false;
    query.value = "";
  }
}
const replacing = computed(() => library.value.installed.some((x) => x.id === pending.value?.id));
</script>
<template>
  <section class="he-panel" aria-label="扩展管理">
    <form class="he-search" @submit.prevent="find">
      <input
        type="search"
        aria-label="搜索 Open VSX"
        placeholder="搜索 Open VSX"
        v-model="query"
        @input="!query && find()"
      />
      <button
        class="hw-icon"
        type="submit"
        aria-label="搜索扩展"
        title="搜索扩展"
        :disabled="loading"
      >
        <Search :size="16" />
      </button>
      <button
        class="hw-icon"
        type="button"
        aria-label="从 VSIX 安装"
        title="从本地 VSIX 安装"
        :disabled="loading || !available"
        @click="picker?.click()"
      >
        <Upload :size="16" />
      </button>
      <input ref="picker" type="file" hidden accept=".vsix" @change="selectFile" />
    </form>
    <p v-if="loading" role="status"><LoaderCircle :size="14" />正在读取扩展…</p>
    <p v-else-if="searchedEmpty">{{ t("没有匹配的扩展", "No matching extensions") }}</p>
    <div ref="list" class="he-scroll">
      <template v-if="results.length">
        <h3>Open VSX · 前 {{ results.length }} 项</h3>
        <article v-for="item in results" :key="item.namespace + '.' + item.name">
          <header>
            <PackageOpen :size="16" /><strong>{{ item.displayName || item.name }}</strong>
            <button
              class="hw-icon"
              :title="'检查并安装 ' + item.name"
              :aria-label="'检查并安装 ' + item.name"
              :disabled="loading || !available || busy"
              @click="run((signal) => inspect(item, signal))"
            >
              <Download :size="16" />
            </button>
          </header>
          <small>{{ item.namespace }} · {{ item.version }}</small>
          <p>{{ item.description }}</p>
        </article>
      </template>
      <h3>编辑器外观</h3>
      <div class="he-options">
        <label
          >文件图标<select
            :value="library.icons"
            :disabled="busy || !available"
            @change="choose($event, 'icons')"
          >
            <option :value="builtinIcons">Material Icon Theme</option>
            <option value="">MistyBerry 默认</option>
            <option v-for="x in iconThemes" :key="x.id" :value="x.id">{{ x.title }}</option>
          </select></label
        >
        <label
          >配色主题<select
            :value="selectedTheme"
            :disabled="busy || !available"
            @change="choose($event, 'theme')"
          >
            <option value="">跟随系统</option>
            <option v-for="x in themes" :key="x.id" :value="x.id">{{ x.label }}</option>
          </select></label
        >
      </div>
      <details class="he-packs" open>
        <summary>{{ t("多语言支持与扩展包", "Language support and extension packs") }}</summary>
        <article v-for="pack in packs" :key="pack.label">
          <header>
            <strong>{{ pack.label }}</strong>
            <button
              class="hw-icon"
              type="button"
              :title="
                t('在 Open VSX 搜索扩展', 'Search Open VSX for extensions') + ' · ' + pack.label
              "
              :aria-label="
                t('在 Open VSX 搜索扩展', 'Search Open VSX for extensions') + ' · ' + pack.label
              "
              :disabled="busy || loading"
              @click="searchPack(pack.query)"
            >
              <Search :size="15" />
            </button>
          </header>
          <p>{{ t(pack.syntax, pack.syntaxEn) }}</p>
          <div class="he-services">
            <span
              v-for="service in pack.services"
              :key="service.name"
              :title="service.id"
              :class="{ ready: service.ready }"
            >
              {{ service.name }} ·
              {{
                service.ready === undefined
                  ? t("未检测", "Unknown")
                  : service.ready
                    ? t("已就绪", "Ready")
                    : t("未就绪", "Unavailable")
              }}
            </span>
          </div>
        </article>
      </details>
      <h3>已安装 · {{ library.installed.length + 1 }}</h3>
      <article>
        <header>
          <Blocks :size="16" /><strong>Material Icon Theme</strong
          ><Check v-if="library.icons === builtinIcons" :size="14" />
        </header>
        <small>内置 · 文件与文件夹图标</small>
        <div v-if="library.icons === builtinIcons" class="he-examples">
          <FileIcon
            v-for="path in [
              'src',
              'app.vue',
              'main.ts',
              'app.py',
              'utils.cs',
              'package.json',
              'README.md',
            ]"
            :key="path"
            :path="path"
            :folder="path === 'src'"
            :size="19"
          />
        </div>
      </article>
      <article v-for="x in library.installed" :key="x.id">
        <header>
          <Blocks :size="16" /><strong :title="x.title">{{ x.title }}</strong>
          <button
            class="hw-icon"
            :aria-pressed="!x.disabled"
            :disabled="busy"
            :title="x.disabled ? '启用扩展' : '禁用扩展'"
            @click="toggle(x.id)"
          >
            <Power :size="14" />
          </button>
          <button
            v-if="workspace"
            class="hw-icon"
            :disabled="busy || x.disabled"
            :title="x.excluded.includes(workspace) ? '在此工作区启用' : '在此工作区禁用'"
            @click="toggle(x.id, true)"
          >
            <FolderX v-if="x.excluded.includes(workspace)" :size="14" /><FolderCheck
              v-else
              :size="14"
            />
          </button>
          <button
            class="hw-icon"
            title="卸载扩展"
            :disabled="busy"
            @click="
              remove = true;
              pending = x;
            "
          >
            <Trash2 :size="14" />
          </button>
        </header>
        <small>{{ x.id }} · {{ x.version }}</small>
        <p>
          {{
            x.disabled
              ? "已禁用"
              : x.excluded.includes(workspace)
                ? "此工作区已禁用"
                : capabilities(x)
          }}
        </p>
      </article>
      <p>当前浏览器内，Code 和 Agent 共用已安装的扩展。仅加载静态资源，不运行扩展脚本。</p>
    </div>
    <FormModal
      :open="!!pending"
      class="hw-compact-modal"
      :maximizable="false"
      :title="remove ? '卸载扩展' : '确认安装扩展'"
      :confirm-text="remove ? '卸载' : replacing ? '替换并启用' : '安装并启用'"
      :busy="busy"
      @cancel="pending = undefined"
      @confirm="confirm"
    >
      <div v-if="pending" class="he-details">
        <strong>{{ pending.title }}</strong
        ><small>{{ pending.id }} · {{ pending.version }}</small>
        <p>{{ capabilities(pending) }}</p>
        <p v-if="pending.debuggers?.length">
          {{
            t("仅显示调试器声明，不运行调试程序", "Debugger metadata only. No adapter will run.")
          }}
          {{ pending.debuggers.map((item) => item.label).join(" · ") }}
        </p>
        <p v-if="remove">同时从本浏览器的 Code 和 Agent 卸载此扩展。</p>
        <p v-else>
          {{
            pending.scripted ? "部分兼容。" : ""
          }}仅加载声明式资源。扩展脚本、命令和第三方格式化服务不会运行。
        </p>
      </div>
    </FormModal>
  </section>
</template>
<style scoped>
.he-panel {
  display: flex;
  flex-direction: column;
  min-height: 0;
  height: 100%;
  background: var(--surface);
  font: 12px/18px var(--font-sans);
}
.he-scroll {
  overflow: auto;
  flex: 1;
}
.he-services {
  display: flex;
  gap: 5px;
  flex-wrap: wrap;
  margin-top: 5px;
}
.he-services span {
  padding: 1px 6px;
  border-radius: 4px;
  font-size: 11px;
  color: var(--text-muted);
  background: var(--surface-muted);
}
.he-services span.ready {
  color: var(--success);
  background: color-mix(in srgb, var(--success) 10%, transparent);
}
.he-packs summary {
  cursor: pointer;
}
.he-packs summary,
.he-panel h3 {
  font: 600 12px/28px var(--font-sans);
  padding: 0 10px;
  margin: 0;
  background: var(--surface-muted);
  border-block: 1px solid var(--border);
}
.he-search,
header,
.he-options label,
.he-examples {
  display: flex;
  align-items: center;
  gap: 5px;
}
.he-search,
.he-options,
article {
  padding: 8px;
}
.he-search input[type="search"],
select {
  width: 0;
  flex: 1;
  min-width: 0;
  font: inherit;
  background: var(--control);
  border: 1px solid var(--border-strong);
  border-radius: 4px;
  padding: 0 6px;
  height: 28px;
  color: var(--text);
}
select option {
  background: var(--surface);
}
.he-options,
.he-details {
  display: grid;
  gap: 8px;
  overflow-wrap: anywhere;
}
.he-examples {
  gap: 10px;
  margin: 9px 0 4px;
  flex-wrap: wrap;
}
article {
  border-bottom: 1px solid var(--border);
  overflow-wrap: anywhere;
}
header strong {
  flex: 1;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: 13px;
}
header > svg {
  color: var(--accent-text);
  flex: none;
}
small,
p {
  color: var(--text-muted);
  font-size: 12px;
  margin: 3px 0;
}
.he-panel > p,
.he-scroll > p {
  padding: 5px 9px;
}
.he-panel button:disabled {
  opacity: 0.45;
  cursor: default;
}
</style>
