import type * as Monaco from "monaco-editor";
import { afterEach, describe, expect, it, vi } from "vitest";
import {
  MAX_GUTTER_DIFF_LINES,
  applyInlayHintsOption,
  applyStickyScrollOption,
  bindEditorEnhancements,
  buildGutterDiffDecorations,
  buildRollbackHunkEdit,
  type ActiveTabEnhancementContext,
  type BindEditorEnhancementsOptions,
  type GitHeadContentResponse,
  type GutterHunkPopoverPayload,
  computeGitHunks,
  computeHunkPopoverPosition,
  hunkPopoverKeyAction,
  discoverUnitTests,
  findHunkAtLine,
  parseLspInlayHints,
  rollbackHunk,
  type RollbackEditorLike,
  type RollbackModelLike,
  type RollbackRangeCoords,
} from "../helpers/editorEnhancements";

class MockRange implements RollbackRangeCoords {
  public readonly startLineNumber: number;
  public readonly startColumn: number;
  public readonly endLineNumber: number;
  public readonly endColumn: number;

  public constructor(
    startLineNumber: number,
    startColumn: number,
    endLineNumber: number,
    endColumn: number,
  ) {
    this.startLineNumber = startLineNumber;
    this.startColumn = startColumn;
    this.endLineNumber = endLineNumber;
    this.endColumn = endColumn;
  }
}

class InMemoryTextModel implements RollbackModelLike {
  private value: string;
  private readonly eol: "\n" | "\r\n";

  public constructor(initial: string, eol: "\n" | "\r\n" = "\n") {
    this.eol = eol;
    this.value = initial;
  }

  public getValue(): string {
    return this.value;
  }

  public getEOL(): string {
    return this.eol;
  }

  private rawLines(): string[] {
    return this.value.split(this.eol);
  }

  public getLineCount(): number {
    return this.rawLines().length;
  }

  public getLineMaxColumn(lineNumber: number): number {
    const line = this.rawLines()[lineNumber - 1] ?? "";
    return line.length + 1;
  }

  public positionToOffset(lineNumber: number, column: number): number {
    const lines = this.rawLines();
    let offset = 0;
    const line = lines[lineNumber - 1];
    if (line === undefined || column < 1 || column > line.length + 1) {
      throw new Error(`Invalid Monaco position ${lineNumber}:${column}`);
    }
    for (let i = 0; i < lineNumber - 1; i++) {
      offset += lines[i]!.length + this.eol.length;
    }
    return offset + column - 1;
  }

  public applyEdit(range: RollbackRangeCoords, text: string): void {
    const start = this.positionToOffset(range.startLineNumber, range.startColumn);
    const end = this.positionToOffset(range.endLineNumber, range.endColumn);
    this.value = this.value.slice(0, start) + text + this.value.slice(end);
  }
}

function createMockEditor(model: InMemoryTextModel): {
  editor: RollbackEditorLike<MockRange>;
  undo: () => void;
  undoStops: number;
} {
  const history: string[] = [];
  let undoStops = 0;
  return {
    get undoStops() {
      return undoStops;
    },
    editor: {
      pushUndoStop() {
        undoStops++;
        return true;
      },
      executeEdits(_source, edits) {
        history.push(model.getValue());
        for (const edit of edits) {
          model.applyEdit(edit.range, edit.text ?? "");
        }
        return true;
      },
    },
    undo() {
      const prev = history.pop();
      if (prev !== undefined) {
        model.applyEdit(
          {
            startLineNumber: 1,
            startColumn: 1,
            endLineNumber: model.getLineCount(),
            endColumn: model.getLineMaxColumn(model.getLineCount()),
          },
          prev,
        );
      }
    },
  };
}

describe("computeGitHunks", () => {
  it("computes added hunks at line 1, middle, EOF, and untracked files", () => {
    const head = "alpha\nbeta\ngamma\n";
    const current = "header\nalpha\ninserted-1\ninserted-2\nbeta\ngamma\nfooter\n";

    const hunks = computeGitHunks(head, current);
    expect(hunks).toHaveLength(3);

    expect(hunks[0]).toMatchObject({
      kind: "added",
      oldStartLine: 1,
      oldLines: [],
      newStartLine: 1,
      newEndLine: 1,
      newLines: ["header"],
    });
    expect(hunks[1]).toMatchObject({
      kind: "added",
      oldStartLine: 2,
      oldLines: [],
      newStartLine: 3,
      newEndLine: 4,
      newLines: ["inserted-1", "inserted-2"],
    });
    expect(hunks[2]).toMatchObject({
      kind: "added",
      oldStartLine: 4,
      oldLines: [],
      newStartLine: 7,
      newEndLine: 7,
      newLines: ["footer"],
    });

    const untracked = computeGitHunks("", "one\ntwo", { existsInHead: false });
    expect(untracked).toHaveLength(1);
    expect(untracked[0]).toMatchObject({
      kind: "added",
      newStartLine: 1,
      newEndLine: 2,
      newLines: ["one", "two"],
    });
  });

  it("computes deleted hunks at line 1, middle, and EOF with accurate gutter matching", () => {
    const head = "line1\nline2\nline3\nline4\nline5";
    const current = "line2\nline4";

    const hunks = computeGitHunks(head, current);
    expect(hunks).toHaveLength(3);

    // Deleted line1 before new line 1
    expect(hunks[0]).toMatchObject({
      kind: "deleted",
      oldStartLine: 1,
      oldLines: ["line1"],
      newStartLine: 1,
      newEndLine: 0,
      newLines: [],
    });
    // Deleted line3 between new line 1 (line2) and new line 2 (line4)
    expect(hunks[1]).toMatchObject({
      kind: "deleted",
      oldStartLine: 3,
      oldLines: ["line3"],
      newStartLine: 2,
      newEndLine: 1,
      newLines: [],
    });
    // Deleted line5 at EOF after new line 2 (line4)
    expect(hunks[2]).toMatchObject({
      kind: "deleted",
      oldStartLine: 5,
      oldLines: ["line5"],
      newStartLine: 3,
      newEndLine: 2,
      newLines: [],
    });

    expect(findHunkAtLine(hunks, 1, 2)?.hunk.oldLines).toEqual(["line1"]);
    expect(findHunkAtLine(hunks, 2, 2)?.hunk.oldLines).toEqual(["line5"]);

    const decorations = buildGutterDiffDecorations({ Range: MockRange }, hunks, 2);
    expect(decorations[0]?.options.linesDecorationsClassName).toContain(
      "cs-gutter-diff-deleted-top",
    );
    expect(decorations[1]?.options.linesDecorationsClassName).toBe("cs-gutter-diff-deleted");
  });

  it("computes modified hunks and ignores pure CRLF vs LF differences", () => {
    expect(computeGitHunks("a\r\nb\r\nc\r\n", "a\nb\nc\n")).toEqual([]);

    const hunks = computeGitHunks("a\nb\nc\nd\n", "a\nB1\nB2\nd\n");
    expect(hunks).toHaveLength(1);
    expect(hunks[0]).toMatchObject({
      kind: "modified",
      oldStartLine: 2,
      oldLines: ["b", "c"],
      newStartLine: 2,
      newEndLine: 3,
      newLines: ["B1", "B2"],
    });
  });

  it("gracefully caps diff computation when line count exceeds 15,000 lines", () => {
    const huge = Array.from({ length: MAX_GUTTER_DIFF_LINES + 5 }, (_, i) => `line-${i}`).join(
      "\n",
    );
    expect(computeGitHunks(huge, `${huge}\nextra`)).toEqual([]);
  });
});

