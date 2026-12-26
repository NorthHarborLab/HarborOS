export type DesktopJsonValue =
  | string
  | number
  | boolean
  | null
  | DesktopJsonValue[]
  | { [key: string]: DesktopJsonValue };

export type DesktopSecretScope = "personal" | "service";
export type DesktopSecretProtectionMode = "tpm2" | "usb-key" | "password" | "host-key" | "none";

export interface DesktopSecretAccess {
  mfaRequired: boolean;
  tpmReady: boolean;
  activeProtectionMode: DesktopSecretProtectionMode;
  hasUsbKey: boolean;
  usbKeyId?: string | null;
  usbKeyLabel?: string | null;
  hasMasterPassword: boolean;
  canUseUsbKey: boolean;
  canSetPassword: boolean;
}

export interface DesktopUsbKeyStatus {
  available: boolean;
  provider: "extension" | "fs-access" | "file";
  extensionInstalled: boolean;
  fileSystemAccessSupported: boolean;
  unlocked: boolean;
  keyDiskId?: string;
  label?: string;
}

export interface DesktopSecretListQuery {
  prefix?: string;
  view?: "keys" | "folders";
  search?: string;
  scope?: DesktopSecretScope;
  offset: number;
  limit: number;
}

export interface DesktopSecretListItem {
  path: string;
  name: string;
  isDirectory: boolean;
  protectionMode: DesktopSecretProtectionMode;
  kind?: string;
  expiresAt?: string;
  version?: number;
  updatedAt?: string;
  deleted?: boolean;
}

export interface DesktopSecretPage extends DesktopSecretListQuery {
  items: DesktopSecretListItem[];
  total: number;
}

export interface DesktopSecretReveal {
  path: string;
  version: number;
  data: Record<string, DesktopJsonValue>;
}

export interface DesktopSecretMutation {
  path: string;
  version: number;
  updatedAt: string;
  deleted: false;
}

export interface DesktopSecretDeleteResult {
  path: string;
  version: number;
  deleted: true;
  currentVersion: number;
  currentVersionDeleted: boolean;
}

export interface DesktopSecretMaterial {
  kind: "folder" | "apiKey" | "token" | "signing" | "ssh" | "sshPassword" | "tls" | "custom";
  generate?: boolean;
  hosts?: string;
  days?: number;
  expiresAt?: string;
}

export interface DesktopSshCaSettings {
  sshCaEnabled: boolean;
  sshDevDefaultTtlMinutes: number;
  sshProdMaxTtlMinutes: number;
  sshRequireApprovalAllEnvs: boolean;
  sshEnforceSourceAddress: boolean;
  sshAllowRootPrincipal: boolean;
}

export interface DesktopSshApplication {
  path: string;
  version: number;
  environment: "dev" | "test" | "prod";
  principal: string;
  ttlMinutes: number;
  sourceAddressCidr: string;
  mfaCode?: string;
  masterPassword?: string;
}

export interface DesktopSshGrant {
  challengeId: string;
  bindingCode: string;
  requiredApprovals: number;
  expiresAt: string;
}

export interface DesktopSshCertificate {
  id: string;
  keyId: string;
  environment: string;
  validBefore: string;
  isRevoked: boolean;
}

export interface DesktopSecretManagement {
  renameFolder(input: {
    path: string;
    name: string;
    scope?: DesktopSecretScope;
    mfaCode?: string;
    masterPassword?: string;
  }): Promise<number>;
  deleteFolder(input: {
    path: string;
    scope?: DesktopSecretScope;
    mfaCode?: string;
    masterPassword?: string;
  }): Promise<number>;
  exportRecovery(input: {
    password: string;
    mfaCode?: string;
    masterPassword?: string;
  }): Promise<string>;
  restoreRecovery(input: {
    password: string;
    archive: string;
    folder: string;
    mfaCode?: string;
    masterPassword?: string;
  }): Promise<number>;
  detectUsbKey(): Promise<DesktopUsbKeyStatus>;
  initAndBindUsbKey(input: {
    label: string;
    pin?: string;
    mfaCode?: string;
    currentMasterPassword?: string;
  }): Promise<DesktopSecretAccess>;
  unlockUsbKey(input?: { expectedKeyDiskId?: string; pin?: string }): Promise<DesktopUsbKeyStatus>;
  lockUsbKey(): Promise<void>;
  unbindUsbKey(input: {
    mfaCode?: string;
    newMasterPassword?: string;
  }): Promise<DesktopSecretAccess>;
  upgradeProtection(input: {
    targetMode: "tpm2" | "usb-key";
    mfaCode?: string;
    currentMasterPassword?: string;
  }): Promise<{ access: DesktopSecretAccess; migratedCount: number }>;
  getSshSettings(): Promise<DesktopSshCaSettings>;
  updateSshSettings(settings: DesktopSshCaSettings): Promise<DesktopSshCaSettings>;
  startSsh(input: DesktopSshApplication): Promise<DesktopSshGrant>;
  checkSsh(id: string): Promise<{ status: string; approvalsCount: number }>;
  issueSsh(id: string): Promise<{ certificateLine: string; validBefore: string }>;
  certificates(): Promise<DesktopSshCertificate[]>;
  revokeSsh(id: string): Promise<boolean>;
  access(scope?: DesktopSecretScope): Promise<DesktopSecretAccess>;
  list(query: DesktopSecretListQuery): Promise<DesktopSecretPage>;
  reveal(
    path: string,
    mfaCode?: string,
    masterPassword?: string,
    scope?: DesktopSecretScope,
  ): Promise<DesktopSecretReveal>;
  create(
    path: string,
    data: Record<string, DesktopJsonValue>,
    material?: DesktopSecretMaterial,
    masterPassword?: string,
    scope?: DesktopSecretScope,
  ): Promise<DesktopSecretMutation>;
  update(
    path: string,
    version: number,
    data: Record<string, DesktopJsonValue>,
    mfaCode?: string,
    masterPassword?: string,
    scope?: DesktopSecretScope,
  ): Promise<DesktopSecretMutation>;
  remove(
    path: string,
    version: number,
    masterPassword?: string,
    scope?: DesktopSecretScope,
  ): Promise<DesktopSecretDeleteResult>;
}

export type DesktopSecretManagementMethod = `secretManagement.${keyof DesktopSecretManagement}`;
