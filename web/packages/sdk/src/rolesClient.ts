import type {
  DesktopRoles,
  DesktopRolesMethod,
  DesktopRoleCreate,
  DesktopRolePatch,
} from "@desktop/contracts";

/** Explicitly copy nested Vue proxies into structured-clone-compatible messages. */
function fields<T extends DesktopRoleCreate | DesktopRolePatch>(input: T): T {
  return {
    ...input,
    ...(input.grants === undefined
      ? {}
      : {
          grants: input.grants.map((grant) => ({
            ...grant,
            actions: [...grant.actions],
            fields: grant.fields.map((field) => ({ ...field })),
          })),
        }),
  };
}

export function createRolesClient(
  call: <T>(method: DesktopRolesMethod, params: object) => Promise<T>,
): DesktopRoles {
  return {
    list: (query) => call("roles.list", { ...query }),
    get: (id) => call("roles.get", { id }),
    createAccess: () => call("roles.createAccess", {}),
    editAccess: (id) => call("roles.editAccess", { id }),
    create: (input) => call("roles.create", { input: fields(input) }),
    update: (id, input) => call("roles.update", { id, input: fields(input) }),
    remove: (id) => call("roles.remove", { id }),
    catalog: () => call("roles.catalog", {}),
    modules: (query) => call("roles.modules", { ...query }),
  };
}
