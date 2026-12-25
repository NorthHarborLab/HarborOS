import JSONbig from "json-bigint";
import { request } from "../auth/api";
import { createSnowflakeId } from "@desktop/core";
import type { DesktopHostDisks } from "@desktop/contracts";
import { nativeClient, required, unavailable, pageItems } from "../hostServices/native";
import { parseTopology, parsePreviewResult, parseSmartOverview } from "./json";
import type {
  DesktopHostDiskSubmitInput,
  DesktopHostDiskOperationKind,
  DesktopHostDiskOperationRecord,
  DesktopHostSmartProbeInput,
} from "@desktop/contracts";
import { hostAccess, type HostAccess } from "../hostShared/access";
const resource = "host.disk";
export const canUseHostDisks = hostAccess("hostDisks", resource);
function previewActionForKind(kind: DesktopHostDiskOperationKind): string {
  switch (kind) {
    case "Mount":
    case "Unmount":
    case "SyncFstab":
    case "CheckFilesystem":
      return "mount";
    case "InitPartitionTable":
    case "CreatePartition":
    case "ResizePartition":
    case "DeletePartition":
      return "partition";
    case "FormatFilesystem":
    case "EraseSignatures":
    case "LuksFormat":
      return "format";
    case "CreateRaid":
    case "ManageRaidMember":
    case "ScrubRaid":
    case "SetRaidSpeed":
    case "AssembleRaid":
      return "raid";
    case "GrowRaid":
    case "StopRaid":
    case "EraseRaidSuperblocks":
      return "raid-destroy";
    case "LuksOpen":
    case "LuksClose":
      return "luks-unlock";
    case "LuksAddKeySlot":
    case "LuksRemoveKeySlot":
      return "luks-keyslot";
  }
}

