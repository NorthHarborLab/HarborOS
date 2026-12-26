import { describe, expect, it } from "vitest";
import type { QuickOpenCandidate } from "../../editor/definitions/types";
import {
  filterQuickOpenCandidates,
  matchCodeStudioShortcut,
  splitSearchMatchPreview,
  toMonacoRevealTarget,
} from "../../editor/helpers/searchAndShortcuts";

describe("code-studio search match positioning, quick open ranking and keyboard shortcuts", () => {
  it("matches Ctrl/Cmd shortcuts without hijacking Alt combinations", () => {
    expect(
      matchCodeStudioShortcut({
        key: "p",
        ctrlKey: true,
        metaKey: false,
        shiftKey: false,
        altKey: false,
      }),
    ).toBe("quick-open");

    expect(
      matchCodeStudioShortcut({
        key: "S",
        ctrlKey: false,
        metaKey: true,
        shiftKey: false,
        altKey: false,
      }),
    ).toBe("save");

    expect(
      matchCodeStudioShortcut({
        key: "S",
        ctrlKey: true,
        metaKey: false,
        shiftKey: true,
        altKey: false,
      }),
    ).toBe("save-all");

    expect(
      matchCodeStudioShortcut({
        key: "f",
        ctrlKey: true,
        metaKey: false,
        shiftKey: true,
        altKey: false,
      }),
    ).toBe("global-search");

    expect(
      matchCodeStudioShortcut({
        key: "d",
        ctrlKey: true,
        metaKey: false,
        shiftKey: true,
        altKey: false,
      }),
    ).toBe("toggle-diff");

    expect(
      matchCodeStudioShortcut({
        key: "p",
        ctrlKey: true,
        metaKey: false,
        shiftKey: false,
        altKey: true,
      }),
    ).toBeNull();

    expect(
      matchCodeStudioShortcut({
        key: "ArrowLeft",
        ctrlKey: false,
        metaKey: false,
        shiftKey: false,
        altKey: true,
      }),
    ).toBe("navigate-back");

    expect(
      matchCodeStudioShortcut({
        key: "ArrowRight",
        ctrlKey: false,
        metaKey: false,
        shiftKey: false,
        altKey: true,
      }),
    ).toBe("navigate-forward");
  });

  it("splits search preview line accurately around 1-based column and matchLength", () => {
    const segments = splitSearchMatchPreview({
      line: 24,
      column: 10,
      matchLength: 11,
      lineText: "  return createStore(initialState);",
    });
    expect(segments).toEqual({
      before: "  return ",
      match: "createStore",
      after: "(initialState);",
    });
  });

  it("normalizes Monaco 1-based reveal coordinates and selection range safely", () => {
    expect(toMonacoRevealTarget({ line: 18, column: 5, matchLength: 6 })).toEqual({
      lineNumber: 18,
      column: 5,
      endColumn: 11,
    });
    expect(toMonacoRevealTarget({ line: 0, column: -3 })).toEqual({
      lineNumber: 1,
      column: 1,
      endColumn: 1,
    });
  });

  it("ranks Quick Open candidates by exact/prefix filename and prioritizes open tabs", () => {
    const candidates: QuickOpenCandidate[] = [
      {
        relativePath: "docs/router-guide.md",
        name: "router-guide.md",
        directory: "docs",
        isOpenTab: false,
        gitStatus: null,
      },
      {
        relativePath: "src/router.ts",
        name: "router.ts",
        directory: "src",
        isOpenTab: false,
        gitStatus: "M",
      },
      {
        relativePath: "src/utils/helper.ts",
        name: "helper.ts",
        directory: "src/utils",
        isOpenTab: true,
        gitStatus: null,
      },
    ];

    const emptyQueryOrder = filterQuickOpenCandidates(candidates, "");
    expect(emptyQueryOrder[0]?.relativePath).toBe("src/utils/helper.ts");

    const routerQueryOrder = filterQuickOpenCandidates(candidates, "router.ts");
    expect(routerQueryOrder[0]?.relativePath).toBe("src/router.ts");
  });
});