describe("rollbackHunk", () => {
  const api = { Range: MockRange };

  it("restores pure additions, modifications, and deletions at BOF, middle, and EOF with LF", () => {
    const cases: Array<{ head: string; current: string }> = [
      // Pure additions at BOF, middle, EOF (with & without trailing newline)
      { head: "a\nb\nc\n", current: "top\na\nb\nc\n" },
      { head: "a\nb\nc\n", current: "a\nmid1\nmid2\nb\nc\n" },
      { head: "a\nb\nc\n", current: "a\nb\nc\nend\n" },
      { head: "a\nb\nc", current: "a\nb\nc\nend" },
      { head: "a\nb\n", current: "a\nb\ntypedOnLastLine" },
      // Modifications
      { head: "a\nb\nc\n", current: "A1\nA2\nb\nc\n" },
      { head: "a\nb\nc\n", current: "a\nB_MOD\nc\n" },
      { head: "a\nb\nc", current: "a\nb\nC1\nC2" },
      // Pure deletions at BOF, middle, EOF, and entire buffer
      { head: "a\nb\nc\n", current: "b\nc\n" },
      { head: "a\nb\nc\n", current: "a\nc\n" },
      { head: "a\nb\nc\n", current: "a\nb\n" },
      { head: "a\nb\nc", current: "a\nb" },
      { head: "a\nb\nc\n", current: "" },
    ];

    for (const { head, current } of cases) {
      const hunks = computeGitHunks(head, current);
      expect(hunks).toHaveLength(1);
      const model = new InMemoryTextModel(current, "\n");
      const mock = createMockEditor(model);
      expect(rollbackHunk(api, mock.editor, model, hunks[0]!)).toBe(true);
      expect(model.getValue()).toBe(head);
      expect(mock.undoStops).toBe(2);

      mock.undo();
      expect(model.getValue()).toBe(current);
    }
  });

  it("preserves CRLF (\\r\\n) model line endings when rolling back hunks", () => {
    const head = "using System;\r\n\r\nnamespace Demo;\r\npublic class Foo {}\r\n";
    const current =
      "using System;\r\nusing System.Linq;\r\n\r\nnamespace Demo;\r\npublic class Bar {\r\n  public int X;\r\n}\r\n";

    // Roll back hunk 2 (modified class) then hunk 1 (added using)
    let hunks = computeGitHunks(head, current);
    expect(hunks).toHaveLength(2);

    const model = new InMemoryTextModel(current, "\r\n");
    const mock = createMockEditor(model);

    expect(rollbackHunk(api, mock.editor, model, hunks[1]!)).toBe(true);
    hunks = computeGitHunks(head, model.getValue());
    expect(hunks).toHaveLength(1);
    expect(rollbackHunk(api, mock.editor, model, hunks[0]!)).toBe(true);

    expect(model.getValue()).toBe(head);
    expect(model.getValue().includes("\r\n")).toBe(true);
  });
});

describe("discoverUnitTests", () => {
  it("extracts C# file-scoped namespace, class, and [Fact]/[Theory] methods while ignoring XML comments", () => {
    const csharpSource = `
using Xunit;

namespace MistyBerry.Kernel.Tests;

/// <summary>
/// 验证 [Fact] 注释中的标记不会被误判为测试方法
/// </summary>
public sealed class OrderPipelineTests(ITestOutputHelper output)
{
    /// <summary>
    /// 验证基础创建流程
    /// </summary>
    [Fact]
    public async Task<int> ShouldCreateOrderAsync()
    {
        return 1;
    }

    /// <summary>
    /// 验证多组参数与泛型返回值
    /// </summary>
    [Theory]
    [InlineData("alpha", 1)]
    [InlineData("beta", 2)]
    public void ShouldComputeDiscount<T>(string code, int count)
    {
    }
}
`;
    const discovered = discoverUnitTests(csharpSource, "csharp", "Tests/OrderPipelineTests.cs");
    expect(discovered).toHaveLength(2);

    expect(discovered[0]).toMatchObject({
      framework: "csharp",
      attributeOrCall: "Fact",
      name: "ShouldCreateOrderAsync",
      namespaceName: "MistyBerry.Kernel.Tests",
      className: "OrderPipelineTests",
      fullyQualifiedName: "MistyBerry.Kernel.Tests.OrderPipelineTests.ShouldCreateOrderAsync",
      filter: "MistyBerry.Kernel.Tests.OrderPipelineTests.ShouldCreateOrderAsync",
    });
    expect(discovered[0]!.attributeLine).toBeLessThan(discovered[0]!.declarationLine);

    // Multiple [InlineData] attributes on [Theory] must not produce duplicate entries
    expect(discovered[1]).toMatchObject({
      framework: "csharp",
      attributeOrCall: "Theory",
      name: "ShouldComputeDiscount",
      fullyQualifiedName: "MistyBerry.Kernel.Tests.OrderPipelineTests.ShouldComputeDiscount",
      filter: "MistyBerry.Kernel.Tests.OrderPipelineTests.ShouldComputeDiscount",
    });
  });

  it("handles block-scoped namespaces, NUnit [Test], MSTest [TestMethod], and global classes without namespace", () => {
    const blockNsSource = `
namespace Outer.Space
{
    public class CalculatorTests
    {
        [NUnit.Framework.Test]
        public void AddsTwoNumbers() {}
    }
}

public class GlobalSmokeTests
{
    [TestMethod]
    public (bool Ok, string Message) RunsWithoutNamespace() => (true, "ok");
}
`;
    const discovered = discoverUnitTests(blockNsSource, "csharp");
    expect(discovered).toHaveLength(2);
    expect(discovered[0]?.filter).toBe("Outer.Space.CalculatorTests.AddsTwoNumbers");
    expect(discovered[1]?.filter).toBe("GlobalSmokeTests.RunsWithoutNamespace");
  });

  it("discovers TypeScript / JavaScript describe + it / test cases while ignoring comments", () => {
    const tsSource = `
import { describe, it, test } from "vitest";

// test("commented out test", () => {});
describe("GitDiff", () => {
  it("computes added lines", () => {});
  test.concurrent('handles CRLF cleanly', async () => {});
});
`;
    const discovered = discoverUnitTests(tsSource, "typescript", "src/diff.test.ts");
    expect(discovered).toHaveLength(2);
    expect(discovered[0]).toMatchObject({
      framework: "js",
      attributeOrCall: "it",
      name: "computes added lines",
      className: "GitDiff",
      filter: "computes added lines",
    });
    expect(discovered[1]).toMatchObject({
      framework: "js",
      attributeOrCall: "test",
      name: "handles CRLF cleanly",
      className: "GitDiff",
    });
  });
});

