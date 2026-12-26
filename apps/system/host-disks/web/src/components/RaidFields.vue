<script setup lang="ts">
import { computed, watch } from "vue";
import type { Device, Draft, Raid } from "../definitions/types";
import { bytes, sharedParent } from "../rules";
const { nodes, raid } = defineProps<{ nodes: Device[]; raid?: Raid }>();
const model = defineModel<Draft>({ required: true });
const paths = defineModel<string[]>("paths", { required: true });
const create = computed(() => model.value.kind === "CreateRaid");
const candidates = computed(() =>
  nodes.filter(
    (d) =>
      d.safetyState === "Available" &&
      !d.readOnly &&
      !d.children.length &&
      d.devicePath !== raid?.devicePath,
  ),
);
const add = computed(() => model.value.raidMemberAction === "add-spare");
const selected = computed(() =>
  raid?.members.find((m) => m.devicePath === model.value.raidMemberDevice),
);
const error = computed(() => {
  const m = model.value;
  const devices = paths.value
    .map((p) => candidates.value.find((d) => d.devicePath === p))
    .filter((d): d is Device => !!d);
  if (devices.length !== paths.value.length) return "候选盘状态已变化，请重置后重新选择";
  if (sharedParent(devices)) return "禁止选择同一物理父盘上的多个设备";
  if (create.value) {
    const spares = m.raidSpareDevices ?? [],
      count = paths.value.length - spares.length;
    if (spares.some((p) => !paths.value.includes(p))) return "请先选中热备盘";
    if (m.raidLevel === "raid0" && spares.length) return "RAID 0 不支持热备";
    if (
      count < 2 ||
      (m.raidLevel === "raid5" && count < 3) ||
      (m.raidLevel === "raid6" && count < 4) ||
      (m.raidLevel === "raid10" && (count < 4 || count % 2))
    )
      return "有效成员数量不符合 RAID 级别要求，RAID 10 需至少四块且为偶数";
  }
  if (m.kind === "ManageRaidMember") {
    if (!add.value && !selected.value) return "请选择成员";
    if (
      ["mark-faulty", "remove"].includes(m.raidMemberAction ?? "") &&
      !selected.value?.canSafelyFaultOrRemove
    )
      return "最后存活冗余保护，不能标故或移除";
    const next = add.value ? m.raidMemberDevice : m.raidReplacementDevice;
    if (
      next &&
      sharedParent(
        nodes.filter(
          (n) => n.devicePath === next || raid?.members.some((r) => r.devicePath === n.devicePath),
        ),
      )
    )
      return "新盘不能与现有成员共用物理父盘";
  }
  if (m.kind === "SetRaidSpeed" && Number(m.raidSpeedMaxKib) < Number(m.raidSpeedMinKib))
    return "最高速率不能低于最低速率";
  return "";
});
defineExpose({ error });
watch(
  () => model.value.raidLevel,
  (level) => {
    if (level === "raid0") model.value.raidSpareDevices = [];
  },
);
watch(
  () => model.value.raidMemberAction,
  () => {
    model.value.raidMemberDevice = null;
    model.value.raidReplacementDevice = null;
  },
);
watch(paths, () => {
  if (create.value)
    model.value.raidSpareDevices = model.value.raidSpareDevices?.filter((p) =>
      paths.value.includes(p),
    );
});
</script>
<template>
  <template v-if="create || model.kind === 'AssembleRaid' || model.kind === 'EraseRaidSuperblocks'">
    <label
      >目标阵列路径<input
        v-model="model.targetDevicePath"
        name="array"
        required
        pattern="/dev/md[0-9]{1,6}"
    /></label>
    <template v-if="create">
      <label
        >级别<select v-model="model.raidLevel" name="level" required>
          <option v-for="l in [0, 1, 5, 6, 10]" :key="l" :value="'raid' + l">RAID {{ l }}</option>
        </select></label
      >
      <label v-if="model.raidLevel !== 'raid1'"
        >条带大小 (KiB)<select v-model="model.raidChunkKib" name="chunk">
          <option v-for="n in 11" :key="n" :value="2 ** (n + 1)">{{ 2 ** (n + 1) }}</option>
        </select></label
      >
    </template>
    <label v-else
      >离线阵列 UUID<input v-model.trim="model.expectedRaidUuid" name="uuid" required
    /></label>
    <div class="wide">选择可用设备，成员及热备须位于不同物理盘。离线操作仅扫描下列选中设备。</div>
    <div v-for="d in candidates" :key="d.devicePath" class="strip">
      <label class="tick"
        ><input v-model="paths" type="checkbox" name="members" :value="d.devicePath" />{{
          d.devicePath
        }}
        · {{ bytes(d.capacityBytes) }}</label
      >
      <label
        v-if="create && paths.includes(d.devicePath) && model.raidLevel !== 'raid0'"
        class="tick"
        ><input
          v-model="model.raidSpareDevices"
          name="spares"
          type="checkbox"
          :value="d.devicePath"
        />热备</label
      >
    </div>
  </template>
  <template v-if="model.kind === 'ManageRaidMember' && raid">
    <label
      >成员动作<select v-model="model.raidMemberAction" name="memberAction" required>
        <option value="add-spare">添加热备</option>
        <option value="replace">替换并重建</option>
        <option value="mark-faulty" :disabled="selected && !selected.canSafelyFaultOrRemove">
          标记故障
        </option>
        <option value="remove" :disabled="selected && !selected.canSafelyFaultOrRemove">
          移除
        </option>
      </select></label
    >
    <label v-if="add"
      >热备设备<select v-model="model.raidMemberDevice" name="spare" required>
        <option v-for="d in candidates" :key="d.devicePath">{{ d.devicePath }}</option>
      </select></label
    >
    <label v-else
      >当前成员<select v-model="model.raidMemberDevice" name="member" required>
        <option v-for="m in raid.members" :key="m.devicePath" :value="m.devicePath">
          {{ m.devicePath }} · {{ m.stateText }}
          {{ m.canSafelyFaultOrRemove ? "" : "· 最后存活冗余保护" }}
        </option>
      </select></label
    >
    <label v-if="model.raidMemberAction === 'replace'"
      >替换盘<select v-model="model.raidReplacementDevice" name="replacement" required>
        <option v-for="d in candidates" :key="d.devicePath">{{ d.devicePath }}</option>
      </select></label
    >
    <p v-if="selected && !selected.canSafelyFaultOrRemove" class="warning wide">
      最后存活冗余保护，禁止标故或移除该成员。
    </p>
  </template>
  <label v-if="model.kind === 'GrowRaid'"
    >目标成员数量（留空扩至最大容量）<input
      v-model.number="model.raidGrowTargetDisks"
      name="grow"
      type="number"
      :min="(raid?.raidDisks ?? 1) + 1"
      max="128"
  /></label>
  <template v-if="model.kind === 'SetRaidSpeed'"
    ><label
      >最低 KiB/s<input
        v-model.number="model.raidSpeedMinKib"
        name="min"
        required
        type="number"
        min="1"
        max="100000000" /></label
    ><label
      >最高 KiB/s<input
        v-model.number="model.raidSpeedMaxKib"
        name="max"
        required
        type="number"
        min="1"
        max="100000000" /></label
  ></template>
  <p v-if="error" class="warning wide">{{ error }}</p>
</template>
