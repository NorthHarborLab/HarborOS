import { describe, expect, it } from "vitest";
import {
  createSessionStateDictionaries,
  cropGeometry,
  formatLinuxUidGid,
  personalDetailsError,
  policySnapshot,
  resolveSudoViewState,
} from "./definitions";

describe("personalCenter definitions", () => {
  it("clamps avatar crop pan and handles 90-degree rotation", () => {
    const base = cropGeometry(800, 400, { rotation: 0, zoom: 1, x: 999, y: 999 });
    expect(base.x).toBeGreaterThan(0);
    expect(base.y).toBe(0);

    const rotated = cropGeometry(800, 400, { rotation: 90, zoom: 1, x: 999, y: 999 });
    expect(rotated.x).toBe(0);
    expect(rotated.y).toBeGreaterThan(0);

    const zoomed = cropGeometry(400, 400, { rotation: 0, zoom: 10, x: 0, y: 0 });
    expect(zoomed.scale).toBeCloseTo((288 / 400) * 4);
  });

  it("validates personal details fields in zh-CN and en-US", () => {
    expect(
      personalDetailsError(
        { displayName: "Hope", email: "hope@example.com", phoneNumber: "+8613800138000", birthday: "2000-01-01" },
        "zh-CN",
        "2026-12-25",
      ),
    ).toBe("");
    expect(
      personalDetailsError(
        { displayName: " ", email: "", phoneNumber: "", birthday: "" },
        "en-US",
        "2026-12-25",
      ),
    ).toMatch(/Display name/);
    expect(
      personalDetailsError(
        { displayName: "Hope", email: "bad-email", phoneNumber: "", birthday: "" },
        "zh-CN",
        "2026-12-25",
      ),
    ).toMatch(/电子邮箱/);
    expect(
      personalDetailsError(
        { displayName: "Hope", email: "", phoneNumber: "123", birthday: "" },
        "en-US",
        "2026-12-25",
      ),
    ).toMatch(/Phone/);
    expect(
      personalDetailsError(
        { displayName: "Hope", email: "", phoneNumber: "", birthday: "2027-01-01" },
        "zh-CN",
        "2026-12-25",
      ),
    ).toMatch(/生日/);
  });

  it("fills default 3 notification policy levels when backend returns empty array", () => {
    expect(policySnapshot([])).toEqual([
      { level: "info", inboxEnabled: true, telegramEnabled: false, emailEnabled: false },
      { level: "warning", inboxEnabled: true, telegramEnabled: false, emailEnabled: false },
      { level: "critical", inboxEnabled: true, telegramEnabled: false, emailEnabled: false },
    ]);

    expect(
      policySnapshot([
        { level: "warning", inboxEnabled: false, telegramEnabled: true, emailEnabled: true },
      ]),
    ).toEqual([
      { level: "info", inboxEnabled: true, telegramEnabled: false, emailEnabled: false },
      { level: "warning", inboxEnabled: false, telegramEnabled: true, emailEnabled: true },
      { level: "critical", inboxEnabled: true, telegramEnabled: false, emailEnabled: false },
    ]);
  });

  it("formats Linux UID/GID and sudo remaining countdown", () => {
    expect(formatLinuxUidGid({ linuxUid: 1000, linuxGid: 1000 })).toBe("1000 / 1000");
    expect(formatLinuxUidGid({ linuxUid: undefined })).toBe("—");

    const now = Date.parse("2026-12-25T10:00:00.000Z");
    const active = resolveSudoViewState(
      { allowSudo: true, isSuperAdmin: true, sudoElevated: true, sudoElevatedUntil: "2026-12-25T10:05:09.000Z" },
      null,
      now,
    );
    expect(active).toEqual({
      allowSudo: true,
      isSuperAdmin: true,
      elevated: true,
      remainingLabel: "05:09",
    });

    const expired = resolveSudoViewState(
      { allowSudo: true, isSuperAdmin: true, sudoElevated: true, sudoElevatedUntil: "2026-12-25T09:59:59.000Z" },
      null,
      now,
    );
    expect(expired.elevated).toBe(false);
    expect(expired.remainingLabel).toBe("");
  });

  it("provides localized session state enum dictionary", async () => {
    const zh = await createSessionStateDictionaries("zh-CN").get("enum.identity-session-state");
    expect(zh.items.map((i) => i.label)).toEqual(["当前会话", "有效", "已撤销"]);

    const en = await createSessionStateDictionaries("en-US").get("enum.identity-session-state");
    expect(en.items.map((i) => i.label)).toEqual(["Current", "Active", "Revoked"]);
  });
});