describe("parseLspInlayHints & editor option helpers", () => {
  it("parses LSP 0-based InlayHint[] with string labels, InlayHintLabelPart[], kind, padding, and textEdits", () => {
    const rawLspResponse = [
      {
        position: { line: 9, character: 14 },
        label: ": OrderSummary",
        kind: 1,
        paddingLeft: false,
        paddingRight: true,
        tooltip: { kind: "markdown", value: "`MistyBerry.Orders.OrderSummary`" },
        textEdits: [
          {
            range: {
              start: { line: 9, character: 14 },
              end: { line: 9, character: 14 },
            },
            newText: ": OrderSummary",
          },
        ],
      },
      {
        position: { line: 12, character: 20 },
        label: [{ value: "workspaceId", tooltip: "Parameter workspaceId: string" }, { value: ":" }],
        kind: 2,
        paddingRight: true,
      },
      // Malformed items should be ignored safely
      { position: { line: 1, character: 0 }, label: "" },
      null,
    ];

    const parsed = parseLspInlayHints(rawLspResponse);
    expect(parsed).toHaveLength(2);

    expect(parsed[0]).toEqual({
      position: { lineNumber: 10, column: 15 },
      label: ": OrderSummary",
      kind: 1,
      paddingLeft: false,
      paddingRight: true,
      tooltip: { kind: "markdown", value: "`MistyBerry.Orders.OrderSummary`" },
      textEdits: [
        {
          range: {
            startLineNumber: 10,
            startColumn: 15,
            endLineNumber: 10,
            endColumn: 15,
          },
          text: ": OrderSummary",
        },
      ],
    });

    expect(parsed[1]).toEqual({
      position: { lineNumber: 13, column: 21 },
      label: [{ label: "workspaceId", tooltip: "Parameter workspaceId: string" }, { label: ":" }],
      kind: 2,
      paddingRight: true,
    });
  });

  it("applies Sticky Scroll (maxLineCount: 4) and Inlay Hints options cleanly", () => {
    const applied: unknown[] = [];
    const fakeEditor = {
      updateOptions(opts: unknown) {
        applied.push(opts);
      },
    };
    applyStickyScrollOption(fakeEditor, true);
    applyStickyScrollOption(fakeEditor, false);
    applyInlayHintsOption(fakeEditor, true);
    applyInlayHintsOption(fakeEditor, false);

    expect(applied).toEqual([
      { stickyScroll: { enabled: true, maxLineCount: 4 } },
      { stickyScroll: { enabled: false, maxLineCount: 4 } },
      { inlayHints: { enabled: "on" } },
      { inlayHints: { enabled: "off" } },
    ]);
  });
});

