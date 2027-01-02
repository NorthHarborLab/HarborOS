import { setDesktopLocale, setDesktopTimeZone } from "@mistyberry/desktop-sdk";
import { afterEach, describe, expect, it, vi } from "vitest";
import type { connectAi } from "./api";
import { formatChinaTime, formatChinaTimeCompact } from "./definitions/time";
import { formatCurrentTimeZoneLabel, t } from "./i18n";
import { AI_USAGE_WIDGET_ID, useInvocationManagement } from "./useInvocationManagement";

function createMockClient() {
  let widgetAdded = false;
  const tip = {
    show: vi.fn(async () => undefined),
    info: vi.fn(async () => undefined),
    success: vi.fn(async () => undefined),
    warning: vi.fn(async () => undefined),
    error: vi.fn(async () => undefined),
    failed: vi.fn(async () => undefined),
  };
  const message = {
    show: vi.fn(async () => ({ action: "confirm" as const, confirmed: true })),
    info: vi.fn(async () => undefined),
    success: vi.fn(async () => undefined),
    warning: vi.fn(async () => undefined),
    error: vi.fn(async () => undefined),
    failed: vi.fn(async () => undefined),
    question: vi.fn(async () => ({ action: "confirm" as const, confirmed: true })),
    confirm: vi.fn(async () => true),
  };

  const client = {
    initialize: vi.fn(async () => ({ mode: "window" })),
    destroy: vi.fn(),
    tip,
    message,
    permissions: {
      can: vi.fn(async () => true),
    },
    widgets: {
      list: vi.fn(async () => [{ id: AI_USAGE_WIDGET_ID, added: widgetAdded }]),
      add: vi.fn(async () => {
        widgetAdded = true;
      }),
      remove: vi.fn(async () => {
        widgetAdded = false;
      }),
    },
    window: {
      open: vi.fn(async () => undefined),
      onOpened: vi.fn(() => () => undefined),
    },
    aiAdmin: {
      usageOverview: vi.fn(async () => ({
        id: "overview",
        readableFields: ["costs"],
        today: { costs: [] },
        allTime: { costs: [] },
      })),
      cliQuotas: vi.fn(async () => ({
        capturedAt: "2026-12-29T00:00:00Z",
        engines: [],
      })),
      usage: vi.fn(async () => ({
        id: "usage",
        readableFields: ["requestCount"],
        requestCount: "0",
      })),
      invocations: vi.fn(async () => ({
        items: [],
        total: 0,
        readableFields: ["createdAt", "model"],
      })),
    },
    enumDictionaries: {},
  };

  return {
    client: client as unknown as ReturnType<typeof connectAi>,
    tip,
    message,
    raw: client,
  };
}

afterEach(() => {
  setDesktopLocale("zh-CN");
  setDesktopTimeZone("Asia/Shanghai");
});

describe("useInvocationManagement host feedback & bilingual i18n", () => {
  it("routes widget add/remove success and async errors through SDK host tip feedback", async () => {
    const { client, tip, raw } = createMockClient();
    const manager = useInvocationManagement(client);

    await manager.initialize();
    expect(manager.state.ready).toBe(true);
    expect(manager.state.widgetAdded).toBe(false);

    await manager.toggleWidget();
    expect(manager.state.widgetAdded).toBe(true);
    expect(tip.success).toHaveBeenCalledWith("已添加到桌面小部件");

    await manager.toggleWidget();
    expect(manager.state.widgetAdded).toBe(false);
    expect(tip.success).toHaveBeenCalledWith("已移出桌面小部件");

    raw.aiAdmin.usage.mockRejectedValueOnce(new Error("上游统计超时"));
    await manager.loadUsage();
    expect(tip.error).toHaveBeenCalledWith("上游统计超时");

    const forbidden = Object.assign(new Error("Forbidden"), { status: 403 });
    raw.aiAdmin.cliQuotas.mockRejectedValueOnce(forbidden);
    await manager.loadCliQuotas(false);
    expect(manager.state.cliQuotasDenied).toBe(true);
  });

  it("switches UI translations and dynamic timezone labels cleanly between zh-CN and en-US", () => {
    setDesktopLocale("zh-CN");
    setDesktopTimeZone("Asia/Shanghai");
    expect(t("nav.usage")).toBe("用量统计");
    expect(formatCurrentTimeZoneLabel()).toBe("北京时间");
    expect(formatChinaTime("2026-10-07T00:01:02Z")).toBe("2026-10-07 08:01:02 北京时间");

    setDesktopLocale("en-US");
    setDesktopTimeZone("UTC");
    expect(t("nav.usage")).toBe("Usage Analytics");
    expect(formatCurrentTimeZoneLabel()).toBe("UTC");
    expect(formatChinaTime("2026-10-07T00:01:02Z")).toBe("2026-10-07 00:01:02 UTC");
    expect(formatChinaTimeCompact("2026-10-07T00:01:02Z")).toBe("2026-10-07 00:01:02");
  });
});
