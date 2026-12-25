<script setup lang="ts">
import type { LadderEvaluation, LadderProbe, LadderState } from "@harbor/desktop-sdk";
import { ref, watch } from "vue";
import { ArrowRight, Route } from "lucide-vue-next";
import { layers } from "../policy";
import type { Client } from "../definitions/types";
import DataGrid from "./DataGrid.vue";
const props = defineProps<{
  initial: LadderProbe;
  state: LadderState;
  api: Client["hostLadder"];
  label: (id: string) => string;
  execute: (f: () => Promise<void>) => Promise<boolean>;
  busy: boolean;
}>();
const input = ref({ ...props.initial }),
  result = ref<LadderEvaluation>();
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
        >系统应用<input
          v-model.trim="input.path"
          list="ladder-probe-apps"
          placeholder="进程名或可执行路径"
      /></label>
      <datalist id="ladder-probe-apps">
        <option v-for="a in state.runtime.apps" :key="a.path" :value="a.path">{{ a.name }}</option>
      </datalist>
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
  </div>
</template>
