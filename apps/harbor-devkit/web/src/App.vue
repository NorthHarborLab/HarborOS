<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { createDesktopClient, type DesktopContext } from "@harbor/desktop-sdk";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";

import { canSaveSnippet } from "./snippet";

interface SnippetItem {
  id: string;
  title: string;
  kind: "code" | "api";
  content: string;
  createdAt: string;
}

interface RuntimeStatus {
  username: string;
  isAdmin: boolean;
  sudoActive: boolean;
  pid: number;
  uptimeSeconds: number;
  dataDir: string;
  grantedCapabilities: string[];
}

const client = createDesktopClient();
const theme = bindModuleTheme(client);
const context = ref<DesktopContext>();
const mode = computed(() => context.value?.mode ?? "window");
const isWidget = computed(() => mode.value === "widget" || mode.value === "widget-popover");

const tab = ref<"snippets" | "runtime" | "workspace" | "ai">("snippets");
const snippets = ref<SnippetItem[]>([]);
const status = ref<RuntimeStatus | null>(null);
const workspaceText = ref("");
const aiPrompt = ref("");
const aiReply = ref("");
const busy = ref(false);
const error = ref("");
const notice = ref("");
const importedFile = ref("");

const draftTitle = ref("");
const draftKind = ref<"code" | "api">("code");
const draftContent = ref("");

async function callBackend<T>(
  path: string,
  method: "GET" | "POST" | "DELETE" = "GET",
  body?: unknown,
): Promise<T> {
  const res = await client.appBackend.request({ path, method, body });
  if (res.status < 200 || res.status >= 300) {
    throw new Error(res.bodyText || `HTTP ${res.status}`);
  }
  return res.bodyText ? (JSON.parse(res.bodyText) as T) : (undefined as T);
}

async function loadSnippets() {
  try {
    snippets.value = await callBackend<SnippetItem[]>("/snippets");
  } catch (err) {
    error.value = err instanceof Error ? err.message : "读取片段失败";
  }
}

async function loadStatus() {
  try {
    status.value = await callBackend<RuntimeStatus>("/status");
  } catch (err) {
    error.value = err instanceof Error ? err.message : "读取运行状态失败";
  }
}

async function saveSnippet() {
  if (!canSaveSnippet(draftTitle.value, draftContent.value)) return;
  busy.value = true;
  error.value = "";
  notice.value = "";
  try {
    await callBackend("/snippets", "POST", {
      title: draftTitle.value.trim(),
      kind: draftKind.value,
      content: draftContent.value,
    });
    draftTitle.value = "";
    draftContent.value = "";
    await loadSnippets();
    notice.value = "代码片段已写入应用私有存储";
  } catch (err) {
    error.value = err instanceof Error ? err.message : "保存失败";
  } finally {
    busy.value = false;
  }
}

async function deleteSnippet(id: string) {
  busy.value = true;
  try {
    await callBackend(`/snippets/${id}`, "DELETE");
    await loadSnippets();
  } catch (err) {
    error.value = err instanceof Error ? err.message : "删除失败";
  } finally {
    busy.value = false;
  }
}

async function sendTestNotification() {
  busy.value = true;
  notice.value = "";
  error.value = "";
  try {
    await callBackend("/notify", "POST", {
      title: "Harbor DevKit 通知",
      body: "来自独立全栈 .hpkg 后端的 SDK 通知测试",
    });
    notice.value = "已通过 kernel-sdk.sock 投递系统通知";
  } catch (err) {
    error.value = err instanceof Error ? err.message : "通知发送失败";
  } finally {
    busy.value = false;
  }
}

async function loadWorkspace() {
  busy.value = true;
  error.value = "";
  try {
    const res = await callBackend<unknown>("/workspace");
    workspaceText.value = JSON.stringify(res, null, 2);
  } catch (err) {
    error.value = err instanceof Error ? err.message : "工作区读取失败";
  } finally {
    busy.value = false;
  }
}

async function askAi() {
  if (!aiPrompt.value.trim()) return;
  busy.value = true;
  error.value = "";
  try {
    const res = await callBackend<unknown>("/ask-ai", "POST", { prompt: aiPrompt.value.trim() });
    aiReply.value = JSON.stringify(res, null, 2);
  } catch (err) {
    error.value = err instanceof Error ? err.message : "AI 调用失败";
  } finally {
    busy.value = false;
  }
}

