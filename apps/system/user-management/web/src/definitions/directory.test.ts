import { describe, expect, it } from "vitest";
import { resourceQuery, remoteSortConfig } from "@mistyberry/desktop-sdk/ui/query/resourceQuery";
import type { DesktopResourceQuerySchema } from "@mistyberry/desktop-sdk";
import { directoryIndex, directorySort, selectedUserId } from "./directory";
import {
  fieldText,
  formatUidGid,
  roleSummary,
  sessionPolicy,
  userInitial,
  userName,
  userStatus,
} from "./format";
const row = { id: "10", editableFields: [] };
const rows = [row, { ...row, id: "11" }];
describe("directory navigation", () => {
  it("keeps the selected identity across reordered pages and falls back on removal", () => {
    expect(selectedUserId(rows, "11")).toBe("11");
    expect(selectedUserId(rows, "99")).toBe("10");
    expect(selectedUserId([], "11")).toBeUndefined();
  });
  it("moves within the current page only", () => {
    expect(directoryIndex("ArrowDown", 1, 2)).toBe(1);
    expect(directoryIndex("ArrowUp", 0, 2)).toBe(0);
    expect(directoryIndex("Home", 1, 2)).toBe(0);
    expect(directoryIndex("End", 0, 2)).toBe(1);
    expect(directoryIndex("Tab", 0, 2)).toBeUndefined();
  });
  it("sends an explicit clear instead of restoring the default", () => {
    const schema: DesktopResourceQuerySchema = {
      resource: "identity.person",
      action: "read",
      fields: [
        { name: "username", label: "用户名", operators: [], sortable: true, valueType: "text" },
      ],
      view: {
        filters: [],
        sortableFields: ["username"],
        defaultSort: [{ field: "username", direction: "desc" }],
      },
    };
    const sort = (field: string, direction?: "asc" | "desc") =>
      resourceQuery(
        schema,
        {},
        { code: "query", sorts: remoteSortConfig(directorySort(field, direction)).defaultSort },
      ).sort;
    expect(resourceQuery(schema, {}, {}).sort).toEqual(schema.view.defaultSort);
    expect(sort("username")).toEqual([{ field: "username", direction: "asc" }]);
    expect(sort("username", "desc")).toEqual(schema.view.defaultSort);
    expect(sort("")).toEqual([]);
    expect(sort("email")).toEqual([]);
  });
});
describe("profile fields", () => {
  it("distinguishes empty values from withheld ones", () => {
    expect(fieldText(undefined)).toBe("无查看权限");
    expect(fieldText(null)).toBe("—");
    expect(fieldText("")).toBe("—");
    expect(formatUidGid({ linuxUid: 0 })).toBe("无查看权限");
    expect(userName(row)).toBe(row.id);
    expect(userInitial({ ...row, username: "operator" })).toBe("O");
    expect(userStatus(row)).toBeUndefined();
    expect(userStatus({ ...row, isActive: true, isArchived: true })).toBe("archived");
  });
  it("never reveals hidden role names or assigns a default session limit", () => {
    expect(roleSummary(undefined, true)).toBe("无查看权限");
    expect(roleSummary([], false)).toBe("未分配");
    expect(roleSummary(["10", "11"], false)).toBe("已分配 2 个（名称无查看权限）");
    expect(sessionPolicy(row)).toBe("无查看权限");
    expect(sessionPolicy({ ...row, allowMultipleSessions: false, maxSessions: 7 })).toContain(
      "仅保留 1 个",
    );
    expect(sessionPolicy({ ...row, allowMultipleSessions: true })).toContain("无查看权限");
    expect(sessionPolicy({ ...row, allowMultipleSessions: true, maxSessions: 7 })).toContain(
      "最大并发 7 个",
    );
  });
});
