import { openAppIntent } from "@mistyberry/desktop-sdk";
import {
  HOST_SFTP_ACTIONS,
  HOST_SFTP_RESOURCE,
  STORAGE_LOCAL_FILE_ACTIONS,
  STORAGE_LOCAL_FILE_RESOURCE,
} from "./definitions/permissions";
import type {
  DesktopLocalFileList,
  DesktopLocalFileListQuery,
  DesktopLocalFilePlaces,
  DesktopSftpDeleteInput,
  DesktopSftpDeleteResult,
  DesktopSftpDownloadTicket,
  DesktopSftpEntryList,
  DesktopSftpHostList,
  DesktopSftpPathResult,
  DesktopSftpPermissionsInput,
  DesktopSftpPermissionsResult,
  DesktopSftpRenameInput,
  DesktopSftpStartTransferInput,
  DesktopSftpTextFile,
  DesktopSftpTransferJob,
  DesktopSftpTransferList,
  DesktopSftpWriteTextInput,
  DesktopSftpWriteTextResult,
  RemoteFilesDesktopClient,
} from "./definitions/types";

export interface TerminalSftpApi {
  canReadSftp(): Promise<boolean>;
  canWriteSftp(): Promise<boolean>;
  canTransferSftp(): Promise<boolean>;
  canReadLocalFiles(): Promise<boolean>;
  listHosts(): Promise<DesktopSftpHostList>;
  listRemoteEntries(hostId: string, path?: string): Promise<DesktopSftpEntryList>;
  createRemoteDirectory(hostId: string, path: string): Promise<DesktopSftpPathResult>;
  renameRemoteEntry(hostId: string, input: DesktopSftpRenameInput): Promise<DesktopSftpPathResult>;
  removeRemoteEntry(
    hostId: string,
    input: DesktopSftpDeleteInput,
  ): Promise<DesktopSftpDeleteResult>;
  setRemotePermissions(
    hostId: string,
    input: DesktopSftpPermissionsInput,
  ): Promise<DesktopSftpPermissionsResult>;
  readRemoteText(hostId: string, path: string): Promise<DesktopSftpTextFile>;
  writeRemoteText(
    hostId: string,
    input: DesktopSftpWriteTextInput,
  ): Promise<DesktopSftpWriteTextResult>;
  createDownloadTicket(hostId: string, remotePath: string): Promise<DesktopSftpDownloadTicket>;
  listTransfers(): Promise<DesktopSftpTransferList>;
  startTransfer(input: DesktopSftpStartTransferInput): Promise<DesktopSftpTransferJob>;
  cancelTransfer(jobId: string): Promise<DesktopSftpTransferJob>;
  localPlaces(): Promise<DesktopLocalFilePlaces>;
  localEntries(query: DesktopLocalFileListQuery): Promise<DesktopLocalFileList>;
  revealLocalPath(path: string): Promise<void>;
}

export function createTerminalSftpApi(client: RemoteFilesDesktopClient): TerminalSftpApi {
  return {
    canReadSftp: () => client.permissions.can(HOST_SFTP_RESOURCE, HOST_SFTP_ACTIONS.read),
    canWriteSftp: () => client.permissions.can(HOST_SFTP_RESOURCE, HOST_SFTP_ACTIONS.write),
    canTransferSftp: () => client.permissions.can(HOST_SFTP_RESOURCE, HOST_SFTP_ACTIONS.transfer),
    canReadLocalFiles: () =>
      client.permissions.can(STORAGE_LOCAL_FILE_RESOURCE, STORAGE_LOCAL_FILE_ACTIONS.read),
    listHosts: () => client.hostSftp.hosts(),
    listRemoteEntries: (hostId, path) => client.hostSftp.listEntries(hostId, path),
    createRemoteDirectory: (hostId, path) => client.hostSftp.createDirectory(hostId, path),
    renameRemoteEntry: (hostId, input) => client.hostSftp.rename(hostId, input),
    removeRemoteEntry: (hostId, input) => client.hostSftp.remove(hostId, input),
    setRemotePermissions: (hostId, input) => client.hostSftp.setPermissions(hostId, input),
    readRemoteText: (hostId, path) => client.hostSftp.readText(hostId, path),
    writeRemoteText: (hostId, input) => client.hostSftp.writeText(hostId, input),
    createDownloadTicket: (hostId, remotePath) =>
      client.hostSftp.createDownloadTicket(hostId, remotePath),
    listTransfers: () => client.hostSftp.listTransfers(),
    startTransfer: (input) => client.hostSftp.startTransfer(input),
    cancelTransfer: (jobId) => client.hostSftp.cancelTransfer(jobId),
    localPlaces: () => client.storageAdmin.localPlaces(false),
    localEntries: (query) => client.storageAdmin.localEntries(query),
    revealLocalPath: (path) =>
      openAppIntent(client, "local-files", {
        intent: "reveal-path",
        path,
      }),
  };
}
