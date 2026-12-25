import { describe, expect, it } from "vitest";
import {
  formatLinuxUidGid,
  formatTelegramAccount,
  formatSudoRemainingSeconds,
  hasLinuxHostIdentity,
  isLinuxRootUid,
  personalDetailsError,
  resolveSudoViewState,
} from "./personalDetails";

describe("optional personal details", () => {
  const original = {
    displayName: "本人",
    email: "",
    phoneNumber: "",
    birthday: "",
  };
  it("formats Telegram names and falls back to binding status", () => {
    expect(formatTelegramAccount({})).toBe("未绑定");
    expect(formatTelegramAccount({ telegramBound: true })).toBe("已绑定");
    expect(formatTelegramAccount({ telegramDisplayName: "Alice" })).toBe("Alice");
    expect(formatTelegramAccount({ telegramUsername: "alice_tg" })).toBe("@alice_tg");
    expect(formatTelegramAccount({ telegramUsername: "alice", telegramDisplayName: "alice" })).toBe(
      "@alice",
    );
    expect(
      formatTelegramAccount({ telegramUsername: "alice_tg", telegramDisplayName: " Alice " }),
    ).toBe("Alice (@alice_tg)");
  });
  it("checks optional email", () => {
    expect(personalDetailsError({ ...original, email: "me@example.org" })).toBe("");
    for (const email of ["invalid", "ab@c@d.org", "a".repeat(250) + "@b.co"])
      expect(personalDetailsError({ ...original, email })).toContain("邮箱");
  });
  it("accepts optional omissions and valid international numbers", () => {
    expect(personalDetailsError(original)).toBe("");
    expect(
      personalDetailsError(
        { ...original, phoneNumber: "+8613800138000", birthday: "2000-02-29" },
        "2026-10-15",
      ),
    ).toBe("");
  });
  it("rejects malformed numbers, invalid calendar dates and future birthdays", () => {
    for (const phoneNumber of ["138-0013-8000", "123456", "+1234567890123456"])
      expect(personalDetailsError({ ...original, phoneNumber })).not.toBe("");
    for (const birthday of ["2001-02-29", "2026-10-16", "2026-13-01"])
      expect(personalDetailsError({ ...original, birthday }, "2026-10-15")).not.toBe("");
  });
  it("validates a trimmed display name and its maximum length", () => {
    expect(personalDetailsError({ ...original, displayName: "  " })).not.toBe("");
    expect(personalDetailsError({ ...original, displayName: "名".repeat(101) })).not.toBe("");
  });
});

describe("Linux host identity and Sudo session helpers", () => {
  it("formats Linux UID / GID and detects root (UID 0) vs unbound records", () => {
    expect(hasLinuxHostIdentity({ linuxUid: 1000 })).toBe(true);
    expect(hasLinuxHostIdentity({ linuxUid: 0 })).toBe(true);
    expect(hasLinuxHostIdentity({ linuxUid: -1 })).toBe(false);
    expect(hasLinuxHostIdentity({})).toBe(false);

    expect(formatLinuxUidGid({ linuxUid: 1000, linuxGid: 1000 })).toBe("1000 / 1000");
    expect(formatLinuxUidGid({ linuxUid: 0, linuxGid: 0 })).toBe("0 / 0");
    expect(formatLinuxUidGid({})).toBe("—");

    expect(isLinuxRootUid(0)).toBe(true);
    expect(isLinuxRootUid(1000)).toBe(false);
  });

  it("derives live Sudo elevation status and tabular countdown", () => {
    const now = Date.parse("2026-12-19T06:00:00Z");
    const active = resolveSudoViewState(
      {
        allowSudo: true,
        isSuperAdmin: true,
        sudoElevated: false,
      },
      {
        allowSudo: true,
        isSuperAdmin: true,
        elevated: true,
        elevatedUntil: "2026-12-19T06:14:05Z",
        remainingSeconds: 845,
        requireMfa: false,
        hostAgentConnected: true,
      },
      now,
    );
    expect(active).toEqual({
      allowSudo: true,
      isSuperAdmin: true,
      elevated: true,
      remainingLabel: "14:05",
    });

    const expired = resolveSudoViewState(
      {
        allowSudo: true,
        isSuperAdmin: false,
        sudoElevated: true,
        sudoElevatedUntil: "2026-12-19T05:59:59Z",
      },
      null,
      now,
    );
    expect(expired).toEqual({
      allowSudo: true,
      isSuperAdmin: false,
      elevated: false,
      remainingLabel: "",
    });
    expect(formatSudoRemainingSeconds(65)).toBe("01:05");
  });
});
