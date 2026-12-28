import { createHash } from "node:crypto";
import { expect, it, vi } from "vitest";
import { linkArchive } from "./portable";

const hash = (text: string) => createHash("sha256").update(text, "utf8").digest("hex");
const account = "17";
const scope = (root: string) => hash(account + "/" + root);
const home = { id: "a".repeat(32), root: "/media/家庭照片" };
const travel = { id: "b".repeat(32), root: "/media/旅行" };
const sources = [home, travel];
const first = { source: home.id, key: hash("key1"), path: "春节/团圆饭.jpg", size: 21 };
const last = { source: home.id, key: hash("key2"), path: "海边/落日.mov", size: 67 };
const digest = hash("original bytes");
const original = { scope: scope(home.root), key: first.key, relative: hash(first.path), digest };
const read = async (item: typeof first) => ({ size: item.size, digest });
const progress = () => {};

it("exports verified path and content hashes, listing a shared root only once", async () => {
  const items = [first, last].map(({ key }) => ({ scope: scope(home.root), key }));
  const other = { ...first, source: travel.id };
  const reader = vi.fn(read);
  const roots = await linkArchive(
    { account, items },
    sources,
    [other, last, first],
    reader,
    false,
    progress,
  );
  expect(roots).toEqual([home.root]);
  expect(items).toMatchObject([original, { key: last.key, relative: hash(last.path), digest }]);
  expect(reader.mock.calls.map(([item]) => item.source)).not.toContain(travel.id);
});

it("prefers the original root on restore and relocates only a unique relative path", async () => {
  const renewed = { ...first, key: hash("renewed") };
  const moved = { ...last, source: travel.id, key: hash("moved") };
  const other = { ...first, source: travel.id, key: hash("unrelated") };
  const items = [
    { ...original },
    { scope: scope("/old"), key: last.key, relative: hash(last.path), digest },
  ];
  const reader = vi.fn(read);
  const roots = await linkArchive(
    { account, items },
    sources,
    [other, moved, renewed],
    reader,
    true,
    progress,
  );
  expect(roots.sort()).toEqual([home.root, travel.root].sort());
  expect(items).toMatchObject([
    { scope: scope(home.root), key: renewed.key },
    { scope: scope(travel.root), key: moved.key },
  ]);
  expect(reader.mock.calls.map(([item]) => item.key)).not.toContain(other.key);
});

it("rejects an ambiguous relocation without probing any candidate bytes", async () => {
  const data = { account, items: [{ ...original, scope: scope("/old") }] };
  const reader = vi.fn(read);
  const other = { ...first, source: travel.id, key: hash("other") };
  await expect(
    linkArchive(data, sources, [first, other], reader, true, progress),
  ).rejects.toThrow();
  expect(reader).not.toHaveBeenCalled();
});

it("prevents two archived entries from claiming the same current version", async () => {
  const items = ["/old1", "/old2"].map((root) => ({
    ...original,
    scope: scope(root),
    key: hash(root),
  }));
  await expect(
    linkArchive({ account, items }, sources, [first], read, true, progress),
  ).rejects.toThrow();
});

it("fails restoration for missing, mixed, malformed or mismatched digests", async () => {
  const incomplete = { scope: scope(home.root), key: last.key, relative: hash(last.path) };
  for (const items of [
    [incomplete],
    [{ ...original }, incomplete],
    [{ ...original, digest: "bad" }],
    [{ ...original, digest: hash("changed") }],
  ]) {
    await expect(
      linkArchive({ account, items }, sources, [first, last], read, true, progress),
    ).rejects.toThrow();
  }
});

it("rejects size drift, read failures and unknown export keys without reading unrelated media", async () => {
  const data = () => ({ account, items: [{ scope: scope(home.root), key: first.key }] });
  await expect(
    linkArchive(
      data(),
      sources,
      [first],
      async () => ({ size: first.size + 1, digest }),
      false,
      progress,
    ),
  ).rejects.toThrow();
  await expect(
    linkArchive(
      data(),
      sources,
      [first],
      async () => {
        throw new Error("unavailable");
      },
      false,
      progress,
    ),
  ).rejects.toThrow();
  const reader = vi.fn(read);
  await expect(linkArchive(data(), sources, [last], reader, false, progress)).rejects.toThrow();
  expect(reader).not.toHaveBeenCalled();
});
