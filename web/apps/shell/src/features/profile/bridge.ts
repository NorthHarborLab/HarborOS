import type { AppManifest } from "@desktop/core";
import { canOpenApp } from "@desktop/core";
import type { DesktopProfile } from "@desktop/contracts";
import { getProfile, updateProfile } from "./api";
import { ApiError } from "../auth/api";

export function canUseProfile(
  running: AppManifest,
  installed: AppManifest | undefined,
  permissions: readonly string[],
  edit = false,
): boolean {
  return Boolean(
    installed &&
    canOpenApp(running, permissions) &&
    canOpenApp(installed, permissions) &&
    running.personalProfile &&
    installed.personalProfile &&
    (!edit || (running.personalProfile === "edit" && installed.personalProfile === "edit")),
  );
}

/** Capabilities come from the installed catalog, identity comes only from the host session. */
export function createProfileBridge(options: {
  accountId: string;
  signal?: AbortSignal;
  active(): boolean;
  can(edit: boolean): boolean;
  onProfile(profile: DesktopProfile): void;
}) {
  let saving = false;
  function requireAccess(edit = false) {
    if (options.signal?.aborted || !options.active() || !options.can(edit))
      throw Object.assign(new Error("没有访问本人资料的权限，或模块能力已撤销"), {
        code: "FORBIDDEN",
      });
  }
  async function get() {
    requireAccess();
    const profile = await getProfile(options.signal);
    requireAccess();
    if (profile.id !== options.accountId) throw new Error("资料与当前登录账号不匹配");
    options.onProfile(profile);
    return profile;
  }
  return {
    get,
    canEdit: () => options.active() && options.can(true),
    async update(displayName: string) {
      requireAccess(true);
      if (saving) throw new Error("资料正在保存，请稍候");
      saving = true;
      try {
        await updateProfile(displayName, options.signal);
        requireAccess(true);
        return await get();
      } catch (reason) {
        if (reason instanceof ApiError && reason.status === 403)
          throw Object.assign(new Error(reason.message), { code: "FORBIDDEN" });
        throw reason;
      } finally {
        saving = false;
      }
    },
  };
}
