import { afterEach, describe, expect, it } from "vitest";
import {
  buildCronForDaily,
  buildCronForInterval,
  buildCronForMonthDay,
  buildCronFromWeekDays,
  describeCronExpression,
  getCronPresets,
  getNextCronOccurrences,
  normalizeToQuartzCron,
  validateCronExpression,
} from "./cron";
import { DEFAULT_DESKTOP_TIME_ZONE, setDesktopTimeZone } from "./dateTime";

import { setDesktopLocale } from "./locale";

it("localizes Cron field errors, previews and presets without changing schedules", () => {
  setDesktopLocale("en-US");
  expect(validateCronExpression("0 0 2 ? * ?").error).toContain("cannot both");
  expect(validateCronExpression("0 61 2 * * ?").error).toContain("Minutes");
  expect(describeCronExpression("0 0 2 * * ?")).toContain("Daily");
  expect(getCronPresets("quartz")[0]?.label).toBe("Every 5 minutes");
});

afterEach(() => {
  setDesktopLocale();
  setDesktopTimeZone(DEFAULT_DESKTOP_TIME_ZONE);
});

describe("cron utilities", () => {
  it("normalizes 5-part Unix expressions to Quartz 6-part format", () => {
    expect(normalizeToQuartzCron("0 2 * * *")).toBe("0 0 2 * * ?");
    expect(normalizeToQuartzCron("30 8 1 * *")).toBe("0 30 8 1 * ?");
    expect(normalizeToQuartzCron("15 9 * * 1-5")).toBe("0 15 9 ? * 1-5");
    expect(normalizeToQuartzCron("0 0 2 * * ?")).toBe("0 0 2 * * ?");
  });

  it("validates quartz and unix-5-6 dialects accurately", () => {
    expect(validateCronExpression("0 0 2 * * ?").valid).toBe(true);
    expect(validateCronExpression("0 2 * * *").valid).toBe(true);
    expect(validateCronExpression("0 0 2 ? * MON-FRI").valid).toBe(true);
    expect(validateCronExpression("0 0 2 ? * ?").valid).toBe(false);
    expect(validateCronExpression("0 61 2 * * ?").valid).toBe(false);

    expect(validateCronExpression("0 3 * * *", { dialect: "unix-5-6" }).valid).toBe(true);
    expect(validateCronExpression("0 */15 * * * *", { dialect: "unix-5-6" }).valid).toBe(true);
    expect(validateCronExpression("0 0 3 * * ?", { dialect: "unix-5-6" }).valid).toBe(false);
    expect(validateCronExpression("0 3 * * 1 2026", { dialect: "unix-5-6" }).valid).toBe(false);
  });

  it("describes common expressions in Chinese", () => {
    expect(describeCronExpression("0 */15 * * * ?")).toBe("每 15 分钟执行一次");
    expect(describeCronExpression("0 0 * * * ?")).toBe("每小时整点执行一次");
    expect(describeCronExpression("0 30 2 * * ?")).toBe("每天 02:30 执行");
    expect(describeCronExpression("0 0 3 ? * MON,WED,FRI")).toBe("每周一、周三、周五 03:00 执行");
    expect(describeCronExpression("0 0 3 1 * ?")).toBe("每月 1 日 03:00 执行");
    expect(describeCronExpression("0 3 * * *", { dialect: "unix-5-6" })).toBe("每天 03:00 执行");
  });

  it("computes next occurrences respecting execution timezone", () => {
    const after = "2026-10-10T01:00:00Z"; // 2026-10-10 09:00 Asia/Shanghai
    const shanghaiRuns = getNextCronOccurrences("0 0 10 * * ?", {
      timeZone: "Asia/Shanghai",
      count: 2,
      after,
    });
    expect(shanghaiRuns.map((d) => d.toISOString())).toEqual([
      "2026-10-10T02:00:00.000Z",
      "2026-10-11T02:00:00.000Z",
    ]);

    const utcRuns = getNextCronOccurrences("0 3 * * *", {
      dialect: "unix-5-6",
      timeZone: "UTC",
      count: 2,
      after,
    });
    expect(utcRuns.map((d) => d.toISOString())).toEqual([
      "2026-10-10T03:00:00.000Z",
      "2026-10-11T03:00:00.000Z",
    ]);
  });

  it("builds valid presets and builder expressions for both dialects", () => {
    for (const preset of getCronPresets("quartz")) {
      expect(validateCronExpression(preset.expression, { dialect: "quartz" }).valid).toBe(true);
    }
    for (const preset of getCronPresets("unix-5-6")) {
      expect(validateCronExpression(preset.expression, { dialect: "unix-5-6" }).valid).toBe(true);
    }
    expect(buildCronForInterval("minute", 10, "quartz")).toBe("0 */10 * * * ?");
    expect(buildCronForInterval("hour", 2, "unix-5-6")).toBe("0 */2 * * *");
    expect(buildCronForDaily(3, 15, "quartz")).toBe("0 15 3 * * ?");
    expect(buildCronForMonthDay(15, 4, 0, "unix-5-6")).toBe("0 4 15 * *");
    expect(buildCronFromWeekDays([1, 5], 9, 30, "quartz")).toBe("0 30 9 ? * MON,FRI");
    expect(buildCronFromWeekDays([1, 5], 9, 30, "unix-5-6")).toBe("30 9 * * 1,5");
  });
});
