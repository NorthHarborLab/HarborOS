<script setup lang="ts">
import { AppPageTransition, type DesktopHostDiskTopology } from "@mistyberry/desktop-sdk";
import { computed, ref, watch } from "vue";
import {
  Activity,
  ChevronRight,
  Database,
  HardDrive,
  KeyRound,
  LockKeyhole,
} from "lucide-vue-next";
import { diskVolumes } from "../layout";
import { bytes } from "../rules";
import { number, t } from "../text";
import PartitionPanel from "./PartitionPanel.vue";
import LuksVolumesView from "./LuksVolumesView.vue";
import SmartDictionary from "./SmartDictionary.vue";
import SmartHealthView from "./SmartHealthView.vue";

const { topology } = defineProps<{ topology: DesktopHostDiskTopology }>();
const emit = defineEmits<{ openAllVolumes: [] }>();

const path = ref("");
const view = ref<"partitions" | "smart" | "luks">("partitions");
const selectedVolume = ref("");

function manage(devicePath = "") {
  selectedVolume.value = devicePath;
  view.value = "luks";
}

const current = computed(
  () => topology.disks.find((d) => d.devicePath === path.value) ?? topology.disks[0],
);
const volumes = computed(
  () => new Map(topology.disks.map((d) => [d.devicePath, diskVolumes(d, topology.luksVolumes)])),
);
const localVolumes = computed(() => volumes.value.get(current.value?.devicePath ?? "") ?? []);
const focusedVolumes = computed(() =>
  selectedVolume.value
    ? localVolumes.value.filter((v) => v.backingDevicePath === selectedVolume.value)
    : localVolumes.value,
);

watch(focusedVolumes, (list) => {
  if (!list.length && view.value === "luks") view.value = "partitions";
});

function select(devicePath: string) {
  path.value = devicePath;
  if (view.value === "luks") view.value = "partitions";
}
</script>

<template>
  <div class="split fill">
    <aside class="drive-list">
      <h2>{{ t("物理磁盘") }} ({{ number(topology.disks.length) }})</h2>
      <div class="drives">
        <button
          v-for="disk in topology.disks"
          :key="disk.devicePath"
          type="button"
          class="disk"
          :aria-pressed="disk === current"
          @click="select(disk.devicePath)"
        >
          <HardDrive :size="18" />
          <strong>{{ disk.devicePath }}</strong>
          <span>{{ bytes(disk.capacityBytes) }}</span>
          <span class="model" :title="disk.model ?? disk.name">{{ disk.model || disk.name }}</span>
          <span v-if="volumes.get(disk.devicePath)?.length" class="encrypted">
            <LockKeyhole :size="14" /> LUKS2
          </span>
          <LockKeyhole
            v-else-if="disk.safetyState === 'Protected'"
            :size="14"
            :aria-label="t('系统保护')"
          />
        </button>
      </div>
      <div class="library">
        <button type="button" class="button" @click="emit('openAllVolumes')">
          <KeyRound :size="16" />{{ t("全部加密卷与档案") }}<ChevronRight :size="14" />
        </button>
      </div>
    </aside>

    <section v-if="current" class="inspector">
      <header class="identity">
        <HardDrive :size="32" />
        <div>
          <h2>{{ current.model || current.name }}</h2>
          <span>
            <code>{{ current.devicePath }}</code> · {{ current.protocol }} {{ current.mediaKind }} ·
            {{ current.partitionTableType?.toUpperCase() || t("无分区表") }}
          </span>
        </div>
        <strong>{{ bytes(current.capacityBytes) }}</strong>
      </header>
      <nav class="tabs">
        <button type="button" :aria-pressed="view === 'partitions'" @click="view = 'partitions'">
          <Database :size="16" />{{ t("分区与挂载") }}
        </button>
        <button type="button" :aria-pressed="view === 'smart'" @click="view = 'smart'">
          <Activity :size="16" />{{ t("SMART 健康") }}
        </button>
        <button
          v-if="localVolumes.length"
          type="button"
          :aria-pressed="view === 'luks'"
          @click="manage()"
        >
          <LockKeyhole :size="16" />{{ t("加密卷") }} ({{ number(localVolumes.length) }})
        </button>
      </nav>
      <AppPageTransition :page-key="`${current.devicePath}:${view}`" direction="horizontal">
        <PartitionPanel
          v-if="view === 'partitions'"
          :disk="current"
          :topology="topology"
          :volumes="localVolumes"
          @manage="manage"
        />
        <SmartHealthView v-else-if="view === 'smart'" :t="topology" :device="current" />
        <LuksVolumesView v-else :t="topology" :volumes="focusedVolumes" />
      </AppPageTransition>
    </section>

    <section v-else class="inspector">
      <p role="status">{{ t("未识别到物理磁盘") }}</p>
      <h2>{{ t("SMART 健康") }} · {{ t("知识库") }}</h2>
      <SmartDictionary />
    </section>
  </div>
</template>
