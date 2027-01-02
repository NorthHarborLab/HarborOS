<script setup lang="ts">
import type { DesktopHostDiskTopology } from "@mistyberry/desktop-sdk";
import { computed, ref } from "vue";
import { ChevronRight, LockKeyhole, ShieldCheck } from "lucide-vue-next";
import { useWorkspace } from "../api";
import { useDiskGrid } from "../grid";
import { diskColumns } from "../definitions/columns";
import { safety } from "../definitions/constants";
import type { Device, Volume } from "../definitions/types";
import { flatten, bytes } from "../rules";
import { diskActions, diskSegments, writable } from "../layout";
import { riskText } from "../riskText";
import { t, number } from "../text";
import DeviceDetails from "./DeviceDetails.vue";
const { disk, topology, volumes } = defineProps<{
  disk: Device;
  topology: DesktopHostDiskTopology;
  volumes: Volume[];
}>();
defineEmits<{ manage: [path: string] }>();
const w = useWorkspace();
const inspected = ref("");
const nodes = computed(() => flatten([disk]));
const detail = computed(() => nodes.value.find((d) => d.devicePath === inspected.value));
const segments = computed(() => diskSegments(disk));
const actions = (d: Device) => diskActions(d, topology);
const encrypted = (d: Device) => volumes.some((v) => v.backingDevicePath === d.devicePath);
const rows = computed(() =>
  disk.children.length && !disk.mounts.length && !encrypted(disk) && !actions(disk).length
    ? nodes.value.slice(1)
    : nodes.value,
);
const actionable = computed(() => rows.value.some((d) => actions(d).length || encrypted(d)));
const [Grid] = useDiskGrid<Device>(
  () => diskColumns(actionable.value),
  rows,
  () => rows.value,
);
const canPartition = computed(() => topology.permissions.canPartition && writable(disk));
function name(d: Device) {
  if (encrypted(d)) return "LUKS2";
  if (d === disk) return d.fileSystemType || t("整盘");
  const mount = d.mounts[0]?.mountPoint;
  return (
    d.label || d.partLabel || (mount === "/boot/efi" ? "EFI" : mount === "/" ? t("系统") : d.name)
  );
}
function tone(d: Device) {
  const i = segments.value.findIndex((s) => s.device?.devicePath === d.devicePath);
  return i < 0 ? "neutral" : "tone-" + (i % 4);
}
const hardware = computed(() => [
  [t("厂商"), disk.vendor],
  [t("序列号"), disk.serial],
  [t("固件"), disk.firmware],
  ["WWN", disk.wwn],
  [t("逻辑扇区"), bytes(disk.identity.logicalSectorBytes)],
  [t("物理扇区"), bytes(disk.identity.physicalSectorBytes)],
]);
</script>
<template>
  <div class="partitions">
    <div
      v-if="disk.safetyState === 'Protected' || disk.readOnly || disk.protectionReasons.length"
      class="protection"
    >
      <ShieldCheck :size="18" /><strong>{{
        disk.readOnly ? t("只读") : t(safety[disk.safetyState])
      }}</strong>
      <span v-if="disk.safetyState === 'Protected' || disk.readOnly">{{
        t(
          disk.safetyState === "Protected" &&
            disk.protectionReasons.some((r) => r.startsWith("承载受保护目录 "))
            ? "此磁盘承载系统目录，已限制写入操作。"
            : "此设备的写入操作受限。",
        )
      }}</span>
      <button class="table-row-action" @click="inspected = disk.devicePath">
        {{ t(disk.safetyState === "Protected" ? "查看保护详情" : "查看详情")
        }}<ChevronRight :size="14" />
      </button>
    </div>
    <div class="section-heading">
      <h2>{{ t("分区布局") }}</h2>
      <span
        >{{ t("已分配") }} {{ bytes(disk.allocatedBytes) }} · {{ t("未分配") }}
        {{ bytes(disk.unallocatedBytes) }}</span
      >
      <button
        v-if="canPartition && !disk.children.length"
        class="button"
        :disabled="w.locked || w.busy"
        @click="w.action = { kind: 'InitPartitionTable', device: disk }"
      >
        {{ riskText("InitPartitionTable") }}
      </button>
    </div>
    <div class="segments">
      <button
        v-for="seg in segments"
        :key="seg.start"
        :class="seg.device ? tone(seg.device) : 'free'"
        :style="{ flexGrow: (seg.size / Math.max(1, disk.capacityBytes)) * 100 }"
        :disabled="
          !!seg.region &&
          (!seg.region.alignedLengthBytes ||
            !disk.partitionTableType ||
            !canPartition ||
            w.locked ||
            w.busy)
        "
        :title="seg.device?.devicePath ?? t('未分配')"
        @click="
          seg.device
            ? (inspected = seg.device.devicePath)
            : (w.action = { kind: 'CreatePartition', device: disk, region: seg.region })
        "
      >
        <strong>{{ seg.device ? name(seg.device) : t("未分配") }}</strong>
        <span>{{ bytes(seg.size) }}</span>
        <span
          v-if="
            seg.region && seg.region.alignedLengthBytes && disk.partitionTableType && canPartition
          "
          >{{ riskText("CreatePartition") }}</span
        >
      </button>
    </div>
    <div class="section-heading">
      <h2>{{ t("分区列表") }}</h2>
    </div>
    <div
      class="partition-grid"
      :style="{
        height: Math.min(8, rows.length) * (actionable ? 66 : 40) + (actionable ? 54 : 42) + 'px',
      }"
    >
      <Grid>
        <template #device="{ row }"
          ><button
            class="node-link table-row-action"
            :class="tone(row)"
            :title="row.devicePath"
            @click="inspected = row.devicePath"
          >
            {{ row.name }}
          </button></template
        >
        <template #fs="{ row }">{{
          encrypted(row) ? "LUKS2" : row.fileSystemType || "—"
        }}</template>
        <template #size="{ row }">{{ bytes(row.capacityBytes) }}</template>
        <template #points="{ row }"
          ><button
            v-if="row.mounts[0]"
            class="table-row-action point"
            :title="row.mounts[0].mountPoint"
            @click="inspected = row.devicePath"
          >
            {{ row.mounts[0].mountPoint }}
            {{ row.mounts.length > 1 ? "+" + number(row.mounts.length - 1) : "" }}</button
          ><span v-else>—</span></template
        >
        <template #usage="{ row }"
          ><span
            v-if="row.mounts[0]"
            class="meter"
            :title="
              t('已用容量') +
              ' ' +
              bytes(row.mounts[0].usedBytes) +
              ' · ' +
              t('剩余可用') +
              ' ' +
              bytes(row.mounts[0].availableBytes)
            "
          >
            <progress
              :value="row.mounts[0].usagePercent"
              max="100"
              :aria-label="row.mounts[0].mountPoint"
            />{{ number(row.mounts[0].usagePercent, 1) }}% </span
          ><span v-else>—</span></template
        >
        <template #state="{ row }"
          ><span class="state"
            ><LockKeyhole v-if="row.safetyState === 'Protected' || row.readOnly" :size="14" />{{
              t(row.readOnly ? "只读" : safety[row.safetyState])
            }}</span
          ></template
        >
        <template #actions="{ row }"
          ><div class="table-row-actions">
            <button
              v-if="encrypted(row)"
              class="table-row-action"
              @click="$emit('manage', row.devicePath)"
            >
              {{ t("管理加密卷") }}
            </button>
            <button
              v-for="kind in actions(row)"
              :key="kind"
              class="table-row-action"
              :data-danger="
                ['FormatFilesystem', 'EraseSignatures', 'DeletePartition', 'LuksFormat'].includes(
                  kind,
                )
              "
              :disabled="w.locked || w.busy"
              @click="w.action = { kind, device: row }"
            >
              {{ riskText(kind) }}
            </button>
          </div></template
        >
      </Grid>
    </div>
    <details class="hardware">
      <summary>{{ t("硬件信息") }}</summary>
      <dl>
        <div v-for="[label, value] in hardware" :key="label ?? ''">
          <dt>{{ label }}</dt>
          <dd>{{ value || "—" }}</dd>
        </div>
      </dl>
    </details>
    <DeviceDetails
      v-if="detail"
      :device="detail"
      :managed="topology.managedMounts.some((m) => m.fsUuid === detail?.fileSystemUuid)"
      @close="inspected = ''"
    />
  </div>
</template>
