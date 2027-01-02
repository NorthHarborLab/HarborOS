import type {
  DesktopHostDiskPreviewInput,
  DesktopHostDiskPreviewResult,
  DesktopHostDiskSubmitInput,
} from "@mistyberry/desktop-sdk";
import { validMount } from "./rules";
import type { Action, Draft } from "./definitions/types";
export function initial(a: Action, key: string): Draft {
  const { kind, device: d, volume: v, raid: r } = a;
  const model: Draft = {
    kind,
    idempotencyKey: key,
    targetDevicePath: d?.devicePath ?? v?.backingDevicePath ?? r?.devicePath ?? "/dev/md0",
    expectedIdentityDigest: "",
    mountOptions: {},
  };
  if (v) model.expectedLuksUuid = v.luksUuid;
  if (r) model.expectedRaidUuid = r.arrayUuid;
  if (["Mount", "Unmount", "ResizePartition", "CheckFilesystem"].includes(kind))
    model.fileSystemType = d?.fileSystemType;
  switch (kind) {
    case "Mount":
      model.mountPoint = "/mnt/mistyberry/";
      break;
    case "Unmount":
    case "ResizePartition":
      model.mountPoint = d?.mounts.find((m) => validMount(m.mountPoint))?.mountPoint;
      break;
    case "CreatePartition":
      model.partitionStartBytes = a.region?.alignedStartBytes;
      model.partitionTypeRole = "filesystem";
      break;
    case "InitPartitionTable":
      model.partitionTableType = "gpt";
      break;
    case "FormatFilesystem":
      model.fileSystemType = "ext4";
      break;
    case "EraseSignatures":
      model.allowOverwriteExistingSignatures = true;
      break;
    case "CreateRaid":
      model.raidLevel = "raid1";
      model.raidChunkKib = 512;
      model.raidSpareDevices = [];
      break;
    case "ManageRaidMember":
      model.raidMemberAction = "add-spare";
      break;
    case "ScrubRaid":
      model.raidScrubAction = a.scrub;
      break;
    case "SetRaidSpeed":
      model.raidSpeedMinKib = r?.syncSpeedMinKib;
      model.raidSpeedMaxKib = r?.syncSpeedMaxKib;
      break;
    case "LuksOpen":
      model.luksMapperName = "mistyberry_crypt_";
      break;
    case "LuksClose":
      model.luksMapperName = v?.activeMapperName;
      break;
  }
  return model;
}
export function previewInput(m: Draft, paths: string[]): DesktopHostDiskPreviewInput {
  const {
    kind,
    targetDevicePath,
    mountPoint,
    fileSystemType,
    allowOverwriteExistingSignatures,
    raidLevel,
    luksTargetKeySlot,
    luksVerifiedSurvivorSlot,
  } = m;
  const secondaryDevicePaths =
    kind === "ManageRaidMember"
      ? [m.raidMemberDevice, m.raidReplacementDevice].filter((x): x is string => !!x)
      : [...paths];
  return {
    kind,
    targetDevicePath,
    secondaryDevicePaths,
    mountPoint,
    fileSystemType,
    allowOverwriteExistingSignatures,
    raidLevel,
    targetKeySlot: luksTargetKeySlot,
    survivorKeySlot: luksVerifiedSurvivorSlot,
  };
}
export function payload(
  m: Draft,
  p: DesktopHostDiskPreviewResult,
  confirmationCode: string,
): DesktopHostDiskSubmitInput {
  return {
    ...m,
    mountOptions: m.kind === "Mount" ? { ...m.mountOptions } : undefined,
    raidSpareDevices: m.raidSpareDevices?.slice(),
    raidGrowTargetDisks: m.raidGrowTargetDisks || null,
    expectedIdentityDigest: p.targetIdentityDigest,
    expectedSecondaryDigests: { ...p.secondaryIdentityDigests },
    expectedTopologyVersion: p.topologyVersion,
    confirmationCode,
  };
}

// 在线主设备与离线阵列都必须绑定预览中核实的完整成员集合。
export function matchesPreview(
  input: DesktopHostDiskPreviewInput,
  plan: DesktopHostDiskPreviewResult,
) {
  if (input.kind !== plan.kind || input.targetDevicePath !== plan.targetDevicePath) return false;
  if (!plan.canExecute || plan.blockingReasons.length) return true;
  const paths = input.secondaryDevicePaths ?? [];
  return (
    !!plan.targetIdentityDigest &&
    !!plan.topologyVersion &&
    (!plan.targetIdentity || plan.targetIdentity.devicePath === input.targetDevicePath) &&
    Object.keys(plan.secondaryIdentityDigests).length === paths.length &&
    paths.every((p) => !!plan.secondaryIdentityDigests[p])
  );
}
