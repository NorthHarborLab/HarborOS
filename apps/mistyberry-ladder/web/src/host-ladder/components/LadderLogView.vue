<script setup lang="ts">
import { computed, onBeforeUnmount, ref, shallowRef, watch } from "vue";
import { createTranslator, desktopLocale, useDesktopTimeZone } from "@mistyberry/desktop-sdk";
import { Pause, Play, Search } from "lucide-vue-next";
import type { Client } from "../definitions/types";
import type { NodeLocation } from "../locations";
import { describeLog, logLevels, type LogBatch, type LogEntry, type LogLevel } from "../logs";

const props = defineProps<{
  client: Client;
  running: boolean;
  events: string[];
  label: (id: string) => string;
  nodeLocation: (id: string) => NodeLocation;
}>();
const t = createTranslator({
  network: { "zh-CN": "请求与诊断", "en-US": "Requests & diagnostics" },
  service: { "zh-CN": "服务操作", "en-US": "Service events" },
  severity: { "zh-CN": "最低日志等级", "en-US": "Minimum log level" },
  find: { "zh-CN": "搜索目标、应用或规则", "en-US": "Search targets, apps or rules" },
  pause: { "zh-CN": "暂停显示", "en-US": "Pause display" },
  resume: { "zh-CN": "继续显示", "en-US": "Resume display" },
  live: { "zh-CN": "实时更新", "en-US": "Live" },
  paused: { "zh-CN": "已暂停显示", "en-US": "Display paused" },
  waiting: { "zh-CN": "等待核心事件", "en-US": "Waiting for events" },
  offline: { "zh-CN": "代理已停止", "en-US": "Proxy stopped" },
  failed: { "zh-CN": "无法读取日志，正在重试", "en-US": "Unable to read logs. Retrying" },
  empty: { "zh-CN": "暂无符合条件的日志", "en-US": "No matching events" },
  missed: { "zh-CN": "缓冲区已覆盖的记录", "en-US": "Events overwritten in buffer" },
  hint: {
    "zh-CN": "Debug 包含每条连接的分流记录和 DNS 诊断，最多保留最近 1,024 条。",
    "en-US": "Debug includes connection routing and DNS diagnostics. Up to 1,024 events are kept.",
  },
});
const level = ref<LogLevel>("info");
const service = ref(false);
const search = ref("");
const paused = ref(false);
const connected = ref(false);
const failed = ref(false);
const missed = ref(0);
const items = shallowRef<LogEntry[]>([]);
const frozen = shallowRef<LogEntry[]>([]);
const { resolvedTimeZone } = useDesktopTimeZone();
const clock = computed(
  () =>
    new Intl.DateTimeFormat(desktopLocale.value, {
      timeZone: resolvedTimeZone.value,
      hourCycle: "h23",
      hour: "2-digit",
      minute: "2-digit",
      second: "2-digit",
      fractionalSecondDigits: 3,
    }),
);
const status = computed(() => {
  if (!props.running) return t("offline");
  if (failed.value) return t("failed");
  if (paused.value) return t("paused");
  return connected.value ? t("live") : t("waiting");
});
const rows = computed(() => {
  const query = search.value.trim().toLowerCase();
  return (paused.value ? frozen.value : items.value)
    .map((entry) => ({ ...entry, ...describeLog(entry.message, props.label, props.nodeLocation) }))
    .filter((entry) => !query || entry.display.toLowerCase().includes(query));
});
function pause() {
  paused.value = !paused.value;
  frozen.value = paused.value ? items.value : [];
}

let timer: number | undefined;
let disposed = false;
let fetching = false;
let stream = "";
let after = 0;
async function poll() {
  if (fetching || disposed || service.value || !props.running) return;
  fetching = true;
  const selected = level.value;
  let wait = 800;
  try {
    const response = await props.client.appBackend.request({
      method: "GET",
      path: "/logs/live",
      query: { level: selected, stream, after },
    });
    if (response.status !== 200) throw new Error();
    const batch = JSON.parse(response.bodyText) as LogBatch;
    if (disposed || selected !== level.value || service.value || !props.running) return;
    if (batch.stream !== stream) {
      stream = batch.stream;
      items.value = [];
      missed.value = 0;
    }
    if (batch.entries.length)
      items.value = [...batch.entries.reverse(), ...items.value].slice(0, 1024);
    after = batch.cursor;
    missed.value += batch.missed;
    connected.value = batch.connected;
    failed.value = false;
    if (batch.more) wait = 30;
  } catch {
    failed.value = true;
    wait = 2000;
  } finally {
    fetching = false;
    if (!disposed && !service.value && props.running) timer = window.setTimeout(poll, wait);
  }
}
watch(level, () => {
  stream = "";
  after = 0;
  items.value = [];
  frozen.value = [];
  paused.value = false;
  missed.value = 0;
});
watch(
  [level, service, () => props.running],
  () => {
    window.clearTimeout(timer);
    connected.value = false;
    void poll();
  },
  { immediate: true },
);
onBeforeUnmount(() => {
  disposed = true;
  window.clearTimeout(timer);
});
</script>

