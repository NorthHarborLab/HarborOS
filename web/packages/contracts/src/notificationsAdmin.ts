import type { DesktopNotificationLevel } from "./selfService";
export type DesktopNotificationAdminKind = "channels";

export type DesktopNotificationChannelEditableField =
  | "isEnabled"
  | "name"
  | "secretReference"
  | "settings";

export interface DesktopNotificationAdminAccess<TField extends string> {
  editableFields: TField[];
  id?: string;
}

/** All fields except id are omitted when the current field grant cannot view them. */
export interface DesktopNotificationChannel {
  adapterCode?: string;
  id: string;
  hasSecret?: boolean;
  isAvailable?: boolean;
  isEnabled?: boolean;
  name?: string;
  secretReference?: string | null;
  settingsJson?: string;
  updatedAt?: string;
  version?: string;
}

export interface DesktopNotificationChannelUpdate {
  isEnabled: boolean;
  name: string;
  secretReference: string | null;
  settingsJson: string;
  version: string;
}

export interface DesktopNotificationChannelMutation {
  code: string;
  updatedAt: string;
  version: string;
}

export interface DesktopNotificationChannelTestInput {
  target: string;
  dryRun: boolean;
}
export interface DesktopNotificationChannelTestResult {
  code: string;
  adapterCode: string;
  dryRun: boolean;
  succeeded: boolean;
  errorCode?: string | null;
  errorMessage?: string | null;
}
export interface DesktopNotificationLevelPolicyUpdate {
  isEnabled: boolean;
  targetAccountIds: string[];
  version: string;
}
export interface DesktopNotificationLevelPolicyMutation {
  level: DesktopNotificationLevel;
  version: string;
  updatedAt: string;
}
export interface DesktopNotificationLevelPolicy
  extends DesktopNotificationLevelPolicyMutation, DesktopNotificationLevelPolicyUpdate {
  name: string;
}
export interface DesktopNotificationTargetAccountOption {
  accountId: string;
  username: string;
  displayName: string;
  hasEmail: boolean;
  hasTelegram: boolean;
  telegramLabel?: string | null;
  hasPhoneNumber: boolean;
}
export interface DesktopNotificationsAdmin {
  channels(): Promise<DesktopNotificationChannel[]>;
  channelEditAccess(
    code: string,
  ): Promise<DesktopNotificationAdminAccess<DesktopNotificationChannelEditableField>>;
  channelSecretReferences(): Promise<string[]>;
  updateChannel(
    code: string,
    input: DesktopNotificationChannelUpdate,
  ): Promise<DesktopNotificationChannelMutation>;
  testChannel(
    code: string,
    input: DesktopNotificationChannelTestInput,
  ): Promise<DesktopNotificationChannelTestResult>;
  levelPolicies(): Promise<DesktopNotificationLevelPolicy[]>;
  recipientOptions(): Promise<DesktopNotificationTargetAccountOption[]>;
  updateLevelPolicy(
    level: DesktopNotificationLevel,
    input: DesktopNotificationLevelPolicyUpdate,
  ): Promise<DesktopNotificationLevelPolicyMutation>;
}
export type DesktopNotificationsAdminMethod =
  `notificationsAdmin.${keyof DesktopNotificationsAdmin}`;
