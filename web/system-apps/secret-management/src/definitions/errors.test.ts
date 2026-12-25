import { expect, it } from "vitest";
import { secretErrorView } from "./errors";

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
