import { afterEach, describe, expect, it, vi } from "vitest";
import { useRateHistory, type RateFeed } from "./rateHistory";

const epoch = 1_800_000_000_000;
const at = (second: number) => epoch + second * 1000;
function feed(first: number, last: number): RateFeed {
  return {
    now: at(last) + 330,
    rates: Array.from({ length: last - first + 1 }, (_, i) => [at(first + i), 100 + i, i]),
  };
}
function live(end: number) {
  return { running: true, traffic: feed(end - 7, end) };
}

afterEach(() => vi.restoreAllMocks());

describe("服务端速率历史", () => {
  it("宿主机时钟回拨后舍弃未来点，迟到的旧全量响应不能覆盖新时间线", async () => {
    let complete!: (data: RateFeed) => void;
    const load = vi
      .fn<() => Promise<RateFeed>>()
      .mockImplementationOnce(
        () =>
          new Promise((resolve) => {
            complete = resolve;
          }),
      )
      .mockResolvedValue(feed(-90, 0));
    const rates = useRateHistory(load);
    rates.receive(live(3600));
    rates.receive(live(0));
    await Promise.resolve();
    expect(load).toHaveBeenCalledTimes(2);
    expect(rates.points.value).toHaveLength(91);
    complete(feed(0, 3600));
    await Promise.resolve();
    expect(rates.serverNow.value).toBe(at(0) + 330);
    expect(rates.points.value.at(-1)?.at).toBe(at(0));
    expect(rates.points.value).toHaveLength(91);
  });
  it("慢历史响应补全前段，同时保留后续快照，去重并优先最新增量", async () => {
    let resolve!: (data: RateFeed) => void;
    const load = vi.fn(
      () =>
        new Promise<RateFeed>((done) => {
          resolve = done;
        }),
    );
    const rates = useRateHistory(load);
    rates.receive(live(20));
    rates.receive(live(21));
    rates.receive(live(22));
    resolve(feed(0, 20));
    await Promise.resolve();
    expect(rates.points.value).toHaveLength(23);
    expect(rates.points.value[20]).toEqual({ at: at(20), down: 105, up: 5 });
    expect(rates.serverNow.value).toBe(at(22) + 330);
    const stable = rates.points.value;
    rates.receive(live(22));
    expect(rates.points.value).toBe(stable);
    for (let i = 23; i <= 100; i++) rates.receive(live(i));
    expect(load).toHaveBeenCalledTimes(1);
    expect(rates.points.value.map((p) => p.at)).toEqual(
      Array.from({ length: 101 }, (_, i) => at(i)),
    );
  });
  it("后台超过尾部八点时补全一次，休眠超一小时后淘汰全部过期点", async () => {
    const load = vi
      .fn<() => Promise<RateFeed>>()
      .mockResolvedValueOnce(feed(0, 20))
      .mockResolvedValueOnce(feed(0, 29))
      .mockResolvedValueOnce(feed(5000, 8600));
    const rates = useRateHistory(load);
    rates.receive(live(20));
    await Promise.resolve();
    rates.receive(live(29));
    await Promise.resolve();
    expect(rates.points.value).toHaveLength(30);
    rates.receive(live(8600));
    await Promise.resolve();
    expect(rates.points.value).toHaveLength(3601);
    expect(rates.points.value[0]?.at).toBe(at(5000));
    expect(load).toHaveBeenCalledTimes(3);
  });
  it("内核停止、重启时保留历史，无采样时窗口仍按服务器时间移动", async () => {
    const load = vi.fn().mockResolvedValue(feed(0, 30));
    const rates = useRateHistory(load);
    rates.receive(live(30));
    await Promise.resolve();
    const old = rates.points.value;
    rates.receive({ running: false, traffic: { ...feed(23, 30), now: at(46) } }, undefined, true);
    expect(rates.serverNow.value).toBe(at(46));
    expect(rates.points.value).toBe(old);
    rates.receive(
      { running: true, traffic: { now: at(47), rates: [...feed(24, 30).rates!, [at(47), 10, 4]] } },
      undefined,
      true,
    );
    expect(rates.points.value).toHaveLength(32);
    expect(rates.points.value.at(-2)?.at).toBe(at(30));
    expect(load).toHaveBeenCalledTimes(1);
  });
  it("无摘要也加载历史，短暂缺失时使用单调时差，恢复后继续按服务器时间滚动", async () => {
    let now = 0;
    vi.spyOn(performance, "now").mockImplementation(() => now);
    const load = vi.fn().mockResolvedValue(feed(0, 12));
    const rates = useRateHistory(load);
    rates.receive({ running: false });
    await Promise.resolve();
    now = 1000;
    rates.receive({ running: true, traffic: {} }, { at: now, down: 123, up: 45 });
    expect(rates.serverNow.value).toBe(at(13) + 330);
    expect(rates.points.value[0]?.at).toBe(at(0));
    now = 2000;
    rates.receive(live(14));
    expect(rates.points.value).toHaveLength(15);
    expect(load).toHaveBeenCalledTimes(1);
  });
  it("旧接口及省略空字段的旧采集器在窗口中采样，升级后改用服务端时间", async () => {
    const load = vi
      .fn<() => Promise<RateFeed>>()
      .mockResolvedValueOnce({ now: at(0), rates: null })
      .mockResolvedValueOnce(feed(0, 20));
    const rates = useRateHistory(load);
    rates.receive({ running: true, traffic: { rates: null } });
    await Promise.resolve();
    for (let i = 1; i <= 5; i++)
      rates.receive({ running: true, traffic: {} }, { at: i * 1000, down: i, up: 1 });
    expect(load).toHaveBeenCalledTimes(1);
    expect(rates.serverNow.value).toBeUndefined();
    expect(rates.points.value).toHaveLength(5);
    rates.receive(live(20));
    await Promise.resolve();
    expect(rates.points.value[0]?.at).toBe(at(0));
    expect(rates.points.value).toHaveLength(21);
    expect(load).toHaveBeenCalledTimes(2);
  });
  it("短暂故障后限频重试，缺失过久回退本地，恢复后重新加载", async () => {
    let now = 0;
    vi.spyOn(performance, "now").mockImplementation(() => now);
    const load = vi
      .fn<() => Promise<RateFeed>>()
      .mockRejectedValueOnce(new Error("暂不可用"))
      .mockResolvedValueOnce(feed(0, 45))
      .mockResolvedValueOnce(feed(0, 50));
    const rates = useRateHistory(load);
    rates.receive(live(30));
    await Promise.resolve();
    for (let i = 1; i < 15; i++) {
      now = i * 1000;
      rates.receive(live(30 + i));
    }
    expect(load).toHaveBeenCalledTimes(1);
    now = 15000;
    rates.receive(live(45));
    await Promise.resolve();
    expect(rates.points.value).toHaveLength(46);
    now = 19000;
    const local = { at: now, down: 100, up: 10 };
    rates.receive({ running: true, traffic: {} }, local);
    expect(rates.points.value).toEqual([local]);
    expect(rates.serverNow.value).toBeUndefined();
    now = 20000;
    rates.receive(live(50));
    await Promise.resolve();
    expect(rates.points.value).toHaveLength(51);
    expect(load).toHaveBeenCalledTimes(3);
  });
  it("拒绝非法值，按时间合并重复数据，关闭后忽略未完成的请求", async () => {
    const rates = useRateHistory(() => Promise.resolve(feed(0, 30)));
    rates.receive({
      running: true,
      traffic: {
        now: at(30),
        rates: [
          [at(30), 2, 3],
          [at(29), 1, 2],
          [at(30), 3, 4],
          [at(27), -1, 3],
          [at(26), NaN, 0],
        ],
      },
    });
    rates.dispose();
    await Promise.resolve();
    expect(rates.points.value).toEqual([
      { at: at(29), down: 1, up: 2 },
      { at: at(30), down: 3, up: 4 },
    ]);
  });
});
