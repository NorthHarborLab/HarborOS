import { describe, expect, it } from "vitest";
import { scopeKey, validLimit } from "./budgets";

describe("AI 预算输入", () => {
  it("按计费口径生成范围键，保留长账号与任务标识", () => {
    expect(scopeKey("global", "", "")).toBe("global");
    expect(scopeKey("account", "", "9223372036854775807")).toBe("account:9223372036854775807");
    for (const id of ["0", "01", "9223372036854775808", "-1", "1.5"]) {
      expect(scopeKey("account", "", id)).toBe("");
    }
    expect(scopeKey("app", "mistyberry-mind", "")).toBe("app:mistyberry-mind");
    expect(scopeKey("task", "writer", "export:123")).toBe("task:writer:export:123");
    expect(scopeKey("task", "writer", "")).toBe("");
    expect(scopeKey("task", "writer", "a b")).toBe("");
    expect(scopeKey("task", "writer", "x".repeat(101))).toBe("");
  });
  it("显式零预算合法，空值、负数和无法无损保存的金额无效", () => {
    for (const value of ["0", "0.00", "0.000000001", "17.25"]) expect(validLimit(value)).toBe(true);
    for (const value of ["", "-1", "0.", "1e-5", "NaN", "0." + "1".repeat(29)])
      expect(validLimit(value)).toBe(false);
  });
});
