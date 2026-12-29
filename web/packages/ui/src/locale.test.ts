import { describe, it, expect, afterEach } from "vitest";
import { computed } from "vue";
import { setDesktopTimeZone } from "./dateTime";
import { createTranslator, setDesktopLocale, useDesktopFormatters } from "./locale";

describe("desktop messages and formatters", () => {
  afterEach(() => {
    setDesktopLocale();
    setDesktopTimeZone("Asia/Shanghai");
  });

  it("updates live labels and defaults to Chinese", () => {
    const t = createTranslator({ save: { "zh-CN": "保存", "en-US": "Save" } });
    const label = computed(() => t("save"));
    expect(label.value).toBe("保存");
    setDesktopLocale("en-US");
    expect(label.value).toBe("Save");
    setDesktopLocale("unsupported");
    expect(label.value).toBe("保存");
  });

  it("supports type-safe placeholder interpolation while preserving zero-arg calls", () => {
    const t = createTranslator({
      summary: {
        "zh-CN": "已选择 {count} 个{kind}",
        "en-US": "{count} {kind} selected",
      },
      rawTemplate: {
        "zh-CN": "字段 {0}",
        "en-US": "Field {0}",
      },
    });

    expect(t("rawTemplate")).toBe("字段 {0}");
    expect(t("summary", { count: 5, kind: "软件包" })).toBe("已选择 5 个软件包");
    setDesktopLocale("en-US");
    expect(t("summary", { count: 0, kind: "packages" })).toBe("0 packages selected");
  });

  it("formats numbers, percentages, currencies, UTC dates and relative times with desktop locale and timeZone", () => {
    const fmt = useDesktopFormatters();
    setDesktopTimeZone("Asia/Shanghai");
    setDesktopLocale("zh-CN");

    expect(fmt.formatNumber(1234567)).toBe("1,234,567");
    expect(fmt.formatNumber(null)).toBe("—");
    expect(fmt.formatPercent(0.856)).toBe("85.6%");
    expect(fmt.formatCurrency(19.5, "USD")).toContain("19.50");
    // Naive UTC ISO string 00:30Z -> 08:30 in Asia/Shanghai
    expect(fmt.formatDateTime("2026-06-15T00:30:00")).toContain("08:30:00");
    expect(
      fmt.formatRelativeTime("2026-06-15T00:25:00Z", {
        now: new Date("2026-06-15T00:30:00Z"),
      }),
    ).toContain("5");

    setDesktopLocale("en-US");
    setDesktopTimeZone("UTC");
    expect(fmt.formatDateTime("2026-06-15T00:30:00")).toContain("00:30:00");
    expect(
      fmt.formatRelativeTime("2026-06-15T00:25:00Z", {
        now: new Date("2026-06-15T00:30:00Z"),
      }),
    ).toContain("5 minutes ago");
  });
});
