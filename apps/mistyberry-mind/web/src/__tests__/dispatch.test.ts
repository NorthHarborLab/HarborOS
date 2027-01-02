import { expect, it, vi } from "vitest";
import { decompose, openDelivery, recommend } from "../dispatch";
import type { MindSystemPulseDto } from "../types";

it("keeps dependency order in a bounded editable draft", () => {
  expect(decompose("列出缺口，然后测试；最后复核", "A", "B")).toBe("列出缺口\n测试\n复核");
  expect(decompose("goal", "A ", "B ")).toBe("A goal\ngoal\nB goal");
  expect(decompose("one then two", "", "")).toBe("one\ntwo");
  for (const goal of ["  ", "1;2;3;4;5", "x".repeat(1025)]) {
    expect(decompose(goal, "", "")).toBeNull();
  }
});

it("samples matching live executors and penalizes confirmed rework and comparable cost", () => {
  const pulse = {
    cpuPercent: 1,
    memoryAvailableMb: 1024,
    globalSpentTodayUsd: "0",
    remainingBudgetUsd: "0",
    collectedAtMs: 1,
    presenceState: "active",
    availableApiModels: [],
    availableCliEngines: ["codex", "cursor"],
    cliVersions: ["codex v1", "cursor v1"],
    budgetKnown: true,
    diskCount: 1,
  } as MindSystemPulseDto;
  const a = {
    id: "a",
    engine: "codex",
    executor: "codex v1",
    time: 1,
    ms: 10,
    kind: "analysis",
    outcome: "approved",
    cost: "0.2",
  };
  const b = { ...a, id: "b", engine: "cursor", executor: "cursor v1", cost: "0.1" };
  const random = () => 0.5;
  expect(recommend("review", { pulse, tasks: [a, b] }, random)?.engine).toBe("cursor");
  expect(
    recommend("review", { pulse, tasks: [a, { ...b, attribution: "rework" }] }, random)?.engine,
  ).toBe("codex");
  expect(
    recommend("review", { pulse, tasks: [a, { ...b, cost: undefined }] }, random)?.engine,
  ).toBe("codex");
  expect(recommend("review", { pulse, tasks: [{ ...a, executor: "codex v0" }] })).toBeUndefined();
  expect(
    recommend("review", {
      pulse: { ...pulse, cliVersions: ["codex —"] },
      tasks: [{ ...a, executor: "codex —" }],
    }),
  ).toBeUndefined();
  expect(recommend("检查依赖", { pulse, tasks: [a] })).toBeUndefined();
  expect(
    recommend("review", { pulse: { ...pulse, budgetKnown: false }, tasks: [a] }),
  ).toBeUndefined();
});

it("passes only opaque references, opts into rollback and surfaces rejections", async () => {
  const choreograph = vi.fn().mockResolvedValue({ ok: true, rejectedAppIds: [] });
  const client = { desktop: { choreograph } } as unknown as Parameters<typeof openDelivery>[0];
  const plan = {
    workspace: "ws",
    task: "dsp_abc",
    operation: "a".repeat(32),
    stage: "completed",
    summary: "secret",
  };
  await openDelivery(client, plan, 5173);
  expect(choreograph).toHaveBeenCalledWith({
    rollbackOnFailure: true,
    steps: [
      { appId: "mistyberry-code", slot: "left", focus: false, params: { mindWorkspace: "ws" } },
      {
        appId: "mistyberry-agent",
        slot: "top-right",
        focus: true,
        params: { mindWorkspace: "ws", mindTask: plan.task, mindOperation: plan.operation },
      },
      {
        appId: "host-ports",
        slot: "bottom-right",
        focus: false,
        intent: { intent: "preview-port", port: 5173 },
      },
    ],
  });
  for (const port of [22, 65536, NaN, 1024.5])
    await expect(openDelivery(client, plan, port)).rejects.toThrow();
  await expect(openDelivery(client, { ...plan, stage: "review" })).rejects.toThrow();
  expect(choreograph).toHaveBeenCalledTimes(1);
  choreograph.mockResolvedValue({ ok: false, rejectedAppIds: ["mistyberry-agent"] });
  await expect(openDelivery(client, plan)).rejects.toThrow("layout_failed");
});
