import type { DesktopDevWorkbench, DesktopDevGitStatus } from "@mistyberry/desktop-sdk";
import { validateCommitInput, type categorizeGitFiles } from "./gitReview";

export async function stageSelection(
  api: Pick<DesktopDevWorkbench, "gitStage">,
  id: string,
  paths: string[],
  unstage: boolean,
  valid: () => boolean,
  apply: (status: DesktopDevGitStatus) => void,
) {
  // 桌面桥接每次最多接受 500 条路径，分批处理时必须保持原工作区。
  for (let offset = 0; offset < paths.length; offset += 500) {
    if (!valid()) return;
    const status = await api.gitStage(id, { paths: paths.slice(offset, offset + 500), unstage });
    if (valid()) apply(status);
  }
}
export async function commitSelection(
  api: Pick<DesktopDevWorkbench, "gitStage" | "gitCommit">,
  id: string,
  groups: ReturnType<typeof categorizeGitFiles>,
  message: string,
  all: boolean,
  valid: () => boolean,
) {
  const problem = validateCommitInput({
    message,
    stagedCount: groups.stagedFiles.length,
    totalChangedCount: groups.totalCount,
    autoStageAll: all,
  });
  if (problem) throw Error(problem);
  if (!valid()) throw Error("工作区已切换或权限已变化");
  if (
    all &&
    (!groups.stagedFiles.length || groups.unstagedFiles.length || groups.untrackedFiles.length)
  ) {
    await api.gitStage(id, { all: true });
    if (!valid()) throw Error("工作区已变化，请核对暂存区，未执行提交");
  }
  return api.gitCommit(id, { message: message.trim() });
}