const kinds: Record<DesktopHostDiskOperationKind, number> = {
  Mount: 1,
  Unmount: 2,
  SyncFstab: 3,
  InitPartitionTable: 10,
  CreatePartition: 11,
  ResizePartition: 12,
  DeletePartition: 13,
  FormatFilesystem: 20,
  CheckFilesystem: 21,
  EraseSignatures: 22,
  CreateRaid: 30,
  ManageRaidMember: 31,
  GrowRaid: 32,
  ScrubRaid: 33,
  SetRaidSpeed: 34,
  AssembleRaid: 35,
  StopRaid: 36,
  EraseRaidSuperblocks: 37,
  LuksFormat: 40,
  LuksOpen: 41,
  LuksClose: 42,
  LuksAddKeySlot: 43,
  LuksRemoveKeySlot: 44,
};
const states = [
  "Requested",
  "Executing",
  "Succeeded",
  "FailedBeforeWrite",
  "PartiallyApplied",
  "OutcomeUnknown",
  "RequiresRecovery",
  "Rejected",
] as const;
const journalJson = JSONbig({ strict: true, storeAsString: true });
function operationId() {
  // Use the full safe integer range. The host also uses this ID to deduplicate submissions.
  const bits = crypto.getRandomValues(new Uint32Array(2));
  return (bits[0]! & 0x1fffff) * 0x100000000 + bits[1]! || 1;
}
interface Execution {
  operationId: number | string;
  state: number;
  irreversibleBoundaryCrossed: boolean;
  createdDeviceOrPath?: string;
  errorCode?: string;
  message: string;
  startedAtUtc: string;
  updatedAtUtc: string;
}
interface Report extends Record<string, unknown> {
  devicePath: string;
  assessment: number;
  attributes: (Record<string, unknown> & { key: string; rawValueDecimalString: string })[];
}
function asset(r: Report, id: string) {
  const assessment =
    [
      "Unknown",
      "Passed",
      "Failed",
      "Unsupported",
      "SkippedSleeping",
      "TimedOut",
      "InvalidData",
      "Unavailable",
    ][r.assessment] ?? "Unknown";
  return {
    ...r,
    id,
    currentDevicePath: r.devicePath,
    hardwareKey: r.hardwareKey ?? r.devicePath,
    serialNumber: r.serial,
    firmwareVersion: r.firmware,
    assessment,
    healthGrade: assessment,
    latestTemperatureC: r.temperatureCelsius,
    latestAvailableSparePercent: r.availableSparePercent,
    latestLifeUsedPercent: r.lifeUsedPercent,
    latestPowerOnHours: r.powerOnHours,
    reallocatedCount: r.reallocatedSectors,
    pendingCount: r.pendingSectors,
    uncorrectableCount: r.uncorrectableErrors,
    mediaErrorCountDecimal: r.mediaErrorsDecimal,
    dataWrittenBytesDecimal: r.dataUnitsWrittenBytesDecimal,
    dataReadBytesDecimal: r.dataUnitsReadBytesDecimal,
    firstSeenAt: r.sampledAt,
    lastSampledAt: r.sampledAt,
    latestAttributes: r.attributes.map((a) => ({
      ...a,
      englishName: a.key,
      chineseName: a.key,
      category: r.protocol,
      chineseDescription: "",
      decodedDisplayValue: a.rawValueDecimalString,
      rawValueDecimal: a.rawValueDecimalString,
      severity: a.preFail ? "attention" : "normal",
    })),
  };
}
export function createHostDisksBridge(options: HostAccess): DesktopHostDisks {
  const api = nativeClient(options, resource);
  const paths = new Map<string, string>();
  function smartId(path: string) {
    for (const [id, device] of paths) if (device === path) return id;
    const id = createSnowflakeId();
    paths.set(id, path);
    return id;
  }
  const root = "/api/system/host/disks";
  const submitted = new Map<
    string,
    Pick<
      DesktopHostDiskSubmitInput,
      "kind" | "idempotencyKey" | "targetDevicePath" | "expectedIdentityDigest"
    >
  >();
  function record(r: Execution): DesktopHostDiskOperationRecord {
    const id = String(r.operationId),
      i = submitted.get(id);
    const status = states[r.state] ?? "OutcomeUnknown";
    return {
      id,
      status,
      idempotencyKey: i?.idempotencyKey ?? "",
      // The journal omits the operation kind and target. Never infer a destructive operation from a message.
      operationKind: i?.kind ?? ("Unknown" as DesktopHostDiskOperationKind),
      targetDeviceSummary: i?.targetDevicePath ?? "",
      targetIdentityDigest: i?.expectedIdentityDigest ?? "",
      irreversiblePointReached: r.irreversibleBoundaryCrossed,
      createdDeviceOrPath: r.createdDeviceOrPath ?? null,
      errorCode: r.errorCode ?? null,
      errorMessage: status === "Succeeded" ? null : r.message,
      recoveryGuidance: null,
      actorDisplayName: "",
      createdAt: r.startedAtUtc,
      completedAt: r.state < 2 ? null : r.updatedAtUtc,
    };
  }
  async function listOperations() {
    api.check();
    // A journal may include Int64 IDs submitted by other clients.
    const journal = await request<{ items: Execution[] }>(
      root + "/operations/journal",
      { method: "GET", signal: options.signal },
      (source) => journalJson.parse(source),
    );
    api.check();
    return journal.items.map(record);
  }
  async function submit(kind: DesktopHostDiskOperationKind, input: DesktopHostDiskSubmitInput) {
    const action =
      kind === "ScrubRaid" && input.raidScrubAction === "repair"
        ? "raid-destroy"
        : previewActionForKind(kind);
    api.check(action);
    if (input.kind !== kind || input.luksSurvivorSecretReference || input.luksSurvivorSecretField)
      throw new Error("invalid_disk_operation");
    const body = {
      ...input,
      operationId: operationId(),
      kind: kinds[kind],
    };
    delete body.luksSurvivorSecretReference;
    delete body.luksSurvivorSecretField;
    const r = await api.write<Execution>(root + "/operations/submit", body, action);
    const { idempotencyKey, targetDevicePath, expectedIdentityDigest } = input;
    submitted.set(String(r.operationId), {
      kind,
      idempotencyKey,
      targetDevicePath,
      expectedIdentityDigest,
    });
    return record(r);
  }
  async function smart(query?: DesktopHostSmartProbeInput, action = "read") {
    const { items } = await api.get<{ items: Report[] }>(
      root + "/smart",
      query ? { devicePath: query.devicePath, includeStandby: query.allowWake } : undefined,
      action,
    );
    return parseSmartOverview({
      assets: items.map((r) => asset(r, smartId(r.devicePath))),
      activeAlerts: [],
      settings: {
        enabled: false,
        scheduleKind: "interval",
        intervalMinutes: 60,
        timeZoneId: "UTC",
        standbyPolicy: "SkipSleeping",
        ssdTempWarnCelsius: 70,
        hddTempWarnCelsius: 55,
        snapshotRetentionDays: 0,
        autoRaidCheckMonthly: false,
        concurrencyVersion: 0,
      },
    });
  }
  return {
    async getTopology() {
      const t = await api.get<{ hostAgentConnected: boolean }>(root + "/topology");
      const can = (action: string) => t.hostAgentConnected && api.can(action);
      return parseTopology({
        ...t,
        sudoPermitted: t.hostAgentConnected,
        sudoElevated: false,
        permissions: {
          canSmart: api.can("smart"),
          canSmartTest: false,
          canMount: can("mount"),
          canPartition: can("partition"),
          canFormat: can("format"),
          canRaid: can("raid"),
          canRaidDestroy: can("raid-destroy"),
          canLuksUnlock: can("luks-unlock"),
          canLuksKeyslot: can("luks-keyslot"),
          canLuksHeaderExport: false,
          canLuksAutoUnlock: false,
          canSettings: false,
        },
      });
    },
    listOperations,
    async getOperation(id) {
      return required((await listOperations()).find((r) => r.id === id));
    },
    async previewOperation(input) {
      const result = await api.write<{ kind: number }>(
        root + "/operations/preview",
        { ...input, kind: kinds[input.kind] },
        previewActionForKind(input.kind),
        "POST",
        false,
      );
      if (result.kind !== kinds[input.kind]) throw new Error("invalid_disk_preview");
      return parsePreviewResult({ ...result, kind: input.kind });
    },
    mountVolume: (i) => submit("Mount", i),
    unmountVolume: (i) => submit("Unmount", i),
    syncFstab: (i) => submit("SyncFstab", i),
    initPartitionTable: (i) => submit("InitPartitionTable", i),
    createPartition: (i) => submit("CreatePartition", i),
    resizePartition: (i) => submit("ResizePartition", i),
    deletePartition: (i) => submit("DeletePartition", i),
    formatFilesystem: (i) => submit("FormatFilesystem", i),
    checkFilesystem: (i) => submit("CheckFilesystem", i),
    eraseSignatures: (i) => submit("EraseSignatures", i),
    createRaid: (i) => submit("CreateRaid", i),
    manageRaidMember: (i) => submit("ManageRaidMember", i),
    growRaid: (i) => submit("GrowRaid", i),
    scrubRaid: (i) => submit("ScrubRaid", i),
    setRaidSpeed: (i) => submit("SetRaidSpeed", i),
    assembleRaid: (i) => submit("AssembleRaid", i),
    stopRaid: (i) => submit("StopRaid", i),
    eraseRaidSuperblocks: (i) => submit("EraseRaidSuperblocks", i),
    formatLuks: (i) => submit("LuksFormat", i),
    openLuks: (i) => submit("LuksOpen", i),
    closeLuks: (i) => submit("LuksClose", i),
    addLuksKeySlot: (i) => submit("LuksAddKeySlot", i),
    removeLuksKeySlot: (i) => submit("LuksRemoveKeySlot", i),
    async listLuksProfiles() {
      api.check();
      return { profiles: [], secretOptions: [] };
    },
    saveLuksProfile: unavailable,
    deleteLuksProfile: unavailable,
    unlockWithProfile: unavailable,
    createLuksHeaderBackupTicket: unavailable,
    getSmartOverview: () => smart(),
    probeSmart: (q) => smart(q, "smart"),
    async listSmartSnapshots(id, limit) {
      const { assets } = await smart({ devicePath: required(paths.get(id)) });
      return assets
        .filter((a) => a.id === id)
        .slice(0, limit)
        .map((a) => ({
          id: a.id + "-" + a.lastSampledAt,
          diskAssetId: a.id,
          triggerSource: "smart",
          assessment: a.assessment,
          healthGrade: a.healthGrade,
          temperatureC: a.latestTemperatureC,
          powerOnHours: a.latestPowerOnHours,
          lifeUsedPercent: a.latestLifeUsedPercent,
          reallocatedCount: a.reallocatedCount,
          pendingCount: a.pendingCount,
          uncorrectableCount: a.uncorrectableCount,
          mediaErrorCountDecimal: a.mediaErrorCountDecimal,
          dataWrittenBytesDecimal: a.dataWrittenBytesDecimal,
          sampledAt: a.lastSampledAt,
          attributes: a.latestAttributes,
        }));
    },
    triggerSmartSelfTest: unavailable,
    async listSmartDictionary(q) {
      api.check();
      return pageItems([], q?.page, q?.pageSize);
    },
    saveSmartDictionaryEntry: unavailable,
    updateInspectionSettings: unavailable,
  };
}
