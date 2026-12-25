export type DesktopSftpEntryKind = "file" | "directory" | "symlink";

export type DesktopSftpTransferDirection = "upload" | "download";

export type DesktopSftpTransferStatus = "queued" | "running" | "completed" | "failed" | "cancelled";

export interface DesktopSftpHost {
  id: string;
  name: string;
  host: string;
  port: number;
  username: string;
  authType: string;
  defaultCwd: string | null;
  pinnedFingerprint: string | null;
  hasPinnedFingerprint: boolean;
}

export interface DesktopSftpHostList {
  canWrite: boolean;
  canTransfer: boolean;
  localHomePath: string | null;
  items: DesktopSftpHost[];
}

export interface DesktopSftpEntry {
  name: string;
  fullPath: string;
  kind: DesktopSftpEntryKind;
  sizeBytes: number;
  permissionsOctal: string;
  permissionsSymbolic: string;
  ownerUid: number | null;
  groupGid: number | null;
  updatedAt: string | null;
  isSymlink: boolean;
}

export interface DesktopSftpEntryList {
  hostId: string;
  currentPath: string;
  parentPath: string | null;
  items: DesktopSftpEntry[];
}

export interface DesktopSftpPathResult {
  path: string;
}

export interface DesktopSftpRenameInput {
  fromPath: string;
  toPath: string;
  overwrite?: boolean;
}

export interface DesktopSftpDeleteInput {
  path: string;
  recursive?: boolean;
}

export interface DesktopSftpDeleteResult {
  deleted: boolean;
  path: string;
}

export interface DesktopSftpPermissionsInput {
  path: string;
  permissionsOctal: string;
}

export interface DesktopSftpPermissionsResult {
  path: string;
  permissionsOctal: string;
}

export interface DesktopSftpTextFile {
  path: string;
  content: string;
  etag: string;
  sizeBytes: number;
  isBinary: boolean;
  isTooLarge: boolean;
}

export interface DesktopSftpWriteTextInput {
  path: string;
  content: string;
  /** Last read etag; a mismatch answers 409 sftp_file_conflict. */
  expectedEtag?: string | null;
}

export interface DesktopSftpWriteTextResult {
  path: string;
  etag: string;
  sizeBytes: number;
}

export interface DesktopSftpDownloadTicket {
  ticket: string;
  /** Absolute URL resolved against the Shell origin. */
  downloadUrl: string;
  fileName: string;
  sizeBytes: number;
  expiresAt: string;
}

export interface DesktopSftpTransferJob {
  id: string;
  hostId: string;
  hostName: string;
  direction: DesktopSftpTransferDirection;
  localPath: string;
  remotePath: string;
  status: DesktopSftpTransferStatus;
  totalBytes: number;
  transferredBytes: number;
  filesTotal: number;
  filesCompleted: number;
  speedBytesPerSec: number;
  resumedFromBytes: number;
  error: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface DesktopSftpTransferList {
  items: DesktopSftpTransferJob[];
}

export interface DesktopSftpStartTransferInput {
  hostId: string;
  direction: DesktopSftpTransferDirection;
  localPath: string;
  remotePath: string;
  overwrite?: boolean;
  resume?: boolean;
}

export interface DesktopHostSftp {
  hosts(): Promise<DesktopSftpHostList>;
  listEntries(hostId: string, path?: string): Promise<DesktopSftpEntryList>;
  createDirectory(hostId: string, path: string): Promise<DesktopSftpPathResult>;
  rename(hostId: string, input: DesktopSftpRenameInput): Promise<DesktopSftpPathResult>;
  remove(hostId: string, input: DesktopSftpDeleteInput): Promise<DesktopSftpDeleteResult>;
  setPermissions(
    hostId: string,
    input: DesktopSftpPermissionsInput,
  ): Promise<DesktopSftpPermissionsResult>;
  readText(hostId: string, path: string): Promise<DesktopSftpTextFile>;
  writeText(hostId: string, input: DesktopSftpWriteTextInput): Promise<DesktopSftpWriteTextResult>;
  createDownloadTicket(hostId: string, remotePath: string): Promise<DesktopSftpDownloadTicket>;
  listTransfers(): Promise<DesktopSftpTransferList>;
  startTransfer(input: DesktopSftpStartTransferInput): Promise<DesktopSftpTransferJob>;
  cancelTransfer(jobId: string): Promise<DesktopSftpTransferJob>;
}

export type DesktopHostSftpMethod = `hostSftp.${keyof DesktopHostSftp}`;
