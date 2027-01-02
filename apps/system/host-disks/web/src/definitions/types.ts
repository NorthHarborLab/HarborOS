import type {
  createDesktopClient,
  DesktopHostDiskFreeRegion,
  DesktopHostDiskOperationKind,
  DesktopHostMdRaidArray,
  DesktopHostBlockNode,
  DesktopHostLuksVolume,
  DesktopHostDiskSubmitInput,
} from "@mistyberry/desktop-sdk";
export type Client = ReturnType<typeof createDesktopClient>;
export type Kind = DesktopHostDiskOperationKind;
export type Device = DesktopHostBlockNode;
export type Raid = DesktopHostMdRaidArray;
export type Volume = DesktopHostLuksVolume;
export interface Action {
  kind: Kind;
  device?: Device;
  region?: DesktopHostDiskFreeRegion;
  raid?: Raid;
  volume?: Volume;
  scrub?: "check" | "repair";
  header?: boolean;
}
export type Draft = DesktopHostDiskSubmitInput & {
  mountOptions: NonNullable<DesktopHostDiskSubmitInput["mountOptions"]>;
};