describe("hunk isolation and exact EOF edits", () => {
  const api = { Range: MockRange };

  for (const eol of ["\n", "\r\n"] as const) {
    const convert = (text: string) => text.replaceAll("\n", eol);
    it.each([
      ["a\nb", "\na\n\nb\n\n", ["a\n\nb\n\n", "\na\nb\n\n", "\na\n\nb"]],
      ["\na\n\nb\n\n", "a\nb", ["\na\nb", "a\n\nb", "a\nb\n\n"]],
      [
        "old\nx\nold2\ny\nold3\n",
        "first\nx\nmiddle\ny\nlast",
        ["old\nx\nmiddle\ny\nlast", "first\nx\nold2\ny\nlast", "first\nx\nmiddle\ny\nold3\n"],
      ],
      [
        "drop\nx\ny\nold",
        "x\nadd\ny\nnew\n",
        ["drop\nx\nadd\ny\nnew\n", "x\ny\nnew\n", "x\nadd\ny\nold"],
      ],
    ] as const)(
      "isolates each of three hunks in %j with " + JSON.stringify(eol),
      (head, working, expected) => {
        const current = convert(working);
        const hunks = computeGitHunks(head, current);
        expect(hunks).toHaveLength(3);
        hunks.forEach((hunk, i) => {
          const model = new InMemoryTextModel(current, eol);
          const mock = createMockEditor(model);
          expect(rollbackHunk(api, mock.editor, model, hunk)).toBe(true);
          expect(model.getValue()).toBe(convert(expected[i]!));
          expect(mock.undoStops).toBe(2);
          mock.undo();
          expect(model.getValue()).toBe(current);
        });
      },
    );

    it.each([
      ["x", "x\n"],
      ["x\n", "x"],
      ["x\n", "y"],
      ["x", "y\n"],
      ["\n", ""],
      ["", "\n"],
      ["", "\n\n"],
      ["\n\n", ""],
      ["\n", "value"],
      ["value", "\n"],
      ["\nabc", "abc"],
      ["abc", "\nabc"],
      ["a\n\nb", "a\nb"],
      ["a\nb", "a\n\nb"],
      ["a\n\n", "a"],
      ["a", "a\n\n"],
      ["a\nb", "a\n"],
      ["a\nb\n", "a"],
      ["a\n", "a\nb"],
      ["a", "a\nb\n"],
    ])("restores %j from %j with " + JSON.stringify(eol), (head, working) => {
      const model = new InMemoryTextModel(convert(working), eol);
      const hunks = computeGitHunks(head, model.getValue());
      expect(hunks).toHaveLength(1);
      const edit = buildRollbackHunkEdit(model, hunks[0]!)!;
      model.applyEdit(edit.range, edit.text);
      expect(model.getValue()).toBe(convert(head));
    });
  }

  it("gives an unchanged last line a separate marker when its terminator changes", () => {
    const model = new InMemoryTextModel("new\nkeep\nend");
    const hunks = computeGitHunks("old\nkeep\nend\n", model.getValue());
    expect(hunks).toHaveLength(2);
    expect(hunks[1]).toMatchObject({
      kind: "modified",
      newStartLine: 3,
      oldHasTrailingNewline: true,
      newHasTrailingNewline: false,
    });
    rollbackHunk(api, createMockEditor(model).editor, model, hunks[1]!);
    expect(model.getValue()).toBe("new\nkeep\nend\n");
  });

  it("round-trips every pair of short documents with repeated and blank lines", () => {
    const documents = new Set([""]);
    let rows = [""];
    for (let n = 0; n < 3; n++) {
      rows = rows.flatMap((prefix) => ["", "a", "b"].map((line) => prefix + line + "\n"));
      for (const row of rows) {
        documents.add(row);
        documents.add(row.slice(0, -1));
      }
    }
    for (const head of documents) {
      for (const working of documents) {
        const model = new InMemoryTextModel(working);
        for (const hunk of computeGitHunks(head, working).reverse()) {
          const edit = buildRollbackHunkEdit(model, hunk)!;
          model.applyEdit(edit.range, edit.text);
        }
        expect(model.getValue(), JSON.stringify({ head, working })).toBe(head);
      }
    }
  });

  it("refuses stale content and out-of-bounds edits without touching undo history", () => {
    const model = new InMemoryTextModel("other");
    const mock = createMockEditor(model);
    const hunk = computeGitHunks("original", "changed")[0]!;
    expect(rollbackHunk(api, mock.editor, model, hunk)).toBe(false);
    expect(buildRollbackHunkEdit(model, { ...hunk, newStartLine: 0 })).toBeNull();
    expect(buildRollbackHunkEdit(model, computeGitHunks("a\nb\nc", "a\nb")[0]!)).toBeNull();
    expect(mock.undoStops).toBe(0);
    expect(model.getValue()).toBe("other");
  });

  it("honors the inclusive logical line limit on either side, including blank and untracked files", () => {
    const limit = "\r\n".repeat(MAX_GUTTER_DIFF_LINES);
    const over = limit + "x";
    expect(computeGitHunks("", limit)[0]?.newLines).toHaveLength(MAX_GUTTER_DIFF_LINES);
    expect(computeGitHunks(over, "")).toEqual([]);
    expect(computeGitHunks("", over)).toEqual([]);
    expect(computeGitHunks("", over, { existsInHead: false })).toEqual([]);
    expect(computeGitHunks("a", "b", { maxLines: 0 })).toEqual([]);
    expect(computeGitHunks("a\nb", "b", { maxLines: 1 })).toEqual([]);
  });

  it("keeps common boundaries intact when the Myers edit budget is exhausted", () => {
    const head = "first\n" + "old\n".repeat(2500) + "last";
    const model = new InMemoryTextModel("first\nnew\nlast");
    const hunks = computeGitHunks(head, model.getValue());
    expect(hunks).toHaveLength(1);
    expect(hunks[0]).toMatchObject({ oldStartLine: 2, newStartLine: 2, newEndLine: 2 });
    rollbackHunk(api, createMockEditor(model).editor, model, hunks[0]!);
    expect(model.getValue()).toBe(head);
  });
});

describe("test discovery across lexical boundaries", () => {
  it("keeps nested C# scopes intact through interpolations, char literals and attribute arguments", () => {
    const source = `namespace A {
namespace B.C {
class Outer {
  char open = '{';
  string text = $"{{prefix}} {Foo("x")} {Foo("} [Fact] void Fake() { //")} {{suffix}}";
  string verbatim = $@"{Foo("/*")} {Bar($"x{Foo("}")}")}";
  class Inner {
    [Fact(DisplayName = "a (b) [c] ] }")]
    public void First() { char close = '}'; }
    [Theory, InlineData("] (")]
    public void Second(int n) {}
  }
  [global::NUnit.Framework.TestAttribute]
  public void Third() {}
}
}
class Other {
  string raw = """ [Fact] void Fake() {} """;
  [Other(false, Test)] public void NotATest() {}
  [TestMethod] public void Fourth() {}
}
}
class Global { [Fact] void Fifth() {} }`;
    const tests = discoverUnitTests(source.replaceAll("\n", "\r\n"), "csharp");
    expect(tests.map((test) => [test.attributeOrCall, test.filter])).toEqual([
      ["Fact", "A.B.C.Outer.Inner.First"],
      ["Theory", "A.B.C.Outer.Inner.Second"],
      ["Test", "A.B.C.Outer.Third"],
      ["TestMethod", "A.Other.Fourth"],
      ["Fact", "Global.Fifth"],
    ]);
    expect(tests[0]).toMatchObject({ attributeLine: 8, declarationLine: 9 });
  });

  it.each(["javascript", "typescript", "typescriptreact", "javascriptreact"])(
    "parses regex literals, division, nested suites and static titles in %s",
    (language) => {
      const source = String.raw`const url = /foo\/bar/;
const stars = /[/*]/; const slashes = /[//]/;
const fake = /test("fake")/;
const ratio = 8 / 2; // it("also fake")
describe("outer", () => {
  describe("inner", () => it("first", () => /\/\*/.test("/*")));
  test.only.each([[Math.max(1, 2)]])("second", () => {});
  url.test("not a test");
});
test("third", () => {});`;
      const tests = discoverUnitTests(source, language);
      expect(tests.map((test) => [test.fullyQualifiedName, test.declarationLine])).toEqual([
        ["outer inner first", 6],
        ["outer second", 7],
        ["third", 10],
      ]);
    },
  );

  it("ignores dynamic templates and distinguishes equal titles on one line", () => {
    const tests = discoverUnitTests(
      'it(`literal`, fn); test(`dynamic ${x}`, fn); it("literal", fn)',
      "typescript",
    );
    expect(tests.map((test) => test.name)).toEqual(["literal", "literal"]);
    expect(tests[0]?.id).not.toBe(tests[1]?.id);
  });
});

