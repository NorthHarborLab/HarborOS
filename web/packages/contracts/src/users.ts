import type { DesktopIdentityAuthenticationStep } from "./identityAdministration";

export interface DesktopUserGovernanceQuery {
  accountId: string;
  page: number;
  pageSize: number;
}

/** Fields other than id and editableFields are omitted when their field grant cannot view them. */
export interface DesktopUserGovernanceRecord {
  accountId?: string;
  createdAt?: string;
  editableFields: string[];
  expiresAt?: string;
  id: string;
  name?: string;
  revokedAt?: string | null;
  sourceIp?: string;
  step?: DesktopIdentityAuthenticationStep;
  userAgent?: string;
  username?: string;
}

export interface DesktopUserGovernancePage {
  items: DesktopUserGovernanceRecord[];
  total: number;
}

export interface DesktopUserGovernanceRevokeResult {
  id: string;
}

/** Identity administrator accounts. Omitted properties were not granted by field projection. */
export interface DesktopUser {
  id: string;
  editableFields: string[];
  username?: string;
  displayName?: string;
  email?: string | null;
  phoneNumber?: string | null;
  birthday?: string | null;
  lastLoginAt?: string | null;
  lastLoginIp?: string | null;
  roleIds?: string[];
  isActive?: boolean;
  isArchived?: boolean;
  allowMultipleSessions?: boolean;
  maxSessions?: number;
  linuxUid?: number;
  linuxGid?: number;
  homeDirectory?: string;
  loginShell?: string;
  linuxGroups?: string[];
  isSuperAdmin?: boolean;
  allowSudo?: boolean;
  isRoot?: boolean;
}
export interface DesktopUserCreate {
  username: string;
  displayName?: string;
  email?: string | null;
  phoneNumber?: string | null;
  birthday?: string | null;
  roleIds?: string[];
  allowMultipleSessions?: boolean;
  maxSessions?: number;
  isSuperAdmin?: boolean;
  allowSudo?: boolean;
  loginShell?: string;
  homeDirectory?: string;
}
export interface DesktopUserPatch extends Partial<Omit<DesktopUserCreate, "username">> {
  isActive?: boolean;
}
export interface DesktopUserReason {
  reason: string;
  verificationNote: string;
}
export interface DesktopUserAccess {
  id?: string;
  editableFields: string[];
}
export interface DesktopRole {
  id: string;
  code?: string;
  name?: string;
  description?: string;
  requireMfa?: boolean;
}
export interface DesktopPage<T> {
  items: T[];
  total: number;
}
import type { DesktopResourceQuery } from "./resourceQuery";

export interface DesktopPageQuery {
  page: number;
  pageSize: number;
  search?: string;
  resourceQuery?: DesktopResourceQuery;
}
export interface DesktopUserQuery extends DesktopPageQuery {
  archived?: boolean;
}
export interface DesktopUserCreated {
  id: string;
  temporaryPassword: string;
}
export interface DesktopLinuxUserSyncResult {
  syncedCount: number;
  createdCount: number;
  updatedCount: number;
}
export interface DesktopUsers {
  sessions(query: DesktopUserGovernanceQuery): Promise<DesktopUserGovernancePage>;
  devices(query: DesktopUserGovernanceQuery): Promise<DesktopUserGovernancePage>;
  revokeSession(id: string): Promise<DesktopUserGovernanceRevokeResult>;
  revokeDevice(id: string): Promise<DesktopUserGovernanceRevokeResult>;
  list(query: DesktopUserQuery): Promise<DesktopPage<DesktopUser>>;
  get(id: string): Promise<DesktopUser>;
  createAccess(): Promise<DesktopUserAccess>;
  editAccess(id: string): Promise<DesktopUserAccess>;
  create(input: DesktopUserCreate): Promise<DesktopUserCreated>;
  update(id: string, input: DesktopUserPatch): Promise<{ id: string }>;
  archive(id: string, input: DesktopUserReason): Promise<{ id: string }>;
  resetPassword(id: string, input: DesktopUserReason): Promise<{ temporaryPassword: string }>;
  resetMfa(id: string, input: DesktopUserReason): Promise<{ id: string }>;
  unlock(id: string, input: DesktopUserReason): Promise<{ id: string }>;
  roles(query: DesktopPageQuery): Promise<DesktopPage<DesktopRole>>;
  syncLinuxUsers(): Promise<DesktopLinuxUserSyncResult>;
}
export type DesktopUsersMethod = `users.${keyof DesktopUsers}`;
