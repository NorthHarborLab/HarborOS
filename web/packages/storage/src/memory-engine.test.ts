import { describe, expect, it } from "vitest";
import { DEFAULT_TTL_MS, MAX_ITEM_BYTES } from "./constants";
import { MemoryStorageService } from "./memory-engine";
describe("MemoryStorageService", () => {
  it("applies default TTL and removes expired values", async () => {
    let now = 100;
    const service = new MemoryStorageService("test", () => now);
    await service.set("key", { ok: true });
    expect(await service.get("key")).toMatchObject({
      revision: 1,
      expiresAt: 100 + DEFAULT_TTL_MS,
    });
    now += DEFAULT_TTL_MS;
    expect(await service.get("key")).toBeNull();
  });
  it("supports permanent values and compare-and-swap", async () => {
    const service = new MemoryStorageService();
    expect(await service.set("key", 1, { ttlMs: null, expectedRevision: null })).toEqual({
      revision: 1,
    });
    await expect(service.set("key", 2, { expectedRevision: null })).rejects.toMatchObject({
      code: "CONFLICT",
    });
    expect(await service.set("key", 2, { ttlMs: null, expectedRevision: 1 })).toEqual({
      revision: 2,
    });
    expect(await service.get("key")).toMatchObject({ value: 2, expiresAt: null, revision: 2 });
  });
  it("rolls back an entire batch on conflict", async () => {
    const service = new MemoryStorageService();
    await service.set("a", 1);
    await expect(
      service.batch([
        { type: "set", key: "b", value: 2 },
        { type: "remove", key: "a", expectedRevision: 7 },
      ]),
    ).rejects.toMatchObject({ code: "CONFLICT" });
    expect(await service.get("b")).toBeNull();
    expect(await service.get("a")).toMatchObject({ value: 1 });
  });
  it("paginates a prefix with opaque cursors", async () => {
    const service = new MemoryStorageService();
    await service.batch([
      { type: "set", key: "p/a", value: 1 },
      { type: "set", key: "p/b", value: 2 },
      { type: "set", key: "x", value: 3 },
    ]);
    const first = await service.list({ prefix: "p/", limit: 1 });
    expect(first.items.map((x) => x.key)).toEqual(["p/a"]);
    expect(first.cursor).not.toBeNull();
    expect(
      (await service.list({ prefix: "p/", limit: 1, cursor: first.cursor! })).items.map(
        (x) => x.key,
      ),
    ).toEqual(["p/b"]);
  });
  it("enforces the per-item JSON byte limit", async () => {
    const service = new MemoryStorageService();
    await expect(service.set("large", "x".repeat(MAX_ITEM_BYTES))).rejects.toMatchObject({
      code: "QUOTA_EXCEEDED",
    });
  });
  it("rejects values that JSON would silently coerce or omit", async () => {
    const service = new MemoryStorageService();
    await expect(service.set("nan", Number.NaN)).rejects.toMatchObject({
      code: "INVALID_ARGUMENT",
    });
    await expect(service.set("function", { value: () => 1 })).rejects.toMatchObject({
      code: "INVALID_ARGUMENT",
    });
    await expect(service.set("bigint", 1n)).rejects.toMatchObject({ code: "INVALID_ARGUMENT" });
    const circular: { self?: unknown } = {};
    circular.self = circular;
    await expect(service.set("circular", circular)).rejects.toMatchObject({
      code: "INVALID_ARGUMENT",
    });
  });
  it("keeps independent change subscribers without callback replacement", async () => {
    const service = new MemoryStorageService();
    const first: string[] = [];
    const second: string[] = [];
    const stop = service.onChange((event) => first.push(event.key));
    service.onChange((event) => second.push(event.key));
    await service.set("a", 1);
    stop();
    await service.set("b", 2);
    expect(first).toEqual(["a"]);
    expect(second).toEqual(["a", "b"]);
  });
});