class MockEmitter<T> {
  readonly listeners = new Set<(value: T) => void>();
  readonly event = (listener: (value: T) => void) => {
    this.listeners.add(listener);
    return { dispose: () => this.listeners.delete(listener) };
  };
  fire(value: T) {
    this.listeners.forEach((listener) => listener(value));
  }
  dispose() {
    this.listeners.clear();
  }
}

class MockModel extends InMemoryTextModel {
  readonly uri = { toString: () => "file:///repo/suite.ts" };
  readonly changed = new MockEmitter<void>();
  readonly onDidChangeContent = this.changed.event;
  version = 1;
  disposed = false;
  language = "typescript";
  getVersionId() {
    return this.version;
  }
  getLanguageId() {
    return this.language;
  }
  isDisposed() {
    return this.disposed;
  }
  override applyEdit(range: RollbackRangeCoords, text: string) {
    super.applyEdit(range, text);
    this.version++;
    this.changed.fire();
  }
  get monaco() {
    return this as unknown as Monaco.editor.ITextModel;
  }
}

function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((done) => {
    resolve = done;
  });
  return { promise, resolve };
}

function makeToken() {
  const cancellation = new MockEmitter<void>();
  const token = { isCancellationRequested: false, onCancellationRequested: cancellation.event };
  return {
    token,
    cancellation,
    cancel() {
      token.isCancellationRequested = true;
      cancellation.fire();
    },
  };
}

function head(content: string): GitHeadContentResponse {
  return { content, existsInHead: true, isGitRepository: true, path: "suite.ts" };
}

function bindMock(text: string, overrides: Partial<BindEditorEnhancementsOptions> = {}) {
  const model = new MockModel(text);
  const ctx: ActiveTabEnhancementContext = {
    rootPath: "/repo",
    relativePath: "suite.ts",
    languageId: "typescript",
  };
  const state = {
    model: model as MockModel | null,
    scrollTop: 0,
    line: 1,
    sticky: true,
    inlay: true,
    tests: true,
    breakpoints: new Set<number>(),
  };
  const scroll = new MockEmitter<{ scrollTopChanged: boolean; scrollTop: number }>();
  const mouse = new MockEmitter<{
    target: { type: number; position: { lineNumber: number } };
    event: {
      posx: number;
      posy: number;
      target?: { classList: { contains(name: string): boolean } };
    };
  }>();
  const switched = new MockEmitter<void>();
  const collection = () => ({
    items: [] as Monaco.editor.IModelDeltaDecoration[],
    set(items: Monaco.editor.IModelDeltaDecoration[]) {
      this.items = items;
    },
    clear() {
      this.items = [];
    },
  });
  const diff = collection();
  const glyphs = collection();
  const collections = [diff, glyphs];
  const editor = {
    getModel: () => state.model,
    getPosition: () => ({ lineNumber: state.line, column: 1 }),
    setPosition: vi.fn(({ lineNumber }: { lineNumber: number }) => {
      state.line = lineNumber;
    }),
    getDomNode: () => ({ getBoundingClientRect: () => ({ left: 10, top: 20 }) }),
    getScrolledVisiblePosition: () => ({ left: 50, top: 30, height: 16 }),
    revealLineInCenterIfOutsideViewport: vi.fn(),
    focus: vi.fn(),
    getScrollTop: () => state.scrollTop,
    onDidScrollChange: scroll.event,
    onMouseDown: mouse.event,
    onDidChangeModel: switched.event,
    updateOptions: vi.fn<(options: Monaco.editor.IEditorOptions) => void>(),
    createDecorationsCollection: () => collections.shift(),
    pushUndoStop: vi.fn(),
    executeEdits: vi.fn((_source: string, edits: { range: MockRange; text: string }[]) => {
      for (const edit of edits) state.model!.applyEdit(edit.range, edit.text);
      return true;
    }),
  };

  let lenses!: Monaco.languages.CodeLensProvider;
  let hints!: Monaco.languages.InlayHintsProvider;
  let command!: (...args: unknown[]) => unknown;
  const disposeCommand = vi.fn();
  const disposeLens = vi.fn();
  const disposeInlay = vi.fn();
  const api = {
    Range: MockRange,
    Emitter: MockEmitter,
    editor: {
      MouseTargetType: { GUTTER_LINE_DECORATIONS: 4 },
      registerCommand(_name: string, handler: typeof command) {
        command = handler;
        return { dispose: disposeCommand };
      },
    },
    languages: {
      InlayHintKind: { Type: 1, Parameter: 2 },
      registerCodeLensProvider(_selector: unknown, provider: typeof lenses) {
        lenses = provider;
        return { dispose: disposeLens };
      },
      registerInlayHintsProvider(_selector: unknown, provider: typeof hints) {
        hints = provider;
        return { dispose: disposeInlay };
      },
    },
  };
  const open = vi.fn<(payload: GutterHunkPopoverPayload) => void>();
  const close = vi.fn();
  const bridge = {
    currentState: "ready",
    sendCustomRequest: vi.fn<(method: string, params: unknown) => Promise<unknown>>(),
  };
  const controller = bindEditorEnhancements(
    api as unknown as typeof Monaco,
    editor as unknown as Monaco.editor.IStandaloneCodeEditor,
    {
      getActiveContext: () => ctx,
      resolveModelContext: () => ({ ...ctx, bridge }),
      stickyScrollEnabled: () => state.sticky,
      inlayHintsEnabled: () => state.inlay,
      unitTestGutterEnabled: () => state.tests,
      getActiveBreakpointLines: () => state.breakpoints,
      onOpenHunkPopover: open,
      onCloseHunkPopover: close,
      editDebounceMs: 20,
      ...overrides,
    },
  );
  const provideHints = (token = makeToken().token) =>
    hints.provideInlayHints(model.monaco, new MockRange(0, -1, 99, 99) as Monaco.Range, token);
  return {
    model,
    state,
    ctx,
    editor,
    controller,
    scroll,
    mouse,
    switched,
    diff,
    glyphs,
    open,
    close,
    lenses,
    hints,
    provideHints,
    command,
    bridge,
    disposeCommand,
    disposeLens,
    disposeInlay,
  };
}

