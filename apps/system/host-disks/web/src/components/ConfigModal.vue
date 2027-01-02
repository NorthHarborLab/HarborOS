<script setup lang="ts">
import { t } from "../text";
import FormModal from "@mistyberry/desktop-sdk/ui/FormModal.vue";
import type {
  DesktopHostLuksProfile,
  DesktopHostLuksSecretOption,
  DesktopHostDiskInspectionSettings,
  DesktopHostSmartDictionaryItem,
  DesktopSaveHostLuksProfileInput,
  DesktopSaveHostSmartDictionaryInput,
} from "@mistyberry/desktop-sdk";
import { computed, ref, onMounted } from "vue";
import { useWorkspace } from "../api";
import { message, validMount } from "../rules";
import { mapperPattern, mountPattern } from "../definitions/constants";
import MountFlags from "./MountFlags.vue";
const props = defineProps<{
  mode: "settings" | "profile" | "delete" | "dictionary";
  profile?: DesktopHostLuksProfile;
  secrets?: DesktopHostLuksSecretOption[];
  entry?: DesktopHostSmartDictionaryItem;
}>();
const emit = defineEmits<{ close: []; saved: [] }>();
const w = useWorkspace();
const titles = {
  settings: "巡检策略",
  profile: "自动解锁档案",
  delete: "删除自动解锁档案",
  dictionary: "SMART 中文词条",
} as const;
let original: DesktopHostDiskInspectionSettings | undefined;
const settings = ref<DesktopHostDiskInspectionSettings>(),
  error = ref("");
function profileInput(): DesktopSaveHostLuksProfileInput {
  const p = props.profile;
  return {
    id: p?.id,
    concurrencyVersion: p?.concurrencyVersion,
    name: p?.name ?? "",
    luksUuid: p?.luksUuid ?? "",
    mapperName: p?.mapperName ?? "mistyberry_crypt_",
    secretReference: p?.secretReference ?? "",
    secretFieldKey: p?.secretFieldKey ?? "",
    expectedInnerFsUuid: p?.expectedInnerFsUuid,
    expectedFsType: p?.expectedFsType,
    autoUnlockOnStartup: p?.autoUnlockOnStartup ?? false,
    autoMountAfterUnlock: p?.autoMountAfterUnlock ?? false,
    mountPoint: p?.mountPoint ?? "/mnt/mistyberry/",
  };
}
function dictionaryInput(): DesktopSaveHostSmartDictionaryInput {
  const d = props.entry;
  return {
    id: d?.id,
    concurrencyVersion: d?.concurrencyVersion,
    protocol: d?.protocol ?? "ATA",
    attributeKey: d?.attributeKey ?? "",
    vendorPattern: d?.vendorPattern,
    modelPattern: d?.modelPattern,
    englishName: d?.englishName ?? "",
    chineseName: d?.chineseName ?? "",
    category: d?.category ?? "",
    rawDecodeKind: d?.rawDecodeKind ?? "RawUInt",
    severityRule: d?.severityRule ?? "Info",
    unitLabel: d?.unitLabel,
    chineseDescription: d?.chineseDescription ?? "",
  };
}
const p = ref(profileInput()),
  flags = ref({ ...props.profile?.mountOptions }),
  d = ref(dictionaryInput());
