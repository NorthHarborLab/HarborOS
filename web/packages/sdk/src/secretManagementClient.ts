import type { DesktopSecretManagement, DesktopSecretManagementMethod } from "@desktop/contracts";

export function createSecretManagementClient(
  call: <T>(method: DesktopSecretManagementMethod, params: object) => Promise<T>,
): DesktopSecretManagement {
  return {
    renameFolder: (input) => call("secretManagement.renameFolder", { input }),
    deleteFolder: (input) => call("secretManagement.deleteFolder", { input }),
    exportRecovery: (input) => call("secretManagement.exportRecovery", { input }),
    restoreRecovery: (input) => call("secretManagement.restoreRecovery", { input }),
    detectUsbKey: () => call("secretManagement.detectUsbKey", {}),
    initAndBindUsbKey: (input) => call("secretManagement.initAndBindUsbKey", { input }),
    unlockUsbKey: (input) => call("secretManagement.unlockUsbKey", input ? { input } : {}),
    lockUsbKey: () => call("secretManagement.lockUsbKey", {}),
    unbindUsbKey: (input) => call("secretManagement.unbindUsbKey", { input }),
    upgradeProtection: (input) => call("secretManagement.upgradeProtection", { input }),
    getSshSettings: () => call("secretManagement.getSshSettings", {}),
    updateSshSettings: (settings) => call("secretManagement.updateSshSettings", { settings }),
    access: (scope) => call("secretManagement.access", scope ? { scope } : {}),
    list: (query) => call("secretManagement.list", { query }),
    reveal: (path, mfaCode, masterPassword, scope) =>
      call("secretManagement.reveal", {
        path,
        mfaCode,
        masterPassword,
        ...(scope ? { scope } : {}),
      }),
    create: (path, data, material, masterPassword, scope) =>
      call("secretManagement.create", {
        path,
        data,
        material,
        masterPassword,
        ...(scope ? { scope } : {}),
      }),
    startSsh: (input) => call("secretManagement.startSsh", { input }),
    checkSsh: (id) => call("secretManagement.checkSsh", { id }),
    issueSsh: (id) => call("secretManagement.issueSsh", { id }),
    certificates: () => call("secretManagement.certificates", {}),
    revokeSsh: (id) => call("secretManagement.revokeSsh", { id }),
    update: (path, version, data, mfaCode, masterPassword, scope) =>
      call("secretManagement.update", {
        path,
        version,
        data,
        mfaCode,
        masterPassword,
        ...(scope ? { scope } : {}),
      }),
    remove: (path, version, masterPassword, scope) =>
      call("secretManagement.remove", {
        path,
        version,
        masterPassword,
        ...(scope ? { scope } : {}),
      }),
  };
}
