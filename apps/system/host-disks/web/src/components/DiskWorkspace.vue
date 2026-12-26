<script setup lang="ts">
import { provide, ref, computed } from "vue";
import { createWorkspace, workspaceKey } from "../api";
import { labels, reconciling } from "../rules";
import { tabs, operations } from "../definitions/constants";
import type { Client } from "../definitions/types";
import DisksPartitionsView from "./DisksPartitionsView.vue";
import LuksVolumesView from "./LuksVolumesView.vue";
import RaidArraysView from "./RaidArraysView.vue";
import SmartHealthView from "./SmartHealthView.vue";
import HighRiskOperationModal from "./HighRiskOperationModal.vue";
import ConfigModal from "./ConfigModal.vue";
const { client } = defineProps<{ client: Client }>();
const w = createWorkspace(client);
provide(workspaceKey, w);
const tab = ref(0),
  settings = ref(false);
const t = computed(() => w.topology);
const tools = computed(() => ({
  mdadm: t.value?.capabilities.mdadmAvailable,
  cryptsetup: t.value?.capabilities.cryptsetupAvailable,
}));
const connected = computed(() => t.value?.hostAgentConnected && !w.offline);
</script>
<template>
  <main class="work">
    <header class="strip top">
      <nav>
        <button v-for="(name, i) in tabs" :key="name" :aria-pressed="tab === i" @click="tab = i">
          {{ name }}
        </button>
      </nav>
      <span class="pill" :class="{ good: connected }"
        >HostAgent {{ connected ? "在线" : w.loading ? "连接中" : "断线" }}</span
      >
      <template v-if="t">
        <span v-for="(ok, name) in tools" :key="name" class="pill" :class="ok ? 'good' : 'warn'"
          >{{ name }} {{ ok ? "就绪" : "缺失" }}</span
        >
        <button
          v-if="!tools.mdadm || !tools.cryptsetup"
          class="table-row-action"
          @click="w.report(() => client.window.open('host-packages'))"
        >
          打开软件包安装
        </button>
        <button
          class="button"
          :disabled="!t.sudoPermitted || t.sudoElevated || w.busy"
          @click="w.report(() => w.run(w.elevate, false))"
        >
          Sudo {{ t.sudoElevated ? "已提权" : t.sudoPermitted ? "提权" : "无权限" }}
        </button>
        <button v-if="t.permissions.canSettings" class="button" @click="settings = true">
          巡检策略
        </button>
      </template>
      <button class="button" :disabled="w.loading || w.busy" @click="w.refresh()">刷新</button>
    </header>
    <div class="notices" aria-live="polite">
      <div v-if="w.offline || (t && (!connected || !t.topologyComplete))" class="banner warn">
        {{ w.offline || t?.incompleteReason || "HostAgent 连接中断" }} · 写操作已暂停，正在自动核对
      </div>
      <div v-if="w.missing || w.unlocking" class="banner warn">{{ reconciling }}</div>
      <div v-for="op in w.records.values()" :key="op.id" class="banner warn">
        {{ operations[op.operationKind][0] }} · {{ op.targetDeviceSummary }} ·
        {{ labels[op.status] }} {{ op.errorMessage }} {{ op.recoveryGuidance }} ·
        自动核对中，请勿重复提交
      </div>
      <div v-if="w.notice" class="banner">
        {{ w.notice }} <button class="table-row-action" @click="w.notice = ''">关闭</button>
      </div>
    </div>
    <template v-if="t">
      <DisksPartitionsView v-if="tab === 0" :t="t" />
      <RaidArraysView v-else-if="tab === 1" :t="t" />
      <LuksVolumesView v-else-if="tab === 2" :t="t" />
      <SmartHealthView v-else :t="t" />
      <HighRiskOperationModal v-if="w.action" :action="w.action" :t="t" />
      <ConfigModal v-if="settings" mode="settings" @close="settings = false" />
    </template>
  </main>
</template>
