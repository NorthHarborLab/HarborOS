<script setup lang="ts">
import type { LadderEvaluation, LadderProbe, LadderState } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { createTranslator } from "@mistyberry/desktop-sdk/ui/locale";
import type { Application } from "../definitions/types";
import { computed, ref, shallowRef, watch } from "vue";
import { ArrowRight, Route, AppWindow, Check } from "lucide-vue-next";
import { layers } from "../policy";
import type { Client } from "../definitions/types";
import DataGrid from "./DataGrid.vue";
const props = defineProps<{
  apps: Application[];
  initial: LadderProbe;
  state: LadderState;
  api: Client["hostLadder"];
  label: (id: string) => string;
  execute: (f: () => Promise<void>) => Promise<boolean>;
  busy: boolean;
}>();
const input = ref({ ...props.initial }),
  result = ref<LadderEvaluation>();
const t = createTranslator({
  choose: { "zh-CN": "选择系统应用", "en-US": "Choose a system app" },
  select: { "zh-CN": "确认选择", "en-US": "Select" },
  search: { "zh-CN": "搜索应用名称或路径", "en-US": "Search by app name or path" },
  manual: { "zh-CN": "进程名或可执行路径", "en-US": "Process name or executable path" },
  none: {
    "zh-CN": "没有匹配的应用，可在下方手动填写路径",
    "en-US": "No matches. Enter a path below.",
  },
  running: { "zh-CN": "运行中", "en-US": "Running" },
  stopped: { "zh-CN": "已停止", "en-US": "Stopped" },
  clear: { "zh-CN": "清除选择", "en-US": "Clear selection" },
});
const dialog = ref(false),
  query = ref(""),
  path = ref("");
const snapshot = shallowRef<Application[]>([]);
const matches = computed(() => {
  const q = query.value.trim().toLowerCase();
  return snapshot.value.filter((a) => a.path && (a.name + " " + a.path).toLowerCase().includes(q));
});
function choose() {
  query.value = "";
  path.value = input.value.path;
  snapshot.value = props.apps;
  dialog.value = true;
}
function accept() {
  input.value.path = path.value.trim();
  dialog.value = false;
}
function clearResult() {
  result.value = undefined;
}
watch(input, clearResult, { deep: true });
watch(() => props.state.version, clearResult);
function test() {
  const version = props.state.version;
  const probe = { ...input.value };
  void props.execute(async () => {
    const next = await props.api.evaluate({ version, probe });
    if (version === props.state.version && JSON.stringify(probe) === JSON.stringify(input.value))
      result.value = next;
  });
}
</script>
<template>
  <div class="test-body">
    <form class="editor probe-input" @submit.prevent="test">
      <label
        >系统应用
        <button
          type="button"
          class="button picker"
          aria-haspopup="dialog"
          :title="input.path || t('choose')"
          @click="choose"
        >
          <AppWindow :size="16" /><span>{{
            apps.find((a) => a.path === input.path)?.name || input.path || t("choose")
          }}</span>
        </button>
      </label>
      <label>目标域名<input v-model.trim="input.host" placeholder="api.github.com" /></label>
      <label>目标 IP<input v-model.trim="input.ip" placeholder="可选，不发起 DNS 查询" /></label>
      <label>来源 IP<input v-model.trim="input.source" placeholder="可选" /></label>
      <label
        >协议<select v-model="input.network">
          <option>TCP</option>
          <option>UDP</option>
        </select></label
      >
      <label
        >目标端口<input v-model.number="input.port" type="number" min="1" max="65535" required
      /></label>
      <label>系统 UID<input v-model.trim="input.uid" placeholder="可选" /></label>
      <button class="button primary" :disabled="busy">开始测试 <ArrowRight :size="15" /></button>
    </form>
    <div v-if="result" class="trace-result">
      <div class="decision">
        <small>预期出口 · 草稿 v{{ state.version }}</small>
        <h2>{{ result.outbound ? label(result.outbound) : "信息不足，无法确定出口" }}</h2>
        <div>DNS · {{ result.dns }}</div>
        <small v-if="result.warnings.length">{{ result.warnings.join(" · ") }}</small>
      </div>
      <DataGrid
        title="匹配过程"
        filter=""
        :items="
          result.steps.map((x, i) => ({
            id: String(i),
            index: i,
            name: layers[x.layer] + ' · ' + x.name,
            detail: x.detail || '剩余连接',
            status:
              x.status +
              (x.status === '命中' || x.status === '候选' ? ' → ' + label(x.outbound) : ''),
            actions: [],
          }))
        "
      />
    </div>
    <div v-else class="test-empty">
      <Route :size="36" />
      <h2>预览连接将使用的出口</h2>
      <small
        >仅试算草稿 v{{
          state.version
        }}，不会访问目标或改变网络。<br />填写应用路径和目标地址可减少不确定的匹配。</small
      >
    </div>
    <FormModal
      :open="dialog"
      :title="t('choose')"
      :show-reset="false"
      :confirm-text="t('select')"
      @confirm="accept"
      @cancel="dialog = false"
    >
      <div class="picker-body">
        <input
          v-model="query"
          type="search"
          :aria-label="t('search')"
          :placeholder="t('search')"
          @keydown.enter.prevent="matches.length === 1 && (path = matches[0]!.path)"
        />
        <div class="results">
          <button
            type="button"
            v-for="app in matches"
            :key="app.path"
            :aria-pressed="path === app.path"
            :title="app.path"
            @click="path = app.path"
            @dblclick="accept"
          >
            <AppWindow :size="17" /><span
              >{{ app.name }}<small>{{ app.path }}</small></span
            >
            <small>{{ app.processes ? t("running") : t("stopped") }}</small
            ><Check v-if="path === app.path" :size="16" />
          </button>
          <small v-if="!matches.length">{{ t("none") }}</small>
        </div>
        <div class="row">
          <input v-model="path" :aria-label="t('manual')" :placeholder="t('manual')" />
          <button type="button" class="text-action" :disabled="!path" @click="path = ''">
            {{ t("clear") }}
          </button>
        </div>
      </div>
    </FormModal>
  </div>
</template>
<style scoped>
.picker-body {
  display: grid;
  gap: 12px;
  width: 100%;
  padding: 0 12px;
  min-width: 0;
  grid-template-columns: minmax(0, 1fr);
}
.picker-body input {
  width: 100%;
  min-width: 0;
}
.results {
  overflow: auto;
  height: min(38vh, 340px);
  padding: 4px;
  border: 1px solid var(--border);
  border-radius: 6px;
}
.results button {
  width: 100%;
  display: grid;
  grid-template-columns: 20px minmax(0, 1fr) auto 18px;
  align-items: center;
  gap: 10px;
  text-align: start;
  background: transparent;
  border: 0;
  padding: 8px;
  color: var(--text);
  border-radius: 4px;
  font: inherit;
}
.results button:hover {
  background: var(--control-hover);
}
.results button[aria-pressed="true"] {
  background: var(--accent-soft);
  color: var(--accent-text);
}
.picker {
  min-width: 0;
  justify-content: flex-start;
}
.picker span,
.results span,
.results small {
  display: block;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
.picker svg {
  flex: none;
}
</style>
