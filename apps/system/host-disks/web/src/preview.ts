import { createFallbackUuid } from "@mistyberry/desktop-sdk";
import type { DesktopPreviewOptions } from "@mistyberry/desktop-sdk/devtools";
import type {
  DesktopHostDiskPreviewInput,
  DesktopHostDiskSubmitInput,
  DesktopHostSmartDictionaryQuery,
  DesktopHostSmartDictionaryItem,
  DesktopHostDiskInspectionSettings,
  DesktopHostLuksProfile,
} from "@mistyberry/desktop-sdk";
import { MiB, operations } from "./definitions/constants";
import { flatten } from "./rules";
import type { Device } from "./definitions/types";
const GiB = 1024 * MiB;
function disk(name: string, gib: number, parent?: string): Device {
  const devicePath = "/dev/" + name,
    capacityBytes = gib * GiB,
    parentDevicePath = parent ? "/dev/" + parent : null;
  const model = name.startsWith("nvme") ? "MistyBerry N900" : "Atlas S6",
    serial = "PREVIEW-" + name;
  return {
    name,
    devicePath,
    model,
    serial,
    parentDevicePath,
    capacityBytes,
    kind: parent ? "part" : "disk",
    safetyState: "Available",
    readOnly: false,
    protectionReasons: [],
    holderDevices: [],
    slaveDevices: [],
    dependentMountPoints: [],
    protocol: name.startsWith("nvme") ? "NVMe" : "SATA",
    mediaKind: "SSD",
    vendor: "Demo",
    firmware: null,
    wwn: null,
    usbId: null,
    rotationalRpm: 0,
    removable: false,
    allocatedBytes: 0,
    unallocatedBytes: capacityBytes,
    partitionTableType: null,
    fileSystemType: null,
    fileSystemUuid: null,
    label: null,
    partLabel: null,
    canGrowPartition: false,
    maxGrowableBytes: 0,
    raidArrayPath: null,
    luksUuid: null,
    mapperName: null,
    mounts: [],
    freeRegions: [],
    children: [],
    identity: {
      wwn: null,
      devicePath,
      capacityBytes,
      parentDevicePath,
      model,
      serial,
      bootId: "demo",
      canonicalByDiskSeqPath: null,
      major: 8,
      minor: 1,
      diskSequence: 1,
      parentMajor: null,
      parentMinor: null,
      parentDiskSequence: null,
      logicalSectorBytes: 512,
      physicalSectorBytes: 4096,
      partitionNumber: parent ? 1 : null,
      partitionStartBytes: parent ? MiB : null,
      partitionLengthBytes: parent ? capacityBytes : null,
      partitionTableUuid: null,
      partitionUuid: null,
      existingSignatures: [],
      observedTopologyVersion: "1",
    },
  };
}
const root = disk("nvme0n1", 1864),
  data = disk("sda", 1024),
  part = disk("sda1", 320, "sda"),
  vault = disk("sdb", 512);
root.safetyState = "Protected";
root.model = "KINGSTON SNVS2000G";
root.identity.model = root.model;
root.partitionTableType = "gpt";
root.protectionReasons = [
  "/",
  "/boot",
  "/boot/efi",
  "/etc",
  "/opt/mistyberry",
  "/usr",
  "/var",
  "/var/lib/docker",
  "/var/lib/containers",
].map((path) => "承载受保护目录 " + path);
root.protectionReasons.push(
  ...Array.from({ length: 126 }, (_, i) => "承载宿主机关键挂载目录 /usr/lib/demo-" + i),
);
root.allocatedBytes = root.capacityBytes;
root.unallocatedBytes = 0;
data.partitionTableType = "gpt";
data.children = [part];
data.allocatedBytes = part.capacityBytes;
data.unallocatedBytes -= part.capacityBytes;
const start = 320 * GiB + MiB,
  length = data.unallocatedBytes - 2 * MiB;
