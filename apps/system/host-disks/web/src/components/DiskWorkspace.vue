<script setup lang="ts">
import { AppSidebarLayout, type AppNavItem } from "@mistyberry/desktop-sdk";
import { provide, ref, computed } from "vue";
import { Shield, RefreshCw, CalendarClock, PackageX, Circle } from "lucide-vue-next";
import { createWorkspace, workspaceKey } from "../api";
import { reconciling } from "../rules";
import { t } from "../text";
import type { Client } from "../definitions/types";
import DisksPartitionsView from "./DisksPartitionsView.vue";
import LuksVolumesView from "./LuksVolumesView.vue";
import RaidArraysView from "./RaidArraysView.vue";
import HighRiskOperationModal from "./HighRiskOperationModal.vue";
import ConfigModal from "./ConfigModal.vue";

const { client } = defineProps<{ client: Client }>();
const w = createWorkspace(client);
provide(workspaceKey, w);

const activeView = ref<"disks" | "luks" | "raid">("disks");
const collapsed = ref(false);
const settings = ref(false);

const topology = computed(() => w.topology);
const luksCount = computed(
  () => topology.value?.luksVolumes.filter((v) => v.version === 2).length ?? 0,
);

const navItems = computed<readonly AppNavItem[]>(() => [
  {
    id: "disks",
    label: t("磁盘与分区"),
    icon: "lucide:hard-drive",
    badge: topology.value?.disks.length,
  },
  {
    id: "luks",
    label: t("全部加密卷与档案"),
    icon: "lucide:key-round",
    badge: luksCount.value || undefined,
  },
  {
    id: "raid",
    label: t("RAID 阵列"),
    icon: "lucide:layers",
    badge: topology.value?.raidArrays.length || undefined,
  },
]);

const missing = computed(() => {
  const tools = topology.value?.capabilities;
  return tools
    ? [!tools.mdadmAvailable && "mdadm", !tools.cryptsetupAvailable && "cryptsetup"]
        .filter(Boolean)
        .join(", ")
    : "";
});

const connected = computed(() => Boolean(topology.value?.hostAgentConnected && !w.offline));

const activeOpLabel = computed(() => {
  if (w.missing || w.unlocking) return t(reconciling);
  if (w.records.size > 0) {
    return `${t("后台操作执行中")} (${w.records.size})`;
  }
  return "";
});

async function handleElevate() {
  await w.report(async () => {
    await w.run(w.elevate, false);
    void w.feedback.tip.success(t("Sudo 已提权"));
  });
}
</script>

<template>
  <AppSidebarLayout
    v-model="activeView"
    v-model:collapsed="collapsed"
    :items="navItems"
    :loading="Boolean(w.initialLoading.visible)"
    :loading-text="t('正在连接工作台…')"
    persistence-key="host-disks.sidebar"
  >
    <template #toolbar>
      <span class="connection" :class="connected ? 'good' : 'warning'" role="status">
        <Circle :size="10" fill="currentColor" />HostAgent
        {{ t(connected ? "在线" : w.loading ? "连接中" : "断线") }}
      </span>
      <span v-if="activeOpLabel" class="pill warning" role="status">
        {{ activeOpLabel }}
      </span>
      <span v-else-if="topology && !topology.topologyComplete" class="pill warning" role="status">
        {{ t("写操作已暂停，正在自动核对") }}
      </span>
      <div class="toolbar-actions">
        <template v-if="topology">
          <button
            v-if="missing"
            type="button"
            class="button missing-tool"
            :title="t('打开软件包安装')"
            @click="w.report(() => client.window.open('host-packages'))"
          >
            <PackageX :size="16" />{{ missing }} {{ t("缺失") }}
          </button>
          <button
            type="button"
            class="button"
            :disabled="!topology.sudoPermitted || topology.sudoElevated || w.busy"
            @click="handleElevate"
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
          <button
            v-if="topology.permissions.canSettings"
            type="button"
            class="button"
            @click="settings = true"
          >
            <CalendarClock :size="16" />{{ t("巡检策略") }}
          </button>
        </template>
        <button type="button" class="button" :disabled="w.loading || w.busy" @click="w.refresh()">
          <RefreshCw :size="16" />{{ t("刷新") }}
        </button>
      </div>
    </template>

    <main v-if="topology" class="work">
      <DisksPartitionsView
        v-if="activeView === 'disks'"
        :topology="topology"
        @open-all-volumes="activeView = 'luks'"
      />
      <section v-else-if="activeView === 'luks'" class="inspector fill">
        <h2>{{ t("全部加密卷与档案") }}</h2>
        <LuksVolumesView :t="topology" />
      </section>
      <RaidArraysView v-else :t="topology" />
    </main>
  </AppSidebarLayout>

  <HighRiskOperationModal v-if="topology && w.action" :action="w.action" :t="topology" />
  <ConfigModal v-if="topology && settings" mode="settings" @close="settings = false" />
</template>
