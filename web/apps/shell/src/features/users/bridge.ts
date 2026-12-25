import { createSnowflakeId } from "@desktop/core";
import type {
  DesktopPage,
  DesktopUser,
  DesktopUserCreate,
  DesktopUserPatch,
  DesktopUserQuery,
  DesktopUserReason,
  DesktopUsers,
} from "@desktop/contracts";
import {
  appAccess,
  kernelClient,
  pageOf,
  required,
  unsupported,
} from "../identityAdministration/kernel";
import { sessionsPath, sessionRow, type Session } from "../selfService/sessions";

export const canUseUserManagement = appAccess((app) => app.userManagement === true);
const path = "/api/system/users";
const target = (id: string) => path + "/" + encodeURIComponent(id);
interface Account {
  id: string;
  username: string;
  displayName: string;
  linuxUid: number | null;
  linuxGid?: number | null;
  homeDirectory?: string | null;
  loginShell?: string | null;
  linuxGroups?: string[];
  isAdmin: boolean;
  allowSudo: boolean;
  status: "active" | "disabled";
  totpEnabled: boolean;
  grantedAppIds: string[];
  preferredLocale: string;
  timeZoneId: string;
  email?: string | null;
  phoneNumber?: string | null;
  birthday?: string | null;
  allowMultipleSessions?: boolean;
  maxSessions?: number | null;
  lastLoginAt?: string | null;
  lastLoginIp?: string | null;
}
interface AppOption {
  id: string;
  name: string;
  category: string;
  icon: string;
}
interface Directory {
  users: Account[];
  assignableApps: AppOption[];
}
type Grants = { grantedAppIds?: string[]; linuxUid?: number | null; isAdmin?: boolean };
type User = DesktopUser & { grantedAppIds: string[]; totpEnabled: boolean };
interface UsersBridge extends DesktopUsers {
  list(query: DesktopUserQuery): Promise<DesktopPage<User> & { assignableApps: AppOption[] }>;
  get(id: string): Promise<User>;
  create(
    input: DesktopUserCreate & Grants & { password?: string },
  ): ReturnType<DesktopUsers["create"]>;
  update(
    id: string,
    input: DesktopUserPatch & Grants & { status?: Account["status"] },
  ): Promise<{ id: string }>;
  resetPassword(
    id: string,
    input: DesktopUserReason | { newPassword: string },
  ): ReturnType<DesktopUsers["resetPassword"]>;
}

