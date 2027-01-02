<script setup lang="ts">
import type {
  DesktopHostDiskTopology,
  DesktopHostSmartOverview,
  DesktopHostSmartDecodedAttribute as Attribute,
  DesktopHostSmartSnapshotDetail as Snapshot,
  DesktopHostSmartSelfTestInput,
} from "@mistyberry/desktop-sdk";
import { computed, ref, watch, shallowRef } from "vue";
import { useWorkspace } from "../api";
import { health } from "../definitions/constants";
import { attributeColumns, historyColumns } from "../definitions/columns";
import { useDiskGrid } from "../grid";
import SmartDictionary from "./SmartDictionary.vue";
const { t } = defineProps<{ t: DesktopHostDiskTopology }>();
const w = useWorkspace(),
  tab = ref(0),
  path = ref(t.disks[0]?.devicePath ?? ""),
  wake = ref(false),
  overview = shallowRef<DesktopHostSmartOverview>();
const names = ["当前磁盘中文 SMART 指标", "历史采样趋势", "SMART 中文知识数据库"];
const modes = { short: "短自检", extended: "长自检", abort: "中止自检" };
const severity = { normal: "正常", attention: "关注", warning: "告警", critical: "严重" };
const device = computed(() => t.disks.find((n) => n.devicePath === path.value));
const asset = computed(() =>
  overview.value?.assets.find(
    (a) =>
      a.currentDevicePath === device.value?.devicePath &&
      (!a.serialNumber || !device.value?.serial || a.serialNumber === device.value.serial),
  ),
);
const metrics = computed(() => {
  const a = asset.value;
  return {
    健康评估: a ? health[a.assessment] : "未采集",
    "温度 °C": a?.latestTemperatureC,
    通电小时: a?.latestPowerOnHours,
    "寿命已用 %": a?.latestLifeUsedPercent,
    重映射: a?.reallocatedCount,
    待映射: a?.pendingCount,
    无法校正: a?.uncorrectableCount,
    媒体错误: a?.mediaErrorCountDecimal,
    "累计写入 B": a?.dataWrittenBytesDecimal,
  };
});
const [Attributes] = useDiskGrid<Attribute>(
  attributeColumns,
  asset,
  () => asset.value?.latestAttributes ?? [],
);
const [History] = useDiskGrid<Snapshot>(
  historyColumns,
  () => [asset.value, tab.value],
  async () =>
    tab.value === 1 && asset.value ? await w.api.listSmartSnapshots(asset.value.id) : [],
);
let seq = 0;
watch(
  () => w.revision,
  () =>
    w.report(async () => {
      const current = ++seq;
      const data = await w.api.getSmartOverview();
      if (seq === current) overview.value = data;
    }),
  { immediate: true },
);
function probe(mode?: DesktopHostSmartSelfTestInput["mode"]) {
  const devicePath = device.value?.devicePath;
  if (!devicePath) return;
  void w.report(() =>
    w.run(async () => {
      if (mode) {
        const result = await w.api.triggerSmartSelfTest({ devicePath, mode });
        w.notice = (result.accepted ? "已受理 · " : "未受理 · ") + result.message;
      } else {
        seq++;
        overview.value = await w.api.probeSmart({ devicePath, allowWake: wake.value });
      }
    }),
  );
}
function decoded(a: Attribute) {
  return a.unitLabel && !a.decodedDisplayValue.includes(a.unitLabel)
    ? a.decodedDisplayValue + " " + a.unitLabel
    : a.decodedDisplayValue;
}
</script>
<template>
  <section class="stack">
    <div class="strip">
      <select v-model="path" aria-label="物理盘">
        <option v-for="n in t.disks" :key="n.devicePath" :value="n.devicePath">
          {{ n.devicePath }} · {{ n.model }}
        </option>
      </select>
      <template v-if="t.permissions.canSmart"
        ><label class="tick"><input v-model="wake" type="checkbox" />允许唤醒休眠盘</label>
        <button class="button primary" :disabled="!device || w.busy || w.locked" @click="probe()">
          立即采集 SMART
        </button></template
      >
      <template v-if="t.permissions.canSmartTest"
        ><button
          v-for="(name, mode) in modes"
          :key="mode"
          class="button"
          :disabled="!device || w.busy || w.locked"
          @click="probe(mode)"
        >
          {{ name }}
        </button></template
      >
    </div>
    <nav>
      <button v-for="(name, i) in names" :key="name" :aria-pressed="tab === i" @click="tab = i">
        {{ name }}
      </button>
    </nav>
    <template v-if="tab !== 2">
      <div class="metrics">
        <div v-for="(value, name) in metrics" :key="name" class="panel">
          {{ name
          }}<strong :class="{ danger: value === '危险', good: value === '通过' }">{{
            value ?? "—"
          }}</strong>
        </div>
      </div>
      <div v-if="asset?.statusMessage || overview?.activeAlerts.length" class="notices">
        {{ asset?.statusMessage }}
        <p v-for="a in overview?.activeAlerts" :key="a.id" class="banner warn">
          {{ a.targetKey }} · {{ a.summary }}
        </p>
      </div>
    </template>
    <div v-show="tab === 0" class="fill">
      <Attributes>
        <template #key="{ row }">{{ row.attributeId ?? "—" }} · {{ row.key }}</template>
        <template #decoded="{ row }">{{ decoded(row) }}</template>
        <template #severity="{ row }"
          ><span class="pill" :class="row.severity">{{ severity[row.severity] }}</span></template
        >
        <template #description="{ row }"
          ><span :title="row.chineseDescription">{{ row.chineseDescription }}</span></template
        >
      </Attributes>
    </div>
    <div v-show="tab === 1" class="fill">
      <History>
        <template #time="{ row }">{{ new Date(row.sampledAt).toLocaleString() }}</template>
        <template #assessment="{ row }">{{ health[row.assessment] }}</template>
      </History>
    </div>
    <SmartDictionary v-if="tab === 2" />
  </section>
</template>
