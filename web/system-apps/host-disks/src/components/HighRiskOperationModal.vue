<script setup lang="ts">
import type { DesktopHostDiskTopology, DesktopHostDiskPreviewResult } from "@mistyberry/desktop-sdk";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import { computed, onBeforeUnmount, onMounted, ref, shallowRef } from "vue";
import { useWorkspace, submitDisk } from "../api";
import { initial, payload, previewInput, matchesPreview } from "../operation";
import type { Action } from "../definitions/types";
import { mountPattern, mapperPattern, operations, MiB } from "../definitions/constants";
import { confirmed, flatten, liveSlots, canRemove, bytes, message, validMount } from "../rules";
import RaidFields from "./RaidFields.vue";
import MountFlags from "./MountFlags.vue";
const { action, t } = defineProps<{ action: Action; t: DesktopHostDiskTopology }>();
const w = useWorkspace(),
  key = crypto.randomUUID();
const { kind, volume, region, device } = action;
const title = action.header
  ? "导出 LUKS2 头备份"
  : action.scrub === "repair"
    ? "奇偶修复 (repair)"
    : action.scrub
      ? "一致性校验 (check)"
      : operations[kind][0];
const model = ref(initial(action, key)),
  paths = ref<string[]>([]),
  plan = shallowRef<DesktopHostDiskPreviewResult>(),
  code = ref(""),
  error = ref(""),
  now = ref(Date.now());
const raidFields = ref<InstanceType<typeof RaidFields>>();
const size = ref(Math.floor((region?.alignedLengthBytes ?? 0) / MiB));
const slots = volume ? liveSlots(volume) : [];
const mounts = device?.mounts.filter((m) => validMount(m.mountPoint)) ?? [];
const nodes = computed(() => flatten(t.disks));
const affected = computed(() =>
  nodes.value.filter(
    (n) =>
      n.devicePath !== plan.value?.targetIdentity?.devicePath &&
      plan.value?.affectedDevices.includes(n.devicePath),
  ),
);
const pass =
  !action.header &&
  ["LuksOpen", "LuksFormat", "LuksAddKeySlot", "LuksRemoveKeySlot"].includes(kind);
const risk =
  action.header ||
  action.scrub === "repair" ||
  ![
    "Mount",
    "Unmount",
    "CheckFilesystem",
    "SetRaidSpeed",
    "LuksOpen",
    "LuksClose",
    "ScrubRaid",
  ].includes(kind);
