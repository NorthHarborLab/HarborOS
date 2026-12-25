import type {
  DesktopIdentityAdministration,
  DesktopIdentityAdministrationMethod,
  DesktopIdentitySecurityPatch,
} from "@desktop/contracts";

function defined<T extends object>(value: T): T {
  return Object.fromEntries(Object.entries(value).filter(([, item]) => item !== undefined)) as T;
}

export function createIdentityAdministrationClient(
  call: <T>(method: DesktopIdentityAdministrationMethod, params: object) => Promise<T>,
): DesktopIdentityAdministration {
  return {
    security: () => call("identityAdministration.security", {}),
    securityEditAccess: () => call("identityAdministration.securityEditAccess", {}),
    updateSecurity: (patch: DesktopIdentitySecurityPatch) =>
      call("identityAdministration.updateSecurity", { patch: defined({ ...patch }) }),
  };
}