function handleOpenParams(params?: Record<string, string | number | boolean | null>) {
  if (params?.intent === "open-in-devkit" && typeof params.filePath === "string") {
    importedFile.value = params.filePath;
    draftTitle.value = params.filePath.split("/").pop() || "Imported Snippet";
    draftContent.value = `// Imported from Harbor File: ${params.filePath}\n`;
    tab.value = "snippets";
  }
}

const offOpened = client.on("window-opened", (payload) => {
  handleOpenParams(payload as Record<string, string | number | boolean | null> | undefined);
});

onMounted(async () => {
  try {
    const ctx = await client.ready();
    context.value = ctx;
    theme.initialize(ctx);
    handleOpenParams(ctx.params);
    await loadSnippets();
    if (!isWidget.value) await loadStatus();
  } catch (err) {
    error.value = err instanceof Error ? err.message : "初始化失败";
  }
});

onBeforeUnmount(() => {
  offOpened();
  theme.stop();
  client.destroy();
});
</script>

<template>
  <main v-if="isWidget" class="widget-view">
    <header>
      <strong>DevKit 代码片段</strong>
      <button type="button" @click="client.widgets.openApp()">打开</button>
    </header>
    <p v-if="error" class="err">{{ error }}</p>
    <ul v-else-if="snippets.length">
      <li v-for="item in snippets.slice(0, 4)" :key="item.id">
        <strong>{{ item.title }}</strong>
        <span>{{ item.kind }}</span>
      </li>
    </ul>
    <p v-else class="muted">暂无保存的代码片段</p>
  </main>

  <main v-else class="devkit-shell">
    <nav class="tabs">
      <button type="button" :aria-pressed="tab === 'snippets'" @click="tab = 'snippets'">代码片段</button>
      <button type="button" :aria-pressed="tab === 'runtime'" @click="tab = 'runtime'; loadStatus()">运行与能力</button>
      <button type="button" :aria-pressed="tab === 'workspace'" @click="tab = 'workspace'; loadWorkspace()">工作区 SDK</button>
      <button type="button" :aria-pressed="tab === 'ai'" @click="tab = 'ai'">AI 联调</button>
    </nav>

    <p v-if="error" class="banner err">{{ error }}</p>
    <p v-else-if="notice" class="banner ok">{{ notice }}</p>
    <p v-if="importedFile" class="banner info">已通过文件关联导入：{{ importedFile }}</p>

    <section v-if="tab === 'snippets'" class="pane split">
      <div class="card">
        <h3>新增代码 / API 片段</h3>
        <label>标题<input v-model="draftTitle" placeholder="例如 Health check" /></label>
        <label>类型
          <select v-model="draftKind">
            <option value="code">代码片段</option>
            <option value="api">API 草稿</option>
          </select>
        </label>
        <label>内容<textarea v-model="draftContent" rows="8" placeholder="输入片段正文..." /></label>
        <button type="button" class="primary" :disabled="busy" @click="saveSnippet">保存片段</button>
      </div>
      <div class="card">
        <h3>已保存片段 ({{ snippets.length }})</h3>
        <div v-if="!snippets.length" class="muted">暂无片段</div>
        <article v-for="item in snippets" :key="item.id" class="snippet">
          <div class="snippet-head">
            <strong>{{ item.title }}</strong>
            <span class="badge">{{ item.kind }}</span>
            <button type="button" @click="deleteSnippet(item.id)">删除</button>
          </div>
          <pre>{{ item.content }}</pre>
        </article>
      </div>
    </section>

    <section v-else-if="tab === 'runtime'" class="pane">
      <div class="card" v-if="status">
        <h3>Native AOT 后端进程状态</h3>
        <dl class="kv">
          <dt>调用账号</dt><dd>{{ status.username }} ({{ status.isAdmin ? "管理员" : "普通用户" }})</dd>
          <dt>Sudo 提权</dt><dd>{{ status.sudoActive ? "活跃" : "未提权" }}</dd>
          <dt>进程 PID</dt><dd>{{ status.pid }}</dd>
          <dt>运行时长</dt><dd>{{ status.uptimeSeconds }} 秒</dd>
          <dt>私有数据目录</dt><dd class="mono">{{ status.dataDir }}</dd>
          <dt>获批能力</dt><dd>{{ status.grantedCapabilities.join("、") || "无" }}</dd>
        </dl>
        <button type="button" class="primary" :disabled="busy" @click="sendTestNotification">
          发送 SDK 系统通知测试
        </button>
      </div>
    </section>

    <section v-else-if="tab === 'workspace'" class="pane">
      <div class="card">
        <h3>kernel-sdk.sock 工作区列表</h3>
        <button type="button" @click="loadWorkspace">刷新</button>
        <pre class="code-out">{{ workspaceText || "暂无数据" }}</pre>
      </div>
    </section>

    <section v-else class="pane">
      <div class="card">
        <h3>AI SDK 联调</h3>
        <textarea v-model="aiPrompt" rows="4" placeholder="输入测试提示词..." />
        <button type="button" class="primary" :disabled="busy" @click="askAi">发送请求</button>
        <pre v-if="aiReply" class="code-out">{{ aiReply }}</pre>
      </div>
    </section>
  </main>
