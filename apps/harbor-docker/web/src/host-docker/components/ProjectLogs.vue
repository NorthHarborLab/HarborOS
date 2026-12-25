<script setup lang="ts">
import { t } from "../i18n";
import { client } from "../desktop";
import type { DesktopHostDockerContainerItem } from "@harbor/desktop-sdk";
import { Copy, RefreshCw } from "lucide-vue-next";
import { onBeforeUnmount, ref, watch } from "vue";
import type { HostDockerModuleApi } from "../api";
import { errorMessage } from "../helpers";
const props = defineProps<{
  api: HostDockerModuleApi;
  items: DesktopHostDockerContainerItem[];
  aggregate?: boolean;
}>();
const emit = defineEmits<{ notify: [message: string, kind?: "success" | "error"] }>();
const text = ref("");
const loading = ref(false);
const errors = ref<string[]>([]);
let request = 0;
async function refresh() {
  const id = ++request;
  const entries: { timestamp: string; line: string }[] = [];
  const items = props.items;
  const failures: string[] = [];
  loading.value = true;
  text.value = "";
  errors.value = [];
  for (let offset = 0; offset < items.length; offset += 4) {
    await Promise.all(
      items.slice(offset, offset + 4).map(async (item) => {
        try {
          const logs = await props.api.containerLogs(item.id, {
            tail: props.aggregate ? 100 : 200,
            timestamps: true,
          });
          for (const entry of logs.items) {
            const timestamp = entry.timestamp ?? "";
            const time = timestamp.includes("T") ? timestamp.slice(11, 19) : timestamp;
            entries.push({
              timestamp,
              line: [time, props.aggregate ? item.name : "", entry.message]
                .filter(Boolean)
                .join("   "),
            });
          }
        } catch (error) {
          failures.push(item.name + " · " + errorMessage(error, t("日志读取失败")));
        }
      }),
    );
    if (id !== request) return;
  }
  if (props.aggregate) entries.sort((a, b) => a.timestamp.localeCompare(b.timestamp));
  text.value = entries.map((entry) => entry.line).join("\n");
  errors.value = failures;
  loading.value = false;
}
async function copy() {
  try {
    await client.clipboard.writeText(text.value);
    emit("notify", t("已复制日志"));
  } catch {
    emit("notify", t("复制失败，可选中日志手动复制"), "error");
  }
}
watch(() => props.items, refresh, { immediate: true });
onBeforeUnmount(() => {
  request++;
});
</script>
<template>
  <Teleport to="#hd-log-actions" :disabled="!!aggregate" defer>
    <div class="hd-inline actions">
      <span v-if="aggregate" class="hd-muted">{{ t("每个容器最近 100 行") }}</span>
      <button class="hd-link" :disabled="!text" @click="copy">
        <Copy :size="14" />{{ t("复制") }}
      </button>
      <button class="hd-link" :disabled="loading" @click="refresh">
        <RefreshCw :size="14" />{{ t("刷新") }}
      </button>
    </div>
  </Teleport>
  <div class="log-panel">
    <div v-for="message in errors" :key="message" role="alert">{{ message }}</div>
    <pre v-if="text" class="hd-mono">{{ text }}</pre>
    <span v-else-if="!errors.length" class="hd-muted">{{
      loading ? t("正在读取日志…") : t("暂无日志")
    }}</span>
  </div>
</template>
<style scoped>
.actions {
  justify-content: flex-end;
  white-space: nowrap;
}
.actions span {
  margin-right: auto;
}
.log-panel {
  flex: 1;
  min-height: 0;
  overflow: auto;
  padding: 12px 6px;
  overflow-wrap: anywhere;
}
[role="alert"] {
  color: var(--danger);
}
pre {
  white-space: pre-wrap;
  font-size: 12px;
  line-height: 21px;
  margin: 0;
}
</style>
