import { isEntityId } from "@desktop/contracts";
import type {
  DesktopRoles,
  DesktopRoleCreate,
  DesktopRolePatch,
  DesktopRoleGrant,
  DesktopFieldGrant,
  DesktopPageQuery,
} from "@desktop/contracts";
import { parseResourceQuery } from "./resourceQuery";

const invalid = () =>
  Object.assign(new Error("权限管理请求参数无效"), { code: "INVALID_ARGUMENT", status: 400 });
function object(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw invalid();
  return value as Record<string, unknown>;
}
function keys(value: Record<string, unknown>, allowed: string[]) {
  if (Object.keys(value).some((key) => !allowed.includes(key))) throw invalid();
}
function text(value: unknown, max: number, required = false): string {
  if (typeof value !== "string" || value.length > max || (required && !value.trim()))
    throw invalid();
  return value;
}
function id(value: unknown): string {
  const result = text(value, 36, true);
  if (!isEntityId(result)) throw invalid();
  return result;
}
function array<T>(value: unknown, parse: (entry: unknown) => T, max = 1000): T[] {
  if (!Array.isArray(value) || value.length > max) throw invalid();
  return value.map(parse);
}
function boolean(value: unknown): boolean {
  if (typeof value !== "boolean") throw invalid();
  return value;
}
function integer(value: unknown, max: number): number {
  if (typeof value !== "number" || !Number.isSafeInteger(value) || value < 1 || value > max)
    throw invalid();
  return value;
}
function page(value: Record<string, unknown>, dynamic = false): DesktopPageQuery {
  keys(value, ["page", "pageSize", "search", ...(dynamic ? ["resourceQuery"] : [])]);
  return {
    page: integer(value.page, 21474836),
    pageSize: integer(value.pageSize, 100),
    ...(value.search === undefined ? {} : { search: text(value.search, 200) }),
    ...(value.resourceQuery === undefined
      ? {}
      : { resourceQuery: parseResourceQuery(value.resourceQuery) }),
  };
}
function field(value: unknown): DesktopFieldGrant {
  const input = object(value);
  keys(input, ["field", "viewPlaintext", "viewMasked", "edit", "exportPlaintext"]);
  return {
    field: text(input.field, 150, true),
    viewPlaintext: boolean(input.viewPlaintext),
    viewMasked: boolean(input.viewMasked),
    edit: boolean(input.edit),
    exportPlaintext: boolean(input.exportPlaintext),
  };
}
function grant(value: unknown): DesktopRoleGrant {
  const input = object(value);
  keys(input, ["resource", "actions", "fields"]);
  return {
    resource: text(input.resource, 150, true),
    actions: array(input.actions, (entry) => text(entry, 100, true)),
    fields: array(input.fields, field),
  };
}
function fields(value: unknown, creating: true): DesktopRoleCreate;
function fields(value: unknown, creating: false): DesktopRolePatch;
function fields(value: unknown, creating: boolean): DesktopRoleCreate | DesktopRolePatch {
  const input = object(value);
  keys(input, ["name", "description", "requireMfa", "grants", ...(creating ? ["code"] : [])]);
  const result: DesktopRolePatch & { code?: string } = {};
  if (creating) result.code = text(input.code, 100, true);
  if (creating || "name" in input) result.name = text(input.name, 100, true);
  if (creating || "description" in input)
    result.description = input.description === null ? null : text(input.description, 1000);
  if (creating || "requireMfa" in input) result.requireMfa = boolean(input.requireMfa);
  if (creating || "grants" in input) result.grants = array(input.grants, grant);
  if (!Object.keys(result).length) throw invalid();
  return result;
}

/** Validate every nested grant before crossing the authenticated host boundary. */
export async function dispatchRoles(
  method: string,
  raw: unknown,
  roles?: DesktopRoles,
): Promise<unknown> {
  if (!roles)
    throw Object.assign(new Error("模块未提供权限管理能力"), { code: "FORBIDDEN", status: 403 });
  const params = object(raw);
  switch (method) {
    case "roles.list":
      return roles.list(page(params, true));
    case "roles.modules":
      return roles.modules(page(params));
    case "roles.createAccess":
      keys(params, []);
      return roles.createAccess();
    case "roles.catalog":
      keys(params, []);
      return roles.catalog();
    case "roles.get":
      keys(params, ["id"]);
      return roles.get(id(params.id));
    case "roles.editAccess":
      keys(params, ["id"]);
      return roles.editAccess(id(params.id));
    case "roles.remove":
      keys(params, ["id"]);
      return roles.remove(id(params.id));
    case "roles.create":
      keys(params, ["input"]);
      return roles.create(fields(params.input, true));
    case "roles.update":
      keys(params, ["id", "input"]);
      return roles.update(id(params.id), fields(params.input, false));
    default:
      throw invalid();
  }
}