data.freeRegions = [
  {
    startBytes: start,
    lengthBytes: length,
    alignedStartBytes: start,
    alignedLengthBytes: length,
    endExclusiveBytes: start + length,
  },
];
part.fileSystemType = "ext4";
part.canGrowPartition = true;
part.maxGrowableBytes = length;
part.safetyState = "InUse";
part.identity.existingSignatures = ["ext4"];
part.mounts = [
  {
    mountId: 1,
    mountPoint: "/mnt/mistyberry/data",
    mountSource: part.devicePath,
    fileSystemType: "ext4",
    isReadOnly: false,
    totalBytes: 320 * GiB,
    usedBytes: 160 * GiB,
    availableBytes: 144 * GiB,
    rootFreeBytes: 160 * GiB,
    usagePercent: 50,
    totalInodes: 200,
    freeInodes: 100,
    mountOptions: ["rw"],
    isManagedFstab: true,
    managedFstabOptions: "rw",
  },
];
root.children = [
  { size: 1, start: 0, mount: "/boot/efi", used: 6, label: "EFI" },
  { size: 511, start: 1, mount: "/", used: 38, label: null },
  { size: 1352, start: 512, mount: "/var", used: 62, label: "数据" },
].map(({ size, start, mount, used, label }, i) => {
  const child = disk(root.name + "p" + (i + 1), size, root.name);
  child.identity.partitionNumber = i + 1;
  child.identity.partitionStartBytes = start * GiB;
  child.safetyState = "Protected";
  child.label = label;
  child.fileSystemType = i === 0 ? "vfat" : "ext4";
  child.protectionReasons = ["承载受保护目录 " + mount];
  child.mounts = [
    {
      ...part.mounts[0]!,
      mountId: i + 2,
      mountSource: child.devicePath,
      mountPoint: mount,
      fileSystemType: child.fileSystemType,
      totalBytes: size * GiB,
      usedBytes: Math.round((size * GiB * used) / 100),
      availableBytes: Math.round((size * GiB * (100 - used)) / 100),
      rootFreeBytes: Math.round((size * GiB * (100 - used)) / 100),
      usagePercent: used,
      isManagedFstab: false,
    },
  ];
  return child;
});
vault.allocatedBytes = vault.capacityBytes;
vault.unallocatedBytes = 0;
vault.luksUuid = "b08ebf8a-6774-443a-8027-2fd958f3c076";
vault.identity.existingSignatures = ["crypto_LUKS"];
export const disks = [
  root,
  data,
  vault,
  ...["c", "d", "e", "f", "g", "h"].map((n) => disk("sd" + n, 512)),
];
const members = [disk("sdi", 512), disk("sdj", 512)];
for (const m of members) {
  m.safetyState = "InUse";
  disks.push(m);
}
const now = new Date().toISOString();
const array = {
  devicePath: "/dev/md1",
  arrayUuid: "demo-md",
  level: "raid1",
  arrayState: "active",
  capacityBytes: 512 * GiB,
  isDegraded: true,
  raidDisks: 2,
  syncAction: "recover",
  syncCompletedPercent: 42,
  syncSpeedKibPerSec: 82300,
  syncEtaSeconds: 1024,
  mismatchCount: 0,
  redundancyMargin: 0,
  safetyState: "Available",
  members: members.map((d, i) => ({
    devicePath: d.devicePath,
    slotIndex: i,
    role: "active",
    stateText: i ? "recovering" : "in_sync",
    canSafelyFaultOrRemove: !!i,
  })),
};
const topology = {
  hostAgentConnected: true,
  topologyComplete: true,
  topologyVersion: "1",
  sudoPermitted: true,
  sudoElevated: false,
  permissions: {
    canSmart: true,
    canSmartTest: true,
    canMount: true,
    canPartition: true,
    canFormat: true,
    canRaid: true,
    canRaidDestroy: true,
    canLuksUnlock: true,
    canLuksKeyslot: true,
    canLuksHeaderExport: true,
    canLuksAutoUnlock: true,
    canSettings: true,
  },
  capabilities: { mdadmAvailable: true, cryptsetupAvailable: true },
  disks,
  raidArrays: [array],
  managedMounts: [],
  activeOperations: [],
  luksVolumes: [
    {
      luksUuid: vault.luksUuid,
      backingDevicePath: vault.devicePath,
      version: 2,
      cipher: "aes",
      isUnlocked: false,
      usableKeySlotCount: 2,
      keySlots: [0, 1].map((slotIndex) => ({
        slotIndex,
        boundToDataSegment: true,
        state: "active",
        kdfType: "argon2id",
      })),
    },
  ],
};
const settings: DesktopHostDiskInspectionSettings = {
  enabled: true,
  scheduleKind: "interval",
  intervalMinutes: 60,
  cronExpression: null,
  timeZoneId: "UTC",
  standbyPolicy: "SkipSleeping",
  ssdTempWarnCelsius: 65,
  hddTempWarnCelsius: 50,
  snapshotRetentionDays: 30,
  autoRaidCheckMonthly: true,
  concurrencyVersion: 1,
};
const attrs = [
  {
    attributeId: 5,
    key: "05",
    englishName: "Reallocated Sectors",
    chineseName: "重映射扇区数",
    category: "介质",
    decodedDisplayValue: "0",
    unitLabel: "个",
    rawValueDecimal: "0",
    rawBytesHex: "000000",
    currentValue: 100,
    worstValue: 100,
    threshold: 10,
    severity: "normal",
    chineseDescription: "磁盘用备用扇区替换了不能可靠读写的扇区，持续增长时请尽快备份。",
  },
  {
    attributeId: 194,
    key: "C2",
    englishName: "Temperature",
    chineseName: "设备温度",
    category: "温度",
    decodedDisplayValue: "37",
    unitLabel: "°C",
    rawValueDecimal: "37",
    rawBytesHex: "25",
    severity: "normal",
    chineseDescription: "内部传感器测得的当前温度，长期过热会加速老化。",
  },
];
const overview = {
  settings,
  activeAlerts: [],
  assets: disks.map((d, i) => ({
    id: String(i + 1),
    currentDevicePath: d.devicePath,
    assessment: i === 2 ? "SkippedSleeping" : i === 3 ? "Unsupported" : "Passed",
    latestTemperatureC: 37,
    latestPowerOnHours: 1280,
    latestLifeUsedPercent: 4,
    reallocatedCount: 0,
    pendingCount: 0,
    uncorrectableCount: 0,
    mediaErrorCountDecimal: "0",
    dataWrittenBytesDecimal: "3029221326848",
    latestAttributes: i === 2 || i === 3 ? [] : attrs,
  })),
};
const dictionary: DesktopHostSmartDictionaryItem[] = Array.from({ length: 36 }, (_, i) => ({
  ...attrs[i % 2]!,
  protocol: i % 2 ? "ATA" : "SATA",
  modelPattern: null,
  vendorPattern: "Demo " + i,
  id: String(i + 1),
  attributeKey: String(i + 1),
  severityRule: "none",
  rawDecodeKind: "decimal",
  isBuiltIn: true,
  concurrencyVersion: 1,
}));
const reference = "vault:record:preview";
let profiles: DesktopHostLuksProfile[] = [
  {
    id: "1",
    name: "归档卷",
    mapperName: "mistyberry_crypt_archive",
    luksUuid: vault.luksUuid,
    secretReference: reference,
    secretFieldKey: "passphrase",
    expectedInnerFsUuid: null,
    expectedFsType: null,
    autoUnlockOnStartup: true,
    autoMountAfterUnlock: false,
    mountPoint: null,
    mountOptions: {},
    lastAutoUnlockError: null,
    lastUnlockedAt: null,
    concurrencyVersion: 1,
  },
];
const sudo = () => ({ elevated: topology.sudoElevated, allowSudo: true, hostAgentConnected: true });
export const handlers: NonNullable<DesktopPreviewOptions["handlers"]> = {
  "sudo.status": sudo,
  "sudo.requestElevation": () => {
    topology.sudoElevated = true;
    return sudo();
  },
  "hostDisks.getTopology": () =>
    new URLSearchParams(location.search).has("sample")
      ? { ...topology, disks: disks.slice(0, 3) }
      : topology,
  "hostDisks.previewOperation": (raw) => {
    const { input: m } = raw as { input: DesktopHostDiskPreviewInput };
    const paths = m.secondaryDevicePaths ?? [];
    return {
      ...m,
      targetIdentity: flatten(disks).find((d) => d.devicePath === m.targetDevicePath)?.identity,
      canExecute: true,
      targetIdentityDigest: "preview",
      secondaryIdentityDigests: Object.fromEntries(paths.map((p) => [p, "preview"])),
      topologyVersion: "1",
      confirmationCode: "DEMO-" + createFallbackUuid().slice(0, 4),
      expiresAtUtc: new Date(Date.now() + 300000).toISOString(),
      warnings: ["本地演示，不会操作真实设备"],
      blockingReasons: [],
      affectedDevices: [m.targetDevicePath, ...paths],
      affectedMounts: m.mountPoint ? [m.mountPoint] : [],
      estimatedUsableBytes: m.raidLevel ? 512 * GiB : null,
      faultToleranceSummary: "演示估算",
    };
  },
  "hostDisks.listLuksProfiles": () => ({
    profiles,
    secretOptions: [{ reference, name: "演示密钥", fieldKeys: ["passphrase"] }],
  }),
  "hostDisks.saveLuksProfile": (raw) => {
    const { input } = raw as { input: DesktopHostLuksProfile };
    const item = { ...input, id: input.id ?? String(Date.now()) };
    profiles = [item, ...profiles.filter((p) => p.id !== item.id)];
    return item;
  },
  "hostDisks.deleteLuksProfile": (raw) => {
    profiles = profiles.filter((p) => p.id !== (raw as { profileId: string }).profileId);
    return { deleted: true };
  },
  "hostDisks.unlockWithProfile": () => ({ status: "Succeeded" }),
  "hostDisks.getSmartOverview": () => overview,
  "hostDisks.probeSmart": () => overview,
  "hostDisks.triggerSmartSelfTest": () => ({ accepted: true, message: "自检模拟完成" }),
  "hostDisks.listSmartSnapshots": () =>
    Array.from({ length: 12 }, (_, i) => ({
      sampledAt: new Date(Date.parse(now) - 3600000 * i).toISOString(),
      temperatureC: 37 - (i % 5),
      powerOnHours: 1280 - i,
      assessment: "Passed",
      lifeUsedPercent: 4,
    })),
  "hostDisks.listSmartDictionary": (raw) => {
    const { query: q } = raw as { query: DesktopHostSmartDictionaryQuery };
    const all = dictionary.filter(
      (d) =>
        (!q.protocol || q.protocol === d.protocol) &&
        (!q.category || q.category === d.category) &&
        (!q.keyword || d.chineseName.includes(q.keyword)),
    );
    const size = q.pageSize ?? 20,
      start = ((q.page ?? 1) - 1) * size;
    return { items: all.slice(start, start + size), total: all.length };
  },
  "hostDisks.saveSmartDictionaryEntry": (raw) => {
    const { input } = raw as { input: DesktopHostSmartDictionaryItem };
    const item = { ...input, id: input.id ?? String(Date.now()) };
    const i = dictionary.findIndex((d) => d.id === item.id);
    if (i < 0) dictionary.unshift(item);
    else dictionary[i] = item;
    return item;
  },
  "hostDisks.updateInspectionSettings": (raw) =>
    Object.assign(settings, (raw as { input: DesktopHostDiskInspectionSettings }).input),
};
for (const [, method] of Object.values(operations))
  handlers[`hostDisks.${method}`] = (raw) => {
    const { input } = raw as { input: DesktopHostDiskSubmitInput };
    return {
      id: "1",
      status: "Succeeded",
      operationKind: input.kind,
      idempotencyKey: input.idempotencyKey,
    };
  };
