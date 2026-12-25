import { describe, expect, it, vi } from "vitest";
import { reactive } from "vue";
import type { DesktopRoles, DesktopRoleGrant, DesktopRolesMethod } from "@desktop/contracts";
import { dispatchRoles } from "./roles";
import { createRolesClient } from "./rolesClient";
const id = "257324193587204101";
const grant: DesktopRoleGrant = {
  resource: "identity.person",
  actions: ["read"],
  fields: [
    {
      field: "displayName",
      viewPlaintext: true,
      viewMasked: false,
      edit: false,
      exportPlaintext: false,
    },
  ],
};
function service() {
  return {
    list: vi.fn(),
    get: vi.fn(),
    createAccess: vi.fn(),
    editAccess: vi.fn(),
    create: vi.fn(),
    update: vi.fn(),
    remove: vi.fn(),
    catalog: vi.fn(),
    modules: vi.fn(),
  } satisfies DesktopRoles;
}
describe("permission management iframe protocol", () => {
  it("rejects route, identity and nested grant injection before invoking the host", async () => {
    const roles = service();
    for (const [method, params] of [
      ["roles.catalog", { accountId: id }],
      ["roles.get", { id: "../access" }],
      ["roles.list", { page: 1, pageSize: 20, url: "/api" }],
      ["roles.modules", { page: 0, pageSize: 20 }],
      ["roles.modules", { page: 1, pageSize: 101 }],
      ["roles.people", { page: 1, pageSize: 20 }],
      ["roles.update", { id, input: { code: "changed" } }],
      ["roles.update", { id, input: {} }],
      ["roles.update", { id, input: { isHighestAdministrator: true } }],
      ["roles.update", { id, input: { grants: [{ ...grant, targetService: "injected" }] } }],
      ["roles.update", { id, input: { grants: [{ ...grant, extra: [id] }] } }],
      [
        "roles.update",
        { id, input: { grants: [{ ...grant, fields: [{ ...grant.fields[0], edit: "true" }] }] } },
      ],
      [
        "roles.update",
        { id, input: { grants: [{ ...grant, fields: [{ ...grant.fields[0], isAdmin: true }] }] } },
      ],
      ["roles.request", { path: "/api" }],
    ] as const)
      await expect(dispatchRoles(method, params, roles)).rejects.toMatchObject({
        status: 400,
        code: "INVALID_ARGUMENT",
      });
    for (const method of Object.values(roles)) expect(method).not.toHaveBeenCalled();
  });
  it("preserves omitted projected fields and explicit empty grant replacement", async () => {
    const roles = service();
    await dispatchRoles("roles.update", { id, input: { description: null } }, roles);
    expect(roles.update).toHaveBeenCalledWith(id, { description: null });
    await dispatchRoles("roles.update", { id, input: { grants: [] } }, roles);
    expect(roles.update).toHaveBeenLastCalledWith(id, { grants: [] });
    const input = {
      code: "auditor",
      name: "审计",
      description: null,
      requireMfa: true,
      grants: [grant],
    };
    await dispatchRoles("roles.create", { input }, roles);
    expect(roles.create).toHaveBeenCalledWith(input);
    await dispatchRoles("roles.modules", { page: 2, pageSize: 100, search: "用户" }, roles);
    expect(roles.modules).toHaveBeenCalledWith({ page: 2, pageSize: 100, search: "用户" });
  });
  it("requires an explicit host capability", async () => {
    await expect(dispatchRoles("roles.catalog", {})).rejects.toMatchObject({ status: 403 });
  });
  it("copies reactive nested grants without changing drafts or introducing hidden defaults", async () => {
    let captured: object = {};
    const call = async <T>(_method: DesktopRolesMethod, params: object): Promise<T> => {
      captured = structuredClone(params);
      return { id } as T;
    };
    const roles = createRolesClient(call);
    const draft = reactive({ grants: [structuredClone(grant)] });
    await roles.update(id, draft);
    expect(captured).toEqual({ id, input: { grants: [grant] } });
    draft.grants[0]!.actions.push("edit");
    expect(captured).toEqual({ id, input: { grants: [grant] } });
  });
});