describe("bindEditorEnhancements", () => {
  afterEach(() => {
    vi.useRealTimers();
  });

  it("syncs sticky scroll at the top boundary and fires hint preference changes only once", () => {
    const { state, scroll, controller, editor, hints } = bindMock("");
    const changed = vi.fn();
    hints.onDidChangeInlayHints?.(changed);
    function move(top: number) {
      state.scrollTop = top;
      scroll.fire({ scrollTop: top, scrollTopChanged: true });
    }
    move(10);
    move(15);
    state.sticky = false;
    state.inlay = false;
    controller.syncPreferences();
    controller.syncPreferences();
    move(20);
    state.sticky = true;
    controller.syncPreferences();
    move(0);
    expect(editor.updateOptions.mock.calls.map(([arg]) => arg)).toEqual([
      { stickyScroll: { enabled: false, maxLineCount: 4 } },
      { inlayHints: { enabled: "on" } },
      { stickyScroll: { enabled: true, maxLineCount: 4 } },
      { stickyScroll: { enabled: false, maxLineCount: 4 } },
      { inlayHints: { enabled: "off" } },
      { stickyScroll: { enabled: true, maxLineCount: 4 } },
      { stickyScroll: { enabled: false, maxLineCount: 4 } },
    ]);
    expect(changed).toHaveBeenCalledTimes(1);
    controller.dispose();
  });

  it("refreshes inlay hints when the LSP becomes ready without toggling preferences", () => {
    const bridge = { currentState: "connecting", sendCustomRequest: vi.fn() };
    const { controller, hints } = bindMock("x", {
      resolveModelContext: () => ({ rootPath: "/repo", relativePath: "suite.ts", bridge }),
    });
    const changed = vi.fn();
    hints.onDidChangeInlayHints?.(changed);
    bridge.currentState = "ready";
    controller.syncPreferences();
    controller.syncPreferences();
    expect(changed).toHaveBeenCalledTimes(1);
    controller.dispose();
  });

  it("clamps outgoing and incoming LSP coordinates and filters malformed edits", async () => {
    const { controller, bridge, provideHints } = bindMock("first\nxy");
    const start = { line: -10, character: -1 };
    const end = { line: 99.8, character: 100 };
    bridge.sendCustomRequest.mockResolvedValue([
      {
        position: end,
        kind: 2,
        label: [{ value: "arg:" }],
        tooltip: { kind: "markdown", value: "**parameter**" },
        textEdits: [
          { range: { start, end }, newText: "arg:" },
          { range: { start: end, end: start }, newText: "reversed" },
          { range: { start: { line: NaN, character: 1 }, end }, newText: "invalid" },
        ],
      },
      { position: start, label: "type", kind: 1 },
      { position: { line: Infinity, character: 0 }, label: "bad" },
    ]);
    const result = await provideHints();
    expect(bridge.sendCustomRequest).toHaveBeenCalledWith("textDocument/inlayHint", {
      textDocument: { uri: "file:///repo/suite.ts" },
      range: { start: { line: 0, character: 0 }, end: { line: 1, character: 2 } },
    });
    expect(result?.hints).toMatchObject([
      {
        position: { lineNumber: 2, column: 3 },
        kind: 2,
        label: [{ label: "arg:" }],
        tooltip: { value: "**parameter**", isTrusted: false },
        textEdits: [{ range: new MockRange(1, 1, 2, 3), text: "arg:" }],
      },
      { position: { lineNumber: 1, column: 1 }, label: "type", kind: 1 },
    ]);
    controller.dispose();
  });

  it.each(["token", "disabled", "edit", "dispose", "switch"])(
    "releases pending hints on %s without waiting for the server",
    async (reason) => {
      const { model, state, controller, provideHints, bridge, switched } = bindMock("a");
      const request = deferred<unknown>();
      bridge.sendCustomRequest.mockReturnValue(request.promise);
      const { token, cancel, cancellation } = makeToken();
      const pending = provideHints(token);
      if (reason === "token") cancel();
      if (reason === "disabled") {
        state.inlay = false;
        controller.syncPreferences();
      }
      if (reason === "edit") model.applyEdit(new MockRange(1, 1, 1, 2), "b");
      if (reason === "dispose") controller.dispose();
      if (reason === "switch") {
        state.model = null;
        switched.fire();
      }
      expect((await pending)?.hints).toEqual([]);
      expect(cancellation.listeners.size).toBe(0);
      request.resolve([{ position: { line: 0, character: 0 }, label: "stale" }]);
      controller.dispose();
    },
  );

  it("skips unavailable or cancelled requests and suppresses stale or failed responses", async () => {
    const { bridge, controller, provideHints, model } = bindMock("a");
    const { token, cancel } = makeToken();
    cancel();
    expect((await provideHints(token))?.hints).toEqual([]);
    bridge.currentState = "starting";
    expect(await provideHints()).toBeUndefined();
    expect(bridge.sendCustomRequest).not.toHaveBeenCalled();
    bridge.currentState = "ready";
    bridge.sendCustomRequest.mockRejectedValueOnce(new Error("offline"));
    expect((await provideHints())?.hints).toEqual([]);
    bridge.sendCustomRequest.mockResolvedValueOnce([
      { label: "x", position: { line: 0, character: 0 } },
    ]);
    const pending = provideHints();
    model.version++;
    expect((await pending)?.hints).toEqual([]);
    controller.dispose();
  });

  it("runs CodeLens commands once, updates statuses, and keeps breakpoints and same-line glyphs separate", async () => {
    const pending = deferred<unknown>();
    const run = vi
      .fn()
      .mockReturnValueOnce(pending.promise)
      .mockRejectedValueOnce(new Error("failed"));
    const { lenses, command, state, model, controller, glyphs, ctx } = bindMock(
      'it("a", fn);\ntest("b", fn); it("c", fn);',
      { onRunUnitTest: run },
    );
    const provide = () => lenses.provideCodeLenses(model.monaco, makeToken().token);
    const result = await provide();
    expect(result?.lenses).toHaveLength(3);
    expect(glyphs.items).toHaveLength(2);
    controller.setUnitTestStatus(controller.getCurrentUnitTests()[2]!.id, "failed");
    expect(glyphs.items[1]?.options.glyphMarginClassName).toContain("-failed");
    state.breakpoints.add(2);
    controller.syncPreferences();
    expect(glyphs.items.map((d) => d.range.startLineNumber)).toEqual([1]);
    const [first] = controller.getCurrentUnitTests();
    const invoke = () => command(null, ...result!.lenses[0]!.command!.arguments!);
    const running = invoke();
    invoke();
    expect(controller.getUnitTestStatus(first!.id)).toBe("running");
    expect(glyphs.items[0]?.options.glyphMarginClassName).toContain("-running");
    expect((await provide())?.lenses[0]?.command?.title).toContain("⏳");
    expect(run).toHaveBeenCalledTimes(1);
    expect(run).toHaveBeenCalledWith(first, ctx);
    pending.resolve({ exitCode: 0 });
    await running;
    expect(controller.getUnitTestStatus(first!.id)).toBe("passed");
    expect(glyphs.items[0]?.options.glyphMarginClassName).toContain("-passed");
    await invoke();
    expect(controller.getUnitTestStatus(first!.id)).toBe("failed");
    expect((await provide())?.lenses[0]?.command?.title).toContain("✗");
    state.tests = false;
    controller.syncPreferences();
    expect(controller.getCurrentUnitTests()).toEqual([]);
    expect(glyphs.items).toEqual([]);
    expect((await provide())?.lenses).toEqual([]);
    invoke();
    expect(run).toHaveBeenCalledTimes(2);
    controller.dispose();
  });

  it("marks a zero-test result as failed even on exit code zero", async () => {
    const { controller, model, lenses, command } = bindMock('test("nothing", fn)', {
      onRunUnitTest: () => ({ succeeded: true, exitCode: 0, total: 0 }),
    });
    const provide = () => lenses.provideCodeLenses(model.monaco, makeToken().token);
    const list = await provide();
    await command(null, ...list!.lenses[0]!.command!.arguments!);
    expect((await provide())?.lenses[0]?.command?.title).toContain("✗");
    controller.dispose();
  });

  it("keeps late test outcomes scoped to the initiating workspace", async () => {
    const pending = deferred<unknown>();
    const { controller, model, ctx, lenses, command } = bindMock('test("same name", fn)', {
      onRunUnitTest: () => pending.promise,
    });
    const result = await lenses.provideCodeLenses(model.monaco, makeToken().token);
    const id = controller.getCurrentUnitTests()[0]!.id;
    const running = command(null, ...result!.lenses[0]!.command!.arguments!);
    ctx.rootPath = "/other";
    pending.resolve({ exitCode: 1 });
    await running;
    expect(controller.getUnitTestStatus(id)).toBe("idle");
    ctx.rootPath = "/repo";
    expect(controller.getUnitTestStatus(id)).toBe("failed");
    controller.dispose();
  });

  it("ignores hints after a file is renamed on the same model version", async () => {
    const { controller, ctx, bridge, provideHints } = bindMock("code");
    bridge.sendCustomRequest.mockResolvedValue([
      { position: { line: 0, character: 1 }, label: "stale" },
    ]);
    const result = provideHints();
    ctx.relativePath = "renamed.ts";
    expect((await result)?.hints).toEqual([]);
    controller.dispose();
  });

  it("anchors C# lenses on attributes and glyphs on declarations, ignoring unrelated or replaced models", async () => {
    const run = vi.fn();
    const { ctx, controller, state, switched, lenses, glyphs, command } = bindMock("", {
      onRunUnitTest: run,
    });
    const first = new MockModel("class A {\n[Fact]\npublic void First() {}\n}");
    first.language = "csharp";
    ctx.relativePath = "A.cs";
    ctx.languageId = "csharp";
    state.model = first;
    switched.fire();
    const { token, cancel } = makeToken();
    const result = await lenses.provideCodeLenses(first.monaco, token);
    expect(result?.lenses[0]?.range.startLineNumber).toBe(2);
    expect(glyphs.items[0]?.range.startLineNumber).toBe(3);
    const second = new MockModel("class B { [Test] void Second() {} }");
    second.language = "csharp";
    expect(await lenses.provideCodeLenses(second.monaco, token)).toBeUndefined();
    state.model = second;
    switched.fire();
    expect(controller.getCurrentUnitTests()[0]?.filter).toBe("B.Second");
    await command(null, ...result!.lenses[0]!.command!.arguments!);
    expect(run).not.toHaveBeenCalled();
    cancel();
    expect((await lenses.provideCodeLenses(second.monaco, token))?.lenses).toEqual([]);
    controller.dispose();
  });

  it("opens only on a diff gutter click, wraps navigation, respects read-only and re-diffs after rollback", async () => {
    const fetchHeadContent = vi.fn(async () => head("a\nkeep\nc\n"));
    const { mouse, controller, model, open, close, ctx, editor, diff } = bindMock("A\nkeep\nC", {
      fetchHeadContent,
    });
    await controller.refresh();
    expect(fetchHeadContent).toHaveBeenCalledTimes(1);
    expect(diff.items).toHaveLength(2);
    const click = (type: number, lineNumber: number) =>
      mouse.fire({
        target: { type, position: { lineNumber } },
        event: { posx: 100, posy: 90 },
      });
    click(2, 1);
    click(4, 2);
    expect(open).not.toHaveBeenCalled();
    ctx.readOnly = true;
    click(4, 1);
    expect(open).toHaveBeenCalledWith(
      expect.objectContaining({
        hunkIndex: 0,
        totalHunks: 2,
        readOnly: true,
        anchor: { x: 60, y: 70, lineNumber: 1 },
      }),
    );
    const previous = controller.navigateHunk("prev")!;
    expect(previous.newStartLine).toBe(3);
    expect(controller.navigateHunk("next", false)?.newStartLine).toBe(1);
    expect(controller.rollbackActiveHunk(previous)).toBe(false);
    ctx.readOnly = false;
    expect(controller.rollbackActiveHunk(previous)).toBe(true);
    expect(model.getValue()).toBe("A\nkeep\nc\n");
    expect(controller.getCurrentHunks()).toHaveLength(1);
    expect(controller.rollbackActiveHunk(previous)).toBe(false);
    expect(editor.pushUndoStop).toHaveBeenCalledTimes(2);
    expect(editor.focus).toHaveBeenCalledOnce();
    expect(close).toHaveBeenCalledOnce();
    controller.dispose();
  });

  it("clears previous decorations instead of showing an oversized HEAD as new", async () => {
    const fetchHeadContent = vi
      .fn()
      .mockResolvedValueOnce(head("old"))
      .mockResolvedValue({ ...head(""), isTooLarge: true });
    const { controller, diff } = bindMock("working", { fetchHeadContent });
    await controller.refresh();
    expect(diff.items).toHaveLength(1);
    await controller.refresh({ reloadHead: true });
    expect(controller.getCurrentHunks()).toEqual([]);
    expect(diff.items).toHaveLength(0);
    controller.dispose();
  });

  it("retains only the 64 most recently used HEAD requests, with explicit close eviction", async () => {
    const fetchHeadContent = vi.fn(async () => head("base"));
    const { controller, ctx } = bindMock("working", { fetchHeadContent });
    await controller.refresh();
    const visit = async (path: string) => {
      ctx.relativePath = path;
      await controller.refresh();
    };
    for (let i = 1; i < 64; i++) await visit(i + ".ts");
    await visit("suite.ts");
    await visit("64.ts");
    await visit("suite.ts");
    expect(fetchHeadContent).toHaveBeenCalledTimes(65);
    await visit("1.ts");
    expect(fetchHeadContent).toHaveBeenCalledTimes(66);
    controller.invalidateHeadCache("1.ts");
    await visit("1.ts");
    expect(fetchHeadContent).toHaveBeenCalledTimes(67);
    controller.dispose();
  });

  it("ignores superseded HEAD results and invalidates in-flight entries by path", async () => {
    const old = deferred<GitHeadContentResponse>();
    const stale = deferred<GitHeadContentResponse>();
    const fetchHeadContent = vi
      .fn()
      .mockReturnValueOnce(old.promise)
      .mockResolvedValueOnce(head("new"))
      .mockReturnValueOnce(stale.promise)
      .mockResolvedValueOnce(head("latest"));
    const { controller } = bindMock("working", { fetchHeadContent });
    const initial = controller.refresh();
    await controller.refresh({ reloadHead: true });
    old.resolve(head("old"));
    await initial;
    await controller.refresh();
    expect(controller.getCurrentHunks()[0]?.oldLines).toEqual(["new"]);
    const obsolete = controller.refresh({ reloadHead: true });
    controller.invalidateHeadCache("suite.ts");
    stale.resolve(head("stale"));
    await obsolete;
    expect(controller.getCurrentHunks()).toEqual([]);
    await controller.refresh();
    expect(controller.getCurrentHunks()[0]?.oldLines).toEqual(["latest"]);
    expect(fetchHeadContent).toHaveBeenCalledTimes(4);
    controller.dispose();
  });

  it("invalidates edits immediately, debounces refreshes and disposes listeners and providers exactly once", async () => {
    vi.useFakeTimers();
    const mock = bindMock('it("a", fn);', { fetchHeadContent: async () => head("") });
    const { controller, model, lenses, scroll, mouse, switched, glyphs, diff } = mock;
    await controller.refresh();
    const original = controller.getCurrentHunks()[0]!;
    const changed = vi.fn();
    lenses.onDidChange?.(changed);
    model.applyEdit(new MockRange(1, 5, 1, 6), "b");
    model.applyEdit(new MockRange(1, 5, 1, 6), "c");
    expect(controller.rollbackActiveHunk(original)).toBe(false);
    expect(diff.items).toEqual([]);
    await vi.advanceTimersByTimeAsync(20);
    expect(changed).toHaveBeenCalledOnce();
    expect(controller.getCurrentUnitTests()[0]?.name).toBe("c");
    expect(controller.getCurrentHunks()[0]?.newLines).toEqual(['it("c", fn);']);
    model.applyEdit(new MockRange(1, 5, 1, 6), "d");
    controller.dispose();
    controller.dispose();
    await vi.runAllTimersAsync();
    expect(changed).toHaveBeenCalledOnce();
    expect(glyphs.items).toEqual([]);
    expect(diff.items).toEqual([]);
    for (const emitter of [model.changed, scroll, mouse, switched])
      expect(emitter.listeners.size).toBe(0);
    for (const dispose of [mock.disposeCommand, mock.disposeLens, mock.disposeInlay]) {
      expect(dispose).toHaveBeenCalledOnce();
    }
    expect(controller.navigateHunk("next")).toBeNull();
  });
});

