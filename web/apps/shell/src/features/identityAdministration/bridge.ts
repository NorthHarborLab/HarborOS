import type { AppManifest } from "@desktop/core";
import type {
  DesktopIdentityAdministration,
  DesktopIdentityAdministrationKind,
  DesktopIdentitySecuritySettings,
  DesktopIdentitySecurityPatch,
} from "@desktop/contracts";
import { appAccess, kernelClient } from "./kernel";

const securityAccess = appAccess((app) => app.identityAdministration === "security");
export function canUseIdentityAdministration(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  kind: DesktopIdentityAdministrationKind,
  permission: string,
): boolean {
  return kind === "security" && securityAccess(running, installed, permissions, permission);
}

const editable = [
  "sessionDurationHours",
  "sudoElevationTtlMinutes",
  "requireMfaForSudo",
  "loginFailureLimit",
  "loginLockMinutes",
  "passwordMinLength",
] as const;
type ExtraSettings = {
  auditRetentionDays: number;
  defaultLocale: string;
  defaultTimeZoneId: string;
  packageIdleTimeoutSeconds: number;
};
type Settings = Pick<DesktopIdentitySecuritySettings, (typeof editable)[number]> & ExtraSettings;
const keys = [
  ...editable,
  "auditRetentionDays",
  "defaultLocale",
  "defaultTimeZoneId",
  "packageIdleTimeoutSeconds",
] as const;
const path = "/api/system/settings";

interface SecurityBridge extends DesktopIdentityAdministration {
  security(): Promise<DesktopIdentitySecuritySettings & ExtraSettings>;
  updateSecurity(
    patch: DesktopIdentitySecurityPatch & Partial<ExtraSettings>,
  ): Promise<{ success: true }>;
}

export function createIdentityAdministrationBridge(options: {
  active(): boolean;
  can(permission: string): boolean;
  kind: DesktopIdentityAdministrationKind;
  onChanged(): Promise<void>;
  signal: AbortSignal;
}): SecurityBridge {
  const { send, write, ensure } = kernelClient(
    options,
    () => options.kind === "security" && options.can("identity.security/read"),
  );
  async function read() {
    const settings = await send<Settings>(path);
    // A missing field on a replacement PUT would silently restore the kernel default.
    for (const key of keys) {
      const value = settings?.[key];
      if (key === "defaultLocale" || key === "defaultTimeZoneId") {
        if (typeof value === "string" && value.trim()) continue;
      } else if (key === "requireMfaForSudo") {
        if (typeof value === "boolean") continue;
      } else if (Number.isSafeInteger(value)) continue;
      throw new Error("invalid_system_settings");
    }
    return settings;
  }
  return {
    async security() {
      const settings = await read();
      return {
        ...settings,
        editableFields: [...editable],
        // Required legacy fields have no editable counterpart in SystemSettingsDto.
        allowRootLogin: false,
        cibaChallengeTtlSeconds: 120,
        cibaLoginEnabled: false,
        loginFailureWindowMinutes: 15,
        passkeyLoginEnabled: false,
        passwordLoginEnabled: true,
        passwordMaxLength: 128,
        requirePasswordlessForAdmins: false,
        sourceFailureLimit: settings.loginFailureLimit,
        stepUpApprovalEnabled: false,
        trustedDeviceDays: 1,
        webPasswordlessEnabled: false,
      };
    },
    async securityEditAccess() {
      ensure();
      return { editableFields: [...editable] };
    },
    updateSecurity: (patch) =>
      write(async () => {
        const current = await read();
        const body = Object.fromEntries(keys.map((key) => [key, patch[key] ?? current[key]]));
        await send<Settings>(path, "PUT", body);
        return { success: true as const };
      }),
  };
}
