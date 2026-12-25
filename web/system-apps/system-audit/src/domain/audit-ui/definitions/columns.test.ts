import { describe, expect, it } from "vitest";
import { auditColumns } from "./columns";

describe("audit columns", () => {
  it("omits protected columns and detail actions when fields are absent", () => {
    const columns = auditColumns(new Set(["operation"]));
    expect(columns.map((column) => column.field)).toEqual(["operation"]);
    expect(columns.some((column) => column.slots?.default === "actions")).toBe(false);
  });

  it("uses the authorized event id for its column and detail action", () => {
    const columns = auditColumns(new Set(["eventId"]));
    expect(columns.map((column) => column.slots?.default)).toEqual(["eventId", "actions"]);
  });
});