</template>

<style scoped>
.devkit-shell {
  height: 100vh;
  display: flex;
  flex-direction: column;
  background: var(--bg);
  color: var(--text);
  font-size: 13px;
}
.tabs {
  display: flex;
  gap: 8px;
  padding: 10px 14px 0;
  border-bottom: 1px solid var(--border);
  background: var(--surface);
}
.tabs button {
  padding: 8px 12px;
  border: 0;
  border-bottom: 2px solid transparent;
  background: transparent;
  color: var(--text-muted);
  cursor: pointer;
}
.tabs button[aria-pressed="true"] {
  color: var(--accent);
  border-bottom-color: var(--accent);
  font-weight: 600;
}
.pane {
  flex: 1;
  overflow: auto;
  padding: 14px;
}
.split {
  display: grid;
  grid-template-columns: 1fr 1.2fr;
  gap: 12px;
}
.card {
  display: flex;
  flex-direction: column;
  gap: 10px;
  padding: 14px;
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--surface);
}
.card h3 {
  margin: 0;
  font-size: 14px;
}
label {
  display: flex;
  flex-direction: column;
  gap: 4px;
}
input, select, textarea {
  padding: 7px 10px;
  border: 1px solid var(--border);
  border-radius: 6px;
  background: var(--bg);
  color: var(--text);
}
button {
  padding: 6px 12px;
  border: 1px solid var(--border);
  border-radius: 6px;
  background: var(--surface);
  color: var(--text);
  cursor: pointer;
}
button.primary {
  background: var(--accent);
  border-color: var(--accent);
  color: var(--on-accent, #fff);
  align-self: flex-start;
}
.snippet {
  border: 1px solid var(--border);
  border-radius: 6px;
  padding: 10px;
}
.snippet-head {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-bottom: 6px;
}
.snippet-head button {
  margin-left: auto;
}
.badge {
  font-size: 11px;
  padding: 1px 6px;
  border-radius: 999px;
  background: var(--control-hover);
}
pre {
  margin: 0;
  white-space: pre-wrap;
  word-break: break-word;
  font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
  font-size: 12px;
}
.code-out {
  padding: 10px;
  border-radius: 6px;
  background: var(--bg);
  border: 1px solid var(--border);
}
.kv {
  display: grid;
  grid-template-columns: 110px 1fr;
  gap: 6px 10px;
  margin: 0;
}
.kv dt { color: var(--text-muted); }
.kv dd { margin: 0; }
.mono { font-family: ui-monospace, SFMono-Regular, Menlo, monospace; font-size: 12px; }
.banner {
  margin: 10px 14px 0;
  padding: 8px 12px;
  border-radius: 6px;
  font-size: 12px;
}
.banner.err, .err { color: #c42b1c; }
.banner.err { background: color-mix(in srgb, #c42b1c 12%, transparent); }
.banner.ok { background: color-mix(in srgb, #107c10 14%, transparent); color: #107c10; }
.banner.info { background: color-mix(in srgb, var(--accent) 12%, transparent); color: var(--accent); }
.muted { color: var(--text-muted); }
.widget-view {
  padding: 10px;
  height: 100vh;
  background: var(--surface);
  color: var(--text);
  display: flex;
  flex-direction: column;
  gap: 6px;
  font-size: 12px;
}
.widget-view header {
  display: flex;
  align-items: center;
  justify-content: space-between;
}
.widget-view ul {
  margin: 0;
  padding: 0;
  list-style: none;
  display: flex;
  flex-direction: column;
  gap: 4px;
}
.widget-view li {
  display: flex;
  justify-content: space-between;
  padding: 4px 6px;
  border-radius: 4px;
  background: var(--bg);
}
</style>
