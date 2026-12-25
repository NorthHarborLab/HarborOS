import type {
  DesktopIdentitySecurityFieldName,
  DesktopIdentitySecuritySettings,
  DesktopIdentitySecurityPatch,
} from "@harbor/desktop-sdk";

export type InfoTab = "status" | "security";
export interface SecurityActions {
  read: boolean;
  edit: boolean;
}

export type SecuritySettings = DesktopIdentitySecuritySettings;
export type SecurityValues = Omit<SecuritySettings, "editableFields">;
export type SecurityPatch = DesktopIdentitySecurityPatch;
export type SecurityField = DesktopIdentitySecurityFieldName;
export type SecurityBooleanField = {
  [K in SecurityField]: SecurityValues[K] extends boolean ? K : never;
}[SecurityField];
export type SecurityNumericField = Exclude<SecurityField, SecurityBooleanField>;
