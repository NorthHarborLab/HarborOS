import type { createDesktopClient } from "@mistyberry/desktop-sdk";
import { inject, provide, shallowRef, type InjectionKey, type ShallowRef } from "vue";
import type {
  DesktopDevGitBranchItem,
  DesktopDevGitCommitItem,
  DesktopDevGitStatus,
} from "@mistyberry/desktop-sdk";
import type { LucideIcon } from "lucide-vue-next";

export interface GitAction {
  label: string;
  icon: LucideIcon;
  run: () => void;
  disabled?: string;
  divider?: boolean;
  danger?: boolean;
}
export type MenuBranch = Pick<
  DesktopDevGitBranchItem,
  "name" | "isRemote" | "isCurrent" | "checkedOutWorkspacePath"
> & { tag?: boolean; upstream?: string | null };

export type BranchActionRequest =
  | { kind: "delete"; branch: string; isRemote: boolean; upstream?: string | null }
  | { kind: "rename"; branch: string }
  | { kind: "merge"; branch: string }
  | { kind: "rebase"; branch: string }
  | { kind: "cherry-pick"; commitHash: string; shortHash: string; subject: string };
export type MenuEvent = MouseEvent | KeyboardEvent;
export interface GitMenuController {
  sync: (operation: SyncRequest["operation"]) => void;
  open: (event: MenuEvent, title: string, actions: GitAction[]) => void;
  branch: (event: MenuEvent, item?: MenuBranch, view?: () => void) => void;
  commit: (event: MenuEvent, item: DesktopDevGitCommitItem, view: () => void) => void;
  copy: (text: string) => void;
}
const menuKey: InjectionKey<ShallowRef<GitMenuController | undefined>> = Symbol("git-menu");
export function provideGitMenu() {
  const menu = shallowRef<GitMenuController>();
  provide(menuKey, menu);
  return menu;
}
export function useGitMenu() {
  return inject(menuKey, shallowRef<GitMenuController>());
}

export type SyncRequest = { operation: "fetch" | "pull" | "push"; branch: string; remote?: string };
export function syncPlan(request: SyncRequest, status: DesktopDevGitStatus, preferred = "origin") {
  const branch = status.branchName ?? null;
  const { operation } = request;
  if (!status.isGitRepository) throw new Error("当前工作区不是 Git 仓库");
  if (operation !== "fetch" && (!branch || branch === "detached" || branch !== request.branch))
    throw new Error("当前分支已变化，请刷新后重新选择分支。");
  const upstream = status.upstream?.trim();
  const tracked = upstream?.includes("/") ? upstream.split("/")[0] : undefined;
  const remote = request.remote || tracked || preferred || "origin";
  // 拉取省略 remoteName 才会遵循异名上游。服务端推送始终以本地同名分支为目标。
  const target =
    operation === "fetch"
      ? remote
      : operation === "pull" && upstream
        ? upstream
        : remote + "/" + branch;
  return { target, remote, upstream, branch, head: status.headOid };
}

export async function confirmGitAction(
  message: Pick<ReturnType<typeof createDesktopClient>["message"], "confirm">,
  title: string,
  content: string,
  label: string,
  destructive = false,
) {
  const answer = await message.confirm({
    type: destructive ? "warning" : "question",
    title,
    content,
    buttons: [
      { id: "cancel", label: "取消", variant: "secondary", autofocus: true },
      { id: "apply", label, variant: destructive ? "danger" : "primary" },
    ],
  });
  return answer.buttonId === "apply";
}
