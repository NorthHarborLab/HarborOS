import { describe, it, expect } from "vitest";
import {
  metadata,
  wrap,
  unwrap,
  proof,
  seal,
  retrieve,
  restore,
  encrypt,
  decrypt,
  binary,
  base64,
  type Call,
  type Entry,
} from "./vault";

function memory() {
  const blocks = new Map<string, string>();
  const entries: Entry[] = [];
  const commits: string[] = [];
  const call: Call = async (action, body = {}) => {
    const index = String(body.id) + "/" + body.part;
    if (action === "start") entries.push(body as unknown as Entry);
    if (action === "part") {
      if (body.data) blocks.set(index, String(body.data));
      return { data: blocks.get(index) };
    }
    if (action === "commit") commits.push(String(body.id));
    return {};
  };
  return { call, blocks, entries, commits };
}
const password = "test-only-2026";
const info = {
  name: "sample.jpg",
  size: 131082,
  type: "image/jpeg",
  thumb: "abcd",
  origin: { source: "a", key: "x" },
};
const bytes = new Uint8Array(info.size);
bytes.set(new TextEncoder().encode("EXIF original bytes"));
const read = async (i: number) => bytes.subarray(i * 131072, i * 131072 + 131072);
const stop = new AbortController().signal;

describe("private album", () => {
  it("binds authenticated bytes to item and part", () => {
    const key = crypto.getRandomValues(new Uint8Array(32));
    const first = encrypt(key, "first/0", bytes);
    expect(first).not.toEqual(encrypt(key, "first/0", bytes));
    expect(() => decrypt(key, "first/1", first)).toThrow();
    first[13] = first[13]! ^ 2;
    expect(() => decrypt(key, "first/0", first)).toThrow();
  });
  it("recovers the same key and rejects another account, password or recovery code", async () => {
    const a = await wrap("123", password);
    expect(await unwrap(a.header, password, false, "123")).toEqual(a.master);
    const k = await unwrap(a.header, a.recovery, true);
    expect(proof(k)).toEqual(proof(a.master));
    await expect(unwrap(a.header, password, false, "456")).rejects.toThrow();
    await expect(unwrap(a.header, "wrong password")).rejects.toThrow();
    await expect(unwrap(a.header, "00".repeat(32), true)).rejects.toThrow();
    const rotated = await wrap("123", "new test password", k);
    expect(await unwrap(rotated.header, "new test password")).toEqual(a.master);
    await expect(unwrap(rotated.header, a.recovery, true)).rejects.toThrow();
  }, 30000);
  it("round trips EXIF, re-encrypts backups without stale file grants, rejects tampering", async () => {
    const a = await wrap("123", password);
    const m = memory(),
      n = memory();
    const entry = await seal(a.master, m.call, info, read, stop);
    expect(metadata(a.master, entry)).toEqual(info);
    expect(m.commits).toHaveLength(1);
    const file = await retrieve(a.master, m.call, entry, stop, a.header);
    expect((await file.text()).includes(info.name)).toBe(false);
    const b = crypto.getRandomValues(new Uint8Array(32));
    const fresh = await restore(b, n.call, file, a.recovery, true, stop);
    expect(metadata(b, fresh).origin).toBeUndefined();
    const original = await retrieve(b, n.call, fresh, stop);
    expect(new Uint8Array(await original.arrayBuffer())).toEqual(bytes);
    const corrupt = new Uint8Array(await file.arrayBuffer());
    corrupt[corrupt.length - 1] = corrupt[corrupt.length - 1]! ^ 1;
    await expect(restore(b, n.call, new Blob([corrupt]), a.recovery, true, stop)).rejects.toThrow();
    await expect(restore(b, n.call, file.slice(0, -1), a.recovery, true, stop)).rejects.toThrow();
    expect(n.commits).toHaveLength(1);
  }, 30000);
  it("never commits failed readback or a locked transfer", async () => {
    const m = memory(),
      key = new Uint8Array(32);
    const broken: Call = async (action, body) => {
      const result = await m.call(action, body);
      if (result.data) result.data = base64(binary(result.data).slice(1));
      return result;
    };
    await expect(seal(key, broken, info, read, stop)).rejects.toThrow();
    await expect(seal(key, m.call, info, read, AbortSignal.abort())).rejects.toThrow();
    expect(m.commits).toHaveLength(0);
  });
});
