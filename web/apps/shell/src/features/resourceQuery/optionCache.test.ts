import { describe, expect, it, vi } from "vitest";
import { createOptionCache } from "./optionCache";

const signal = () => new AbortController().signal;
const value = { items: [{ id: "one", name: "原始" }], total: 1 };

describe("宿主完整下拉项缓存", () => {
  it("合并并发请求并隔离每位调用者的返回对象", async () => {
    const cache = createOptionCache();
    const load = vi.fn(async () => value);
    const [first, second] = await Promise.all([
      cache.read("account:version:resource", signal(), load),
      cache.read("account:version:resource", signal(), load),
    ]);
    first.items[0]!.name = "已修改";
    expect(second.items[0]!.name).toBe("原始");
    expect((await cache.read("account:version:resource", signal(), load)).items[0]!.name).toBe(
      "原始",
    );
    expect(load).toHaveBeenCalledTimes(1);
    expect(cache.stats()).toMatchObject({ hits: 1, coalesced: 1, entries: 1 });
  });

  it("关闭一个窗口不取消其他窗口，最后一个等待者退出则取消底层请求", async () => {
    const cache = createOptionCache();
    const first = new AbortController();
    const second = new AbortController();
    let complete!: (result: typeof value) => void;
    let upstream!: AbortSignal;
    const load = vi.fn((next: AbortSignal) => {
      upstream = next;
      return new Promise<typeof value>((resolve) => {
        complete = resolve;
      });
    });
    const a = cache.read("shared", first.signal, load);
    const rejected = expect(a).rejects.toMatchObject({ name: "AbortError" });
    const b = cache.read("shared", second.signal, load);
    await Promise.resolve();
    first.abort();
    await rejected;
    expect(upstream.aborted).toBe(false);
    complete(value);
    expect(await b).toEqual(value);
    const last = new AbortController();
    const pending = cache.read("other", last.signal, load);
    const stopped = expect(pending).rejects.toMatchObject({ name: "AbortError" });
    await Promise.resolve();
    last.abort();
    await stopped;
    expect(upstream.aborted).toBe(true);
    complete(value);
    await Promise.resolve();
    expect(cache.stats().pending).toBe(0);
  });

  it("变更或退出登录使在途结果失效，旧请求不能删除或覆盖新请求", async () => {
    const cache = createOptionCache();
    let complete!: (result: typeof value) => void;
    const old = cache.read(
      "same",
      signal(),
      () =>
        new Promise<typeof value>((resolve) => {
          complete = resolve;
        }),
    );
    const rejected = expect(old).rejects.toMatchObject({ name: "AbortError" });
    await Promise.resolve();
    cache.clear();
    const fresh = { items: [{ id: "two", name: "最新" }], total: 1 };
    await cache.read("same", signal(), async () => fresh);
    complete(value);
    await rejected;
    await Promise.resolve();
    expect(await cache.read("same", signal(), async () => value)).toEqual(fresh);
  });

  it("账号、权限版本和资源查询隔离；过期、容量和失败都正确处理", async () => {
    let time = 0;
    const cache = createOptionCache({ capacity: 2, ttlMs: 100, now: () => time });
    const load = vi.fn(async () => value);
    await cache.read("account1:v1:people", signal(), load);
    await cache.read("account2:v1:people", signal(), load);
    await cache.read("account1:v2:roles", signal(), load);
    expect(load).toHaveBeenCalledTimes(3);
    expect(cache.stats()).toMatchObject({ entries: 2, evictions: 1 });
    time = 101;
    await cache.read("account1:v2:roles", signal(), load);
    expect(load).toHaveBeenCalledTimes(4);
    const fail = vi.fn(async () => {
      throw new Error("403");
    });
    await expect(cache.read("denied", signal(), fail)).rejects.toThrow("403");
    await expect(cache.read("denied", signal(), fail)).rejects.toThrow("403");
    expect(fail).toHaveBeenCalledTimes(2);
  });

  it("命中后的同一微任务中发生失效也不返回旧选项", async () => {
    const cache = createOptionCache();
    await cache.read("hit", signal(), async () => value);
    const result = cache.read("hit", signal(), async () => value);
    cache.clear();
    await expect(result).rejects.toMatchObject({ name: "AbortError" });
  });
});
