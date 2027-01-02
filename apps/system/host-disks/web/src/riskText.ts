import { createTranslator, desktopLocale, resolveDesktopTimeZone } from "@mistyberry/desktop-sdk";

export const riskText = createTranslator({
  AssembleRaid: {
    "zh-CN": "扫描重组离线阵列",
    "en-US": "Scan and assemble offline array",
  },
  CheckFilesystem: {
    "zh-CN": "只读检查",
    "en-US": "Read-only check",
  },
  CreatePartition: {
    "zh-CN": "新建分区",
    "en-US": "Create partition",
  },
  CreateRaid: {
    "zh-CN": "创建 RAID 阵列",
    "en-US": "Create RAID array",
  },
  DeletePartition: {
    "zh-CN": "删除分区",
    "en-US": "Delete partition",
  },
  EraseRaidSuperblocks: {
    "zh-CN": "擦除超级块",
    "en-US": "Erase superblocks",
  },
  EraseSignatures: {
    "zh-CN": "擦除签名",
    "en-US": "Erase signatures",
  },
  FormatFilesystem: {
    "zh-CN": "格式化",
    "en-US": "Format file system",
  },
  GrowRaid: {
    "zh-CN": "阵列扩容",
    "en-US": "Expand array",
  },
  InitPartitionTable: {
    "zh-CN": "初始化分区表",
    "en-US": "Initialize partition table",
  },
  LuksAddKeySlot: {
    "zh-CN": "新增口令槽",
    "en-US": "Add key slot",
  },
  LuksClose: {
    "zh-CN": "锁定关闭",
    "en-US": "Lock and close",
  },
  LuksFormat: {
    "zh-CN": "初始化加密",
    "en-US": "Initialize encryption",
  },
  LuksOpen: {
    "zh-CN": "手动解锁",
    "en-US": "Unlock manually",
  },
  LuksRemoveKeySlot: {
    "zh-CN": "删除密钥槽",
    "en-US": "Remove key slot",
  },
  ManageRaidMember: {
    "zh-CN": "成员与换盘恢复",
    "en-US": "Manage members and recovery",
  },
  Mount: {
    "zh-CN": "挂载",
    "en-US": "Mount",
  },
  ResizePartition: {
    "zh-CN": "无损扩容",
    "en-US": "Expand partition",
  },
  ScrubRaid: {
    "zh-CN": "阵列一致性",
    "en-US": "Check array consistency",
  },
  SetRaidSpeed: {
    "zh-CN": "同步限速",
    "en-US": "Limit sync speed",
  },
  StopRaid: {
    "zh-CN": "停用阵列",
    "en-US": "Stop array",
  },
  SyncFstab: {
    "zh-CN": "同步 fstab",
    "en-US": "Sync fstab",
  },
  Unmount: {
    "zh-CN": "卸载",
    "en-US": "Unmount",
  },
  affected: {
    "zh-CN": "受影响设备",
    "en-US": "Affected devices",
  },
  allow: {
    "zh-CN": "允许覆盖现有设备签名",
    "en-US": "Allow overwriting existing device signatures",
  },
  atime: {
    "zh-CN": "默认访问时间",
    "en-US": "Default access time",
  },
  blocked: {
    "zh-CN": "服务端已阻止执行",
    "en-US": "Server blocked the operation",
  },
  chain: {
    "zh-CN": "挂载链",
    "en-US": "Mount chain",
  },
  check: {
    "zh-CN": "一致性校验 (check)",
    "en-US": "Check consistency",
  },
  confirm: {
    "zh-CN": "手动输入确认码",
    "en-US": "Enter the confirmation code manually",
  },
  differentPassword: {
    "zh-CN": "新旧口令必须不同",
    "en-US": "The new passphrase must differ from the current one",
  },
  differentSlot: {
    "zh-CN": "请指定不同的目标槽与保留存活槽",
    "en-US": "Choose different slots to remove and retain",
  },
  download: {
    "zh-CN": "已发起头备份下载，请妥善离线保管",
    "en-US": "Header backup download started. Keep it safe offline.",
  },
  estimated: {
    "zh-CN": "预计可用",
    "en-US": "Estimated usable capacity",
  },
  exec: {
    "zh-CN": "允许执行",
    "en-US": "Execution enabled",
  },
  execute: {
    "zh-CN": "确认执行",
    "en-US": "Confirm and run",
  },
  expand: {
    "zh-CN": "扩至相邻可用空间上限 · 可扩",
    "en-US": "Expand to fill adjacent free space · Available",
  },
  expired: {
    "zh-CN": "已过期，请重置",
    "en-US": "Expired. Reset to continue.",
  },
  expiredPlan: {
    "zh-CN": "计划已过期，请重置预览",
    "en-US": "Plan expired. Reset the preview.",
  },
  expires: {
    "zh-CN": "计划过期时间",
    "en-US": "Plan expires",
  },
  exportHeader: {
    "zh-CN": "导出 LUKS2 头备份",
    "en-US": "Export LUKS2 header backup",
  },
  filesystem: {
    "zh-CN": "文件系统",
    "en-US": "File system",
  },
  grow: {
    "zh-CN": "扩容目标",
    "en-US": "Expansion target",
  },
  irreversible: {
    "zh-CN": "请核对设备和备份，操作可能不可逆。",
    "en-US": "Verify the device and backups. This action may be irreversible.",
  },
  keptPass: {
    "zh-CN": "保留槽口令",
    "en-US": "Passphrase for retained slot",
  },
  luksPass: {
    "zh-CN": "LUKS 口令",
    "en-US": "LUKS passphrase",
  },
  mapping: {
    "zh-CN": "映射名",
    "en-US": "Mapping name",
  },
  maximum: {
    "zh-CN": "最大可用容量",
    "en-US": "Maximum available capacity",
  },
  members: {
    "zh-CN": " 块成员盘",
    "en-US": " member disks",
  },
  mismatch: {
    "zh-CN": "预览目标不匹配",
    "en-US": "Preview target mismatch",
  },
  mountPoint: {
    "zh-CN": "挂载点",
    "en-US": "Mount point",
  },
  nameRule: {
    "zh-CN": "名称限 2–48 位小写字母、数字、下划线或短横线，首尾须为字母或数字",
    "en-US":
      "Use 2–48 lowercase letters, digits, underscores or hyphens. Start and end with a letter or digit.",
  },
  newPass: {
    "zh-CN": "新口令",
    "en-US": "New passphrase",
  },
  noAtime: {
    "zh-CN": "不更新访问时间",
    "en-US": "Do not update access time",
  },
  noExec: {
    "zh-CN": "禁止执行",
    "en-US": "Execution disabled",
  },
  noSignature: {
    "zh-CN": "无签名",
    "en-US": "No signatures",
  },
  none: {
    "zh-CN": "无",
    "en-US": "None",
  },
  options: {
    "zh-CN": "挂载选项",
    "en-US": "Mount options",
  },
  overwrite: {
    "zh-CN": "允许覆盖已有签名（可能永久丢失数据）",
    "en-US": "Allow overwriting existing signatures (may permanently destroy data)",
  },
  partitionSize: {
    "zh-CN": "新分区大小 (MiB) · 起点",
    "en-US": "New partition size (MiB) · Start",
  },
  pending: {
    "zh-CN": "请先核对连接和后台操作",
    "en-US": "Check the connection and background operations first",
  },
  preview: {
    "zh-CN": "预览操作",
    "en-US": "Preview operation",
  },
  readOnly: {
    "zh-CN": "只读",
    "en-US": "Read only",
  },
  readWrite: {
    "zh-CN": "读写",
    "en-US": "Read and write",
  },
  removeEntry: {
    "zh-CN": "同时移除托管 fstab 条目",
    "en-US": "Also remove the managed fstab entry",
  },
  removeManaged: {
    "zh-CN": "同时移除 fstab 托管条目",
    "en-US": "Also remove the managed fstab entry",
  },
  removeSlot: {
    "zh-CN": "删除槽",
    "en-US": "Remove slot",
  },
  repair: {
    "zh-CN": "奇偶修复 (repair)",
    "en-US": "Repair parity",
  },
  role: {
    "zh-CN": "用途",
    "en-US": "Purpose",
  },
  selectMember: {
    "zh-CN": "请选择成员设备",
    "en-US": "Select member devices",
  },
  sensitive: {
    "zh-CN": "头备份包含敏感密钥材料，60 秒单次票据将触发下载，请妥善离线保管。",
    "en-US":
      "The header backup contains sensitive key material. A single-use ticket valid for 60 seconds starts the download. Store the backup offline.",
  },
  separator: {
    "zh-CN": "、",
    "en-US": ", ",
  },
  serial: {
    "zh-CN": "序列号",
    "en-US": "Serial number",
  },
  signature: {
    "zh-CN": "签名",
    "en-US": "Signatures",
  },
  size: {
    "zh-CN": "大小",
    "en-US": "Size",
  },
  spare: {
    "zh-CN": "热备",
    "en-US": "Hot spare",
  },
  spareWarning: {
    "zh-CN": "预览接口未区分热备，实际可用容量与容错可能更低。",
    "en-US":
      "Preview does not distinguish hot spares. Actual capacity and fault tolerance may be lower.",
  },
  start: {
    "zh-CN": "起点",
    "en-US": "Start",
  },
  stripe: {
    "zh-CN": "条带大小",
    "en-US": "Stripe size",
  },
  survivor: {
    "zh-CN": "保留验证槽号",
    "en-US": "Slot to keep and verify",
  },
  table: {
    "zh-CN": "分区表",
    "en-US": "Partition table",
  },
  target: {
    "zh-CN": "删除槽号",
    "en-US": "Slot to remove",
  },
  temporary: {
    "zh-CN": "临时挂载",
    "en-US": "Temporary mount",
  },
  ticket: {
    "zh-CN": "票据已过期或下载地址不可信",
    "en-US": "The ticket expired or the download address is untrusted",
  },
  unknown: {
    "zh-CN": "未知",
    "en-US": "Unknown",
  },
  unknownModel: {
    "zh-CN": "型号未知",
    "en-US": "Unknown model",
  },
  unknownVolume: {
    "zh-CN": "未识别到卷身份",
    "en-US": "Unable to identify the volume",
  },
  uuid: {
    "zh-CN": "阵列 UUID",
    "en-US": "Array UUID",
  },
  verifySlot: {
    "zh-CN": "，验证保留槽",
    "en-US": ", verify retained slot",
  },
  writeFstab: {
    "zh-CN": "写入 fstab",
    "en-US": "Write to fstab",
  },
});

export function formatDiskTime(utc: string) {
  const date = new Date(utc);
  if (!Number.isFinite(date.getTime())) return "—";
  return new Intl.DateTimeFormat(desktopLocale.value, {
    timeZone: resolveDesktopTimeZone(),
    year: "numeric",
    month: "short",
    day: "numeric",
    hour: "2-digit",
    minute: "2-digit",
    second: "2-digit",
    timeZoneName: "short",
  }).format(date);
}
