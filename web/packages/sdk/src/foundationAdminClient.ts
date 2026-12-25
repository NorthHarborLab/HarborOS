import type { DesktopFoundationAdmin, DesktopFoundationAdminMethod } from "@desktop/contracts";

export function createFoundationAdminClient(
  call: <T>(method: DesktopFoundationAdminMethod, params: object) => Promise<T>,
): DesktopFoundationAdmin {
  return {
    listPermissions: () => call("foundationAdmin.listPermissions", {}),
    permissionDisplayAccess: (target) =>
      call("foundationAdmin.permissionDisplayAccess", { target }),
    updatePermissionDisplay: (target, input) =>
      call("foundationAdmin.updatePermissionDisplay", { target, input }),
    resetPermissionDisplay: (target, expectedVersion) =>
      call("foundationAdmin.resetPermissionDisplay", { target, expectedVersion }),
    endpointAccess: (serviceId, endpointId) =>
      call("foundationAdmin.endpointAccess", { serviceId, endpointId }),
    updateEndpointAccess: (serviceId, endpointId, input) =>
      call("foundationAdmin.updateEndpointAccess", { serviceId, endpointId, input }),
    resetEndpointAccess: (serviceId, endpointId, expectedVersion) =>
      call("foundationAdmin.resetEndpointAccess", { serviceId, endpointId, expectedVersion }),
    getAuditSettings: () => call("foundationAdmin.getAuditSettings", {}),
    updateAuditSettings: (input) =>
      call(
        "foundationAdmin.updateAuditSettings",
        typeof input === "number" ? { retentionDays: input } : { ...input },
      ),
    cleanupAudit: () => call("foundationAdmin.cleanupAudit", {}),
    permissionMaintenanceSettings: () => call("foundationAdmin.permissionMaintenanceSettings", {}),
    updatePermissionMaintenanceSettings: (input) =>
      call("foundationAdmin.updatePermissionMaintenanceSettings", { input }),
  };
}
