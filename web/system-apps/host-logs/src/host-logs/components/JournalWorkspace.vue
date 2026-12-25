<script setup lang="ts">
import type { LogsApi } from "../api";
import { Download, RefreshCw, Search, ScrollText } from "lucide-vue-next";
import { computed, onMounted, ref, watch } from "vue";
import { priorities, ranges } from "../definitions/constants";
import type { LogFilters } from "../definitions/types";
import { downloadLogs } from "../journal";
import JournalEntry from "./JournalEntry.vue";
import JournalMaintenance from "./JournalMaintenance.vue";
import { useJournal } from "../useJournal";

const props = defineProps<{
  logs: LogsApi["logs"];
  elevate: LogsApi["elevate"];
  canManage: boolean;
}>();
const filters = defineModel<LogFilters>({ required: true });
const draft = ref(filters.value.search);
const stream = ref<HTMLElement>();
const { sources, units, result, busy, live, queryError, sourceError, refresh, query } = useJournal(
  props.logs,
  filters,
);

const notice = computed(() => {
  if (result.value?.notice) return result.value.notice;
  if ((result.value?.journaldAvailable ?? sources.value?.journaldAvailable) === false)
    return "宿主机未提供 Journald 日志";
  return "";
});

function search() {
  const value = draft.value.trim();
  if (filters.value.search === value) void query();
  else filters.value = { ...filters.value, search: value };
}

watch(filters, () => {
  draft.value = filters.value.search;
  if (stream.value) stream.value.scrollTop = 0;
});
onMounted(refresh);
</script>

<template>
  <section class="journal" aria-label="系统日志流">
    <Teleport defer to="#view-actions">
      <label class="live"> <input v-model="live" type="checkbox" />实时跟踪 </label>
      <button
        class="button"
        :disabled="!result?.items.length"
        @click="result && downloadLogs(result.items)"
      >
        <Download :size="14" />导出文本
      </button>
    </Teleport>
    <JournalMaintenance
      v-if="canManage"
      :logs="logs"
      :elevate="elevate"
      :connected="sources?.hostAgentConnected === true"
      @cleaned="refresh"
    />
    <form class="filters" @submit.prevent="search">
      <select v-model="filters.unit" aria-label="服务单元">
        <option value="">全部服务单元</option>
        <option v-for="unit in units" :key="unit" :value="unit">{{ unit }}</option>
      </select>
      <select v-model="filters.priority" aria-label="日志级别">
        <option v-for="(label, value) in priorities" :key="value" :value="value">
          {{ label }}
        </option>
      </select>
      <select v-model="filters.sinceMinutes" aria-label="时间范围">
        <option v-for="[minutes, label] in ranges" :key="minutes" :value="minutes">
          {{ label }}
        </option>
      </select>
      <input
        v-model="draft"
        type="search"
        aria-label="消息关键词"
        placeholder="消息关键词"
        @search="!draft && filters.search && search()"
      />
      <button class="button primary" type="submit"><Search :size="14" />查询</button>
      <button
        class="button"
        type="button"
        :disabled="busy"
        aria-label="刷新日志和服务单元"
        @click="refresh"
      >
        <RefreshCw :size="14" />
      </button>
    </form>
    <p v-if="sourceError" class="error" role="alert">{{ sourceError }}</p>
    <p v-if="queryError" class="error" role="alert">{{ queryError }}</p>
    <p v-if="notice" class="notice" role="status">{{ notice }}</p>
    <div ref="stream" class="stream" :aria-busy="busy">
      <div v-if="!result?.items.length" class="empty">
        <ScrollText :size="32" />
        {{ busy ? "正在查询日志…" : queryError ? "请检查筛选条件后重试" : "没有匹配的日志" }}
      </div>
      <div v-if="result?.items.length" class="log-line log-head">
        <span></span>
        <span>时间</span>
        <span class="level-title">级别</span>
        <span>服务单元</span>
        <span>进程 / PID</span>
        <span>消息</span>
      </div>
      <JournalEntry
        v-for="(item, index) in result?.items"
        :key="item.cursor || index"
        :item="item"
      />
    </div>
    <footer class="status">
      <span v-if="sources">宿主代理{{ sources.hostAgentConnected ? "已连接" : "未连接" }}</span>
      <span v-if="result">返回 {{ result.totalReturned }} 条</span>
      <span v-if="filters.search" class="applied">搜索「{{ filters.search }}」</span>
      <span class="tracking" :class="{ running: live }">{{
        live ? "实时跟踪中" : "手动刷新"
      }}</span>
    </footer>
  </section>
</template>
