import { expect, it } from "vitest";
import { check, http, manifest, options, reply } from "./kernelTest";
import { canUseIdentityAdministration, createIdentityAdministrationBridge } from "./bridge";

const settings = {
  sessionDurationHours: 168,
  sudoElevationTtlMinutes: 15,
  requireMfaForSudo: true,
  loginFailureLimit: 5,
  loginLockMinutes: 15,
  passwordMinLength: 8,
  auditRetentionDays: 90,
  defaultLocale: "zh-CN",
  defaultTimeZoneId: "Asia/Shanghai",
  packageIdleTimeoutSeconds: 300,
};
it("uses the app gate for settings writes", () => {
  const app = manifest({ identityAdministration: "security" });
  expect(canUseIdentityAdministration(app, app, ["read"], "security", "edit")).toBe(true);
  expect(canUseIdentityAdministration(app, undefined, ["read"], "security", "edit")).toBe(false);
  expect(canUseIdentityAdministration(app, app, [], "security", "edit")).toBe(false);
});
it("exposes kernel settings and local access without a field permissions request", async () => {
  const bridge = createIdentityAdministrationBridge({ ...options(), kind: "security" });
  reply(settings);
  const result = await bridge.security();
  expect(result).toMatchObject(settings);
  expect((await bridge.securityEditAccess()).editableFields).toEqual(result.editableFields);
  expect(result.editableFields).not.toContain("passkeyLoginEnabled");
  check(0, "GET", "/api/system/settings");
  expect(http).toHaveBeenCalledOnce();
});
it("merges full settings, keeping false and excluding legacy-only keys", async () => {
  const opts = options(),
    bridge = createIdentityAdministrationBridge({ ...opts, kind: "security" });
  const updated = {
    ...settings,
    requireMfaForSudo: false,
    auditRetentionDays: 7,
    defaultLocale: "en-US",
  };
  reply(settings, updated);
  expect(
    await bridge.updateSecurity({
      requireMfaForSudo: false,
      auditRetentionDays: 7,
      defaultLocale: "en-US",
      passkeyLoginEnabled: true,
    }),
  ).toEqual({ success: true });
  check(0, "GET", "/api/system/settings");
  check(1, "PUT", "/api/system/settings", updated);
  expect(opts.onChanged).toHaveBeenCalledOnce();
});
it("propagates sudo errors and serializes read-modify-write", async () => {
  const opts = options(),
    bridge = createIdentityAdministrationBridge({ ...opts, kind: "security" });
  reply(settings, Response.json({ code: "sudo_elevation_required" }, { status: 403 }));
  const pending = bridge.updateSecurity({ sessionDurationHours: 10 });
  await expect(bridge.updateSecurity({})).rejects.toMatchObject({ code: "BUSY" });
  await expect(pending).rejects.toMatchObject({ code: "sudo_elevation_required" });
  expect(opts.onChanged).not.toHaveBeenCalled();
});
it("never replaces settings from an incomplete GET response", async () => {
  reply({ ...settings, defaultTimeZoneId: undefined });
  const bridge = createIdentityAdministrationBridge({ ...options(), kind: "security" });
  await expect(bridge.updateSecurity({ sessionDurationHours: 12 })).rejects.toThrow(
    "invalid_system_settings",
  );
  expect(http).toHaveBeenCalledOnce();
});
