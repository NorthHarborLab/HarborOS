<script setup lang="ts">
import { createDesktopClient } from "@harbor/desktop-sdk";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";
import { FolderPlus, FolderOpen, Images, RefreshCw, Unlink } from "lucide-vue-next";
import { computed, onBeforeUnmount, ref, watch } from "vue";
import { choose, load, type Source } from "./sources";

const client = createDesktopClient();
const theme = bindModuleTheme(client);
const en = ref(false);
const busy = ref(true);
const error = ref(false);
const sources = ref<Source[]>([]);
const query = ref("");
const selected = ref("");
const results = ref<string[]>();
const preview = ref<{ path: string; url: string }>();
const canPreview = computed(
  () => sources.value.find((item) => item.id === selected.value)?.preview,
);
watch([selected, query, results], () => {
  preview.value = undefined;
});
function showImage(path: string) {
  if (preview.value?.path === path) {
    preview.value = undefined;
    return;
  }
  const source = selected.value;
  const text = query.value;
  preview.value = undefined;
  void update(async () => {
    const res = await client.appBackend.request({
      path: "/sources/" + source + "/preview",
      query: { path },
    });
    if (res.status !== 200) throw new Error("preview_unavailable");
    if (text === query.value && source === selected.value) {
      const mime = /\.png$/i.test(path) ? "png" : /\.webp$/i.test(path) ? "webp" : "jpeg";
      preview.value = { path, url: "data:image/" + mime + ";base64," + res.bodyText };
    }
  });
}
const timeZone = ref<string>();
const t = (zh: string, english: string) => (en.value ? english : zh);
const date = (ms: number) =>
  new Date(ms).toLocaleString(t("zh-CN", "en-US"), { timeZone: timeZone.value });
let timer: ReturnType<typeof setInterval> | undefined;

async function update(action?: () => Promise<unknown>) {
  if (busy.value) return;
  busy.value = true;
  try {
    await action?.();
    const before = sources.value.find((item) => item.id === selected.value);
    sources.value = await load(client.appBackend);
    const current = sources.value.find((item) => item.id === selected.value);
    if (before?.completed !== current?.completed || !current?.preview) preview.value = undefined;
    if (!sources.value.some((source) => source.id === selected.value)) {
      selected.value = sources.value[0]?.id ?? "";
      results.value = undefined;
    }
    error.value = false;
  } catch {
    results.value = undefined;
    sources.value = [];
    error.value = true;
  } finally {
    busy.value = false;
  }
}
function search() {
  results.value = undefined;
  void update(async () => {
    const res = await client.appBackend.request({
      path: "/sources/" + selected.value + "/search",
      query: { q: query.value.trim() },
    });
    if (res.status !== 200) throw new Error("search_unavailable");
    results.value = JSON.parse(res.bodyText) as string[];
  });
}
function change(item: Source, method: "POST" | "DELETE") {
  void update(async () => {
    const response = await client.appBackend.request({ path: "/sources/" + item.id, method });
    if (response.status !== 204) throw new Error("change_failed");
  });
}
void client
  .ready()
  .then(async (context) => {
    theme.initialize(context);
    timeZone.value = context.timeZone;
    en.value = context.locale?.startsWith("en") ?? false;
    busy.value = false;
    await update();
    timer = setInterval(() => void update(), 15000);
  })
  .catch(() => {
    error.value = true;
    busy.value = false;
  });
