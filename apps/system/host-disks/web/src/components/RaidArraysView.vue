<script setup lang="ts">
import { riskText } from "../riskText";
import { t as tr } from "../text";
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
      <strong>{{ tr("MD 软阵列") }}</strong>
      <template v-if="t.permissions.canRaid">
        <button
          class="button primary"
          :disabled="blocked"
          @click="w.action = { kind: 'CreateRaid' }"
        >
          {{ riskText("CreateRaid") }}
        </button>
        <button class="button" :disabled="blocked" @click="w.action = { kind: 'AssembleRaid' }">
          {{ riskText("AssembleRaid") }}
        </button>
      </template>
      <button
        v-if="t.permissions.canRaidDestroy"
        class="button"
        :disabled="blocked"
        @click="w.action = { kind: 'EraseRaidSuperblocks' }"
      >
        {{ tr("擦除离线阵列超级块") }}
      </button>
    </div>
    <div v-if="active.length" class="raid-sync-list">
      <div v-for="a in active" :key="a.devicePath" class="panel raid-sync-item">
        <strong
          >{{ a.devicePath }} {{ a.isDegraded ? tr("已降级") : "" }} · {{ a.syncAction }}</strong
        >
        <progress max="100" :value="a.syncCompletedPercent ?? undefined" />
        {{ a.syncCompletedPercent ?? "—" }}% · {{ a.syncSpeedKibPerSec ?? "—" }} KiB/s ·
        {{ tr("剩余") }} {{ a.syncEtaSeconds ?? "—" }} {{ tr("秒") }} · {{ tr("不一致") }}
        {{ a.mismatchCount }}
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
                {{ riskText("ManageRaidMember") }}
              </button>
              <button
                class="table-row-action"
                :disabled="blocked || row.syncAction !== 'idle'"
                @click="w.action = { kind: 'ScrubRaid', raid: row, scrub: 'check' }"
              >
                {{ tr("一致性校验 (check)") }}
              </button>
              <button
                class="table-row-action"
                :disabled="blocked || row.syncAction !== 'idle'"
                @click="w.action = { kind: 'ScrubRaid', raid: row, scrub: 'repair' }"
              >
                {{ tr("奇偶修复 (repair)") }}
              </button>
              <button
                class="table-row-action"
                :disabled="blocked || row.syncAction !== 'idle'"
                @click="w.action = { kind: 'GrowRaid', raid: row }"
              >
                {{ riskText("GrowRaid") }}
              </button>
              <button
                class="table-row-action"
                :disabled="blocked"
                @click="w.action = { kind: 'SetRaidSpeed', raid: row }"
              >
                {{ riskText("SetRaidSpeed") }}
              </button>
            </template>
            <template v-if="t.permissions.canRaidDestroy">
              <button
                class="table-row-action"
                :disabled="blocked || row.safetyState !== 'Available'"
                @click="w.action = { kind: 'StopRaid', raid: row }"
              >
                {{ riskText("StopRaid") }}
              </button>
              <button
                class="table-row-action"
                disabled
                :title="tr('仅可擦除已停用阵列，请使用上方离线操作')"
              >
                {{ riskText("EraseRaidSuperblocks") }}
              </button>
            </template>
          </div></template
        ></Grid
      >
    </div>
  </section>
</template>
