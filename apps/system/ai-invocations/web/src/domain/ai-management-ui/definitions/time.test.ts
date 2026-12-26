import { describe, expect, it } from "vitest";
import { formatChinaTime, formatChinaTimeCompact } from "./time";
describe("formatChinaTime", () => {
  it("formats UTC values in Asia/Shanghai", () => {
    expect(formatChinaTime("2026-10-07T00:01:02Z")).toBe("2026-10-07 08:01:02 北京时间");
  });
  it("omits the repeated timezone label in compact table cells", () => {
    expect(formatChinaTimeCompact("2026-10-07T00:01:02Z")).toBe("2026-10-07 08:01:02");
  });
  it("uses a stable placeholder for empty and invalid values", () => {
    expect(formatChinaTime(null)).toBe("—");
    expect(formatChinaTime("")).toBe("—");
    expect(formatChinaTime("invalid")).toBe("—");
  });
});
