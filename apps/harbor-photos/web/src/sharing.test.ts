import { describe, expect, it } from "vitest";
import { daysUntil, shareDefaults, sharePermission } from "./sharing";

describe("share settings", () => {
  it("starts with sanitized previews and never upgrades an explicit preview-only policy", () => {
    expect(shareDefaults()).toEqual({ role: "viewer", expires: 0, download: false });
    expect(sharePermission({})).toEqual(shareDefaults());
    expect(sharePermission({ download: false }).download).toBe(false);
    expect(sharePermission({ role: "commenter", expires: 12, download: true })).toEqual({
      role: "commenter",
      expires: 12,
      download: true,
    });
  });
  it("retains exact expiration while editing another setting", () => {
    const now = Date.now();
    const expires = daysUntil(7);
    expect(expires).toBeGreaterThanOrEqual(now + 7 * 86400000);
    expect(sharePermission({ expires }).expires).toBe(expires);
    expect(daysUntil(0)).toBe(0);
  });
});
