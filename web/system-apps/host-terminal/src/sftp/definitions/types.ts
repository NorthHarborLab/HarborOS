import type {
  createDesktopClient,
  DesktopLocalFileEntry,
  DesktopLocalFileList,
  DesktopLocalFileListQuery,
  DesktopLocalFileMount,
  DesktopLocalFilePlace,
  DesktopLocalFilePlaces,
  DesktopSftpDeleteInput,
  DesktopSftpDeleteResult,
  DesktopSftpDownloadTicket,
  DesktopSftpEntry,
  DesktopSftpEntryKind,
  DesktopSftpEntryList,
  DesktopSftpHost,
  DesktopSftpHostList,
  DesktopSftpPathResult,
  DesktopSftpPermissionsInput,
  DesktopSftpPermissionsResult,
  DesktopSftpRenameInput,
  DesktopSftpStartTransferInput,
  DesktopSftpTextFile,
  DesktopSftpTransferDirection,
  DesktopSftpTransferJob,
  DesktopSftpTransferList,
  DesktopSftpTransferStatus,
  DesktopSftpWriteTextInput,
  DesktopSftpWriteTextResult,
} from "@mistyberry/desktop-sdk";

export type {
  DesktopLocalFileEntry,
  DesktopLocalFileList,
  DesktopLocalFileListQuery,
  DesktopLocalFileMount,
  DesktopLocalFilePlace,
  DesktopLocalFilePlaces,
  DesktopSftpDeleteInput,
  DesktopSftpDeleteResult,
  DesktopSftpDownloadTicket,
  DesktopSftpEntry,
  DesktopSftpEntryKind,
  DesktopSftpEntryList,
  DesktopSftpHost,
  DesktopSftpHostList,
  DesktopSftpPathResult,
  DesktopSftpPermissionsInput,
  DesktopSftpPermissionsResult,
  DesktopSftpRenameInput,
  DesktopSftpStartTransferInput,
  DesktopSftpTextFile,
  DesktopSftpTransferDirection,
  DesktopSftpTransferJob,
  DesktopSftpTransferList,
  DesktopSftpTransferStatus,
  DesktopSftpWriteTextInput,
  DesktopSftpWriteTextResult,
};

export type RemoteFilesDesktopClient = ReturnType<typeof createDesktopClient>;

export type SemanticTone = "accent" | "success" | "warning" | "danger" | "info" | "neutral";

export type PaneSide = "local" | "remote";

export interface PosixBreadcrumb {
  name: string;
  path: string;
}

export interface LocalPaneRow {
  path: string;
  parentPath: string;
  name: string;
  entryKind: "file" | "directory" | "symlink";
  sizeBytes: number;
  modeOctal: string;
  modeText: string;
  modifiedAt: string | null;
  isHidden: boolean;
  isManualStaged?: boolean;
}

export interface RemoteFilesResolvedIntent {
  kind: "open-remote-files";
  hostId?: string;
  remotePath?: string;
  localPath?: string;
}

export interface SftpDragPayload {
  side: PaneSide;
  path: string;
  name: string;
  entryKind: "file" | "directory" | "symlink";
  hostId?: string;
}

export interface UntrustedFingerprintIssue {
  hostId: string;
  kind: "untrusted" | "mismatch";
  message: string;
}

export interface SftpUnsupportedIssue {
  hostId: string;
  message: string;
}

export type SftpDockTab = "files" | "transfers";

export interface ChmodRoleBits {
  read: boolean;
  write: boolean;
  execute: boolean;
}

export interface ChmodMatrixState {
  specialDigit: number;
  owner: ChmodRoleBits;
  group: ChmodRoleBits;
  other: ChmodRoleBits;
}

export interface TransferStatusMeta {
  label: string;
  tone: SemanticTone;
  isActive: boolean;
  canCancel: boolean;
  canRetryResume: boolean;
}
