export type DesktopIdentityAdministrationKind = "security";

export type DesktopIdentityAuthenticationStep =
  | "authenticated"
  | "bind-mfa"
  | "change-password"
  | "login"
  | "verify-mfa";

export type DesktopIdentitySecurityFieldName =
  | "allowRootLogin"
  | "cibaChallengeTtlSeconds"
  | "cibaLoginEnabled"
  | "loginFailureLimit"
  | "loginFailureWindowMinutes"
  | "loginLockMinutes"
  | "passkeyLoginEnabled"
  | "passwordLoginEnabled"
  | "passwordMaxLength"
  | "passwordMinLength"
  | "requireMfaForSudo"
  | "requirePasswordlessForAdmins"
  | "sessionDurationHours"
  | "sourceFailureLimit"
  | "stepUpApprovalEnabled"
  | "sudoElevationTtlMinutes"
  | "trustedDeviceDays"
  | "webPasswordlessEnabled";

export interface DesktopIdentitySecurityValues {
  allowRootLogin?: boolean;
  cibaChallengeTtlSeconds: number;
  cibaLoginEnabled: boolean;
  loginFailureLimit: number;
  loginFailureWindowMinutes: number;
  loginLockMinutes: number;
  passkeyLoginEnabled: boolean;
  passwordLoginEnabled: boolean;
  passwordMaxLength: number;
  passwordMinLength: number;
  requireMfaForSudo?: boolean;
  requirePasswordlessForAdmins: boolean;
  sessionDurationHours: number;
  sourceFailureLimit: number;
  stepUpApprovalEnabled: boolean;
  sudoElevationTtlMinutes?: number;
  trustedDeviceDays: number;
  webPasswordlessEnabled: boolean;
}

export interface DesktopIdentitySecuritySettings extends DesktopIdentitySecurityValues {
  allowRootLogin: boolean;
  requireMfaForSudo: boolean;
  sudoElevationTtlMinutes: number;
  editableFields: DesktopIdentitySecurityFieldName[];
}

export type DesktopIdentitySecurityPatch = Partial<DesktopIdentitySecurityValues>;

export interface DesktopIdentitySecurityEditAccess {
  editableFields: DesktopIdentitySecurityFieldName[];
}

export interface DesktopIdentitySecurityUpdateResult {
  success: true;
}

export interface DesktopIdentityAdministration {
  security(): Promise<DesktopIdentitySecuritySettings>;
  securityEditAccess(): Promise<DesktopIdentitySecurityEditAccess>;
  updateSecurity(patch: DesktopIdentitySecurityPatch): Promise<DesktopIdentitySecurityUpdateResult>;
}

export type DesktopIdentityAdministrationMethod =
  | "identityAdministration.security"
  | "identityAdministration.securityEditAccess"
  | "identityAdministration.updateSecurity";
