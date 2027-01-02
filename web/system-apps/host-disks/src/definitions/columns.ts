import type {
  DesktopHostLuksProfile,
  DesktopHostSmartDecodedAttribute,
  DesktopHostSmartDictionaryItem,
  DesktopHostSmartSnapshotDetail,
} from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import type { Device, Raid, Volume } from "./types";
type Col<T extends object> = NonNullable<VxeTableGridOptions<T>["columns"]>[number];
function column<T extends object>() {
  return (field: keyof T & string, title: string, minWidth = 110, slot?: string): Col<T> => ({
    field,
    title,
    minWidth,
    ...(slot ? { slots: { default: slot } } : {}),
  });
}
const actions = {
  field: "actions",
  title: "操作",
  fixed: "right",
  width: 156,
  slots: { default: "actions" },
} as const;
const disk = column<Device>(),
  raid = column<Raid>(),
  vol = column<Volume>(),
  profile = column<DesktopHostLuksProfile>(),
  attr = column<DesktopHostSmartDecodedAttribute>(),
  dict = column<DesktopHostSmartDictionaryItem>(),
  history = column<DesktopHostSmartSnapshotDetail>();
export const diskColumns = [
  disk("devicePath", "设备路径", 160),
  disk("kind", "类型", 92),
  disk("capacityBytes", "总容量", 105, "size"),
  disk("fileSystemType", "文件系统"),
  disk("mounts", "挂载点", 180, "points"),
  disk("allocatedBytes", "已用容量", 106, "used"),
  disk("unallocatedBytes", "剩余可用", 110, "available"),
  disk("dependentMountPoints", "使用率", 150, "usage"),
  disk("fileSystemUuid", "fstab", 88, "fstab"),
  disk("safetyState", "安全状态", 110, "state"),
  actions,
];
export const raidColumns = [
  raid("devicePath", "阵列", 126),
  raid("level", "级别", 85),
  raid("arrayState", "状态"),
  raid("capacityBytes", "容量", 110, "size"),
  raid("members", "成员槽位 · 角色 · 状态", 330, "members"),
  raid("redundancyMargin", "冗余余量"),
  raid("mismatchCount", "不一致数"),
  raid("arrayUuid", "阵列 UUID", 305),
  actions,
];
export const volumeColumns = [
  vol("backingDevicePath", "加密设备", 150),
  vol("isUnlocked", "状态", 100, "lock"),
  vol("activeMapperPath", "映射路径", 230),
  vol("keySlots", "密钥槽 · 状态 · KDF", 265, "slots"),
  vol("cipher", "算法"),
  vol("luksUuid", "LUKS UUID", 310),
  actions,
];
export const profileColumns = [
  profile("name", "档案名称", 150),
  profile("mapperName", "映射名称", 175),
  profile("autoUnlockOnStartup", "启动解锁", 95, "auto"),
  profile("mountPoint", "自动挂载点", 175),
  profile("secretReference", "Secrets 引用", 230),
  profile("secretFieldKey", "字段"),
  profile("lastAutoUnlockError", "最近错误", 200),
  actions,
];
export const attributeColumns = [
  attr("attributeId", "ID / 键", 145, "key"),
  attr("chineseName", "中文名称", 160),
  attr("decodedDisplayValue", "解码值", 145, "decoded"),
  attr("severity", "严重级别", 100, "severity"),
  attr("chineseDescription", "原理说明", 380, "description"),
  attr("englishName", "英文原名", 180),
  attr("category", "分类"),
  attr("currentValue", "当前值", 84),
  attr("worstValue", "最差值", 84),
  attr("threshold", "阈值", 78),
  attr("rawValueDecimal", "原始十进制", 155),
  attr("rawBytesHex", "原始十六进制", 172),
];
export const historyColumns = [
  history("sampledAt", "采样时间", 185, "time"),
  history("assessment", "健康状态", 140, "assessment"),
  history("temperatureC", "温度 °C"),
  history("powerOnHours", "通电小时"),
  history("lifeUsedPercent", "寿命已用 %"),
  history("reallocatedCount", "重映射"),
  history("pendingCount", "待映射"),
  history("uncorrectableCount", "无法校正"),
  history("mediaErrorCountDecimal", "媒体错误"),
  history("dataWrittenBytesDecimal", "累计写入 B", 180),
];
export const dictionaryColumns = [
  dict("protocol", "协议", 90),
  dict("attributeKey", "属性键", 140),
  dict("chineseName", "中文名称", 155),
  dict("chineseDescription", "中文释义", 380, "description"),
  dict("category", "分类"),
  dict("englishName", "英文原名", 185),
  dict("unitLabel", "单位", 84),
  dict("isBuiltIn", "来源", 85, "source"),
  actions,
];
