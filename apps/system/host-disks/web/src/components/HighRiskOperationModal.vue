<script setup lang="ts">
import { createFallbackUuid } from "@harbor/desktop-sdk";
import type { DesktopHostDiskTopology, DesktopHostDiskPreviewResult } from "@harbor/desktop-sdk";
import FormModal from "@harbor/desktop-sdk/ui/FormModal.vue";
import { computed, onBeforeUnmount, onMounted, ref, shallowRef } from "vue";
import { useWorkspace, submitDisk } from "../api";
import { initial, payload, previewInput, matchesPreview } from "../operation";
import type { Action } from "../definitions/types";
import { mountPattern, mapperPattern, MiB } from "../definitions/constants";
import { confirmed, flatten, liveSlots, canRemove, bytes, message, validMount } from "../rules";
import { riskText as tr, formatDiskTime } from "../riskText";
import RaidFields from "./RaidFields.vue";
import MountFlags from "./MountFlags.vue";
const { action, t } = defineProps<{ action: Action; t: DesktopHostDiskTopology }>();
const w = useWorkspace(),
  key = createFallbackUuid();
const { kind, volume, region, device } = action;
const title = computed(() =>
  action.header
    ? tr("exportHeader")
    : action.scrub === "repair"
      ? tr("repair")
      : action.scrub
        ? tr("check")
        : tr(kind),
);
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
    return tr("selectMember");
  if (
    kind === "LuksRemoveKeySlot" &&
    volume &&
    !canRemove(volume, m.luksTargetKeySlot, m.luksVerifiedSurvivorSlot)
  )
    return tr("differentSlot");
  if (kind === "LuksAddKeySlot" && m.luksPassphrase && m.luksPassphrase === m.luksNewPassphrase)
    return tr("differentPassword");
  if (kind === "Mount" && !validMount(m.mountPoint ?? "")) return tr("nameRule");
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
      if (!matchesPreview(input, p)) throw new Error(tr("mismatch"));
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
      if (!ready()) throw new Error(tr("expiredPlan"));
      if (action.header) {
        if (!volume) throw new Error(tr("unknownVolume"));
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
          throw new Error(tr("ticket"));
        const a = document.createElement("a");
        a.download = ticket.fileName;
        a.referrerPolicy = "no-referrer";
        a.href = url.href;
        a.click();
        w.notice = tr("download");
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
    :confirm-text="plan ? tr('execute') : tr('preview')"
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
          >{{ tr("mountPoint")
          }}<input v-model="model.mountPoint" required name="mountPoint" :pattern="mountPattern"
        /></label>
        <label class="tick"
          ><input v-model="model.persistFstab" name="fstab" type="checkbox" />{{
            tr("writeFstab")
          }}</label
        ><MountFlags v-model="model.mountOptions"
      /></template>
      <template v-if="kind === 'Unmount'"
        ><label
          >{{ tr("mountPoint")
          }}<select v-model="model.mountPoint" name="mountPoint" required>
            <option v-for="m in mounts" :key="m.mountId">{{ m.mountPoint }}</option>
          </select></label
        >
        <label class="tick"
          ><input v-model="model.persistFstab" type="checkbox" name="fstab" />{{
            tr("removeEntry")
          }}</label
        ></template
      >
      <label v-if="kind === 'InitPartitionTable'"
        >{{ tr("table")
        }}<select v-model="model.partitionTableType" name="table" required>
          <option value="gpt">GPT</option>
          <option value="mbr">MBR</option>
        </select></label
      >
      <template v-if="region"
        ><label
          >{{ tr("partitionSize") }} {{ bytes(region.alignedStartBytes)
          }}<input
            v-model.number="size"
            name="size"
            type="number"
            min="1"
            :max="Math.floor(region.alignedLengthBytes / MiB)"
            required
        /></label>
        <label
          >{{ tr("role")
          }}<select v-model="model.partitionTypeRole" name="role">
            <option value="filesystem">{{ tr("filesystem") }}</option>
            <option value="raid">RAID</option>
            <option value="luks">LUKS</option>
          </select></label
        ></template
      >
      <label v-if="kind === 'FormatFilesystem'"
        >{{ tr("filesystem")
        }}<select v-model="model.fileSystemType" name="fs" required>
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
        />{{ tr("overwrite") }}</label
      >
      <label v-if="kind === 'LuksOpen' && !action.header"
        >{{ tr("mapping")
        }}<input v-model="model.luksMapperName" required name="mapper" :pattern="mapperPattern"
      /></label>
      <template v-if="kind === 'LuksRemoveKeySlot'">
        <label
          >{{ tr("target")
          }}<select v-model="model.luksTargetKeySlot" name="target" required>
            <option v-for="n in slots" :key="n" :value="n">{{ n }}</option>
          </select></label
        >
        <label
          >{{ tr("survivor")
          }}<select v-model="model.luksVerifiedSurvivorSlot" name="survivor" required>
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
        >{{ kind === "LuksRemoveKeySlot" ? tr("keptPass") : tr("luksPass")
        }}<input
          v-model="model.luksPassphrase"
          name="passphrase"
          autocomplete="new-password"
          type="password"
          required
      /></label>
      <label v-if="kind === 'LuksAddKeySlot'"
        >{{ tr("newPass")
        }}<input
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
        {{ plan.targetIdentity.model || tr("unknownModel") }} · {{ tr("serial") }}
        {{ plan.targetIdentity.serial || tr("unknown") }} ·
        {{ bytes(plan.targetIdentity.capacityBytes) }} · {{ tr("signature") }}
        {{ plan.targetIdentity.existingSignatures.join(tr("separator")) || tr("none") }}
      </p>
      <p v-for="n in affected" :key="n.devicePath">
        {{ n.devicePath }} · {{ n.model }} · {{ n.serial }} · {{ bytes(n.capacityBytes) }} ·
        {{ n.identity.existingSignatures.join(tr("separator")) || tr("noSignature") }}
      </p>
      <p>
        {{ tr("affected") }} {{ plan.affectedDevices.join(" → ") || tr("none") }}<br />{{
          tr("chain")
        }}
        {{ plan.affectedMounts.join(" → ") || tr("none") }}
      </p>
      <p>
        {{ model.partitionTableType }} {{ model.fileSystemType }} {{ model.mountPoint }}
        {{ model.raidLevel }} {{ model.raidMemberAction }} {{ model.raidMemberDevice }}
        {{ model.raidReplacementDevice }} {{ model.luksMapperName }}
      </p>
      <p v-if="kind === 'Mount'">
        {{ tr("options") }} · {{ model.mountOptions.readOnly ? tr("readOnly") : tr("readWrite") }} ·
        {{ model.mountOptions.noExec ? tr("noExec") : tr("exec") }} ·
        {{ model.mountOptions.noAtime ? tr("noAtime") : tr("atime") }} ·
        {{ model.persistFstab ? tr("writeFstab") : tr("temporary") }}
      </p>
      <p v-if="kind === 'Unmount' && model.persistFstab">{{ tr("removeManaged") }}</p>
      <p v-if="model.expectedRaidUuid">{{ tr("uuid") }} · {{ model.expectedRaidUuid }}</p>
      <p v-if="model.expectedLuksUuid">LUKS UUID · {{ model.expectedLuksUuid }}</p>
      <p v-if="kind === 'SetRaidSpeed'">
        {{ model.raidSpeedMinKib }} – {{ model.raidSpeedMaxKib }} KiB/s
      </p>
      <p v-if="kind === 'GrowRaid'">
        {{ tr("grow") }} ·
        {{ model.raidGrowTargetDisks ? model.raidGrowTargetDisks + tr("members") : tr("maximum") }}
      </p>
      <p v-if="kind === 'CreateRaid' && model.raidLevel !== 'raid1'">
        {{ tr("stripe") }} · {{ model.raidChunkKib }} KiB
      </p>
      <p v-if="model.allowOverwriteExistingSignatures" class="danger">{{ tr("allow") }}</p>
      <p v-if="region">
        {{ tr("role") }} {{ model.partitionTypeRole }} · {{ tr("start") }}
        {{ bytes(region.alignedStartBytes) }} · {{ tr("size") }}
        {{ bytes(model.partitionSizeBytes) }}
      </p>
      <p v-if="kind === 'ResizePartition'">
        {{ tr("expand") }} {{ bytes(device?.maxGrowableBytes) }}
      </p>
      <p v-if="kind === 'LuksRemoveKeySlot'">
        {{ tr("removeSlot") }} {{ model.luksTargetKeySlot }}{{ tr("verifySlot") }}
        {{ model.luksVerifiedSurvivorSlot }}
      </p>
      <p v-if="plan.estimatedUsableBytes != null">
        {{ tr("estimated") }} {{ bytes(plan.estimatedUsableBytes) }} ·
        {{ plan.faultToleranceSummary }}
      </p>
      <p v-if="model.raidSpareDevices?.length" class="warning">
        {{ tr("spare") }} {{ model.raidSpareDevices.join(tr("separator")) }} ·
        {{ tr("spareWarning") }}
      </p>
      <p v-if="action.header" class="banner warn">
        {{ tr("sensitive") }}
      </p>
      <p v-if="risk || plan.isDestructive" class="warning">{{ tr("irreversible") }}</p>
      <p v-for="warning in plan.warnings" :key="warning" class="banner warn">{{ warning }}</p>
      <p v-for="reason in plan.blockingReasons" :key="reason" class="danger">{{ reason }}</p>
      <p v-if="!plan.canExecute" class="danger">{{ tr("blocked") }}</p>
      <p>
        {{ tr("expires") }} {{ formatDiskTime(plan.expiresAtUtc) }}
        {{ expired ? tr("expired") : "" }}
      </p>
      <label v-if="mustType && plan.canExecute && !plan.blockingReasons.length"
        >{{ tr("confirm") }} <code>{{ plan.confirmationCode }}</code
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
      {{ error || tr("pending") }}
    </p>
  </FormModal>
</template>
