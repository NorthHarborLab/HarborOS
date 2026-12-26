import { describe, expect, it } from "vitest";
import {
  EditorNavigationHistory,
  type EditorNavigationLocation,
} from "../helpers/navigationHistory";

const loc = (relativePath: string, lineNumber = 1, column = 1): EditorNavigationLocation => ({
  rootPath: "/workspace/demo",
  relativePath,
  lineNumber,
  column,
});

describe("EditorNavigationHistory", () => {
  it("tracks file switches and navigates back and forward to exact cursor locations", async () => {
    const history = new EditorNavigationHistory();
    history.record(loc("src/a.ts", 12, 4));
    history.record(loc("src/a.ts", 14, 9)); // small edit slides current anchor
    expect(history.canGoBack).toBe(false);

    // Jump to another file (e.g. go to definition / tab click)
    history.record(loc("src/b.ts", 88, 2), { explicit: true });
    expect(history.canGoBack).toBe(true);
    expect(history.canGoForward).toBe(false);

    const visited: EditorNavigationLocation[] = [];
    expect(
      await history.step("back", (target) => {
        visited.push(target);
        // Re-entrant cursor updates during navigation must be ignored
        history.record(loc("src/ignored.ts", 1, 1), { explicit: true });
      }),
    ).toBe(true);
    expect(visited.at(-1)).toEqual(loc("src/a.ts", 14, 9));
    expect(history.canGoBack).toBe(false);
    expect(history.canGoForward).toBe(true);

    expect(
      await history.step("forward", (target) => {
        visited.push(target);
      }),
    ).toBe(true);
    expect(visited.at(-1)).toEqual(loc("src/b.ts", 88, 2));
  });

  it("records large in-file cursor jumps while ignoring adjacent line edits", async () => {
    const history = new EditorNavigationHistory({ sameFileLineThreshold: 10 });
    history.record(loc("src/app.vue", 20, 1));
    history.record(loc("src/app.vue", 23, 5));
    history.record(loc("src/app.vue", 26, 2));
    expect(history.canGoBack).toBe(false);

    // Jump 80 lines down in the same file
    history.record(loc("src/app.vue", 106, 1));
    expect(history.canGoBack).toBe(true);

    let landed: EditorNavigationLocation | undefined;
    await history.step("back", (target) => {
      landed = target;
    });
    expect(landed).toEqual(loc("src/app.vue", 26, 2));

    await history.step("forward", (target) => {
      landed = target;
    });
    expect(landed).toEqual(loc("src/app.vue", 106, 1));
  });

  it("clears forward stack on new navigation branch and rolls back failed steps", async () => {
    const history = new EditorNavigationHistory();
    history.record(loc("a.ts", 1, 1));
    history.record(loc("b.ts", 10, 1), { explicit: true });
    await history.step("back", () => true);
    expect(history.canGoForward).toBe(true);

    // Failed forward step restores stacks cleanly
    expect(await history.step("forward", () => false)).toBe(false);
    expect(history.canGoForward).toBe(true);

    // New jump clears forward stack
    history.record(loc("c.ts", 30, 1), { explicit: true });
    expect(history.canGoForward).toBe(false);
  });
});
