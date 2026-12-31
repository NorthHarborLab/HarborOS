import { it, expect, vi } from "vitest";
import { standings, excerpts } from "../growth";
import { deliverCard } from "../activity";
import type { MindSystemPulseDto } from "../types";
it("only offers short UTF-8 lines from approved file types", () => {
  const input = new TextEncoder().encode("one\r\n\ntwo");
  expect(excerpts("1.md", input)).toEqual(["one", "two"]);
  expect(excerpts("2.exe", input)).toEqual([]);
  expect(excerpts("3.txt", new Uint8Array([0xff]))).toEqual([]);
  expect(excerpts("4.csv", new Uint8Array(65537))).toEqual([]);
});
it("ranks within a task, excludes unavailable versions and preserves unknown costs", () => {
  const pulse = {
    availableApiModels: ["a"],
    availableCliEngines: ["codex"],
    budgetKnown: true,
    diskCount: 1,
    cliVersions: ["codex v1"],
    remainingBudgetUsd: "0",
  } as MindSystemPulseDto;
  const row = { id: "a", engine: "codex", kind: "analysis", time: 1, ms: 10, outcome: "approved" };
  const result = standings(
    [
      { ...row, version: "readonly-v1/v0/s" },
      { ...row, version: "readonly-v1/v1/s", rating: "redo" },
      { ...row, kind: "chat", engine: "api:a" },
      { ...row, kind: "chat", engine: "offline", cost: "0" },
    ],
    pulse,
  );
  expect(result.map((r) => r.eligible)).toEqual([true, false, true, false]);
  expect(result[0]).toMatchObject({ cost: null, rejected: 1, adopted: 0 });
  expect(result[2]).toMatchObject({ cost: 0, adopted: 1 });
});
it("delivers typed diagnostic and preview intents via the SDK", async () => {
  const choreograph = vi.fn().mockResolvedValue({ ok: true, rejectedAppIds: [] });
  const steps = [
    { appId: "host-logs", slot: "left", intent: { intent: "open-service-logs", search: "error" } },
    {
      appId: "host-terminal",
      slot: "top-right",
      intent: { intent: "open-local-cwd", cwd: "/var/log" },
    },
    { appId: "host-ports", slot: "bottom-right", intent: { intent: "preview-port", port: 5173 } },
  ];
  await deliverCard(
    {
      cardId: "layout",
      cardType: "diff",
      summary: "",
      title: "",
      choreographyJson: JSON.stringify({ steps }),
    },
    { desktop: { choreograph } } as unknown as Parameters<typeof deliverCard>[1],
  );
  expect(choreograph).toHaveBeenCalledWith({ steps, rollbackOnFailure: true });
});
