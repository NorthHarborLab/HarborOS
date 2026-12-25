import { describe, expect, it } from "vitest";
import { quotaWindowName } from "./quotaWindow";
describe("对话额度窗口", () => {
  it.each([
    ["7.00:00:00", "7 天"],
    ["05:00:00", "5 小时"],
    ["1.02:30:00", "1 天 2 小时 30 分钟"],
    ["00:45:00", "45 分钟"],
    ["团队额度", "团队额度"],
  ])("格式化 %s", (raw, label) => {
    expect(quotaWindowName(raw, true)).toBe(label);
  });
  it("保留其他引擎的原始名称", () => expect(quotaWindowName("primary", false)).toBe("primary"));
});
