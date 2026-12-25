<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { createDesktopClient } from "@harbor/desktop-sdk";
import { bindModuleTheme } from "@harbor/desktop-sdk/ui/theme";

const client = createDesktopClient();
const theme = bindModuleTheme(client);
const messages = {
  "zh-CN": { title: "后端状态", refresh: "刷新", loading: "正在连接", error: "连接失败", file: "文件路径" },
  "en-US": { title: "Backend status", refresh: "Refresh", loading: "Connecting", error: "Connection failed", file: "File path" },
};
const locale = ref<keyof typeof messages>("zh-CN");
const t = computed(() => messages[locale.value]);
const widget = ref(false);
const file = ref("");
const status = ref("");
const busy = ref(true);

function opened(params: unknown) {
  if (params && typeof params === "object" && "intent" in params && params.intent === "show-path"
      && "filePath" in params && typeof params.filePath === "string") {
    file.value = params.filePath;
  }
}

async function refresh() {
  busy.value = true;
  try {
    const res = await client.appBackend.request({ method: "GET", path: "/status" });
    status.value = res.status === 200 ? res.bodyText : "";
  } catch {
    status.value = "";
  } finally {
    busy.value = false;
  }
}

const unsubscribe = client.on("window-opened", opened);
onMounted(async () => {
  try {
    const context = await client.ready();
    theme.initialize(context);
    locale.value = context.locale?.startsWith("en") ? "en-US" : "zh-CN";
    document.documentElement.lang = locale.value;
    widget.value = context.mode === "widget";
    opened(context.params);
    await refresh();
  } catch {
    busy.value = false;
  }
});

onBeforeUnmount(() => {
  unsubscribe();
  theme.stop();
  client.destroy();
});
</script>

<template>
  <main :class="{ widget }">
    <header>
      <h1>{{ t.title }}</h1>
      <button v-if="!widget" :disabled="busy" @click="refresh">{{ t.refresh }}</button>
    </header>
    <output aria-live="polite">{{ busy ? t.loading : status || t.error }}</output>
    <p v-if="file && !widget">{{ t.file }} · {{ file }}</p>
  </main>
</template>

<style scoped>
main { padding: 24px; color: var(--text); overflow-wrap: anywhere; }
header { display: flex; align-items: center; justify-content: space-between; margin-bottom: 16px; }
h1 { margin: 0; font-size: 20px; font-weight: 600; }
button { border: 0; border-radius: 5px; padding: 7px 18px; background: var(--accent); color: var(--on-accent); }
button:disabled { opacity: .6; }
output { font-family: monospace; color: var(--text-muted); }
.widget { padding: 8px; }
.widget header { margin-bottom: 4px; }
.widget h1 { font-size: 14px; }
</style>
