import { describe, expect, it } from "vitest";
import { emptyAuditFilters, toAuditFilters } from "./filters";

describe("audit filters", () => {
  it("trims text and converts local dates to UTC", () => {
    const filters = emptyAuditFilters();
    filters.from = "2026-10-06T08:30";
    filters.operation = "  identity.login  ";
    filters.outcome = "Succeeded";
    const result = toAuditFilters(filters);
    expect(result.from).toBe("2026-10-06T00:30:00.000Z");
    expect(result.operation).toBe("identity.login");
    expect(result.outcome).toBe("Succeeded");
  });

  it("rejects reversed time ranges", () => {
    const filters = emptyAuditFilters();
    filters.from = "2026-10-06T09:00";
    filters.to = "2026-10-06T08:00";
    expect(() => toAuditFilters(filters)).toThrow("结束时间必须晚于开始时间");
  });
});
