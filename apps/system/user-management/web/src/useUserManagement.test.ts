import { readdirSync, readFileSync } from "node:fs";
import { dirname, extname, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { desktopLocale, setDesktopLocale, useAppFeedback } from "@mistyberry/desktop-sdk";
import { describe, expect, it, vi } from "vitest";
import { POSIX_USERNAME_PATTERN } from "./definitions/constants";
import { formatUidGid, isRootAccount } from "./definitions/format";
import type { PersonDraft } from "./definitions/types";
import { t } from "./i18n";
import { buildChangedInput, buildCreateInput } from "./useUserManagement";

const draft = (): PersonDraft => ({
  username: "operator",
  displayName: "操作员",
  email: "operator@example.test",
  phoneNumber: "",
  birthday: "",
  roleIds: ["role-a"],
  isActive: true,
  allowMultipleSessions: false,
  maxSessions: 5,
  loginShell: "/bin/bash",
  homeDirectory: "",
  isSuperAdmin: false,
  allowSudo: false,
});

describe("user mutation projection", () => {
  it("preserves optional values and submits explicit clears only with field permission", () => {
    const initial = { ...draft(), phoneNumber: "+8613800138000", birthday: "2000-02-29" };
    expect(buildCreateInput(initial, ["phoneNumber", "birthday"])).toEqual({
      username: "operator",
      phoneNumber: "+8613800138000",
      birthday: "2000-02-29",
    });
    expect(
      buildChangedInput({ ...initial, phoneNumber: " ", birthday: "" }, initial, [
        "phoneNumber",
        "birthday",
      ]),
    ).toEqual({ phoneNumber: null, birthday: null });
    expect(
      buildChangedInput({ ...initial, phoneNumber: " ", birthday: "" }, initial, ["displayName"]),
    ).toEqual({});
  });

  it("always submits username but omits create fields outside authoritative metadata", () => {
    expect(buildCreateInput(draft(), ["displayName", "roleIds"])).toEqual({
      username: "operator",
      displayName: "操作员",
      roleIds: ["role-a"],
    });
  });

  it("omits blank optional values so server defaults remain authoritative", () => {
    expect(
      buildCreateInput(
        {
          ...draft(),
          displayName: " ",
          email: "",
          roleIds: [],
        },
        ["displayName", "email", "roleIds", "allowMultipleSessions", "maxSessions"],
      ),
    ).toEqual({ username: "operator" });
  });

  it("submits only changed editable fields on update", () => {
    const initial = draft();
    const changed = {
      ...draft(),
      displayName: "新名称",
      email: "new@example.test",
      maxSessions: 8,
    };
    expect(buildChangedInput(changed, initial, ["displayName", "maxSessions"])).toEqual({
      displayName: "新名称",
      maxSessions: 8,
    });
  });

  it("normalizes editable blank email to null", () => {
    const initial = draft();
    expect(buildChangedInput({ ...initial, email: "  " }, initial, ["email"])).toEqual({
      email: null,
    });
  });

  it("projects Linux host fields and blocks privilege escalation for non-SuperAdmins", () => {
    const candidate: PersonDraft = {
      ...draft(),
      loginShell: "/usr/bin/zsh",
      homeDirectory: "/home/operator",
      isSuperAdmin: true,
      allowSudo: true,
    };
    const allLinuxFields = ["loginShell", "homeDirectory", "isSuperAdmin", "allowSudo"];

    expect(buildCreateInput(candidate, allLinuxFields, true)).toEqual({
      username: "operator",
      loginShell: "/usr/bin/zsh",
      homeDirectory: "/home/operator",
      isSuperAdmin: true,
      allowSudo: true,
    });

    expect(buildCreateInput(candidate, allLinuxFields, false)).toEqual({
      username: "operator",
      loginShell: "/usr/bin/zsh",
      homeDirectory: "/home/operator",
    });

    const initial = draft();
    expect(buildChangedInput(candidate, initial, allLinuxFields, true)).toEqual({
      loginShell: "/usr/bin/zsh",
      homeDirectory: "/home/operator",
      isSuperAdmin: true,
      allowSudo: true,
    });
    expect(buildChangedInput(candidate, initial, allLinuxFields, false)).toEqual({
      loginShell: "/usr/bin/zsh",
      homeDirectory: "/home/operator",
    });
  });

  it("formats Linux UID:GID, root badges, and validates POSIX usernames", () => {
    expect(formatUidGid({ linuxUid: 1000, linuxGid: 1000 })).toBe("1000:1000");
    expect(formatUidGid({ linuxUid: 0, linuxGid: 0 })).toBe("0:0");
    expect(formatUidGid({})).toBe("无查看权限");
    expect(isRootAccount({ linuxUid: 0 })).toBe(true);
    expect(isRootAccount({ linuxUid: 1000, isRoot: false })).toBe(false);
    expect(POSIX_USERNAME_PATTERN.test("hope_01")).toBe(true);
    expect(POSIX_USERNAME_PATTERN.test("RootUser")).toBe(false);
    expect(POSIX_USERNAME_PATTERN.test("1bad")).toBe(false);
  });

  it("integrates SDK 1.2.0 useAppFeedback, bilingual translations, and zero in-page banners/toasts", async () => {
    const tipSuccess = vi.fn().mockResolvedValue(undefined);
    const tipError = vi.fn().mockResolvedValue(undefined);
    const feedback = useAppFeedback({
      tip: {
        show: vi.fn(),
        info: vi.fn(),
        success: tipSuccess,
        warning: vi.fn(),
        error: tipError,
        failed: vi.fn(),
      },
      message: {
        show: vi.fn(),
        info: vi.fn(),
        success: vi.fn(),
        warning: vi.fn(),
        error: vi.fn(),
        failed: vi.fn(),
        question: vi.fn(),
        confirm: vi.fn(),
      },
    });
    await feedback.tip.success(t("userCreated"));
    await feedback.notifyError(new Error("permission denied"), t("operationFailedFallback"));
    expect(tipSuccess).toHaveBeenCalledWith("用户已创建");
    expect(tipError).toHaveBeenCalledWith("permission denied");

    const prevLocale = desktopLocale.value;
    try {
      setDesktopLocale("en-US");
      expect(t("createUser")).toBe("New user");
      expect(formatUidGid({})).toBe("No view permission");
      setDesktopLocale("zh-CN");
      expect(t("createUser")).toBe("新建用户");
      expect(formatUidGid({})).toBe("无查看权限");
    } finally {
      setDesktopLocale(prevLocale);
    }

    const srcRoot = dirname(fileURLToPath(import.meta.url));
    const collect = (dir: string): string[] => {
      const acc: string[] = [];
      for (const entry of readdirSync(dir, { withFileTypes: true })) {
        const full = resolve(dir, entry.name);
        if (entry.isDirectory()) acc.push(...collect(full));
        else if (
          [".vue", ".ts", ".css"].includes(extname(entry.name)) &&
          !full.endsWith(".test.ts")
        ) {
          acc.push(full);
        }
      }
      return acc;
    };
    for (const file of collect(srcRoot)) {
      const content = readFileSync(file, "utf8");
      expect(
        /\b(?:FeedbackToast|useToastFeedback)\b|window\.(?:alert|confirm)\s*\(|crypto\.randomUUID|navigator\.clipboard|<h1[\s>]|#[0-9a-fA-F]{3,8}\b/.test(
          content,
        ),
        `Compliance violation in ${file}`,
      ).toBe(false);
    }
  });
});
