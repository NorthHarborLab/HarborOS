import { describe, expect, it } from "vitest";
import { parsePreferences } from "./api";
import { accentForeground } from "@desktop/ui/theme";

const basePreferences = {
  wallpaperId: "aurora",
  backgroundColor: "#12243b",
  shortcutAppIds: [],
  version: 1,
};
describe("theme preferences", () => {
  it("normalizes a valid custom color and uses defaults for omitted optional fields", () => {
    expect(parsePreferences(basePreferences)).toMatchObject({
      themeMode: "light",
      accentColor: "#0067c0",
      timeZone: "Asia/Shanghai",
    });
    expect(
      parsePreferences({
        ...basePreferences,
        themeMode: "system",
        accentColor: "#AB12CD",
        timeZoneId: "America/New_York",
      }),
    ).toMatchObject({
      themeMode: "system",
      accentColor: "#ab12cd",
      timeZone: "America/New_York",
    });
  });
  it.each([
    { themeMode: "auto" },
    { themeMode: ["dark"] },
    { accentColor: "red" },
    { accentColor: "#fff;background:url(https://example.test)" },
    { accentColor: 123 },
    { timeZoneId: "Mars/Olympus" },
    { timeZoneId: "" },
    { timeZoneId: 42 },
  ])("rejects malformed stored theme values: %j", (value) => {
    expect(() => parsePreferences({ ...basePreferences, ...value })).toThrow("桌面偏好字段无效");
  });
  it("keeps foreground text legible on both very light and very dark custom colors", () => {
    expect(accentForeground("#ffeeaa")).toBe("#000000");
    expect(accentForeground("#ffffff")).toBe("#000000");
    expect(accentForeground("#000000")).toBe("#ffffff");
    expect(accentForeground("#7c3aed")).toBe("#ffffff");
  });
});
