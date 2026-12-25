import { isEntityId } from "@desktop/contracts";
import type {
  DesktopUsers,
  DesktopUserCreate,
  DesktopUserPatch,
  DesktopPageQuery,
} from "@desktop/contracts";
import { parseResourceQuery } from "./resourceQuery";

const invalid = () =>
  Object.assign(new Error("用户管理请求参数无效"), { code: "INVALID_ARGUMENT", status: 400 });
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
function ids(value: unknown): string[] {
  if (!Array.isArray(value) || value.length > 1000) throw invalid();
  return value.map(id);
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
function page(value: Record<string, unknown>): DesktopPageQuery {
  return {
    page: integer(value.page, 21474836),
    pageSize: integer(value.pageSize, 100),
    ...(value.search === undefined ? {} : { search: text(value.search, 200) }),
    ...(value.resourceQuery === undefined
      ? {}
      : { resourceQuery: parseResourceQuery(value.resourceQuery) }),
  };
}
function fields(value: unknown, creating: true): DesktopUserCreate;
function fields(value: unknown, creating: false): DesktopUserPatch;
function fields(value: unknown, creating: boolean): DesktopUserCreate | DesktopUserPatch {
  const source = object(value);
  keys(source, [
    "displayName",
    "email",
    "phoneNumber",
    "birthday",
    "roleIds",
    "allowMultipleSessions",
    "maxSessions",
    "isSuperAdmin",
    "allowSudo",
    "loginShell",
    "homeDirectory",
    ...(creating ? ["username"] : ["isActive"]),
  ]);
  const result: DesktopUserPatch & { username?: string } = {};
  if (creating) {
    result.username = text(source.username, 64, true);
    if (result.username.includes("@") || result.username.trim() !== result.username)
      throw invalid();
  }
  if ("displayName" in source) result.displayName = text(source.displayName, 100, true);
  if ("email" in source) result.email = source.email === null ? null : text(source.email, 254);
  if ("phoneNumber" in source)
    result.phoneNumber = source.phoneNumber === null ? null : text(source.phoneNumber, 16);
  if ("birthday" in source) {
    const birthday = source.birthday === null ? null : text(source.birthday, 10);
    if (
      birthday !== null &&
      (!/^\d{4}-\d{2}-\d{2}$/.test(birthday) ||
        !Number.isFinite(Date.parse(birthday)) ||
        new Date(birthday).toISOString().slice(0, 10) !== birthday)
    )
      throw invalid();
    result.birthday = birthday;
  }
  if ("roleIds" in source) result.roleIds = ids(source.roleIds);
  if ("allowMultipleSessions" in source)
    result.allowMultipleSessions = boolean(source.allowMultipleSessions);
  if ("isActive" in source) result.isActive = boolean(source.isActive);
  if ("maxSessions" in source) result.maxSessions = integer(source.maxSessions, 100);
  if (source.isSuperAdmin !== undefined) result.isSuperAdmin = boolean(source.isSuperAdmin);
  if (source.allowSudo !== undefined) result.allowSudo = boolean(source.allowSudo);
  if (source.loginShell !== undefined) result.loginShell = text(source.loginShell, 128);
  if (source.homeDirectory !== undefined) result.homeDirectory = text(source.homeDirectory, 512);
  if (!Object.keys(result).length) throw invalid();
  return result;
}

/** Whitelist the iframe protocol before invoking any authenticated host capability. */
export async function dispatchUsers(
  method: string,
  raw: unknown,
  users?: DesktopUsers,
): Promise<unknown> {
  if (!users)
    throw Object.assign(new Error("模块未提供用户管理能力"), { code: "FORBIDDEN", status: 403 });
  const params = object(raw);
  switch (method) {
    case "users.sessions":
    case "users.devices": {
      keys(params, ["accountId", "page", "pageSize"]);
      const query = {
        accountId: id(params.accountId),
        page: integer(params.page, 1_000_000),
        pageSize: integer(params.pageSize, 100),
      };
      return method === "users.sessions" ? users.sessions(query) : users.devices(query);
    }
    case "users.revokeSession":
    case "users.revokeDevice":
      keys(params, ["id"]);
      return method === "users.revokeSession"
        ? users.revokeSession(id(params.id))
        : users.revokeDevice(id(params.id));
    case "users.list":
      keys(params, ["page", "pageSize", "search", "archived", "resourceQuery"]);
      return users.list({
        ...page(params),
        ...(params.archived === undefined ? {} : { archived: boolean(params.archived) }),
      });
    case "users.roles":
      keys(params, ["page", "pageSize", "search"]);
      return users.roles(page(params));
    case "users.syncLinuxUsers":
      keys(params, []);
      return users.syncLinuxUsers();
    case "users.createAccess":
      keys(params, []);
      return users.createAccess();
    case "users.get":
    case "users.editAccess":
      keys(params, ["id"]);
      return method === "users.get" ? users.get(id(params.id)) : users.editAccess(id(params.id));
    case "users.create":
      keys(params, ["input"]);
      return users.create(fields(params.input, true));
    case "users.update":
      keys(params, ["id", "input"]);
      return users.update(id(params.id), fields(params.input, false));
    case "users.archive":
    case "users.resetPassword":
    case "users.resetMfa":
    case "users.unlock": {
      keys(params, ["id", "input"]);
      const input = object(params.input);
      keys(input, ["reason", "verificationNote"]);
      const reason = {
        reason: text(input.reason, 2000, true),
        verificationNote: text(input.verificationNote, 2000),
      };
      const target = id(params.id);
      switch (method) {
        case "users.archive":
          return users.archive(target, reason);
        case "users.resetPassword":
          return users.resetPassword(target, reason);
        case "users.resetMfa":
          return users.resetMfa(target, reason);
        default:
          return users.unlock(target, reason);
      }
    }
    default:
      throw invalid();
  }
}
