import type { DesktopHostLogs, DesktopHostLogQueryResult } from "@mistyberry/desktop-sdk";
import { effectScope, nextTick, ref, type EffectScope } from "vue";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { defaultFilters } from "./definitions/constants";
import { useJournal } from "./useJournal";

const response: DesktopHostLogQueryResult = {
  journaldAvailable: true,
  totalReturned: 0,
  items: [],
  notice: null,
};
let scope: EffectScope;
beforeEach(() => {
  vi.useFakeTimers();
  scope = effectScope();
});
afterEach(() => {
  scope.stop();
  vi.useRealTimers();
});

function setup() {
  const filters = ref({ ...defaultFilters });
  const logs = {
    sources: vi.fn<DesktopHostLogs["sources"]>().mockResolvedValue({
      units: ["ssh.service"],
      journaldAvailable: true,
      hostAgentConnected: false,
    }),
    query: vi.fn<DesktopHostLogs["query"]>().mockResolvedValue(response),
    toolchains: vi.fn<DesktopHostLogs["toolchains"]>(),
  };
  const journal = scope.run(() => useJournal(logs, filters))!;
  return { filters, logs, journal };
}

describe("实时跟踪", () => {
  it("满三秒才轮询，关闭后无残留计时器", async () => {
    const { logs, journal } = setup();
    journal.live.value = true;
    await nextTick();
    await vi.advanceTimersByTimeAsync(2999);
    expect(logs.query).not.toHaveBeenCalled();
    await vi.advanceTimersByTimeAsync(3001);
    expect(logs.query).toHaveBeenCalledTimes(2);
    journal.live.value = false;
    await nextTick();
    expect(vi.getTimerCount()).toBe(0);
  });

  it("临时故障保留最近结果并在下一轮自动恢复", async () => {
    const { logs, journal } = setup();
    await journal.query();
    journal.live.value = true;
    await nextTick();
    logs.query
      .mockRejectedValueOnce(Object.assign(new Error("offline"), { status: 503 }))
      .mockRejectedValueOnce(Object.assign(new Error("network"), { code: "DESKTOP_ERROR" }))
      .mockResolvedValueOnce({ ...response, notice: "recovered" });
    await vi.advanceTimersByTimeAsync(6000);
    expect(journal.live.value).toBe(true);
    expect(journal.result.value).toEqual(response);
    expect(journal.queryError.value).toContain("network");
    await vi.advanceTimersByTimeAsync(3000);
    expect(journal.queryError.value).toBe("");
    expect(journal.result.value?.notice).toBe("recovered");
  });

  it("重试遇到权限撤销立即清空日志并停止", async () => {
    const { logs, journal } = setup();
    await journal.query();
    journal.live.value = true;
    await nextTick();
    logs.query
      .mockRejectedValueOnce(Object.assign(new Error("timeout"), { status: 504 }))
      .mockRejectedValueOnce(Object.assign(new Error("forbidden"), { status: 403 }));
    await vi.advanceTimersByTimeAsync(9000);
    expect(journal.live.value).toBe(false);
    expect(journal.result.value).toBeUndefined();
    expect(logs.query).toHaveBeenCalledTimes(3);
  });

  it("卸载时停止跟踪，忽略在途响应", async () => {
    const { journal } = setup();
    journal.live.value = true;
    await nextTick();
    const pending = journal.query();
    scope.stop();
    await pending;
    expect(vi.getTimerCount()).toBe(0);
    expect(journal.result.value).toBeUndefined();
  });

  it("按新到旧显示并保留同一时刻的宿主顺序", async () => {
    const { logs, journal } = setup();
    const entry = {
      cursor: "1",
      timestamp: "2026-12-20T00:00:00Z",
      message: "old",
      pid: null,
      identifier: "worker",
      unit: "test.service",
      priority: "info",
    };
    const newest = { ...entry, cursor: "2", timestamp: "2026-12-20T01:00:00Z", message: "new" };
    const items = [entry, newest, { ...newest, cursor: "3" }];
    logs.query.mockResolvedValueOnce({ ...response, totalReturned: 3, items });
    await journal.query();
    expect(journal.result.value?.items.map((item) => item.cursor)).toEqual(["2", "3", "1"]);
    expect(items[0]).toBe(entry);
  });

  it("慢查询跨过轮询周期时不并发", async () => {
    const { logs, journal } = setup();
    logs.query.mockImplementationOnce(
      () => new Promise((resolve) => setTimeout(() => resolve(response), 4000)),
    );
    journal.live.value = true;
    await nextTick();
    await vi.advanceTimersByTimeAsync(6000);
    expect(logs.query).toHaveBeenCalledTimes(1);
    await vi.advanceTimersByTimeAsync(3000);
    expect(logs.query).toHaveBeenCalledTimes(2);
  });

  it("筛选切换后旧查询不覆盖新结果", async () => {
    const { filters, logs, journal } = setup();
    logs.query.mockImplementationOnce(
      () =>
        new Promise((resolve) => setTimeout(() => resolve({ ...response, notice: "旧结果" }), 100)),
    );
    const first = journal.query();
    filters.value.unit = "other.service";
    await nextTick();
    await vi.advanceTimersByTimeAsync(100);
    await first;
    expect(logs.query).toHaveBeenLastCalledWith(expect.objectContaining({ unit: "other.service" }));
    expect(journal.result.value?.notice).toBeNull();
  });

  it("服务清单不含 Intent 指定的单元时仍保留条件", async () => {
    const { filters, journal } = setup();
    filters.value.unit = "custom.service";
    journal.refresh();
    await nextTick();
    expect(journal.units.value).toEqual(["ssh.service", "custom.service"]);
  });

  it("来源加载失败时单独提示，仍可读取日志", async () => {
    const { logs, journal } = setup();
    logs.sources.mockRejectedValueOnce(new Error("不可达"));
    journal.refresh();
    await nextTick();
    expect(journal.sourceError.value).toContain("不可达");
    expect(journal.result.value).toEqual(response);
  });

  it("拒绝访问后清空可导出结果，暂停自动查询并反馈错误", async () => {
    const onError = vi.fn();
    const filters = ref({ ...defaultFilters });
    const logs = {
      sources: vi.fn<DesktopHostLogs["sources"]>().mockResolvedValue({
        units: ["ssh.service"],
        journaldAvailable: true,
        hostAgentConnected: false,
      }),
      query: vi.fn<DesktopHostLogs["query"]>().mockResolvedValue(response),
    };
    const journal = scope.run(() => useJournal(logs, filters, { onError }))!;
    await journal.query();
    journal.live.value = true;
    logs.query.mockRejectedValueOnce(new Error("拒绝访问"));
    await journal.query();
    await nextTick();
    expect(journal.queryError.value).toContain("拒绝访问");
    expect(onError).toHaveBeenCalledTimes(1);
    expect(journal.result.value).toBeUndefined();
    expect(journal.live.value).toBe(false);
    expect(vi.getTimerCount()).toBe(0);
  });
});
