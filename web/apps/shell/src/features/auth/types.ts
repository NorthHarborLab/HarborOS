export type AuthPhase =
  | "initializing"
  | "bootstrap"
  | "login"
  | "change-password"
  | "bind-mfa"
  | "verify-mfa"
  | "authenticated";

export type AuthStep = Exclude<AuthPhase, "initializing">;

export interface AuthResult {
  accessToken: string | null;
  expiresAt: string | null;
  step: AuthStep;
}

export interface CurrentUser {
  id: string;
  username: string;
  displayName: string;
  email: string | null;
  hasAvatar?: boolean;
  mfaEnabled: boolean;
  mfaRequired: boolean;
  mfaEmergencyDisabled: boolean;
  step: AuthStep;
  sessionId: string;
  expiresAt: string;
  linuxUid?: number;
  linuxGid?: number;
  homeDirectory?: string;
  loginShell?: string;
  linuxGroups?: string[];
  isSuperAdmin?: boolean;
  allowSudo?: boolean;
  sudoElevated?: boolean;
  sudoElevatedUntil?: string | null;
  hostAgentConnected?: boolean;
  preferredLocale?: string;
}

export interface MfaSetup {
  secret: string;
  otpAuthUri: string;
  expiresAt: string;
  qrImage?: string;
}

export interface AccessResponse {
  isHighestAdministrator: boolean;
  permissions: Array<{ actions: string[]; resource: string }>;
}

export interface AuthCapabilities {
  webPasswordlessEnabled: boolean;
  cibaLoginEnabled: boolean;
  passkeyLoginEnabled: boolean;
  passwordLoginEnabled: boolean;
  requirePasswordlessForAdmins: boolean;
  cibaChallengeTtlSeconds: number;
  stepUpApprovalEnabled: boolean;
  sshCaEnabled: boolean;
  keyStoreProvider: string;
  keyStoreHardwareBacked: boolean;
}

export interface CibaChallenge {
  challengeId: string;
  bindingCode: string;
  expiresAt: string;
  pollIntervalSeconds: number;
}

export interface CibaPollResult {
  status: "authenticated" | "consumed" | "expired" | "pending" | "rejected";
  accessToken: string | null;
  expiresAt: string | null;
  step: AuthStep | null;
}

export interface PasskeyLoginOptions {
  challengeId: string;
  challenge: string;
  rpId: string;
  allowCredentials: Array<{ id: string; type: "public-key" }>;
  userVerification: "discouraged" | "preferred" | "required";
  timeout: number;
}