const editable = [
  "displayName",
  "roleIds",
  "isActive",
  "isSuperAdmin",
  "allowSudo",
  "linuxUid",
  "homeDirectory",
  "loginShell",
  "grantedAppIds",
];
// Generate a clean 16-character temporary credential safe for Linux chpasswd/PAM.
function temporaryPassword() {
  const alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%";
  const bytes = crypto.getRandomValues(new Uint8Array(16));
  return Array.from(bytes, (b) => alphabet[b % alphabet.length]).join("");
}
export function createUserManagementBridge(options: {
  signal: AbortSignal;
  active(): boolean;
  onChanged(): Promise<void>;
  can(permission: string): boolean;
}): UsersBridge {
  const { send, write, ensure } = kernelClient(options, () => options.can("identity.person/read"));
  // The desktop SDK only accepts numeric role IDs. Keep aliases local to this
  // bridge and send the original app IDs to the kernel.
  const roles = new Map<string, string>();
  const apps = new Map<string, string>();
  function roleId(appId: string) {
    const existing = roles.get(appId);
    if (existing) return existing;
    const id = createSnowflakeId();
    roles.set(appId, id);
    apps.set(id, appId);
    return id;
  }
  function grants(input: Grants & { roleIds?: string[] }) {
    return input.grantedAppIds ?? input.roleIds?.map((id) => apps.get(id) ?? id);
  }
  function user(row: Account): User {
    return {
      ...row,
      linuxUid: row.linuxUid ?? undefined,
      linuxGid: row.linuxGid ?? undefined,
      homeDirectory: row.homeDirectory || undefined,
      loginShell: row.loginShell || undefined,
      linuxGroups: row.linuxGroups ?? [],
      email: row.email ?? null,
      phoneNumber: row.phoneNumber ?? null,
      birthday: row.birthday ?? null,
      allowMultipleSessions: row.allowMultipleSessions ?? true,
      maxSessions: row.maxSessions ?? 10,
      lastLoginAt: row.lastLoginAt ?? null,
      lastLoginIp: row.lastLoginIp ?? null,
      isSuperAdmin: row.isAdmin,
      roleIds: row.grantedAppIds.map(roleId),
      isActive: row.status === "active",
      isArchived: row.status === "disabled",
      editableFields: [...editable],
    };
  }
  const directory = () => send<Directory>(path);
  const account = async (id: string) =>
    required((await directory()).users.find((row) => row.id === id));
  const update: UsersBridge["update"] = (id, input) =>
    write(async () => {
      const row = await account(id);
      const saved = await send<Account>(target(id), "PUT", {
        displayName: input.displayName ?? row.displayName,
        linuxUid: input.linuxUid === undefined ? row.linuxUid : input.linuxUid,
        homeDirectory: input.homeDirectory ?? row.homeDirectory ?? null,
        loginShell: input.loginShell ?? row.loginShell ?? null,
        isAdmin: input.isAdmin ?? input.isSuperAdmin ?? row.isAdmin,
        allowSudo: input.allowSudo ?? row.allowSudo,
        status:
          input.status ??
          (input.isActive === undefined ? row.status : input.isActive ? "active" : "disabled"),
        grantedAppIds: grants(input) ?? row.grantedAppIds,
      });
      return { id: saved.id };
    });
  return {
    async list(query) {
      const { users, assignableApps } = await directory();
      const term = query.search?.trim().toLowerCase();
      const rows = users.filter(
        (row) =>
          (query.archived === undefined || (row.status === "disabled") === query.archived) &&
          (!term ||
            [row.username, row.displayName].some((value) => value.toLowerCase().includes(term))),
      );
      return { ...pageOf(rows.map(user), query), assignableApps };
    },
    get: async (id) => user(await account(id)),
    async roles(query) {
      const { assignableApps } = await directory();
      const term = query.search?.trim().toLowerCase();
      return pageOf(
        assignableApps
          .filter(
            (app) =>
              !term || [app.id, app.name].some((value) => value.toLowerCase().includes(term)),
          )
          .map((app) => ({ ...app, id: roleId(app.id), code: app.id, description: app.category })),
        query,
      );
    },
    async createAccess() {
      ensure();
      return { editableFields: ["username", ...editable] };
    },
    async editAccess(id) {
      ensure();
      return { id, editableFields: [...editable] };
    },
    create: (input) =>
      write(async () => {
        const password = input.password ?? temporaryPassword();
        const result = await send<Account>(path, "POST", {
          username: input.username,
          displayName: input.displayName ?? input.username,
          password,
          linuxUid: input.linuxUid ?? null,
          homeDirectory: input.homeDirectory ?? null,
          loginShell: input.loginShell ?? null,
          isAdmin: input.isAdmin ?? input.isSuperAdmin ?? false,
          allowSudo: input.allowSudo ?? false,
          grantedAppIds: grants(input) ?? [],
        });
        return { id: result.id, temporaryPassword: password };
      }),
    update,
    archive: (id) => update(id, { isActive: false }),
    resetPassword: (id, input) =>
      write(async () => {
        const newPassword = "newPassword" in input ? input.newPassword : temporaryPassword();
        await send<void>(target(id) + "/reset-password", "POST", { newPassword });
        return { temporaryPassword: newPassword };
      }),
    async sessions(query) {
      // The kernel only returns the caller's sessions. Never attribute them to another account.
      const me = await send<{ id: string; username: string }>("/api/auth/me");
      if (query.accountId !== me.id) return { items: [], total: 0 };
      const rows = await send<Session[]>(sessionsPath);
      return pageOf(
        rows.map((row) => ({
          ...sessionRow(row),
          accountId: me.id,
          username: me.username,
          editableFields: [],
        })),
        query,
      );
    },
    revokeSession: (id) =>
      write(async () => {
        await send<void>(sessionsPath + "/" + encodeURIComponent(id), "DELETE");
        return { id };
      }),
    async devices() {
      ensure();
      return { items: [], total: 0 };
    },
    revokeDevice: unsupported,
    resetMfa: unsupported,
    unlock: unsupported,
    syncLinuxUsers: () =>
      write(() =>
        send<{ syncedCount: number; createdCount: number; updatedCount: number }>(
          path + "/sync-linux",
          "POST",
        ),
      ),
  };
}
