import { describe, expect, it } from "vitest";
import { buildFolderTreeNodes } from "./folderTree";

describe("buildFolderTreeNodes", () => {
  it("nests top-level folders at depth 1 under root and computes tree guide metadata", () => {
    const nodes = buildFolderTreeNodes(["ai", "ai/openai", "db"], new Set(), "");
    expect(nodes).toEqual([
      {
        path: "ai",
        name: "ai",
        depth: 1,
        branch: true,
        expanded: true,
        isLast: false,
        ancestorGuides: [],
      },
      {
        path: "ai/openai",
        name: "openai",
        depth: 2,
        branch: false,
        expanded: true,
        isLast: true,
        ancestorGuides: [true],
      },
      {
        path: "db",
        name: "db",
        depth: 1,
        branch: false,
        expanded: true,
        isLast: true,
        ancestorGuides: [],
      },
    ]);
  });

  it("synthesizes missing parent folders when given deeply nested paths", () => {
    const nodes = buildFolderTreeNodes(["prod/ai/openai"], new Set(), "");
    expect(nodes.map((node) => [node.path, node.depth, node.branch])).toEqual([
      ["prod", 1, true],
      ["prod/ai", 2, true],
      ["prod/ai/openai", 3, false],
    ]);
  });

  it("respects root and branch folding unless a search query is active", () => {
    expect(buildFolderTreeNodes(["ai", "ai/openai"], new Set(), "", true)).toEqual([]);
    expect(buildFolderTreeNodes(["ai", "ai/openai"], new Set(["ai"]), "")).toHaveLength(1);
    expect(
      buildFolderTreeNodes(["ai", "ai/openai"], new Set(["ai"]), "openai", true).map((n) => n.path),
    ).toEqual(["ai", "ai/openai"]);
  });
});
