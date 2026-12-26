import type { AuditExportRow } from "./types";
import { describe, expect, it } from "vitest";
import { retainCurrentExports } from "./exports";

function auditExport(index: number, expiresAt: string): AuditExportRow {
  return {
    createdAt: "2026-10-06T00:00:00Z",
    expiresAt,
    id: `export-${index}`,
    rowCount: index,
    status: "succeeded",
    progress: 100,
    attemptCount: 1,
    cancellationRequested: false,
    errorCode: null,
    errorMessage: null,
  };
}

describe("audit export history", () => {
  it("drops expired entries and keeps at most one hundred current exports", () => {
    const current = Array.from({ length: 105 }, (_, index) =>
      auditExport(index, "2026-10-07T00:00:00Z"),
    );
    current.splice(3, 0, auditExport(999, "2026-10-05T00:00:00Z"));
    const result = retainCurrentExports(current, Date.parse("2026-10-06T00:00:00Z"));
    expect(result).toHaveLength(100);
    expect(result.some((item) => item.id === "export-999")).toBe(false);
    expect(result[0]?.id).toBe("export-0");
  });
});
