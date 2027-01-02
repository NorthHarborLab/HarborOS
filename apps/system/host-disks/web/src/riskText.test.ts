import { afterEach, expect, it } from "vitest";
import { setDesktopLocale, setDesktopTimeZone } from "@mistyberry/desktop-sdk";
import { formatDiskTime, riskText } from "./riskText";

afterEach(() => {
  setDesktopLocale();
  setDesktopTimeZone();
});

it("switches confirmation and warning text with the desktop language", () => {
  expect(riskText("execute")).toBe("确认执行");
  setDesktopLocale("en-US");
  expect(riskText("execute")).toBe("Confirm and run");
  expect(riskText("irreversible")).toContain("irreversible");
});

it("uses the desktop time zone at a year boundary and handles invalid input", () => {
  setDesktopLocale("en-US");
  const utc = "2026-12-31T18:30:00Z";
  setDesktopTimeZone("Asia/Shanghai");
  expect(formatDiskTime(utc)).toContain("2027");
  setDesktopTimeZone("America/New_York");
  expect(formatDiskTime(utc)).toContain("2026");
  expect(formatDiskTime("invalid")).toBe("—");
});
