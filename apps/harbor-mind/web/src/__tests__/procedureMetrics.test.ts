import { describe, it, expect } from "vitest";
import { groupMetrics, reportedCost, type ProcedureMetric } from "../procedureMetrics";

describe("procedure receipts", () => {
  it("keeps unreported cost distinct from a measured zero", () => {
    for (const value of [null, "", " ", "-1", "NaN", Number.NaN]) {
      expect(reportedCost(value)).toBeNull();
    }
    expect(reportedCost("0")).toBe(0);
    expect(reportedCost(0)).toBe(0);
    expect(reportedCost("0.000041")).toBe(0.000041);
  });

  it("separates versions, paths and procedure identities without mutating receipts", () => {
    const receipt: ProcedureMetric = {
      procedureId: "one",
      version: 1,
      engine: "codex",
      dependency: "test",
      path: "manual",
      samples: 1,
      approved: 1,
      rework: 0,
      failed: 0,
      elapsedMs: 300,
      tokens: null,
      costUsd: null,
    };
    const rows: ProcedureMetric[] = [
      receipt,
      { ...receipt, procedureId: "two" },
      { ...receipt, version: 2, path: "compare" },
      { ...receipt, version: 2 },
    ];
    const groups = groupMetrics(rows);
    expect(groups.get("one")).toEqual([rows[3], rows[2], rows[0]]);
    expect(groups.get("two")).toEqual([rows[1]]);
    expect(rows[0]).toEqual(receipt);
  });
});
