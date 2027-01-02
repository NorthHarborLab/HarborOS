<script setup lang="ts">
import type { DesktopHostDiskTopology, DesktopHostDiskMountUsage } from "@mistyberry/desktop-sdk";
import { computed, ref } from "vue";
import { LockKeyhole } from "lucide-vue-next";
import { useWorkspace } from "../api";
import { useDiskGrid } from "../grid";
import { diskColumns } from "../definitions/columns";
import { operations, safety } from "../definitions/constants";
import type { Device, Kind } from "../definitions/types";
import { flatten, bytes, validMount } from "../rules";
const { t } = defineProps<{ t: DesktopHostDiskTopology }>();
const w = useWorkspace(),
  path = ref("");
const current = computed(() => t.disks.find((d) => d.devicePath === path.value) ?? t.disks[0]);
const segments = computed(() => {
  const d = current.value;
  if (!d) return [];
  return [
    ...d.children
      .filter((c) => c.identity.partitionNumber != null)
      .map((c) => ({
        start: c.identity.partitionStartBytes ?? 0,
        size: c.capacityBytes,
        label: c.name,
        region: null,
      })),
    ...d.freeRegions.map((r) => ({
      start: r.startBytes,
      size: r.lengthBytes,
      label: "空闲",
      region: r,
    })),
  ].sort((a, b) => a.start - b.start);
});
const [Grid] = useDiskGrid<Device>(diskColumns, current, () =>
  current.value ? flatten([current.value]) : [],
);
const writable = (d: Device) => !d.readOnly && d.safetyState === "Available";
function actions(d: Device) {
  const list: Kind[] = [],
    p = t.permissions;
  if (d.readOnly || !["Available", "InUse"].includes(d.safetyState)) return list;
  if (p.canMount && d.mounts.some((m) => validMount(m.mountPoint))) list.push("Unmount");
  if (d.canGrowPartition && p.canPartition) list.push("ResizePartition");
  if (!writable(d) || d.mounts.length || d.children.length) return list;
  if (p.canMount && ["ext4", "vfat", "xfs"].includes(d.fileSystemType ?? "")) list.push("Mount");
  if (p.canFormat) {
    if (d.fileSystemType === "ext4") list.push("CheckFilesystem");
    list.push("FormatFilesystem");
    if (d.identity.existingSignatures.length) list.push("EraseSignatures");
  }
  if (p.canLuksKeyslot && t.capabilities.cryptsetupAvailable && !d.luksUuid)
    list.push("LuksFormat");
  if (p.canPartition && d.identity.partitionNumber != null) list.push("DeletePartition");
  return list;
}
function usage(
  d: Device,
  key: keyof Pick<DesktopHostDiskMountUsage, "availableBytes" | "usedBytes">,
) {
  return d.mounts.map((m) => bytes(m[key])).join(" / ") || "—";
}
function persistent(d: Device) {
  return d.mounts.some((m) => m.isManagedFstab) ||
    t.managedMounts.some((m) => m.fsUuid === d.fileSystemUuid)
    ? "托管"
    : "—";
}
</script>
<template>
  <div class="split fill">
    <aside>
      <button
        v-for="disk in t.disks"
        :key="disk.devicePath"
        class="disk"
        :aria-pressed="disk === current"
        @click="path = disk.devicePath"
      >
        <strong>{{ disk.devicePath }} · {{ bytes(disk.capacityBytes) }}</strong>
        <span>{{ disk.model || disk.name }}</span>
        <div class="strip">
          <span class="pill">{{ disk.protocol }} {{ disk.mediaKind }}</span
          ><span class="pill" :class="{ good: writable(disk) }"
            ><LockKeyhole v-if="disk.safetyState === 'Protected'" :size="14" />{{
              safety[disk.safetyState]
            }}</span
          >
        </div>
        <progress :max="disk.capacityBytes || 1" :value="disk.allocatedBytes" />
        <span
          >已分配 {{ bytes(disk.allocatedBytes) }} · 未分配 {{ bytes(disk.unallocatedBytes) }}</span
        >
      </button>
    </aside>
    <section class="stack">
      <div v-if="current" class="panel">
        <div class="strip">
          <strong>{{ current.devicePath }}</strong
          >{{ current.model }} · {{ current.serial || "序列号未知" }} ·
          {{ current.partitionTableType || "无分区表" }}
          <button
            v-if="t.permissions.canPartition"
            class="button"
            :disabled="w.locked || !writable(current) || !!current.children.length"
            @click="w.action = { kind: 'InitPartitionTable', device: current }"
          >
            初始化 GPT/MBR 分区表
          </button>
        </div>
        <p v-if="current.protectionReasons.length" class="warning">
          {{ current.protectionReasons.join(" · ") }}
        </p>
        <div class="segments">
          <button
            v-for="seg in segments"
            :key="seg.start"
            :style="{ flexGrow: seg.size }"
            :title="seg.label + ' ' + bytes(seg.size)"
            :class="{ free: seg.region }"
            :disabled="
              !seg.region ||
              !seg.region.alignedLengthBytes ||
              !current.partitionTableType ||
              !t.permissions.canPartition ||
              !writable(current) ||
              w.locked
            "
            @click="
              seg.region &&
              (w.action = { kind: 'CreatePartition', device: current, region: seg.region })
            "
          >
            {{ seg.label }} · {{ bytes(seg.size) }} {{ seg.region ? "新建分区" : "" }}
          </button>
          <button
            v-if="!segments.length"
            :disabled="!t.permissions.canPartition || w.locked || !writable(current)"
            @click="w.action = { kind: 'InitPartitionTable', device: current }"
          >
            整盘 · {{ bytes(current.capacityBytes) }}
          </button>
        </div>
      </div>
      <p v-else>未识别到物理磁盘</p>
      <div class="fill">
        <Grid>
          <template #size="{ row }">{{ bytes(row.capacityBytes) }}</template>
          <template #points="{ row }"
            ><span v-for="m in row.mounts" :key="m.mountId">{{ m.mountPoint }} </span></template
          >
          <template #used="{ row }">{{ usage(row, "usedBytes") }}</template
          ><template #available="{ row }">{{ usage(row, "availableBytes") }}</template>
          <template #usage="{ row }"
            ><span v-for="m in row.mounts" :key="m.mountId"
              ><progress :value="m.usagePercent" max="100" /> {{ m.usagePercent.toFixed(1) }}%</span
            ></template
          >
          <template #fstab="{ row }">{{ persistent(row) }}</template>
          <template #state="{ row }"
            ><span class="pill" :title="row.protectionReasons.join(' · ')">{{
              safety[row.safetyState]
            }}</span></template
          >
          <template #actions="{ row }"
            ><div class="table-row-actions">
              <button
                v-for="kind in actions(row)"
                :key="kind"
                class="table-row-action"
                :disabled="w.locked || w.busy"
                @click="w.action = { kind, device: row }"
              >
                {{ operations[kind][0] }}
              </button>
            </div></template
          >
        </Grid>
      </div>
    </section>
  </div>
</template>
