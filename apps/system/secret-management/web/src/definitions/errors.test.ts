import { setDesktopLocale } from "@mistyberry/desktop-sdk";
import { afterEach, expect, it } from "vitest";
import { secretErrorView } from "./errors";

afterEach(() => {
  setDesktopLocale("zh-CN");
});

it("distinguishes unavailable MFA from a version conflict and clears plaintext state", () => {
  expect(secretErrorView({ status: 409, code: "mfa_unavailable" })).toEqual({
    clearSensitive: true,
    message: "当前账号没有可用的 MFA，请先在个人中心完成绑定或恢复 MFA。",
  });
  expect(secretErrorView({ status: 409, code: "secret_version_conflict" })).toMatchObject({
    clearSensitive: false,
    message: expect.stringContaining("版本已变化"),
  });
});

it("returns localized en-US error messages when locale is switched", () => {
  setDesktopLocale("en-US");
  expect(secretErrorView({ status: 409, code: "mfa_unavailable" })).toEqual({
    clearSensitive: true,
    message: "MFA is unavailable for this account. Configure or recover MFA in your profile first.",
  });
  expect(secretErrorView({ code: "usb_key_required" })).toEqual({
    clearSensitive: false,
    message: "Insert and unlock the bound Portable USB Key (no password downgrade).",
  });
});
