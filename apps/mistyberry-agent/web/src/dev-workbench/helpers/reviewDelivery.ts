import type { DesktopOpenParams } from "@mistyberry/desktop-sdk";

// Cross-window parameters identify the receipt. Only the caller's own backend supplies its text.
export async function readReview(
  params: DesktopOpenParams,
  fetchTask: (path: string) => Promise<Record<string, unknown>>,
) {
  const { mindTask, mindOperation, mindWorkspace } = params;
  if (
    typeof mindTask !== "string" ||
    !/^dsp_[A-Za-z0-9_-]{1,124}$/.test(mindTask) ||
    typeof mindOperation !== "string" ||
    !/^[a-f0-9]{32}$/.test(mindOperation) ||
    typeof mindWorkspace !== "string" ||
    !mindWorkspace.trim() ||
    mindWorkspace.length > 128
  )
    throw Error("delivery");
  const task = await fetchTask("/dispatch/tasks/" + mindTask);
  if (
    task.taskId !== mindTask ||
    task.workspaceId !== mindWorkspace ||
    task.operationId !== mindOperation ||
    task.status !== "completed" ||
    task.mode !== "read-only-analysis" ||
    task.changedFilesCount !== 0 ||
    task.insertions !== 0 ||
    task.deletions !== 0 ||
    typeof task.summary !== "string" ||
    !task.summary.trim() ||
    task.summary.length > 1024
  )
    throw Error("receipt");
  return { workspace: mindWorkspace, summary: task.summary };
}
