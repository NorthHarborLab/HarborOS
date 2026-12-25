import { describe, expect, it } from "vitest";
import type { AppManifest } from "@desktop/core";
import { buildStartMenu, filterStartMenu } from "./menu";

const app = (id: string): AppManifest => ({
  id,
  name: `应用 ${id}`,
  description: "业务模块",
  icon: "box",
  version: "1.0.0",
  entryUrl: "https://example.test/app",
  protocolVersion: 1,
  permissions: [`${id}/read`],
  defaultSize: { width: 800, height: 600 },
  minSize: { width: 400, height: 300 },
});

describe("desktop catalog start menu", () => {
  it("uses catalog names, categories, icons and ordering", () => {
    const navigation = {
      visible: true,
      menuKey: "accounts",
      name: "共享用户",
      icon: "lucide:users",
      iconBackground: "#184A72",
      sort: 2,
      categories: [
        { key: "shared", name: "共享分类", icon: "lucide:folder", sort: 1 },
        { key: "operations", name: "运维", sort: 2 },
      ],
    };
    const accounts = { ...app("accounts"), navigation };
    const roles = { ...app("roles"), navigation: { ...navigation, name: "共享角色", sort: 1 } };
    const groups = buildStartMenu([accounts, roles]);
    expect(groups).toHaveLength(1);
    expect(groups[0]).toMatchObject({ key: "shared", name: "共享分类", icon: "lucide:folder" });
    expect(groups[0]?.sections[0]?.apps.map((entry) => entry.name)).toEqual([
      "共享角色",
      "共享用户",
    ]);
    expect(groups[0]?.sections[0]?.apps[0]?.icon).toBe("lucide:users");
    expect(groups[0]?.sections[0]?.apps[0]?.iconBackground).toBe("#184A72");
  });

  it("keeps unbound packages in other applications and excludes hidden navigation", () => {
    const hidden = {
      ...app("accounts"),
      navigation: { visible: false, menuKey: "deleted", sort: 0, categories: [] },
    };
    const unbound = { ...app("unbound"), navigation: { visible: true, sort: 0, categories: [] } };
    const groups = buildStartMenu([hidden, unbound, app("builtin-calculator")]);
    expect(groups.map((entry) => entry.key)).toEqual(["__framework__", "__uncategorized__"]);
    expect(groups[1]?.sections[0]?.apps.map((entry) => entry.id)).toEqual(["unbound"]);
    expect(filterStartMenu(groups, "accounts")).toEqual([]);
  });

  it("searches categories, sections and package details", () => {
    const categorized = {
      ...app("accounts"),
      navigation: {
        visible: true,
        sort: 0,
        name: "共享用户",
        categories: [
          { key: "shared", name: "共享分类", sort: 1 },
          { key: "operations", name: "运维", sort: 2 },
        ],
      },
    };
    const groups = buildStartMenu([categorized]);
    expect(filterStartMenu(groups, "共享分类")).toHaveLength(1);
    expect(filterStartMenu(groups, "运维")).toHaveLength(1);
    expect(filterStartMenu(groups, "ACCOUNTS")[0]?.sections[0]?.apps[0]?.id).toBe("accounts");
  });
});
