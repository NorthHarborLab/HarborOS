import type { DesktopHostDiskTopology } from "@mistyberry/desktop-sdk";
import type { Device, Kind, Volume } from "./definitions/types";
import { flatten, validMount } from "./rules";

export function diskVolumes<T extends Pick<Volume, "version" | "backingDevicePath">>(
  disk: Device,
  volumes: T[],
) {
  const paths = new Set(flatten([disk]).map((d) => d.devicePath));
  return volumes.filter((v) => v.version === 2 && paths.has(v.backingDevicePath));
}

export function diskSegments(disk: Device) {
  const parts = disk.children
    .filter((d) => d.identity.partitionNumber !== null)
    .map((device) => ({
      device,
      region: null,
      start: device.identity.partitionStartBytes ?? 0,
      size: device.capacityBytes,
    }));
  const free = disk.freeRegions.map((region) => ({
    device: null,
    region,
    start: region.startBytes,
    size: region.lengthBytes,
  }));
  if (!parts.length && (!disk.partitionTableType || !free.length))
    return [{ device: disk, region: null, start: 0, size: disk.capacityBytes }];
  return [...parts, ...free].sort((a, b) => a.start - b.start);
}
export const writable = (d: Device) => !d.readOnly && d.safetyState === "Available";
export function diskActions(
  d: Device,
  topology: {
    permissions: Pick<
      DesktopHostDiskTopology["permissions"],
      "canMount" | "canFormat" | "canPartition" | "canLuksKeyslot"
    >;
    capabilities: Pick<DesktopHostDiskTopology["capabilities"], "cryptsetupAvailable">;
  },
) {
  const list: Kind[] = [],
    p = topology.permissions;
  if (d.readOnly || !["Available", "InUse"].includes(d.safetyState)) return list;
  if (p.canMount && d.mounts.some((m) => validMount(m.mountPoint))) list.push("Unmount");
  if (d.canGrowPartition && p.canPartition) list.push("ResizePartition");
  if (!writable(d) || d.mounts.length || d.children.length) return list;
  if (p.canMount && ["ext4", "vfat", "xfs"].includes(d.fileSystemType ?? "")) list.push("Mount");
  if (p.canFormat) {
    if (d.fileSystemType === "ext4") list.push("CheckFilesystem");
    list.push("FormatFilesystem");
    if (d.identity.existingSignatures.length) list.push("EraseSignatures");
  }
  if (p.canLuksKeyslot && topology.capabilities.cryptsetupAvailable && !d.luksUuid)
    list.push("LuksFormat");
  if (p.canPartition && d.identity.partitionNumber != null) list.push("DeletePartition");
  return list;
}
