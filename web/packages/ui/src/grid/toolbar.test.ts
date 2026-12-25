import { Comment, Fragment, h } from "vue";
import { expect, it } from "vitest";
import { gridToolbarNodes } from "./toolbar";

it("groups contextual controls, business actions, exports and refresh in a consistent toolbar", () => {
  const filter = h("button", { "data-grid-action": "filter" }, "筛选");
  const create = h("button", { "data-grid-action": "business" }, "新增");
  const refresh = h("button", { "data-grid-action": "refresh" }, "刷新");
  const exportButton = h("button", { "data-grid-action": "export" }, "导出");
  const context = h("label", "范围");
  const result = gridToolbarNodes(
    [h(Fragment, [context, create, h(Comment)])],
    [filter, refresh, exportButton],
  );
  expect(result.actions).toEqual([context, filter]);
  expect(result.tools).toEqual([create]);
  expect(result.refresh).toEqual([refresh]);
  expect(result.exports).toEqual([exportButton]);
  expect(result.hasFilter).toBe(true);
});
