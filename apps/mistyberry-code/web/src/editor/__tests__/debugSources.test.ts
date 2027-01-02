import { effectScope, nextTick, reactive } from "vue";
import { expect, it } from "vitest";
import { useDebugSources, type DebugSources } from "../helpers/debugSources";
import { debugLanguage, isTypeScriptEntry } from "../helpers/debugLanguages";

function script(path: string) {
  return {
    key: path,
    relativePath: path,
    rootPath: "/work",
    isBinary: false,
    isTooLarge: false,
    content: "private",
    etag: "v1",
    dirty: false,
    saving: false,
    conflict: null,
    viewMode: "code" as const,
    cursor: { lineNumber: 1, column: 1 },
  };
}
function fixture(path: string, embedded = true) {
  const tab = script(path);
  const props = reactive({
    embedded,
    debugEnabled: true,
    canRead: true,
    currentRootPath: "/work",
    tabs: [tab],
    activeTab: tab,
  });
  const events: DebugSources[] = [];
  const scope = effectScope();
  const debug = scope.run(() => useDebugSources(props, new Map(), (value) => events.push(value)))!;
  return { props, events, debug, scope };
}
it.each([
  ["src/main.py", "pdb", false],
  ["index.js", "node", false],
  ["index.cjs", "node", false],
  ["index.mjs", "node", false],
  ["含 空格/示例.ts", "node", true],
  ["src/main.cts", "node", true],
  ["src/main.mts", "node", true],
  ["src/main.c", "gdb", false],
  ["src/main.cc", "gdb", false],
  ["src/main.cpp", "gdb", false],
  ["src/main.cxx", "gdb", false],
  ["src/main.C", "gdb", false],
  ["src/main.c++", "gdb", false],
] as const)(
  "selects the debugger and reports versions without code for %s",
  async (path, engine, typescript) => {
    expect(debugLanguage(path)).toBe(engine);
    expect(isTypeScriptEntry(path)).toBe(typescript);
    const { props, events, scope } = fixture(path);
    expect(events).toEqual([
      { root: "/work", active: path, files: [{ path, etag: "v1", lines: [], dirty: false }] },
    ]);
    const moved = { ...props.activeTab, cursor: { lineNumber: 2, column: 3 } };
    props.tabs = [moved];
    props.activeTab = moved;
    await nextTick();
    expect(events).toHaveLength(1);
    props.activeTab.dirty = true;
    await nextTick();
    expect(events.at(-1)?.files[0]?.dirty).toBe(true);
    props.activeTab.etag = "v2";
    props.activeTab.dirty = false;
    await nextTick();
    expect(events.at(-1)?.files).toEqual([{ path, etag: "v2", lines: [], dirty: false }]);
    scope.stop();
    expect(events.at(-1)).toEqual({ root: "", active: "", files: [] });
  },
);
it("clears the snapshot on revocation, tab switch and root change", async () => {
  const { props, events, scope, debug } = fixture("a.py");
  props.debugEnabled = false;
  await nextTick();
  expect(events.at(-1)?.root).toBe("");
  props.debugEnabled = true;
  const other = script("b.mjs");
  props.tabs.push(other);
  props.activeTab = other;
  await nextTick();
  expect(events.at(-1)?.active).toBe("b.mjs");
  props.currentRootPath = "/elsewhere";
  await nextTick();
  expect(events.at(-1)).toEqual({ root: "/elsewhere", active: "", files: [] });
  props.canRead = false;
  await nextTick();
  expect(debug.active.value).toBeNull();
  expect(events.at(-1)).toEqual({ root: "", active: "", files: [] });
  scope.stop();
});
it.each(["x.js", "x.mts", "x.cpp"])("keeps %s out of standalone debugging", (path) => {
  const independent = fixture(path, false);
  independent.scope.stop();
  expect(independent.events).toEqual([]);
});
it.each([
  "index.d.ts",
  "src/index.d.cts",
  "src/index.d.mts",
  "view.tsx",
  "src/item.h",
  "item.hh",
  "item.hpp",
  "item.hxx",
  "item.h++",
  "src/app.cpp.bak",
  "item.cs",
])("ignores unsupported entry %s", (path) => {
  expect(debugLanguage(path)).toBeUndefined();
  expect(isTypeScriptEntry(path)).toBe(false);
  const unsupported = fixture(path);
  expect(unsupported.debug.active.value).toBeNull();
  expect(unsupported.events).toEqual([{ root: "/work", active: "", files: [] }]);
  unsupported.scope.stop();
});
it("drops binary or oversized files even with a supported extension", async () => {
  const { props, events, scope, debug } = fixture("src/sample.cpp");
  props.activeTab.isBinary = true;
  await nextTick();
  expect(debug.active.value).toBeNull();
  expect(events.at(-1)?.files).toEqual([]);
  props.activeTab.isBinary = false;
  props.activeTab.isTooLarge = true;
  await nextTick();
  expect(debug.active.value).toBeNull();
  expect(events.at(-1)?.files).toEqual([]);
  scope.stop();
});
