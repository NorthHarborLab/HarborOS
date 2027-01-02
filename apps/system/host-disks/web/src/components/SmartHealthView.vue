<script setup lang="ts">
import type { Device } from "../definitions/types";
import { formatDiskTime } from "../riskText";
import { t as tr, number } from "../text";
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
const { t, device } = defineProps<{ t: DesktopHostDiskTopology; device: Device }>();
const w = useWorkspace(),
  tab = ref(0),
  wake = ref(false),
  overview = shallowRef<DesktopHostSmartOverview>();
const names = ["指标", "历史采样", "知识库"] as const;
const modes = { short: "短自检", extended: "长自检", abort: "中止自检" } as const;
const severity = { normal: "正常", attention: "关注", warning: "告警", critical: "严重" } as const;
const asset = computed(() =>
  overview.value?.assets.find(
    (a) =>
      a.currentDevicePath === device.devicePath &&
      (!a.serialNumber || !device.serial || a.serialNumber === device.serial),
  ),
);
const metrics = computed(() => {
  const a = asset.value;
  return {
    [tr("健康评估")]: tr(a ? health[a.assessment] : "未采集"),
    [tr("温度 °C")]: a?.latestTemperatureC,
    [tr("通电小时")]: a?.latestPowerOnHours,
    [tr("寿命已用 %")]: a?.latestLifeUsedPercent,
    [tr("重映射")]: a?.reallocatedCount,
    [tr("待映射")]: a?.pendingCount,
    [tr("无法校正")]: a?.uncorrectableCount,
    [tr("媒体错误")]: a?.mediaErrorCountDecimal,
    [tr("累计写入 B")]: a?.dataWrittenBytesDecimal,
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
  const devicePath = device.devicePath;
  if (!devicePath) return;
  void w.report(() =>
    w.run(async () => {
      if (mode) {
        const result = await w.api.triggerSmartSelfTest({ devicePath, mode });
        const summary =
          devicePath + " · " + (tr(result.accepted ? "已受理" : "未受理") + " · ") + result.message;
        if (result.accepted) void w.feedback.tip.success(summary);
        else void w.feedback.tip.warning(summary);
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
      <template v-if="t.permissions.canSmart"
        ><label class="tick"
          ><input v-model="wake" type="checkbox" />{{ tr("允许唤醒休眠盘") }}</label
        >
        <button class="button primary" :disabled="w.busy || w.locked" @click="probe()">
          {{ tr("立即采集 SMART") }}
        </button></template
      >
      <template v-if="t.permissions.canSmartTest"
        ><button
          v-for="(name, mode) in modes"
          :key="mode"
          class="button"
          :disabled="w.busy || w.locked"
          @click="probe(mode)"
        >
          {{ tr(name) }}
        </button></template
      >
    </div>
    <nav>
      <button v-for="(name, i) in names" :key="name" :aria-pressed="tab === i" @click="tab = i">
        {{ tr(name) }}
      </button>
    </nav>
    <template v-if="tab !== 2">
      <div class="metrics">
        <div v-for="(value, name) in metrics" :key="name" class="panel">
          {{ name
          }}<strong :class="{ danger: value === tr('危险'), good: value === tr('通过') }">{{
            typeof value === "number" ? number(value) : (value ?? "—")
          }}</strong>
        </div>
      </div>
      <div v-if="asset?.statusMessage || overview?.activeAlerts.length" class="strip smart-tags">
        <span v-if="asset?.statusMessage" class="smart-status-text">{{ asset.statusMessage }}</span>
        <span v-for="a in overview?.activeAlerts" :key="a.id" class="pill warning">
          {{ a.targetKey }} · {{ a.summary }}
        </span>
      </div>
    </template>
    <div v-show="tab === 0" class="fill">
      <Attributes>
        <template #key="{ row }">{{ row.attributeId ?? "—" }} · {{ row.key }}</template>
        <template #decoded="{ row }">{{ decoded(row) }}</template>
        <template #severity="{ row }"
          ><span class="pill" :class="row.severity">{{
            tr(severity[row.severity as keyof typeof severity])
          }}</span></template
        >
        <template #description="{ row }"
          ><span :title="row.chineseDescription">{{ row.chineseDescription }}</span></template
        >
      </Attributes>
    </div>
    <div v-show="tab === 1" class="fill">
      <History>
        <template #time="{ row }">{{ formatDiskTime(row.sampledAt) }}</template>
        <template #assessment="{ row }">{{
          tr(health[row.assessment as keyof typeof health])
        }}</template>
      </History>
    </div>
    <SmartDictionary v-if="tab === 2" />
  </section>
</template>
