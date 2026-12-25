import type {
  DesktopUsers,
  DesktopUsersMethod,
  DesktopUserCreate,
  DesktopUserPatch,
} from "@desktop/contracts";

/** Build a plain message payload even when the caller uses reactive form objects. */
function fields<T extends DesktopUserCreate | DesktopUserPatch>(input: T): T {
  const copy = {
    ...input,
    ...(input.roleIds === undefined ? {} : { roleIds: [...input.roleIds] }),
  };
  return Object.fromEntries(Object.entries(copy).filter(([, value]) => value !== undefined)) as T;
}

export function createUsersClient(
  call: <T>(method: DesktopUsersMethod, params: object) => Promise<T>,
): DesktopUsers {
  return {
    sessions: (query) => call("users.sessions", { ...query }),
    devices: (query) => call("users.devices", { ...query }),
    revokeSession: (id) => call("users.revokeSession", { id }),
    revokeDevice: (id) => call("users.revokeDevice", { id }),
    list: (query) => call("users.list", { ...query }),
    get: (id) => call("users.get", { id }),
    createAccess: () => call("users.createAccess", {}),
    editAccess: (id) => call("users.editAccess", { id }),
    create: (input) => call("users.create", { input: fields(input) }),
    update: (id, input) => call("users.update", { id, input: fields(input) }),
    archive: (id, input) => call("users.archive", { id, input: { ...input } }),
    resetPassword: (id, input) => call("users.resetPassword", { id, input: { ...input } }),
    resetMfa: (id, input) => call("users.resetMfa", { id, input: { ...input } }),
    unlock: (id, input) => call("users.unlock", { id, input: { ...input } }),
    roles: (query) => call("users.roles", { ...query }),
    syncLinuxUsers: () => call("users.syncLinuxUsers", {}),
  };
}
