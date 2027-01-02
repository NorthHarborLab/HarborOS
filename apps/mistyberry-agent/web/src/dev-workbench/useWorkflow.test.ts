import { effectScope, ref } from "vue";
import { it, expect, vi } from "vitest";
import { useWorkflow } from "./useWorkflow";
import type { DesktopDevSession, DesktopDevWorkflow } from "@mistyberry/desktop-sdk";

const sessionId = "188000000000000303";
function setup(completed = 0) {
  const row: DesktopDevWorkflow = {
    sessionId,
    engine: "agy",
    model: null,
    name: "review",
    sequence: 3,
    revision: "A".repeat(64),
    steps: ["first", "second"],
    completed,
  };
  const api = {
    listWorkflows: vi.fn(async () => ["review", "other"]),
    previewWorkflow: vi.fn(async (_id: string, name: string) => ({ ...row, name })),
    runWorkflowStep: vi.fn(async () => ({ id: sessionId }) as DesktopDevSession),
  };
  const scope = effectScope(),
    locked = ref(false),
    sent = vi.fn();
  const flow = scope.run(() => useWorkflow(api, sessionId, locked, sent))!;
  return { api, flow, scope, sent, locked, row };
}
it("never starts on open and sends only the reviewed step once", async () => {
  const { api, flow, scope, locked, sent } = setup(1);
  await flow.load();
  expect(api.previewWorkflow).not.toHaveBeenCalled();
  await flow.load("review");
  expect(flow.step.value).toBe(2);
  expect(api.runWorkflowStep).not.toHaveBeenCalled();
  locked.value = true;
  await flow.submit();
  expect(api.runWorkflowStep).not.toHaveBeenCalled();
  locked.value = false;
  await Promise.all([flow.submit(), flow.submit()]);
  expect(api.runWorkflowStep).toHaveBeenCalledTimes(1);
  expect(api.runWorkflowStep).toHaveBeenCalledWith(sessionId, {
    name: "review",
    step: 2,
    expectedSequence: 3,
    revision: "A".repeat(64),
    clientRequestId: expect.stringMatching(/^[a-f0-9]{32}$/),
  });
  expect(sent).toHaveBeenCalledTimes(1);
  expect(flow.step.value).toBe(0);
  scope.stop();
});
it("requires explicit restart and drops invalid previews after a conflict", async () => {
  const { api, flow, scope } = setup(2);
  await flow.load();
  await flow.load("review");
  await flow.submit();
  expect(api.runWorkflowStep).not.toHaveBeenCalled();
  flow.restart.value = true;
  api.runWorkflowStep.mockRejectedValueOnce(new Error("stale"));
  await flow.submit();
  expect(api.runWorkflowStep).toHaveBeenCalledWith(sessionId, expect.objectContaining({ step: 1 }));
  expect(flow.preview.value).toBeUndefined();
  expect(flow.issue.value).toBeTruthy();
  await flow.submit();
  expect(api.runWorkflowStep).toHaveBeenCalledTimes(1);
  await flow.load("review");
  expect(flow.restart.value).toBe(false);
  scope.stop();
});
it("ignores preview results after selection changes or permission loss", async () => {
  const { api, flow, scope, row } = setup();
  await flow.load();
  let finish!: (preview: DesktopDevWorkflow) => void;
  api.previewWorkflow.mockImplementationOnce(
    () =>
      new Promise((resolve) => {
        finish = resolve;
      }),
  );
  const prior = flow.load("review");
  await flow.load("other");
  finish(row);
  await prior;
  expect(flow.preview.value?.name).toBe("other");
  const next = flow.load("review");
  scope.stop();
  await next;
  expect(flow.preview.value).toBeUndefined();
});
