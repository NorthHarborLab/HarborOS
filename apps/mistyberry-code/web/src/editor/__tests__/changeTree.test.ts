import { expect, it } from "vitest";
import { changeRows } from "../helpers/changeTree";
const first = "src/app/first.vue",
  second = "src/app/second.vue";
const groups = [
  { id: "index", label: "已暂存", staged: true, files: [{ key: "s", path: first, badge: "A" }] },
  {
    id: "work",
    label: "变更",
    files: [first, second, "root.txt"].map((path) => ({ key: path, path, badge: "M" })),
  },
];
it("同一文件的索引与工作树分别显示，合并单一目录链", () => {
  const rows = changeRows(groups, "", false);
  expect(new Set(rows.map((r) => r.key)).size).toBe(rows.length);
  expect(rows.filter((r) => r.label === "src/app").map((r) => r.files.length)).toEqual([1, 2]);
  expect(rows.filter((r) => r.file?.path === first).map((r) => r.staged)).toEqual([true, false]);
});
it("筛选限制目录下的批量操作，平铺保留完整路径", () => {
  const filtered = changeRows(groups, "SECOND", false);
  expect(filtered[0]?.files.map((f) => f.path)).toEqual([second]);
  expect(changeRows(groups, "second", true).map((r) => r.label)).toEqual(["变更", second]);
  expect(changeRows(groups, "missing", false)).toEqual([]);
});