<template>
  <div class="log-view">
    <div class="row tools">
      <div class="tabs">
        <button :class="{ chosen: !service }" :aria-pressed="!service" @click="service = false">
          {{ t("network") }}
        </button>
        <button :class="{ chosen: service }" :aria-pressed="service" @click="service = true">
          {{ t("service") }}
        </button>
      </div>
      <template v-if="!service">
        <select v-model="level" :aria-label="t('severity')" :title="t('severity')">
          <option v-for="option in logLevels" :key="option" :value="option">
            {{ option.toUpperCase() }}
          </option>
        </select>
        <label class="search">
          <Search :size="15" />
          <input v-model="search" type="search" :placeholder="t('find')" :aria-label="t('find')" />
        </label>
        <button class="action" @click="pause">
          <component :is="paused ? Play : Pause" :size="14" />
          {{ paused ? t("resume") : t("pause") }}
        </button>
      </template>
    </div>
    <div v-if="service" class="log-list" tabindex="0" :aria-label="t('service')">
      <div v-for="(line, index) in events" :key="index" class="event">{{ line }}</div>
      <p v-if="!events.length">{{ t("empty") }}</p>
    </div>
    <template v-else>
      <div class="log-state">
        <span role="status">{{ status }}</span>
        <span v-if="missed" class="warning"
          >{{ t("missed") }} · {{ missed.toLocaleString(desktopLocale) }}</span
        >
        <span>{{ t("hint") }}</span>
      </div>
      <div class="log-list" tabindex="0" :aria-label="t('network')">
        <div v-for="entry in rows" :key="entry.id" class="log-line" :class="entry.level">
          <time :datetime="new Date(entry.timeMs).toISOString()">{{
            clock.format(entry.timeMs)
          }}</time>
          <strong>{{ entry.level.toUpperCase() }}</strong>
          <span v-if="entry.protocol" class="payload">
            <b>{{ entry.protocol }}</b> {{ entry.source }} →
            <b class="target">{{ entry.target }}</b>
            <span v-if="entry.detail" class="detail">{{ entry.detail }}</span>
          </span>
          <span v-else class="payload">{{ entry.display }}</span>
        </div>
        <p v-if="!rows.length">{{ t("empty") }}</p>
      </div>
    </template>
  </div>
</template>

<style scoped>
.log-view {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
}
.tools {
  padding: 0 16px 8px;
  flex-wrap: wrap;
  gap: 8px;
}
.tools .search {
  flex: 1 1 150px;
  min-width: 120px;
}
.tools .search input {
  min-width: 0;
  width: 100%;
}
.action {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 6px;
  border-radius: 4px;
  height: 32px;
  padding: 0 12px;
  color: var(--text);
  background: var(--control);
  border: 1px solid var(--border-strong);
}
.action:hover {
  background: var(--control-hover);
}
.log-state {
  display: flex;
  padding: 0 16px 10px;
  gap: 4px 14px;
  flex-wrap: wrap;
  font-size: 12px;
  color: var(--text-muted);
}
.log-list {
  flex: 1;
  min-height: 0;
  overflow: auto;
  border-top: 1px solid var(--border);
  font: 12px / 1.65 var(--font-mono);
  font-variant-numeric: tabular-nums;
  user-select: text;
}
.log-list p {
  text-align: center;
  color: var(--text-muted);
  font-family: var(--font-sans);
}
.log-line,
.event {
  padding: 6px 16px;
  border-bottom: 1px solid var(--border);
  overflow-wrap: anywhere;
}
.log-line {
  display: grid;
  grid-template-columns: 13ch 8ch minmax(0, 1fr);
  column-gap: 8px;
  content-visibility: auto;
  contain-intrinsic-size: auto 46px;
}
.log-line:hover,
.event:hover {
  background: var(--surface-muted);
}
.log-line time,
.detail {
  color: var(--text-muted);
}
.detail {
  display: block;
}
.payload {
  white-space: pre-wrap;
}
.info strong,
.target {
  color: var(--accent);
}
.debug strong {
  color: var(--violet);
}
.warning strong,
.log-state .warning {
  color: var(--warning);
}
.error strong {
  color: var(--danger);
}
.warning {
  background: var(--warning-soft);
}
.error {
  background: var(--danger-soft);
}
@media (max-width: 760px) {
  .log-line {
    grid-template-columns: 13ch minmax(0, 1fr);
  }
  .payload {
    grid-column: 1 / -1;
  }
}
</style>
