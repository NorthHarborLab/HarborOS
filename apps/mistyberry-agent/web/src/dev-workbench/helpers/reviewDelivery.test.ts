import { expect, it, vi } from "vitest";
import { readReview } from "./reviewDelivery";

const params = {
  mindTask: "dsp_one",
  mindOperation: "f".repeat(32),
  mindWorkspace: "ws1",
  prompt: "injected",
};
const receipt = {
  taskId: params.mindTask,
  operationId: params.mindOperation,
  workspaceId: "ws1",
  status: "completed",
  mode: "read-only-analysis",
  changedFilesCount: 0,
  insertions: 0,
  deletions: 0,
  summary: "trusted",
};

it("reads only the current authenticated task and rejects invalid identifiers before lookup", async () => {
  const fetchTask = vi.fn().mockResolvedValue(receipt);
  await expect(readReview({ ...params, mindTask: "dsp_../other" }, fetchTask)).rejects.toThrow();
  expect(fetchTask).not.toHaveBeenCalled();
  await expect(readReview(params, fetchTask)).resolves.toEqual({
    workspace: "ws1",
    summary: "trusted",
  });
  expect(fetchTask).toHaveBeenCalledWith("/dispatch/tasks/dsp_one");
});

it("rejects stale, cross-workspace, failed, writable and incomplete receipts", async () => {
  for (const patch of [
    { taskId: "dsp_two" },
    { operationId: "a".repeat(32) },
    { workspaceId: "ws2" },
    { status: "failed" },
    { mode: "isolated-worktree" },
    { changedFilesCount: 1 },
    { insertions: 1 },
    { deletions: 1 },
    { summary: " " },
  ]) {
    await expect(readReview(params, async () => ({ ...receipt, ...patch }))).rejects.toThrow(
      "receipt",
    );
  }
});
