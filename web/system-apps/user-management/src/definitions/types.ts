import type {
  DesktopRole,
  DesktopUser,
  DesktopUserAccess,
  DesktopUserCreate,
  DesktopUserPatch,
  DesktopUserReason,
} from "@mistyberry/desktop-sdk";
import type { PersonAction } from "./permissions";

export type PersonRow = DesktopUser;

export interface PersonPage {
  items: PersonRow[];
  total: number;
}

export type PersonEditAccess = DesktopUserAccess;

export type LookupItem = DesktopRole;

export interface LookupPage {
  items: LookupItem[];
  total: number;
}

export interface PersonDraft {
  username: string;
  displayName: string;
  email: string;
  phoneNumber: string;
  birthday: string;
  roleIds: string[];
  isActive: boolean;
  allowMultipleSessions: boolean;
  maxSessions: number;
  loginShell: string;
  homeDirectory: string;
  isSuperAdmin: boolean;
  allowSudo: boolean;
}

export type CreatePersonInput = DesktopUserCreate;

export type UpdatePersonInput = DesktopUserPatch;

export interface PersonMutationResult {
  id: string;
}

export interface TemporaryPasswordResult {
  id?: string;
  temporaryPassword: string;
}

export type SensitivePersonInput = DesktopUserReason;

export type SensitivePersonAction = Extract<
  PersonAction,
  "archive" | "reset-password" | "reset-mfa" | "unlock"
>;

export interface UserManagementCapabilities {
  actions: PersonAction[];
}
