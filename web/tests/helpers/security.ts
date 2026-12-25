import type {
  DesktopIdentitySecurityFieldName,
  DesktopIdentitySecurityValues,
} from "@desktop/contracts";
import type { Page, Route } from "@playwright/test";
import { installSession, json } from "./session";
export const initialSecurity: DesktopIdentitySecurityValues = {
  allowRootLogin: false,
  requireMfaForSudo: false,
  sudoElevationTtlMinutes: 15,
  passwordMinLength: 12,
  passwordMaxLength: 128,
  loginFailureWindowMinutes: 15,
  loginFailureLimit: 5,
  loginLockMinutes: 30,
  sourceFailureLimit: 20,
  sessionDurationHours: 8,
  trustedDeviceDays: 30,
  webPasswordlessEnabled: false,
  cibaLoginEnabled: true,
  passkeyLoginEnabled: true,
  passwordLoginEnabled: true,
  requirePasswordlessForAdmins: false,
  cibaChallengeTtlSeconds: 120,
  stepUpApprovalEnabled: true,
};

export async function securityFixture(page: Page, actions: ("edit" | "read")[]) {
  await installSession(page);
  const resource = "identity.security";
  const state = {
    actions,
    security: { ...initialSecurity },
    editableFields: Object.keys(initialSecurity) as DesktopIdentitySecurityFieldName[],
    securityReads: 0,
    editAccessReads: 0,
    securityPatches: [] as Array<Partial<DesktopIdentitySecurityValues>>,
    securityStatus: 200,
    editAccessStatus: 200,
    updateStatus: 200,
  };

  await page.unroute("**/api/identity/admin/access**");
  await page.route("**/api/identity/admin/access**", (route) =>
    json(route, {
      isHighestAdministrator: false,
      permissions: [{ resource, actions: state.actions }],
    }),
  );
  await page.route("**/api/identity/admin/**", async (route) => {
    const request = route.request();
    const url = new URL(request.url());
    const path = url.pathname;
    const method = request.method();
    if (path === "/api/identity/admin/security-settings/edit-access" && method === "GET") {
      state.editAccessReads += 1;
      if (state.editAccessStatus !== 200)
        return identityError(route, state.editAccessStatus, "安全策略编辑权限已收回");
      return json(route, { editableFields: state.editableFields });
    }

    if (path === "/api/identity/admin/security-settings" && method === "GET") {
      state.securityReads += 1;
      if (state.securityStatus !== 200)
        return identityError(route, state.securityStatus, "安全策略读取权限已收回");
      return json(route, { ...state.security, editableFields: state.editableFields });
    }

    if (path === "/api/identity/admin/security-settings" && method === "PUT") {
      const patch = request.postDataJSON() as Partial<DesktopIdentitySecurityValues>;
      state.securityPatches.push(patch);
      if (state.updateStatus !== 200)
        return identityError(route, state.updateStatus, "安全策略编辑权限已收回");
      Object.assign(state.security, patch);
      return json(route, { success: true });
    }

    return route.fallback();
  });
  return state;
}
function identityError(route: Route, status: number, message: string): Promise<void> {
  const code = status === 409 ? "operation_in_progress" : "permission_denied";
  return json(route, { code, message }, status);
}
