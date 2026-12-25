import type { StorageService } from "@desktop/contracts";
import { MemoryStorageService } from "@desktop/storage";
import { describe, expect, it, vi } from "vitest";
import { deleteMemo, loadAllMemos, parseMemo, writeMemo } from "./memoStore";

const validValue = {
  id: "one",
  title: "第一条",
  content: "内容",
  completed: false,
  createdAt: "2026-10-06T00:00:00.000Z",
  updatedAt: "2026-10-06T01:00:00.000Z",
};

describe("memo storage", () => {
  it("rejects malformed or mismatched storage values", () => {
    expect(
      parseMemo({ key: "memo:one", value: validValue, revision: 2, expiresAt: null }),
    ).toMatchObject({ id: "one", revision: 2 });
    expect(
      parseMemo({
        key: "memo:other",
        value: validValue,
        revision: 2,
        expiresAt: null,
      }),
    ).toBeNull();
    expect(
      parseMemo({
        key: "memo:one",
        value: { ...validValue, title: "" },
        revision: 2,
        expiresAt: null,
      }),
    ).toBeNull();
  });

  it("reads every real cursor page and reports invalid rows", async () => {
    const list = vi
      .fn()
      .mockResolvedValueOnce({
        items: [{ key: "memo:one", value: validValue, revision: 1, expiresAt: null }],
        cursor: "next-page",
      })
      .mockResolvedValueOnce({
        items: [
          {
            key: "memo:two",
            value: {
              ...validValue,
              id: "two",
              title: "第二条",
              updatedAt: "2026-10-06T02:00:00.000Z",
            },
            revision: 1,
            expiresAt: null,
          },
          { key: "memo:bad", value: { title: 42 }, revision: 1, expiresAt: null },
        ],
        cursor: null,
      });
    const storage = { list } as unknown as StorageService;

    const result = await loadAllMemos(storage);

    expect(list).toHaveBeenNthCalledWith(1, {
      prefix: "memo:",
      cursor: undefined,
      limit: 100,
    });
    expect(list).toHaveBeenNthCalledWith(2, {
      prefix: "memo:",
      cursor: "next-page",
      limit: 100,
    });
    expect(result.items.map((item) => item.id)).toEqual(["two", "one"]);
    expect(result.invalidCount).toBe(1);
  });

  it("stops a repeated cursor instead of looping forever", async () => {
    const storage = {
      list: vi.fn().mockResolvedValue({ items: [], cursor: "same" }),
    } as unknown as StorageService;

    await expect(loadAllMemos(storage)).rejects.toThrow("分页游标重复");
  });

  it("uses revisions to reject stale edits and deletes", async () => {
    const storage = new MemoryStorageService();
    const created = await writeMemo(storage, validValue, null);
    const updated = await writeMemo(storage, { ...validValue, title: "已更新" }, created.revision);

    await expect(writeMemo(storage, validValue, created.revision)).rejects.toThrow();
    await expect(
      deleteMemo(storage, { key: "memo:one", revision: created.revision }),
    ).rejects.toThrow();
    await expect(
      deleteMemo(storage, { key: "memo:one", revision: updated.revision }),
    ).resolves.toBe(true);
  });
});