const mustType = computed(() => risk || plan.value?.isDestructive);
const expired = computed(() => plan.value && !(Date.parse(plan.value.expiresAtUtc) > now.value));
const problem = computed(() => {
  const m = model.value;
  if (raidFields.value?.error) return raidFields.value.error;
  if (["CreateRaid", "AssembleRaid", "EraseRaidSuperblocks"].includes(kind) && !paths.value.length)
    return "请选择成员设备";
  if (
    kind === "LuksRemoveKeySlot" &&
    volume &&
    !canRemove(volume, m.luksTargetKeySlot, m.luksVerifiedSurvivorSlot)
  )
    return "请指定不同的目标槽与保留存活槽";
  if (kind === "LuksAddKeySlot" && m.luksPassphrase && m.luksPassphrase === m.luksNewPassphrase)
    return "新旧口令必须不同";
  if (kind === "Mount" && !validMount(m.mountPoint ?? ""))
    return "名称限 2–48 位小写字母、数字、下划线或短横线，首尾须为字母或数字";
  return "";
});
function ready() {
  const p = plan.value;
  return !!p && confirmed(p, mustType.value ? code.value : p.confirmationCode, Date.now());
}
function reset() {
  model.value = initial(action, key);
  paths.value = [];
  plan.value = undefined;
  code.value = "";
  error.value = "";
  size.value = Math.floor((region?.alignedLengthBytes ?? 0) / MiB);
}
function clearSecrets() {
  model.value.luksPassphrase = null;
  model.value.luksNewPassphrase = null;
  code.value = "";
}
function close() {
  clearSecrets();
  w.action = undefined;
}
async function preview() {
  if (problem.value || w.locked || w.busy) return;
  error.value = "";
  if (region) model.value.partitionSizeBytes = size.value * MiB;
  try {
    await w.run(async () => {
      const input = previewInput(model.value, paths.value);
      const p = await w.api.previewOperation(input);
      if (!matchesPreview(input, p)) throw new Error("预览目标不匹配");
      plan.value = p;
      now.value = Date.now();
    }, false);
  } catch (e) {
    error.value = message(e);
  }
}
async function submit() {
  if (!plan.value) return preview();
  if (!ready() || w.locked || w.busy) return;
  const p = plan.value;
  try {
    await w.run(async () => {
      if (!ready()) throw new Error("计划已过期，请重置预览");
      if (action.header) {
        if (!volume) throw new Error("未识别到卷身份");
        const ticket = await w.api.createLuksHeaderBackupTicket({
          devicePath: volume.backingDevicePath,
          expectedIdentityDigest: p.targetIdentityDigest,
          expectedLuksUuid: volume.luksUuid,
          confirmationCode: code.value,
        });
        const url = new URL(ticket.downloadUrl, location.href);
        if (
          !ticket.downloadUrl ||
          url.username ||
          url.password ||
          url.origin !== location.origin ||
          !["http:", "https:"].includes(url.protocol) ||
          !(Date.parse(ticket.expiresAt) > Date.now())
        )
          throw new Error("票据已过期或下载地址不可信");
        const a = document.createElement("a");
        a.download = ticket.fileName;
        a.referrerPolicy = "no-referrer";
        a.href = url.href;
        a.click();
        w.notice = "已发起头备份下载，请妥善离线保管";
      } else {
        const input = payload(model.value, p, mustType.value ? code.value : p.confirmationCode);
        await w.execute({ key }, () => submitDisk(w.api, input));
      }
      close();
    });
  } catch (e) {
    error.value = message(e);
    code.value = "";
  }
}
let timer: number;
onMounted(() => {
  timer = window.setInterval(() => (now.value = Date.now()), 1000);
  if (
    action.header ||
    [
      "DeletePartition",
      "CheckFilesystem",
      "EraseSignatures",
      "ScrubRaid",
      "StopRaid",
      "LuksClose",
      "ResizePartition",
    ].includes(kind)
  )
    void preview();
});
onBeforeUnmount(() => {
  clearInterval(timer);
  clearSecrets();
});
</script>
<template>
  <FormModal
    open
    :title="title"
    :busy="w.busy"
    initial-focus="cancel"
    :confirm-text="plan ? '确认执行' : '预览操作'"
    :confirm-disabled="w.locked || (plan ? !!expired || !ready() : !!problem)"
    @cancel="close"
    @reset="reset"
    @confirm="submit"
  >
    <div v-if="!plan" class="fields" :inert="w.busy">
      <strong class="wide"
        >{{ model.targetDevicePath }} {{ device?.model }} {{ device?.serial }}</strong
      >
      <RaidFields
        v-if="kind.includes('Raid')"
        ref="raidFields"
        v-model="model"
        v-model:paths="paths"
        :nodes="nodes"
        :raid="action.raid"
      />
      <template v-if="kind === 'Mount'"
        ><label
          >挂载点<input
            v-model="model.mountPoint"
            required
            name="mountPoint"
            :pattern="mountPattern"
        /></label>
        <label class="tick"
          ><input v-model="model.persistFstab" name="fstab" type="checkbox" />写入 fstab</label
        ><MountFlags v-model="model.mountOptions"
      /></template>
      <template v-if="kind === 'Unmount'"
        ><label
          >挂载点<select v-model="model.mountPoint" name="mountPoint" required>
            <option v-for="m in mounts" :key="m.mountId">{{ m.mountPoint }}</option>
          </select></label
        >
        <label class="tick"
          ><input v-model="model.persistFstab" type="checkbox" name="fstab" />同时移除托管 fstab
          条目</label
        ></template
      >
      <label v-if="kind === 'InitPartitionTable'"
        >分区表<select v-model="model.partitionTableType" name="table" required>
          <option value="gpt">GPT</option>
          <option value="mbr">MBR</option>
        </select></label
      >
      <template v-if="region"
        ><label
          >新分区大小 (MiB) · 起点 {{ bytes(region.alignedStartBytes)
          }}<input
            v-model.number="size"
            name="size"
            type="number"
            min="1"
            :max="Math.floor(region.alignedLengthBytes / MiB)"
            required
        /></label>
        <label
          >用途<select v-model="model.partitionTypeRole" name="role">
            <option value="filesystem">文件系统</option>
            <option value="raid">RAID</option>
            <option value="luks">LUKS</option>
          </select></label
        ></template
      >
      <label v-if="kind === 'FormatFilesystem'"
        >文件系统<select v-model="model.fileSystemType" name="fs" required>
          <option>ext4</option>
          <option>xfs</option>
          <option>vfat</option>
        </select></label
      >
      <label
        v-if="
          [
            'InitPartitionTable',
            'FormatFilesystem',
            'LuksFormat',
            'CreateRaid',
            'ManageRaidMember',
          ].includes(kind)
        "
        class="tick wide"
        ><input
          v-model="model.allowOverwriteExistingSignatures"
          type="checkbox"
          name="overwrite"
        />允许覆盖已有签名（可能永久丢失数据）</label
      >
      <label v-if="kind === 'LuksOpen' && !action.header"
        >映射名<input
          v-model="model.luksMapperName"
          required
          name="mapper"
          :pattern="mapperPattern"
      /></label>
      <template v-if="kind === 'LuksRemoveKeySlot'">
        <label
          >删除槽号<select v-model="model.luksTargetKeySlot" name="target" required>
            <option v-for="n in slots" :key="n" :value="n">{{ n }}</option>
          </select></label
        >
        <label
          >保留验证槽号<select v-model="model.luksVerifiedSurvivorSlot" name="survivor" required>
            <option
              v-for="n in slots"
              :key="n"
              :disabled="n === model.luksTargetKeySlot"
              :value="n"
            >
              {{ n }}
            </option>
          </select></label
        >
      </template>
      <label v-if="pass"
        >{{ kind === "LuksRemoveKeySlot" ? "保留槽口令" : "LUKS 口令"
        }}<input
          v-model="model.luksPassphrase"
          name="passphrase"
          autocomplete="new-password"
          type="password"
          required
      /></label>
      <label v-if="kind === 'LuksAddKeySlot'"
        >新口令<input
          v-model="model.luksNewPassphrase"
          name="newPassphrase"
          autocomplete="new-password"
          type="password"
          required
      /></label>
      <p v-if="problem && !raidFields?.error" class="wide warning">{{ problem }}</p>
    </div>
    <div v-else class="review" :inert="w.busy">
      <strong>{{ plan.targetDevicePath }} · {{ title }} · {{ plan.safetyState }}</strong>
      <p v-if="plan.targetIdentity">
        {{ plan.targetIdentity.model || "型号未知" }} · 序列号
        {{ plan.targetIdentity.serial || "未知" }} ·
        {{ bytes(plan.targetIdentity.capacityBytes) }} · 签名
        {{ plan.targetIdentity.existingSignatures.join("、") || "无" }}
      </p>
      <p v-for="n in affected" :key="n.devicePath">
        {{ n.devicePath }} · {{ n.model }} · {{ n.serial }} · {{ bytes(n.capacityBytes) }} ·
        {{ n.identity.existingSignatures.join("、") || "无签名" }}
      </p>
      <p>
        受影响设备 {{ plan.affectedDevices.join(" → ") || "无" }}<br />挂载链
        {{ plan.affectedMounts.join(" → ") || "无" }}
      </p>
      <p>
        {{ model.partitionTableType }} {{ model.fileSystemType }} {{ model.mountPoint }}
        {{ model.raidLevel }} {{ model.raidMemberAction }} {{ model.raidMemberDevice }}
        {{ model.raidReplacementDevice }} {{ model.luksMapperName }}
      </p>
      <p v-if="kind === 'Mount'">
        挂载选项 · {{ model.mountOptions.readOnly ? "只读" : "读写" }} ·
        {{ model.mountOptions.noExec ? "禁止执行" : "允许执行" }} ·
        {{ model.mountOptions.noAtime ? "不更新访问时间" : "默认访问时间" }} ·
        {{ model.persistFstab ? "写入 fstab" : "临时挂载" }}
      </p>
      <p v-if="kind === 'Unmount' && model.persistFstab">同时移除 fstab 托管条目</p>
      <p v-if="model.expectedRaidUuid">阵列 UUID · {{ model.expectedRaidUuid }}</p>
      <p v-if="model.expectedLuksUuid">LUKS UUID · {{ model.expectedLuksUuid }}</p>
      <p v-if="kind === 'SetRaidSpeed'">
        {{ model.raidSpeedMinKib }} – {{ model.raidSpeedMaxKib }} KiB/s
      </p>
      <p v-if="kind === 'GrowRaid'">
        扩容目标 ·
        {{ model.raidGrowTargetDisks ? model.raidGrowTargetDisks + " 块成员盘" : "最大可用容量" }}
      </p>
      <p v-if="kind === 'CreateRaid' && model.raidLevel !== 'raid1'">
        条带大小 · {{ model.raidChunkKib }} KiB
      </p>
      <p v-if="model.allowOverwriteExistingSignatures" class="danger">允许覆盖现有设备签名</p>
      <p v-if="region">
        用途 {{ model.partitionTypeRole }} · 起点 {{ bytes(region.alignedStartBytes) }} · 大小
        {{ bytes(model.partitionSizeBytes) }}
      </p>
      <p v-if="kind === 'ResizePartition'">
        扩至相邻可用空间上限 · 可扩 {{ bytes(device?.maxGrowableBytes) }}
      </p>
      <p v-if="kind === 'LuksRemoveKeySlot'">
        删除槽 {{ model.luksTargetKeySlot }}，验证保留槽 {{ model.luksVerifiedSurvivorSlot }}
      </p>
      <p v-if="plan.estimatedUsableBytes != null">
        预计可用 {{ bytes(plan.estimatedUsableBytes) }} · {{ plan.faultToleranceSummary }}
      </p>
      <p v-if="model.raidSpareDevices?.length" class="warning">
        热备 {{ model.raidSpareDevices.join("、") }} ·
        预览接口未区分热备，实际可用容量与容错可能更低。
      </p>
      <p v-if="action.header" class="banner warn">
        头备份包含敏感密钥材料，60 秒单次票据将触发下载，请妥善离线保管。
      </p>
      <p v-if="risk || plan.isDestructive" class="warning">请核对设备和备份，操作可能不可逆。</p>
      <p v-for="warning in plan.warnings" :key="warning" class="banner warn">{{ warning }}</p>
      <p v-for="reason in plan.blockingReasons" :key="reason" class="danger">{{ reason }}</p>
      <p v-if="!plan.canExecute" class="danger">服务端已阻止执行</p>
      <p>
        计划过期时间 {{ new Date(plan.expiresAtUtc).toLocaleString() }}
        {{ expired ? "已过期，请重置" : "" }}
      </p>
      <label v-if="mustType && plan.canExecute && !plan.blockingReasons.length"
        >手动输入确认码 <code>{{ plan.confirmationCode }}</code
        ><input
          v-model="code"
          required
          name="confirmationCode"
          autocomplete="off"
          @paste.prevent
          @drop.prevent
      /></label>
    </div>
    <p v-if="error || w.locked" class="danger" role="alert">
      {{ error || "请先核对连接和后台操作" }}
    </p>
  </FormModal>
</template>
