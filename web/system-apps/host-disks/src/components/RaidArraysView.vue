<script setup lang="ts">
import type { DesktopHostDiskTopology } from "@mistyberry/desktop-sdk";
import { computed } from "vue";
import { useWorkspace } from "../api";
import { raidColumns } from "../definitions/columns";
import { useDiskGrid } from "../grid";
import type { Raid } from "../definitions/types";
import { bytes } from "../rules";
const { t } = defineProps<{ t: DesktopHostDiskTopology }>();
const w = useWorkspace();
const blocked = computed(() => w.locked || w.busy || !t.capabilities.mdadmAvailable);
const active = computed(() =>
  t.raidArrays.filter(
    (a) =>
      a.isDegraded || ["recover", "resync", "check", "reshape", "repair"].includes(a.syncAction),
  ),
);
const [Grid] = useDiskGrid<Raid>(
  raidColumns,
  () => t.raidArrays,
  () => t.raidArrays,
);
function members(a: Raid) {
  return a.members
    .map((m) => `#${m.slotIndex ?? "—"} ${m.devicePath} · ${m.role} · ${m.stateText}`)
    .join(" / ");
}
</script>
<template>
  <section class="stack">
    <div class="strip">
      <strong>MD 软阵列</strong>
      <template v-if="t.permissions.canRaid">
        <button
          class="button primary"
          :disabled="blocked"
          @click="w.action = { kind: 'CreateRaid' }"
        >
          创建 RAID 阵列
        </button>
        <button class="button" :disabled="blocked" @click="w.action = { kind: 'AssembleRaid' }">
          扫描重组离线阵列
        </button>
      </template>
      <button
        v-if="t.permissions.canRaidDestroy"
        class="button"
        :disabled="blocked"
        @click="w.action = { kind: 'EraseRaidSuperblocks' }"
      >
        擦除离线阵列超级块
      </button>
    </div>
    <div v-if="active.length" class="notices">
      <div v-for="a in active" :key="a.devicePath" class="banner warn">
        <strong>{{ a.devicePath }} {{ a.isDegraded ? "已降级" : "" }} · {{ a.syncAction }}</strong>
        <progress max="100" :value="a.syncCompletedPercent ?? undefined" />
        {{ a.syncCompletedPercent ?? "—" }}% · {{ a.syncSpeedKibPerSec ?? "—" }} KiB/s · 剩余
        {{ a.syncEtaSeconds ?? "—" }} 秒 · 不一致 {{ a.mismatchCount }}
      </div>
    </div>
    <div class="fill">
      <Grid>
        <template #size="{ row }">{{ bytes(row.capacityBytes) }}</template>
        <template #members="{ row }"
          ><span :title="members(row)">{{ members(row) }}</span></template
        >
        <template #actions="{ row }"
          ><div class="table-row-actions">
            <template v-if="t.permissions.canRaid">
              <button
                class="table-row-action"
                :disabled="blocked"
                @click="w.action = { kind: 'ManageRaidMember', raid: row }"
              >
                成员与换盘恢复
              </button>
              <button
                class="table-row-action"
                :disabled="blocked || row.syncAction !== 'idle'"
                @click="w.action = { kind: 'ScrubRaid', raid: row, scrub: 'check' }"
              >
                一致性校验 (check)
              </button>
              <button
                class="table-row-action"
                :disabled="blocked || row.syncAction !== 'idle'"
                @click="w.action = { kind: 'ScrubRaid', raid: row, scrub: 'repair' }"
              >
                奇偶修复 (repair)
              </button>
              <button
                class="table-row-action"
                :disabled="blocked || row.syncAction !== 'idle'"
                @click="w.action = { kind: 'GrowRaid', raid: row }"
              >
                阵列扩容
              </button>
              <button
                class="table-row-action"
                :disabled="blocked"
                @click="w.action = { kind: 'SetRaidSpeed', raid: row }"
              >
                同步限速
              </button>
            </template>
            <template v-if="t.permissions.canRaidDestroy">
              <button
                class="table-row-action"
                :disabled="blocked || row.safetyState !== 'Available'"
                @click="w.action = { kind: 'StopRaid', raid: row }"
              >
                停用阵列
              </button>
              <button
                class="table-row-action"
                disabled
                title="仅可擦除已停用阵列，请使用上方离线操作"
              >
                擦除超级块
              </button>
            </template>
          </div></template
        ></Grid
      >
    </div>
  </section>
</template>
