import JSONbig from "json-bigint";
import { request } from "../auth/api";
import type { DesktopHostDisks } from "@desktop/contracts";
import { nativeClient, required, unavailable } from "../hostServices/native";
import {
  parseTopology,
  parsePreviewResult,
  parseSmartOverview,
  parseSmartSnapshots,
  parseSmartSelfTestResult,
  parseSmartDictionaryItem,
  parseSmartDictionaryPage,
  parseInspectionSettings,
} from "./json";
import type {
  DesktopHostDiskSubmitInput,
  DesktopHostDiskOperationKind,
  DesktopHostDiskOperationRecord,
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
export function createHostDisksBridge(options: HostAccess): DesktopHostDisks {
  const api = nativeClient(options, resource);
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
  return {
    async getTopology() {
      const t = await api.get<{ hostAgentConnected: boolean }>(root + "/topology");
      const can = (action: string) => t.hostAgentConnected && api.can(action);
      return parseTopology({
        ...t,
        sudoPermitted: t.hostAgentConnected,
        sudoElevated: false,
        permissions: {
          canSmart: api.can("smart") || api.can("read"),
          canSmartTest: can("smart-test") || can("read"),
          canMount: can("mount"),
          canPartition: can("partition"),
          canFormat: can("format"),
          canRaid: can("raid"),
          canRaidDestroy: can("raid-destroy"),
          canLuksUnlock: can("luks-unlock"),
          canLuksKeyslot: can("luks-keyslot"),
          canLuksHeaderExport: false,
          canLuksAutoUnlock: false,
          canSettings: api.can("settings") || api.can("read"),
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
    async getSmartOverview() {
      const data = await api.get<unknown>(root + "/smart/overview");
      return parseSmartOverview(data);
    },
    async probeSmart(input) {
      const data = await api.write<unknown>(
        root + "/smart/probe",
        input ?? {},
        "read",
        "POST",
        false,
      );
      return parseSmartOverview(data);
    },
    async listSmartSnapshots(id, limit) {
      const data = await api.get<unknown>(
        root + "/smart/assets/" + encodeURIComponent(id) + "/snapshots",
        limit === undefined ? undefined : { limit },
      );
      return parseSmartSnapshots(data);
    },
    async triggerSmartSelfTest(input) {
      const data = await api.write<unknown>(root + "/smart/selftest", input, "read", "POST", true);
      return parseSmartSelfTestResult(data);
    },
    async listSmartDictionary(query) {
      const data = await api.get<unknown>(root + "/smart/dictionary", query);
      return parseSmartDictionaryPage(data);
    },
    async saveSmartDictionaryEntry(input) {
      const data = await api.write<unknown>(root + "/smart/dictionary", input, "read", "POST", false);
      return parseSmartDictionaryItem(data);
    },
    async updateInspectionSettings(input) {
      const data = await api.write<unknown>(root + "/smart/settings", input, "read", "PUT", false);
      return parseInspectionSettings(data);
    },
  };
}
