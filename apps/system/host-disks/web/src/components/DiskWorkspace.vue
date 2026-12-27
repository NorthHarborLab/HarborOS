<script setup lang="ts">
import { provide, ref, computed } from "vue";
import {
  Database,
  Layers,
  Shield,
  RefreshCw,
  CalendarClock,
  PackageX,
  Circle,
} from "lucide-vue-next";
import { createWorkspace, workspaceKey } from "../api";
import { labels, reconciling } from "../rules";
import { riskText } from "../riskText";
import { t } from "../text";
import type { Client } from "../definitions/types";
import DisksPartitionsView from "./DisksPartitionsView.vue";
import RaidArraysView from "./RaidArraysView.vue";
import HighRiskOperationModal from "./HighRiskOperationModal.vue";
import ConfigModal from "./ConfigModal.vue";
const { client } = defineProps<{ client: Client }>();
const w = createWorkspace(client);
provide(workspaceKey, w);
const raid = ref(false),
  settings = ref(false);
const topology = computed(() => w.topology);
const missing = computed(() => {
  const tools = topology.value?.capabilities;
  return tools
    ? [!tools.mdadmAvailable && "mdadm", !tools.cryptsetupAvailable && "cryptsetup"]
        .filter(Boolean)
        .join(", ")
    : "";
});
const connected = computed(() => topology.value?.hostAgentConnected && !w.offline);
</script>
<template>
  <main class="work">
    <header class="strip top">
      <nav class="tabs">
        <button :aria-pressed="!raid" @click="raid = false">
          <Database :size="16" />{{ t("磁盘与分区") }}
        </button>
        <button :aria-pressed="raid" @click="raid = true">
          <Layers :size="16" />{{ t("RAID 阵列") }}
        </button>
      </nav>
      <span class="connection" :class="connected ? 'good' : 'warning'" role="status"
        ><Circle :size="10" fill="currentColor" />HostAgent
        {{ t(connected ? "在线" : w.loading ? "连接中" : "断线") }}</span
      >
      <template v-if="topology">
        <button
          v-if="missing"
          class="button missing-tool"
          :title="t('打开软件包安装')"
          @click="w.report(() => client.window.open('host-packages'))"
        >
          <PackageX :size="16" />{{ missing }} {{ t("缺失") }}
        </button>
        <button
          class="button"
          :disabled="!topology.sudoPermitted || topology.sudoElevated || w.busy"
          @click="w.report(() => w.run(w.elevate, false))"
        >
          <Shield :size="16" />{{
            t(
              topology.sudoElevated
                ? "Sudo 已提权"
                : topology.sudoPermitted
                  ? "Sudo 提权"
                  : "Sudo 无权限",
            )
          }}
        </button>
        <button v-if="topology.permissions.canSettings" class="button" @click="settings = true">
          <CalendarClock :size="16" />{{ t("巡检策略") }}
        </button>
      </template>
      <button class="button" :disabled="w.loading || w.busy" @click="w.refresh()">
        <RefreshCw :size="16" />{{ t("刷新") }}
      </button>
    </header>
    <div class="notices" aria-live="polite">
      <div
        v-if="w.offline || (topology && (!connected || !topology.topologyComplete))"
        class="banner warn"
      >
        {{ w.offline || topology?.incompleteReason || t("HostAgent 连接中断") }} ·
        {{ t("写操作已暂停，正在自动核对") }}
      </div>
      <div v-if="w.missing || w.unlocking" class="banner warn">{{ t(reconciling) }}</div>
      <div v-for="op in w.records.values()" :key="op.id" class="banner warn">
        {{ riskText(op.operationKind) }} · {{ op.targetDeviceSummary }} · {{ t(labels[op.status]) }}
        {{ op.errorMessage }} {{ op.recoveryGuidance }}
        <span v-if="op.status !== 'OutcomeUnknown'"> · {{ t(reconciling) }}</span>
      </div>
      <div v-if="w.notice" class="banner">
        {{ w.notice }}
        <button class="table-row-action" @click="w.notice = ''">{{ t("关闭") }}</button>
      </div>
    </div>
    <template v-if="topology">
      <DisksPartitionsView v-show="!raid" :topology="topology" />
      <RaidArraysView v-if="raid" :t="topology" />
      <HighRiskOperationModal v-if="w.action" :action="w.action" :t="topology" />
      <ConfigModal v-if="settings" mode="settings" @close="settings = false" />
    </template>
  </main>
</template>
