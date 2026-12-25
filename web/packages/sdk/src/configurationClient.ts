import type { DesktopConfiguration, DesktopConfigurationMethod } from "@desktop/contracts";

export function createConfigurationClient(
  call: <T>(method: DesktopConfigurationMethod, params: object) => Promise<T>,
): DesktopConfiguration {
  return {
    list: (query) => call("configuration.list", { ...query }),
    maintenanceSettings: () => call("configuration.maintenanceSettings", {}),
    updateMaintenanceSettings: (input) =>
      call("configuration.updateMaintenanceSettings", { input: { ...input } }),
    get: (id) => call("configuration.get", { id }),
    editAccess: (id) => call("configuration.editAccess", { id }),
    history: (query) => call("configuration.history", { ...query }),
    create: (input) => call("configuration.create", { input: { ...input } }),
    update: (id, input) => call("configuration.update", { id, input: { ...input } }),
    remove: (id, version) => call("configuration.remove", { id, version }),
    groups: (query) => call("configuration.groups", { ...query }),
    createParameterGroup: (input) =>
      call("configuration.createParameterGroup", { input: { ...input } }),
    updateParameterGroup: (id, input) =>
      call("configuration.updateParameterGroup", { id, input: { ...input } }),
    removeParameterGroup: (id, version) =>
      call("configuration.removeParameterGroup", { id, version }),
  };
}