describe("gutter popover", () => {
  it("fits below, flips above and clamps offscreen anchors after a resize", () => {
    const viewport = { width: 800, height: 500 };
    const size = { width: 520, height: 160 };
    expect(computeHunkPopoverPosition({ x: 50, y: 70 }, size, viewport)).toEqual({
      left: 50,
      top: 70,
    });
    expect(computeHunkPopoverPosition({ x: 700, y: 490 }, size, viewport)).toEqual({
      left: 270,
      top: 302,
    });
    expect(computeHunkPopoverPosition({ x: -40, y: -30 }, size, viewport)).toEqual({
      left: 10,
      top: 10,
    });
    expect(computeHunkPopoverPosition({ x: 999, y: 999 }, size, viewport)).toEqual({
      left: 270,
      top: 330,
    });
    expect(computeHunkPopoverPosition(null, size, { width: 540, height: 180 })).toEqual({
      left: 10,
      top: 10,
    });
  });

  it("preserves scrolling, IME, modified keys and normal button activation", () => {
    const event = {
      key: "ArrowUp",
      isComposing: false,
      defaultPrevented: false,
      shiftKey: false,
      ctrlKey: false,
      metaKey: false,
      altKey: false,
    };
    expect(hunkPopoverKeyAction(event, true)).toBe("prev");
    expect(hunkPopoverKeyAction({ ...event, key: "ArrowDown" }, true)).toBe("next");
    expect(hunkPopoverKeyAction(event, false)).toBeNull();
    expect(hunkPopoverKeyAction({ ...event, key: "Escape" }, false)).toBe("close");
    expect(hunkPopoverKeyAction({ ...event, key: "Enter" }, true)).toBeNull();
    for (const field of [
      "isComposing",
      "defaultPrevented",
      "shiftKey",
      "ctrlKey",
      "metaKey",
      "altKey",
    ]) {
      expect(hunkPopoverKeyAction({ ...event, [field]: true }, true)).toBeNull();
    }
  });

  it("selects the correct triangle when both deletions share a single remaining line", async () => {
    const { mouse, controller, open } = bindMock("middle", {
      fetchHeadContent: async () => head("before\nmiddle\nafter"),
    });
    await controller.refresh();
    for (const top of [true, false]) {
      const classes = new Set(["cs-gutter-diff-deleted"]);
      if (top) classes.add("cs-gutter-diff-deleted-top");
      mouse.fire({
        target: { type: 4, position: { lineNumber: 1 } },
        event: {
          posx: 1,
          posy: 1,
          target: { classList: { contains: (name) => classes.has(name) } },
        },
      });
      expect(open.mock.lastCall?.[0].hunk.oldLines).toEqual([top ? "before" : "after"]);
    }
    controller.dispose();
  });
});
