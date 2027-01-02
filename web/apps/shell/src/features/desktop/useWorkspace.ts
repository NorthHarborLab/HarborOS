import { watch } from "vue";
import type { AppManifest, DesktopWindow } from "@desktop/core";
import type { StorageService } from "@desktop/contracts";
import {
  parseWorkspace,
  snapshotWorkspace,
  type Workspace,
  type WorkspaceWindow,
} from "./workspace";
import { storageDatabaseName, type StorageIdentity } from "@desktop/storage";
interface Options {
  identity(): Pick<StorageIdentity, "accountId" | "environmentId"> | undefined;
  windows: DesktopWindow[];
  apps(): AppManifest[];
  storage(): StorageService | undefined;
  locked(): boolean;
  open(app: AppManifest, saved: WorkspaceWindow): Promise<DesktopWindow | undefined>;
  reorder(): void;
  error(reason: unknown): void;
}
export function useWorkspace(options: Options) {
  let epoch = 0;
  let tabKey: string | undefined;
  let restoring = false;
  let pending: WorkspaceWindow[] = [];
  let timer: ReturnType<typeof setTimeout> | undefined;
  let serverTimer: ReturnType<typeof setTimeout> | undefined;
  function openTab() {
    if (!tabKey || options.locked()) return;
    // A new same-origin tab inherits sessionStorage. Detach it before loading the shell.
    const tab = window.open("about:blank", "_blank");
    if (!tab) {
      options.error(new Error("浏览器已拦截新标签页，请允许本站打开弹窗后重试。"));
      return;
    }
    try {
      tab.opener = null;
      tab.sessionStorage.setItem(tabKey, JSON.stringify(snapshotWorkspace([])));
      tab.location.replace(location.origin + location.pathname);
    } catch (reason) {
      tab.close();
      options.error(reason);
    }
  }
  function scheduleServerSave() {
    clearTimeout(serverTimer);
    if (!tabKey || restoring || pending.length) return;
    const snapshot = snapshotWorkspace(options.windows);
    serverTimer = setTimeout(() => {
      serverTimer = undefined;
      void options.storage()?.set("workspace:v1", snapshot, { ttlMs: null }).catch(options.error);
    }, 250);
  }
  function save() {
    clearTimeout(timer);
    if (!tabKey || restoring || pending.length) return;
    try {
      sessionStorage.setItem(tabKey, JSON.stringify(snapshotWorkspace(options.windows)));
    } catch (reason) {
      options.error(reason);
    }
    scheduleServerSave();
  }
  watch(
    () => snapshotWorkspace(options.windows),
    (next, previous) => {
      clearTimeout(timer);
      if (!tabKey || restoring || pending.length) return;
      if (
        next.windows.length !== previous.windows.length ||
        next.windows.some((item, i) => item.appId !== previous.windows[i]?.appId)
      )
        save();
      else timer = setTimeout(save, 100);
    },
    { flush: "sync" },
  );
  async function restore() {
    if (!tabKey || restoring || options.locked() || !pending.length) return;
    restoring = true;
    const expected = epoch;
    try {
      while (pending.length && expected === epoch && !options.locked()) {
        const saved = pending[0]!;
        const app = options.apps().find((app) => app.id === saved.appId);
        if (app) await options.open(app, saved);
        if (expected !== epoch) return;
        if (options.locked()) return;
        pending.shift();
      }
      options.reorder();
    } catch (reason) {
      if (expected === epoch) options.error(reason);
    } finally {
      if (expected === epoch) {
        restoring = false;
        save();
      }
    }
  }
  async function load(fromBackup = false) {
    reset();
    const identity = options.identity();
    if (!identity) return;
    const expected = epoch;
    const key = "mistyberry-tab-windows:v1:" + storageDatabaseName(identity);
    let saved: unknown;
    try {
      const raw = fromBackup ? null : sessionStorage.getItem(key);
      if (raw !== null) saved = JSON.parse(raw);
    } catch (reason) {
      options.error(reason);
    }
    if (saved === undefined)
      saved = (await options.storage()?.get<Workspace>("workspace:v1"))?.value;
    if (expected !== epoch) return;
    pending = parseWorkspace(saved);
    tabKey = key;
    if (!pending.length) save();
    else await restore();
  }
  function reset() {
    epoch++;
    tabKey = undefined;
    restoring = false;
    pending = [];
    clearTimeout(timer);
    clearTimeout(serverTimer);
    serverTimer = undefined;
  }
  function clearTab() {
    if (tabKey) sessionStorage.removeItem(tabKey);
    reset();
  }
  async function flush() {
    if (!tabKey || restoring || pending.length) return;
    clearTimeout(serverTimer);
    serverTimer = undefined;
    save();
    clearTimeout(serverTimer);
    serverTimer = undefined;
    await options
      .storage()
      ?.set("workspace:v1", snapshotWorkspace(options.windows), { ttlMs: null });
  }
  return { load, restore, save, reset, clearTab, openTab, flush };
}
