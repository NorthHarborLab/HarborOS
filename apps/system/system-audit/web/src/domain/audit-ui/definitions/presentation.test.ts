import type { DesktopAuditRecord } from "@mistyberry/desktop-sdk";
import { describe, expect, it } from "vitest";
import { auditFieldLabels } from "./constants";
import { auditDetailEntries, displayAuditValue } from "./presentation";

describe("audit detail projection", () => {
  it("renders only fields present in the authorized projection and omits retired fields", () => {
    const record = {
      eventId: "4a96cbb7-a785-44e4-9b42-fcdf560252a2",
      operation: "configuration.edit",
      changedFields: ["name", "value"],
    } satisfies DesktopAuditRecord;
    const entries = auditDetailEntries(record);
    expect(entries.map((entry) => entry.key)).toEqual(["changedFields", "eventId", "operation"]);
    expect(entries.some((entry) => entry.key === "actorId")).toBe(false);
    expect(Object.keys(auditFieldLabels)).toHaveLength(17);
    expect(displayAuditValue(["name", "value"], "changedFields")).toBe("name、value");
  });
});