onBeforeUnmount(() => {
  clearInterval(timer);
  theme.stop();
  client.destroy();
});
</script>
<template>
  <main>
    <header>
      <Images :size="28" />
      <h1>{{ t("相册", "Photos") }}</h1>
      <button :disabled="busy" :aria-label="t('刷新', 'Refresh')" @click="update()">
        <RefreshCw :size="16" />
      </button>
      <button class="primary" :disabled="busy" @click="update(() => choose(client.dialogs))">
        <FolderPlus :size="16" />{{ t("添加文件夹", "Add folder") }}
      </button>
    </header>
    <section v-if="sources.length" class="search">
      <form @submit.prevent="search">
        <select
          v-model="selected"
          :disabled="busy"
          :aria-label="t('选择来源', 'Choose a source')"
          @change="results = undefined"
        >
          <option v-for="source in sources" :key="source.id" :value="source.id">
            {{ source.root }}
          </option>
        </select>
        <input
          v-model="query"
          :disabled="busy"
          type="search"
          maxlength="120"
          :aria-label="t('搜索', 'Search')"
          :placeholder="t('图片名称或路径', 'Image name or path')"
          @input="results = undefined"
        />
        <button :disabled="busy || !query.trim() || !selected">{{ t("搜索", "Search") }}</button>
      </form>
      <small>{{ t("仅文本搜索 · 最多显示 20 项", "Text search only · Up to 20 results") }}</small>
      <ul v-if="results?.length">
        <li v-for="path in results" :key="path">
          <button
            v-if="canPreview && /\.(png|jpe?g|webp)$/i.test(path)"
            :disabled="busy"
            :aria-expanded="preview?.path === path"
            @click="showImage(path)"
          >
            {{ path }} · {{ preview?.path === path ? t("收起", "Hide") : t("预览", "Preview") }}
          </button>
          <span v-else>{{ path }}</span>
          <img v-if="preview?.path === path" :src="preview.url" :alt="path" />
        </li>
      </ul>
      <p v-else-if="results" role="status">{{ t("没有匹配的图片", "No matching images") }}</p>
    </section>
    <h2>{{ t("照片来源", "Photo sources") }}</h2>
    <p>
      {{
        t(
          "仅索引图片名称和文件信息。关闭窗口后继续，解除授权将清除索引并保留原件。",
          "Indexes image names and metadata in the background. Disconnecting clears the index and keeps your originals.",
        )
      }}
    </p>
    <div v-if="error" role="alert">
      {{
        t(
          "无法核验照片来源，请检查文件服务和应用授权后刷新。",
          "Unable to verify sources. Check Files and app permissions, then refresh.",
        )
      }}
    </div>
    <section v-else-if="!sources.length" class="empty">
      <Images :size="44" :stroke-width="1.3" />
      <h2>{{ busy ? t("正在读取…", "Loading…") : t("还没有照片来源", "No photo sources yet") }}</h2>
      <p>
        {{
          t(
            "选择本机文件夹，授权期限为 30 天。",
            "Choose a local folder to grant access for 30 days.",
          )
        }}
      </p>
    </section>
    <article v-for="item in sources" v-else :key="item.id">
      <FolderOpen :size="24" />
      <div>
        <strong>{{ item.root }}</strong>
        <p v-if="item.failures" role="status">
          {{
            item.failures >= 5
              ? t("扫描暂停，请检查目录后重试", "Paused. Check the folder and retry.")
              : t("扫描失败，将自动重试", "Scan failed. Retrying automatically.")
          }}
        </p>
        <p v-else>
          {{
            item.completed
              ? item.count + t(" 张图片 · ", " images · ") + date(item.completed)
              : t("等待后台扫描", "Queued for scanning")
          }}
        </p>
        <small>{{ t("授权到期 ", "Access expires ") }}{{ date(item.expires) }}</small>
      </div>
      <button :disabled="busy" @click="change(item, 'POST')">{{ t("重新扫描", "Rescan") }}</button>
      <button :disabled="busy" @click="change(item, 'DELETE')">
        <Unlink :size="15" />{{ t("解除授权", "Disconnect") }}
      </button>
    </article>
  </main>
</template>
<style>
.search img {
  display: block;
  max-width: 100%;
  max-height: 42vh;
  margin-block: 12px;
  object-fit: contain;
  border-radius: 8px;
}
.search {
  margin-bottom: 22px;
  overflow-wrap: anywhere;
}
form {
  display: flex;
  gap: 8px;
  margin-bottom: 4px;
}
select,
input {
  min-width: 0;
  padding: 6px 10px;
  border: 1px solid var(--border-strong);
  border-radius: 5px;
  color: inherit;
  background: var(--control);
  font: inherit;
}
select {
  max-width: 36%;
}
input {
  flex: 1;
}
body {
  margin: 0;
  background: var(--canvas);
  color: var(--text);
  font: 14px/1.5 var(--font-sans);
}
main {
  max-width: 1040px;
  margin: auto;
  padding: clamp(16px, 4vw, 40px);
}
header,
article,
button,
.empty {
  display: flex;
  align-items: center;
  gap: 10px;
}
header {
  margin-bottom: 32px;
}
h1 {
  font-size: 26px;
  margin: 0;
  flex: 1;
}
h2 {
  margin: 0;
  font-size: 18px;
}
h1,
h2,
strong {
  font-weight: 600;
}
p,
small {
  margin: 4px 0;
  color: var(--text-muted);
}
button {
  background: var(--control);
  color: inherit;
  border: 1px solid var(--border-strong);
  border-radius: 5px;
  min-height: 34px;
  padding: 6px 12px;
  font: inherit;
  cursor: pointer;
}
button:hover {
  background: var(--control-hover);
}
button.primary {
  background: var(--accent);
  color: var(--on-accent);
  border-color: transparent;
}
button.primary:hover {
  background: var(--accent-hover);
}
button:disabled {
  opacity: 0.6;
  cursor: default;
}
button:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 2px;
}
article,
.empty,
[role="alert"] {
  background: var(--surface);
  border: 1px solid var(--border);
  border-radius: 8px;
  margin-top: 14px;
  padding: 18px;
}
article div {
  flex: 1;
  overflow-wrap: anywhere;
}
.empty {
  flex-direction: column;
  gap: 6px;
  padding: 64px 18px;
}
.empty svg,
article svg,
header > svg {
  color: var(--accent);
}
[role="alert"],
[role="status"] {
  color: var(--danger);
}
@media (max-width: 640px) {
  article {
    flex-wrap: wrap;
  }
  article div {
    min-width: 80%;
  }
}
</style>
