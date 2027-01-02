import type { DesktopHostDisks, DesktopHostSmartAssessment } from "@mistyberry/desktop-sdk";
import type { Kind } from "./types";
export const tabs = ["磁盘与分区", "RAID 阵列", "加密卷 (LUKS)", "SMART 健康中心"];
export const safety = {
  Unknown: "未知",
  Protected: "系统保护",
  Reserved: "已保留",
  Available: "可用",
  InUse: "使用中",
};
export const health: Record<DesktopHostSmartAssessment, string> = {
  Passed: "通过",
  Failed: "危险",
  Unsupported: "协议暂不支持",
  SkippedSleeping: "休眠跳过",
  Unknown: "未知",
  TimedOut: "采集超时",
  InvalidData: "数据无效",
  Unavailable: "不可用",
};
export const operations = {
  Mount: ["挂载", "mountVolume"],
  Unmount: ["卸载", "unmountVolume"],
  SyncFstab: ["同步 fstab", "syncFstab"],
  InitPartitionTable: ["初始化分区表", "initPartitionTable"],
  CreatePartition: ["新建分区", "createPartition"],
  ResizePartition: ["无损扩容", "resizePartition"],
  DeletePartition: ["删除分区", "deletePartition"],
  FormatFilesystem: ["格式化", "formatFilesystem"],
  CheckFilesystem: ["只读检查", "checkFilesystem"],
  EraseSignatures: ["擦除签名", "eraseSignatures"],
  CreateRaid: ["创建 RAID 阵列", "createRaid"],
  ManageRaidMember: ["成员与换盘恢复", "manageRaidMember"],
  GrowRaid: ["阵列扩容", "growRaid"],
  ScrubRaid: ["阵列一致性", "scrubRaid"],
  SetRaidSpeed: ["同步限速", "setRaidSpeed"],
  AssembleRaid: ["扫描重组离线阵列", "assembleRaid"],
  StopRaid: ["停用阵列", "stopRaid"],
  EraseRaidSuperblocks: ["擦除超级块", "eraseRaidSuperblocks"],
  LuksFormat: ["初始化加密", "formatLuks"],
  LuksOpen: ["手动解锁", "openLuks"],
  LuksClose: ["锁定关闭", "closeLuks"],
  LuksAddKeySlot: ["新增口令槽", "addLuksKeySlot"],
  LuksRemoveKeySlot: ["删除密钥槽", "removeLuksKeySlot"],
} as const satisfies Record<Kind, [string, keyof DesktopHostDisks]>;
export const mountPattern = "/mnt/mistyberry/[a-z0-9][a-z0-9_\\-]{0,46}[a-z0-9]";
export const mapperPattern = "mistyberry_crypt_[a-z0-9_]{1,40}";
export const MiB = 1048576;