const fields = computed(
  () => props.secrets?.find((s) => s.reference === p.value.secretReference)?.fieldKeys ?? [],
);
const volumes = computed(() => w.topology?.luksVolumes.filter((v) => v.version === 2));
function bindVolume() {
  const v = volumes.value?.find((v) => v.luksUuid === p.value.luksUuid);
  p.value.expectedInnerFsUuid = v?.innerFileSystemUuid;
  p.value.expectedFsType = v?.innerFileSystemType;
}
function reset() {
  error.value = "";
  if (original) settings.value = { ...original };
  p.value = profileInput();
  flags.value = { ...props.profile?.mountOptions };
  d.value = dictionaryInput();
}
onMounted(async () => {
  if (props.mode === "settings")
    try {
      original = (await w.api.getSmartOverview()).settings;
      reset();
    } catch (e) {
      error.value = message(e);
    }
});
const problem = computed(() => {
  if (props.mode === "profile") {
    if (!fields.value.includes(p.value.secretFieldKey))
      return t("请选择 MistyBerry.Secrets 引用和可用字段");
    if (p.value.autoMountAfterUnlock && !validMount(p.value.mountPoint ?? ""))
      return t("挂载点必须为 /mnt/mistyberry/ 下的单个合法名称");
  }
  return "";
});
async function save() {
  if (problem.value || w.busy) return;
  try {
    await w.run(async () => {
      if (props.mode === "settings" && settings.value) {
        const m = settings.value;
        await w.api.updateInspectionSettings({
          ...m,
          cronExpression: m.scheduleKind === "cron" ? m.cronExpression : null,
        });
      } else if (props.mode === "profile") {
        const m = p.value;
        await w.api.saveLuksProfile({
          ...m,
          mountPoint: m.autoMountAfterUnlock ? m.mountPoint : null,
          mountOptions: { ...flags.value },
          expectedInnerFsUuid: m.expectedInnerFsUuid || null,
          expectedFsType: m.expectedFsType || null,
        });
      } else if (props.mode === "delete" && props.profile)
        await w.api.deleteLuksProfile(props.profile.id);
      else if (props.mode === "dictionary") {
        const m = d.value;
        await w.api.saveSmartDictionaryEntry({
          ...m,
          unitLabel: m.unitLabel || null,
          vendorPattern: m.vendorPattern || null,
          modelPattern: m.modelPattern || null,
        });
      } else return;
      void w.feedback.tip.success(t("已保存"));
      emit("saved");
      emit("close");
    });
  } catch (e) {
    error.value = message(e);
  }
}
</script>
<template>
  <FormModal
    open
    :title="t(titles[mode])"
    :busy="w.busy"
    :maximizable="mode !== 'settings'"
    :show-reset="mode !== 'delete'"
    :initial-focus="mode === 'delete' ? 'cancel' : 'field'"
    :confirm-disabled="!!problem || (mode === 'settings' && !settings) || w.locked"
    :confirm-text="t(mode === 'delete' ? '确认删除' : '保存')"
    :draft-error="error || problem"
    @cancel="emit('close')"
    @reset="reset"
    @confirm="save"
  >
    <div class="fields" :inert="w.busy">
      <template v-if="mode === 'settings' && settings">
        <label class="tick"
          ><input v-model="settings.enabled" type="checkbox" name="enabled" />{{
            t("启用巡检")
          }}</label
        >
        <label class="tick"
          ><input v-model="settings.autoRaidCheckMonthly" type="checkbox" name="monthly" />{{
            t("每月校验 RAID")
          }}</label
        >
        <label
          >{{ t("调度方式")
          }}<select v-model="settings.scheduleKind" name="schedule">
            <option value="interval">{{ t("固定间隔") }}</option>
            <option value="cron">Cron</option>
          </select></label
        >
        <label v-if="settings.scheduleKind === 'interval'"
          >{{ t("间隔分钟")
          }}<input
            v-model.number="settings.intervalMinutes"
            type="number"
            required
            name="minutes"
            min="1"
            max="525600"
        /></label>
        <label v-else
          >{{ t("Cron 表达式") }}<input v-model.trim="settings.cronExpression" required name="cron"
        /></label>
        <label
          >{{ t("时区") }}<input v-model.trim="settings.timeZoneId" required name="timezone"
        /></label>
        <label
          >{{ t("休眠盘策略")
          }}<select v-model="settings.standbyPolicy" name="standby">
            <option value="SkipSleeping">{{ t("跳过") }}</option>
            <option value="AllowWake">{{ t("允许唤醒") }}</option>
          </select></label
        >
        <label
          >{{ t("SSD 告警温度 °C")
          }}<input
            v-model.number="settings.ssdTempWarnCelsius"
            required
            name="ssd"
            type="number"
            min="1"
            max="120"
        /></label>
        <label
          >{{ t("HDD 告警温度 °C")
          }}<input
            v-model.number="settings.hddTempWarnCelsius"
            required
            name="hdd"
            type="number"
            min="1"
            max="120"
        /></label>
        <label
          >{{ t("历史保留天数")
          }}<input
            v-model.number="settings.snapshotRetentionDays"
            name="days"
            required
            type="number"
            min="1"
            max="3650"
        /></label>
      </template>
      <p v-if="mode === 'delete'" class="wide">
        {{
          t("确定删除“{name}”并停止其自动解锁与挂载？").replace("{name}", () => profile?.name ?? "")
        }}
      </p>
      <template v-if="mode === 'profile'">
        <label>{{ t("档案名称") }}<input v-model.trim="p.name" required name="name" /></label>
        <label
          >{{ t("加密卷")
          }}<select v-model="p.luksUuid" name="uuid" required @change="bindVolume">
            <option v-for="v in volumes" :key="v.luksUuid" :value="v.luksUuid">
              {{ v.backingDevicePath }} · {{ v.luksUuid }}
            </option>
          </select></label
        >
        <label
          >{{ t("映射名")
          }}<input v-model="p.mapperName" name="mapper" required :pattern="mapperPattern"
        /></label>
        <label
          >{{ t("MistyBerry.Secrets 引用")
          }}<select
            v-model="p.secretReference"
            name="secret"
            required
            @change="p.secretFieldKey = ''"
          >
            <option v-for="s in secrets" :key="s.reference" :value="s.reference">
              {{ s.name }} · {{ s.reference }}
            </option>
          </select></label
        >
        <label
          >{{ t("密钥字段")
          }}<select v-model="p.secretFieldKey" required name="field">
            <option v-for="f in fields" :key="f">{{ f }}</option>
          </select></label
        >
        <label class="tick"
          ><input v-model="p.autoUnlockOnStartup" name="auto" type="checkbox" />{{
            t("启动时自动解锁")
          }}</label
        >
        <label class="tick"
          ><input v-model="p.autoMountAfterUnlock" name="mount" type="checkbox" />{{
            t("解锁后自动挂载")
          }}</label
        >
        <template v-if="p.autoMountAfterUnlock">
          <label
            >{{ t("挂载点")
            }}<input v-model="p.mountPoint" required :pattern="mountPattern" name="point"
          /></label>
          <label
            >{{ t("内部文件系统 UUID")
            }}<input v-model.trim="p.expectedInnerFsUuid" name="fsUuid" required
          /></label>
          <label
            >{{ t("文件系统")
            }}<select v-model="p.expectedFsType" name="fs" required>
              <option>ext4</option>
              <option>xfs</option>
              <option>vfat</option>
            </select></label
          >
          <MountFlags v-model="flags" /></template
      ></template>
      <template v-if="mode === 'dictionary'">
        <label>{{ t("协议") }}<input v-model.trim="d.protocol" required name="protocol" /></label>
        <label>{{ t("属性键") }}<input v-model.trim="d.attributeKey" required name="key" /></label>
        <label>{{ t("中文名称") }}<input v-model.trim="d.chineseName" required name="cn" /></label>
        <label>{{ t("英文原名") }}<input v-model.trim="d.englishName" required name="en" /></label>
        <label>{{ t("分类") }}<input v-model.trim="d.category" required name="category" /></label>
        <label>{{ t("单位") }}<input v-model.trim="d.unitLabel" name="unit" /></label>
        <label>{{ t("厂商匹配") }}<input v-model.trim="d.vendorPattern" name="vendor" /></label>
        <label>{{ t("型号匹配") }}<input v-model.trim="d.modelPattern" name="model" /></label>
        <label
          >{{ t("解码方式") }}<input v-model.trim="d.rawDecodeKind" required name="decode"
        /></label>
        <label
          >{{ t("严重级别规则") }}<input v-model.trim="d.severityRule" required name="severity"
        /></label>
        <label class="wide"
          >{{ t("中文白话释义")
          }}<textarea v-model.trim="d.chineseDescription" required name="description" rows="3" />
        </label>
      </template>
    </div>
  </FormModal>
</template>
