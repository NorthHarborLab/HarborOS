import { describe, expect, it } from "vitest";
import { formatBytes, formatCountdownMmSs, formatDurationSeconds } from "./formatters";

describe("formatters", () => {
  it("formats bytes using binary units", () => {
    expect(formatBytes(null)).toBe("—");
    expect(formatBytes(-1)).toBe("—");
    expect(formatBytes(0)).toBe("0 B");
    expect(formatBytes(512)).toBe("512 B");
    expect(formatBytes(1024)).toBe("1 KiB");
    expect(formatBytes(1536)).toBe("1.5 KiB");
    expect(formatBytes(1024 * 1024 * 2.5)).toBe("2.5 MiB");
    expect(formatBytes(1024 * 1024 * 120)).toBe("120 MiB");
  });

  it("formats countdown mm:ss safely", () => {
    expect(formatCountdownMmSs(undefined)).toBe("00:00");
    expect(formatCountdownMmSs(-5)).toBe("00:00");
    expect(formatCountdownMmSs(0)).toBe("00:00");
    expect(formatCountdownMmSs(65)).toBe("01:05");
    expect(formatCountdownMmSs(600)).toBe("10:00");
  });

  it("formats durations in readable Chinese", () => {
    expect(formatDurationSeconds(null)).toBe("—");
    expect(formatDurationSeconds(0)).toBe("0 秒");
    expect(formatDurationSeconds(45)).toBe("45 秒");
    expect(formatDurationSeconds(300)).toBe("5 分钟");
    expect(formatDurationSeconds(7200)).toBe("2 小时");
    expect(formatDurationSeconds(86400)).toBe("1 天");
  });
});
