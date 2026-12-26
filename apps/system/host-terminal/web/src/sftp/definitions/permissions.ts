export const HOST_SFTP_RESOURCE = "host.sftp" as const;

export const HOST_SFTP_ACTIONS = {
  read: "read",
  write: "write",
  transfer: "transfer",
} as const;

export const STORAGE_LOCAL_FILE_RESOURCE = "storage.local-file" as const;

export const STORAGE_LOCAL_FILE_ACTIONS = {
  read: "read",
} as const;
