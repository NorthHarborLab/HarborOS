import type { StorageService } from "@mistyberry/desktop-sdk";

/** Runs against the supplied SDK storage; never clears or overwrites unrelated keys. */
export async function checkStorage(storage: StorageService): Promise<string[]> {
  const bytes = new Uint8Array(8);
  if (typeof globalThis.crypto?.getRandomValues === "function") {
    globalThis.crypto.getRandomValues(bytes);
  }
  const suffix = `${Date.now().toString(36)}-${Array.from(bytes, (b) => b.toString(16).padStart(2, "0")).join("")}`;
  const prefix = `lab:check:${suffix}:`;
  const a = `${prefix}a`,
    b = `${prefix}b`,
    expiry = `${prefix}ttl`;
  const passed: string[] = [];
  const expect = (condition: boolean, label: string) => {
    if (!condition) throw new Error(`检查失败：${label}`);
    passed.push(label);
  };
  try {
    const first = await storage.set(a, { text: "桌面存储", count: 1 }, { expectedRevision: null });
    const stored = await storage.get<{ text: string; count: number }>(a);
    expect(
      stored?.value.text === "桌面存储" && stored.revision === first.revision,
      "JSON 读写与版本一致",
    );
    await storage.set(a, { count: 2 }, { expectedRevision: first.revision });
    let conflict = false;
    try {
      await storage.set(a, "stale", { expectedRevision: first.revision });
    } catch (error) {
      if (error instanceof Error && "code" in error && error.code === "CONFLICT") conflict = true;
      else throw error;
    }
    expect(conflict, "旧版本写入返回 CONFLICT");
    let rolledBack = false;
    try {
      await storage.batch([
        { type: "set", key: b, value: "rollback" },
        { type: "set", key: a, value: "stale", expectedRevision: first.revision },
      ]);
    } catch (error) {
      if (error instanceof Error && "code" in error && error.code === "CONFLICT") rolledBack = true;
      else throw error;
    }
    expect(rolledBack && (await storage.get(b)) === null, "批量操作冲突时全部回滚");
    await storage.batch([
      { type: "set", key: b, value: "committed" },
      { type: "set", key: expiry, value: true, ttlMs: 150 },
    ]);
    const firstPage = await storage.list({ prefix, limit: 1 });
    const secondPage = await storage.list({
      prefix,
      limit: 1,
      cursor: firstPage.cursor ?? undefined,
    });
    expect(
      firstPage.items.length === 1 &&
        Boolean(firstPage.cursor) &&
        secondPage.items.length === 1 &&
        firstPage.items[0]?.key !== secondPage.items[0]?.key,
      "前缀过滤与游标分页",
    );
    await new Promise((resolve) => setTimeout(resolve, 250));
    expect((await storage.get(expiry)) === null, "TTL 到期后读取为空");
    expect(await storage.remove(b), "删除已有键返回 true");
    expect(!(await storage.remove(b)), "重复删除返回 false");
    return passed;
  } finally {
    await storage.batch([a, b, expiry].map((key) => ({ type: "remove", key })));
  }
}
