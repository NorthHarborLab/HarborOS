import { setDesktopLocale } from "@mistyberry/desktop-sdk";
import { afterEach, describe, expect, it } from "vitest";
import { errorMessage } from "./api";

afterEach(() => {
  setDesktopLocale("zh-CN");
});

describe("audit export errors", () => {
  it("guides users to regenerate after authorization conflicts", () => {
    const error = Object.assign(new Error("导出授权已变化"), { status: 409 });
    expect(errorMessage(error)).toContain("按当前权限重新生成导出");
  });

  it("guides users to regenerate expired exports", () => {
    const error = Object.assign(new Error("导出已过期"), { status: 410 });
    expect(errorMessage(error)).toContain("请重新生成");
  });

  it("formats localized en-US conflict and expiration messages", () => {
    setDesktopLocale("en-US");
    const conflict = Object.assign(new Error("Scope changed"), { status: 409 });
    expect(errorMessage(conflict)).toContain("regenerate the export with current grants");
    const expired = Object.assign(new Error("Expired"), { status: 410 });
    expect(errorMessage(expired)).toContain("Export has expired");
  });
});
