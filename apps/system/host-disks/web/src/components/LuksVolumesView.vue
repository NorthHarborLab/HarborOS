<script setup lang="ts">
import { riskText } from "../riskText";
import { t as tr } from "../text";
import type {
  DesktopHostDiskTopology,
  DesktopHostLuksProfile as Profile,
  DesktopHostLuksProfileList,
} from "@mistyberry/desktop-sdk";
import { ref, computed } from "vue";
import { useWorkspace } from "../api";
import { useDiskGrid } from "../grid";
import type { Volume } from "../definitions/types";
import { volumeColumns, profileColumns } from "../definitions/columns";
import { liveSlots } from "../rules";
import ConfigModal from "./ConfigModal.vue";
const { t, volumes } = defineProps<{ t: DesktopHostDiskTopology; volumes?: Volume[] }>();
const w = useWorkspace(),
  profiles = ref(false),
  editing = ref<Profile>(),
  mode = ref<"profile" | "delete">();
const secrets = ref<DesktopHostLuksProfileList["secretOptions"]>([]);
const blocked = computed(() => w.busy || w.locked || !t.capabilities.cryptsetupAvailable);
const [Volumes] = useDiskGrid<Volume>(
  volumeColumns,
  () => volumes ?? t.luksVolumes,
  () => volumes ?? t.luksVolumes.filter((v) => v.version === 2),
);
const [Profiles, grid] = useDiskGrid<Profile>(
  profileColumns,
  () => w.revision,
  async () => {
    if (volumes || !t.permissions.canLuksAutoUnlock) return [];
    secrets.value = [];
    const data = await w.api.listLuksProfiles();
    secrets.value = data.secretOptions;
    return data.profiles;
  },
);
function edit(row?: Profile, remove = false) {
  editing.value = row;
  mode.value = remove ? "delete" : "profile";
}
function slots(v: Volume) {
  return v.keySlots
    .map(
      (s) =>
        `#${s.slotIndex} · ${s.state} · ${s.kdfType} ${s.boundToDataSegment ? "" : tr("未绑定")}`,
    )
    .join(" / ");
}
function isOpen(row: Profile) {
  return t.luksVolumes.some((v) => v.luksUuid === row.luksUuid && v.isUnlocked);
}
function unlock(row: Profile) {
  void w.report(() =>
    w.run(async () => {
      await w.execute({ luksUuid: row.luksUuid }, () => w.api.unlockWithProfile(row.id));
    }),
  );
}
</script>
<template>
  <section class="stack">
    <div v-if="!volumes" class="strip">
      <nav>
        <button :aria-pressed="!profiles" @click="profiles = false">
          {{ tr("LUKS2 加密卷") }}
        </button>
        <button
          v-if="t.permissions.canLuksAutoUnlock"
          :aria-pressed="profiles"
          @click="profiles = true"
        >
          {{ tr("自动解锁档案") }}
        </button>
      </nav>
      <button
        v-if="profiles && t.permissions.canLuksAutoUnlock"
        class="button primary"
        @click="edit()"
      >
        {{ tr("新增档案") }}
      </button>
    </div>
    <div v-show="!profiles" class="fill">
      <Volumes>
        <template #lock="{ row }">{{ row.isUnlocked ? tr("已解锁") : tr("已锁定") }}</template>
        <template #slots="{ row }"
          ><span :title="slots(row)"
            >{{ row.usableKeySlotCount }} {{ tr("可用") }} · {{ slots(row) }}</span
          ></template
        >
        <template #actions="{ row }"
          ><div class="table-row-actions">
            <button
              v-if="t.permissions.canLuksUnlock"
              class="table-row-action"
              :disabled="blocked || (row.isUnlocked && !row.activeHolderMatches)"
              @click="w.action = { kind: row.isUnlocked ? 'LuksClose' : 'LuksOpen', volume: row }"
            >
              {{ row.isUnlocked ? riskText("LuksClose") : riskText("LuksOpen") }}
            </button>
            <template v-if="t.permissions.canLuksKeyslot">
              <button
                class="table-row-action"
                :disabled="blocked"
                @click="w.action = { kind: 'LuksAddKeySlot', volume: row }"
              >
                {{ riskText("LuksAddKeySlot") }}
              </button>
              <button
                class="table-row-action"
                :disabled="blocked || row.usableKeySlotCount <= 1 || liveSlots(row).length <= 1"
                :title="tr('必须至少保留一个存活槽')"
                @click="w.action = { kind: 'LuksRemoveKeySlot', volume: row }"
              >
                {{ riskText("LuksRemoveKeySlot") }}
              </button>
            </template>
            <button
              v-if="t.permissions.canLuksHeaderExport"
              class="table-row-action"
              :disabled="blocked"
              @click="
                w.action = {
                  kind: row.isUnlocked ? 'LuksClose' : 'LuksOpen',
                  header: true,
                  volume: row,
                }
              "
            >
              {{ tr("导出 LUKS2 头备份") }}
            </button>
          </div></template
        ></Volumes
      >
    </div>
    <div v-show="profiles && t.permissions.canLuksAutoUnlock" class="fill">
      <Profiles>
        <template #auto="{ row }">{{ row.autoUnlockOnStartup ? tr("启用") : tr("关闭") }}</template>
        <template #actions="{ row }"
          ><div class="table-row-actions">
            <button
              v-if="t.permissions.canLuksUnlock"
              class="table-row-action"
              :disabled="blocked || isOpen(row)"
              @click="unlock(row)"
            >
              {{ tr("一键免密解锁") }}
            </button>
            <button class="table-row-action" @click="edit(row)">{{ tr("编辑") }}</button>
            <button class="table-row-action" @click="edit(row, true)">{{ tr("删除") }}</button>
          </div></template
        ></Profiles
      >
    </div>
    <ConfigModal
      v-if="mode && t.permissions.canLuksAutoUnlock"
      :mode="mode"
      :profile="editing"
      :secrets="secrets"
      @saved="grid.query()"
      @close="mode = undefined"
    />
  </section>
</template>
