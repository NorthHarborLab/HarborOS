import { describe, expect, it } from "vitest";
import { checkShareView, createShareSubmission, validShareAccount } from "./shares";

const ref = {
  sessionId: "200000000000003",
  startSequence: 1,
  endSequence: 2,
  offset: 3,
  length: 7,
  revision: "A".repeat(64),
};
const row = {
  shareId: "200000000000001",
  ownerAccountId: "200000000000002",
  recipientAccountId: "200000000000004",
  expiresAt: "2030-05-07T12:00:00.0000000+00:00",
};
describe("direct shares", () => {
  it("keeps exact recipient identifiers and rejects an out of range account", () => {
    expect(validShareAccount("9223372036854775807")).toBe(true);
    for (const id of [
      "0",
      "01",
      "-1",
      "+2",
      " 12",
      "1.0",
      "10e2",
      "９",
      "9223372036854775808",
      "12\n",
    ])
      expect(validShareAccount(id)).toBe(false);
  });
  it("retries the same decision without carrying original text or extending a grant", () => {
    const prepare = createShareSubmission(ref);
    const request = prepare(row.recipientAccountId, 15);
    expect(request.requestId).toMatch(/^[0-9a-f]{32}$/u);
    expect(prepare(row.recipientAccountId, 15)).toBe(request);
    const later = prepare(row.recipientAccountId, 60);
    expect(later.requestId).not.toBe(request.requestId);
    expect(prepare(row.ownerAccountId, 60).requestId).not.toBe(later.requestId);
    expect(() => prepare("12.4", 15)).toThrow();
  });
  it("clears the visible original at the earlier of expiry and one minute", () => {
    const end = Date.parse(row.expiresAt);
    expect(checkShareView(row, row, end - 500)).toBe(500);
    expect(checkShareView(row, row, end - 100000)).toBe(60000);
    expect(() => checkShareView(row, row, end)).toThrow();
    for (const field of Object.keys(row))
      expect(() => checkShareView(row, { ...row, [field]: "other" }, end - 2000)).toThrow();
  });
});
