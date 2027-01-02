import { describe, expect, it, vi } from "vitest";
import type * as Monaco from "monaco-editor";
import {
  applyLspTextEditsToText,
  applyWorkspaceTextEdits,
  assembleDocCommentReplacement,
  bindIdeActionsAndAi,
  buildAiActionPrompts,
  type AiModalSession,
  type WorkspaceDiskFileSnapshot,
  computeDocumentFormattingEdits,
  computeUnifiedDiffLines,
  detectAiCodeContext,
  detectDeclarationAtLine,
  formatRenameSummary,
  extractCodeFromAiReply,
  parseImplementationLocations,
  parseLspCodeActions,
  parseLspWorkspaceEdit,
  type LspRequestAdapter,
  type TextLineView,
} from "../helpers/ideActionsAndAi";
import { score } from "monaco-editor/esm/vs/editor/common/languageSelector.js";
import { normalizeWorkspaceEdit, toFileUri } from "../helpers/lspClient";

function createFakeTextModel(source: string, eol: "\n" | "\r\n" = "\n"): TextLineView {
  const lines = source.replace(/\r\n?/gu, "\n").split("\n");
  return {
    getLineCount: () => lines.length,
    getLineContent: (lineNumber: number) => lines[lineNumber - 1] ?? "",
    getLineMaxColumn: (lineNumber: number) => (lines[lineNumber - 1]?.length ?? 0) + 1,
    getEOL: () => eol,
    getVersionId: () => 7,
    getValueInRange(range: Monaco.IRange) {
      const startLineIdx = Math.max(0, range.startLineNumber - 1);
      const endLineIdx = Math.min(lines.length - 1, range.endLineNumber - 1);
      if (startLineIdx > endLineIdx) return "";
      if (startLineIdx === endLineIdx) {
        return (lines[startLineIdx] ?? "").slice(
          Math.max(0, range.startColumn - 1),
          Math.max(0, range.endColumn - 1),
        );
      }
      const chunks: string[] = [];
      for (let i = startLineIdx; i <= endLineIdx; i++) {
        const line = lines[i] ?? "";
        if (i === startLineIdx) {
          chunks.push(line.slice(Math.max(0, range.startColumn - 1)));
        } else if (i === endLineIdx) {
          chunks.push(line.slice(0, Math.max(0, range.endColumn - 1)));
        } else {
          chunks.push(line);
        }
      }
      return chunks.join(eol);
    },
  };
}

describe("LSP CodeAction & WorkspaceEdit 解析", () => {
  const rootPath = "/workspace/mistyberry-app";

  it("同时解析 changes 与 documentChanges 并拦截越界工作区外 URI", () => {
    const uriA = toFileUri(rootPath, "src/UserService.cs");
    const uriB = toFileUri(rootPath, "src/Models/UserDto.cs");
    const outsideUri = "file:///etc/passwd";

    const parsed = parseLspWorkspaceEdit(
      {
        changes: {
          [uriA]: [
            {
              range: { start: { line: 2, character: 4 }, end: { line: 2, character: 10 } },
              newText: "Account",
            },
          ],
          [outsideUri]: [
            {
              range: { start: { line: 0, character: 0 }, end: { line: 0, character: 4 } },
              newText: "hacked",
            },
          ],
        },
        documentChanges: [
          {
            textDocument: { uri: uriB, version: 1 },
            edits: [
              {
                range: { start: { line: 0, character: 18 }, end: { line: 0, character: 25 } },
                newText: "AccountDto",
              },
            ],
          },
        ],
      },
      rootPath,
    );

    expect(parsed).toEqual([
      {
        relativePath: "src/UserService.cs",
        edits: [
          {
            range: { start: { line: 2, character: 4 }, end: { line: 2, character: 10 } },
            newText: "Account",
          },
        ],
      },
      {
        relativePath: "src/Models/UserDto.cs",
        version: 1,
        edits: [
          {
            range: { start: { line: 0, character: 18 }, end: { line: 0, character: 25 } },
            newText: "AccountDto",
          },
        ],
      },
    ]);
  });

  it("兼容解析 LSP Command 与带 WorkspaceEdit/isPreferred/kind 的 CodeAction", () => {
    const fileUri = toFileUri(rootPath, "src/Program.cs");
    const actions = parseLspCodeActions(
      [
        {
          title: "添加 using System.Text.Json;",
          kind: "quickfix",
          isPreferred: true,
          diagnostics: [{ message: "找不到类型或命名空间名 JsonSerializer" }],
          edit: {
            changes: {
              [fileUri]: [
                {
                  range: { start: { line: 0, character: 0 }, end: { line: 0, character: 0 } },
                  newText: "using System.Text.Json;\n",
                },
              ],
            },
          },
        },
        {
          title: "整理未使用的引用",
          command: "csharp.organizeImports",
          arguments: [fileUri],
        },
      ],
      rootPath,
    );

    expect(actions).toHaveLength(2);
    expect(actions[0]?.title).toBe("添加 using System.Text.Json;");
    expect(actions[0]?.isPreferred).toBe(true);
    expect(actions[0]?.kind).toBe("quickfix");
    expect(actions[0]?.edits[0]?.relativePath).toBe("src/Program.cs");
    expect(actions[0]?.diagnosticMessages).toEqual(["找不到类型或命名空间名 JsonSerializer"]);

    expect(actions[1]?.title).toBe("整理未使用的引用");
    expect(actions[1]?.command).toEqual({
      title: "整理未使用的引用",
      command: "csharp.organizeImports",
      arguments: [fileUri],
    });
  });
});

describe("跨文件重命名与多文件编辑应用 (打开的 Monaco 模型 + 未打开的磁盘文件)", () => {
  it("准确在 CRLF 与同位置多次插入场景下将 LSP TextEdit 应用到纯文本", () => {
    const original = "using A;\r\npublic class OldName\r\n{\r\n    public OldName() {}\r\n}\r\n";
    const result = applyLspTextEditsToText(
      original,
      [
        {
          range: { start: { line: 0, character: 0 }, end: { line: 0, character: 0 } },
          newText: "using First;\n",
        },
        {
          range: { start: { line: 0, character: 0 }, end: { line: 0, character: 0 } },
          newText: "using Second;\n",
        },
        {
          range: { start: { line: 1, character: 13 }, end: { line: 1, character: 20 } },
          newText: "NewName",
        },
        {
          range: { start: { line: 3, character: 11 }, end: { line: 3, character: 18 } },
          newText: "NewName",
        },
      ],
      "crlf",
    );

    expect(result).toBe(
      "using First;\r\nusing Second;\r\nusing A;\r\npublic class NewName\r\n{\r\n    public NewName() {}\r\n}\r\n",
    );
  });

  it("活动模型走 editor.executeEdits、后台已打开标签走 model.pushEditOperations、未打开文件走 readFile+writeFile", async () => {
    const rootPath = "/workspace/demo";
    const executedOnActive: Monaco.editor.IIdentifiedSingleEditOperation[][] = [];
    const executedOnBackground: Monaco.editor.IIdentifiedSingleEditOperation[][] = [];
    const diskWrites: Array<{
      relativePath: string;
      content: string;
      expectedEtag?: string | null;
      lineEnding?: "lf" | "crlf" | null;
    }> = [];

    const activeModel = {
      isDisposed: () => false,
      pushStackElement: vi.fn(),
      pushEditOperations: vi.fn(),
    } as unknown as Monaco.editor.ITextModel;

    const backgroundOpenModel = {
      isDisposed: () => false,
      pushStackElement: vi.fn(),
      pushEditOperations: vi.fn((_sel, ops: Monaco.editor.IIdentifiedSingleEditOperation[]) => {
        executedOnBackground.push(ops);
        return null;
      }),
    } as unknown as Monaco.editor.ITextModel;

    const activeEditor = {
      getModel: () => activeModel,
      pushUndoStop: vi.fn(),
      executeEdits: vi.fn(
        (_source: string, ops: Monaco.editor.IIdentifiedSingleEditOperation[]) => {
          executedOnActive.push(ops);
          return true;
        },
      ),
    };

    const summary = await applyWorkspaceTextEdits(
      [
        {
          relativePath: "src/Active.ts",
          edits: [
            {
              range: { start: { line: 3, character: 6 }, end: { line: 3, character: 13 } },
              newText: "renamedHelper",
            },
          ],
        },
        {
          relativePath: "src/BackgroundTab.ts",
          edits: [
            {
              range: { start: { line: 1, character: 9 }, end: { line: 1, character: 16 } },
              newText: "renamedHelper",
            },
          ],
        },
        {
          relativePath: "src/ClosedOnDisk.ts",
          edits: [
            {
              range: { start: { line: 0, character: 9 }, end: { line: 0, character: 16 } },
              newText: "renamedHelper",
            },
            {
              range: { start: { line: 2, character: 9 }, end: { line: 2, character: 16 } },
              newText: "renamedHelper",
            },
          ],
        },
      ],
      {
        rootPath,
        activeEditor,
        findOpenModel: (rel) => {
          if (rel === "src/Active.ts") return activeModel;
          if (rel === "src/BackgroundTab.ts") return backgroundOpenModel;
          return null;
        },
        readFile: async (_root, rel) => ({
          content: `import { oldName } from "./Active";\nexport function run() {\n  return oldName();\n}\n`,
          etag: `etag-${rel}`,
          lineEnding: "lf",
          isBinary: false,
          readOnly: false,
        }),
        writeFile: async (input) => {
          diskWrites.push({
            relativePath: input.relativePath,
            content: input.content,
            expectedEtag: input.expectedEtag,
            lineEnding: input.lineEnding,
          });
        },
      },
      "mistyberry.rename",
    );

    expect(executedOnActive).toHaveLength(1);
    expect(executedOnActive[0]?.[0]?.range).toEqual({
      startLineNumber: 4,
      startColumn: 7,
      endLineNumber: 4,
      endColumn: 14,
    });
    expect(activeEditor.pushUndoStop).toHaveBeenCalledTimes(2);

    expect(executedOnBackground).toHaveLength(1);
    expect(executedOnBackground[0]?.[0]?.text).toBe("renamedHelper");

    expect(diskWrites).toEqual([
      {
        relativePath: "src/ClosedOnDisk.ts",
        content: `import { renamedHelper } from "./Active";\nexport function run() {\n  return renamedHelper();\n}\n`,
        expectedEtag: "etag-src/ClosedOnDisk.ts",
        lineEnding: "lf",
      },
    ]);

    expect(summary).toEqual({
      filesModified: 3,
      editsApplied: 4,
      modifiedPaths: ["src/Active.ts", "src/BackgroundTab.ts", "src/ClosedOnDisk.ts"],
      openFilesModified: ["src/Active.ts", "src/BackgroundTab.ts"],
      diskFilesModified: ["src/ClosedOnDisk.ts"],
    });
    expect(formatRenameSummary(summary)).toBe("已重命名 3 个文件中的 4 处引用");
  });
});

describe("MistyBerry AI 上下文感知与 C# 三行中文 XML 注释规范", () => {
  it("当存在 Error/Warning 诊断时零网络调用返回修复与解释动作", () => {
    const model = createFakeTextModel(
      [
        "namespace Demo;",
        "public sealed class Calculator",
        "{",
        "    public int Divide(int a, int b)",
        "    {",
        "        if (b == 0) return 0;",
        "        return a / b;",
        "    }",
        "}",
      ].join("\n"),
    );

    const actions = detectAiCodeContext(
      model,
      { startLineNumber: 6, startColumn: 9, endLineNumber: 6, endColumn: 9 },
      [
        {
          severity: 8,
          code: "MISTYBERRY001",
          source: "csharp-style",
          message: "控制流 if 必须使用显式花括号 {}",
          startLineNumber: 6,
          startColumn: 9,
          endLineNumber: 6,
          endColumn: 30,
        },
      ],
      "csharp",
      "src/Calculator.cs",
    );

    expect(actions.map((a) => a.title)).toEqual(["✨ AI 修复此问题", "✨ AI 解释此问题"]);
    expect(actions[0]?.mode).toBe("replace");
    expect(actions[1]?.mode).toBe("explain");

    const prompts = buildAiActionPrompts(actions[0]!);
    expect(prompts.userPrompt).toContain("MISTYBERRY001");
    expect(prompts.systemPrompt).toContain("显式花括号 `{}`");
  });

  it("识别带特性的 C# 方法/类型声明并确保三行中文 XML 文档注释插入在全部特性上方", () => {
    const csharpSource = [
      "using Xunit;",
      "",
      "public sealed class OrderTests",
      "{",
      "    [Fact]",
      '    [Trait("Category", "Smoke")]',
      "    public async Task<bool> CreateOrderAsync<T>(string orderId, CancellationToken ct)",
      "    {",
      "        return await Task.FromResult(!string.IsNullOrEmpty(orderId));",
      "    }",
      "}",
    ].join("\n");

    const model = createFakeTextModel(csharpSource);

    // Cursor on declaration line 7 (or on [Fact] attribute line 5)
    const declFromAttr = detectDeclarationAtLine(model, 5, "csharp", "tests/OrderTests.cs");
    const declFromSig = detectDeclarationAtLine(model, 7, "csharp", "tests/OrderTests.cs");
    expect(declFromAttr?.name).toBe("CreateOrderAsync");
    expect(declFromSig?.name).toBe("CreateOrderAsync");
    expect(declFromSig?.kind).toBe("method");
    expect(declFromSig?.attributeStartLineNumber).toBe(5);
    expect(declFromSig?.declarationLineNumber).toBe(7);

    const actions = detectAiCodeContext(
      model,
      { startLineNumber: 7, startColumn: 12, endLineNumber: 7, endColumn: 12 },
      [],
      "csharp",
      "tests/OrderTests.cs",
    );

    const docAction = actions.find((a) => a.actionKind === "generate-doc-comment");
    const testAction = actions.find((a) => a.actionKind === "generate-unit-test");
    expect(docAction?.title).toBe("✨ AI 生成规范文档注释");
    expect(testAction?.title).toBe("✨ AI 生成单元测试");

    // Verify system prompt enforces MistyBerry 3-line Chinese XML doc rules
    const docPrompts = buildAiActionPrompts(docAction!);
    expect(docPrompts.systemPrompt).toContain("<summary>");
    expect(docPrompts.systemPrompt).toContain("<param");
    expect(docPrompts.systemPrompt).toContain("<returns>");
    expect(docPrompts.systemPrompt).toContain("全部特性之前");

    // Verify assembleDocCommentReplacement places XML doc strictly ABOVE [Fact] & [Trait] with matching 4-space indentation
    const assembled = assembleDocCommentReplacement(
      docAction!,
      [
        "```csharp",
        "/// <summary>",
        "/// 验证订单创建流程在非空标识下返回成功结果",
        "/// </summary>",
        '/// <typeparam name="T">负载类型</typeparam>',
        '/// <param name="orderId">订单标识</param>',
        '/// <param name="ct">取消令牌</param>',
        "/// <returns>是否创建成功</returns>",
        "```",
      ].join("\n"),
    );

    expect(assembled).toBe(
      [
        "    /// <summary>",
        "    /// 验证订单创建流程在非空标识下返回成功结果",
        "    /// </summary>",
        '    /// <typeparam name="T">负载类型</typeparam>',
        '    /// <param name="orderId">订单标识</param>',
        '    /// <param name="ct">取消令牌</param>',
        "    /// <returns>是否创建成功</returns>",
        "    [Fact]",
        '    [Trait("Category", "Smoke")]',
        "    public async Task<bool> CreateOrderAsync<T>(string orderId, CancellationToken ct)",
      ].join("\n"),
    );
  });

  it("识别 TS 函数与 Python def/class 声明，并在存在非空选区时提供按指令重构与解释动作", () => {
    const pyModel = createFakeTextModel(
      [
        "class TokenValidator:",
        "    async def verify_token(self, raw: str) -> bool:",
        "        return bool(raw)",
      ].join("\n"),
    );
    expect(detectDeclarationAtLine(pyModel, 1, "python", "auth.py")?.kind).toBe("class");
    const pyFn = detectDeclarationAtLine(pyModel, 2, "python", "auth.py");
    expect(pyFn?.kind).toBe("function");
    expect(pyFn?.name).toBe("verify_token");

    const tsModel = createFakeTextModel(
      [
        "export async function fetchWidgets(limit = 20) {",
        "  const items = [];",
        "  return items.slice(0, limit);",
        "}",
      ].join("\n"),
    );
    const selectionActions = detectAiCodeContext(
      tsModel,
      { startLineNumber: 2, startColumn: 3, endLineNumber: 3, endColumn: 32 },
      [],
      "typescript",
      "src/widgets.ts",
    );
    expect(selectionActions.map((a) => a.actionKind)).toEqual([
      "refactor-selection",
      "explain-selection",
    ]);
    expect(selectionActions[0]?.requiresInstruction).toBe(true);
  });

  it("生成清晰的修改前后统一 Diff 行序列", () => {
    const diff = computeUnifiedDiffLines(
      "const a = 1;\nconst b = 2;",
      "const a = 1;\nconst b = 3;\nconst c = 4;",
    );
    expect(diff).toEqual([
      { kind: "context", oldLineNumber: 1, newLineNumber: 1, text: "const a = 1;" },
      { kind: "remove", oldLineNumber: 2, newLineNumber: null, text: "const b = 2;" },
      { kind: "add", oldLineNumber: null, newLineNumber: 2, text: "const b = 3;" },
      { kind: "add", oldLineNumber: null, newLineNumber: 3, text: "const c = 4;" },
    ]);
  });
});

describe("Ctrl+Alt+B 实现位置解析与 Ctrl+Alt+L 文档格式化回退", () => {
  const rootPath = "/workspace/mistyberry";

  it("兼容解析 Location、Location[] 与 LocationLink[] 并自动去重及过滤越界路径", () => {
    const implA = toFileUri(rootPath, "src/Impl/SqliteStore.cs");
    const implB = toFileUri(rootPath, "src/Impl/MemoryStore.cs");

    const locations = parseImplementationLocations(
      [
        {
          uri: implA,
          range: { start: { line: 14, character: 6 }, end: { line: 14, character: 20 } },
        },
        // Duplicate of implA
        {
          uri: implA,
          range: { start: { line: 14, character: 6 }, end: { line: 14, character: 20 } },
        },
        // LocationLink shape
        {
          targetUri: implB,
          targetRange: { start: { line: 8, character: 0 }, end: { line: 30, character: 1 } },
          targetSelectionRange: {
            start: { line: 9, character: 13 },
            end: { line: 9, character: 24 },
          },
        },
        // Outside workspace root
        {
          uri: "file:///usr/include/stdio.h",
          range: { start: { line: 0, character: 0 }, end: { line: 0, character: 5 } },
        },
      ],
      rootPath,
    );

    expect(locations).toEqual([
      {
        uri: implA,
        relativePath: "src/Impl/SqliteStore.cs",
        lineNumber: 15,
        column: 7,
        endLineNumber: 15,
        endColumn: 21,
      },
      {
        uri: implB,
        relativePath: "src/Impl/MemoryStore.cs",
        lineNumber: 10,
        column: 14,
        endLineNumber: 10,
        endColumn: 25,
      },
    ]);
  });

  it("LSP 就绪时优先采用 textDocument/formatting，LSP 不可用时平滑回退 Prettier 格式化", async () => {
    const lspBridge: LspRequestAdapter = {
      currentState: "ready",
      requestRename: async () => null,
      sendCustomRequest: async (method) => {
        expect(method).toBe("textDocument/formatting");
        return [
          {
            range: { start: { line: 0, character: 0 }, end: { line: 0, character: 12 } },
            newText: "public class A { }",
          },
        ];
      },
    };

    const csEdits = await computeDocumentFormattingEdits(
      {
        getValue: () => "public class A{}",
        getLanguageId: () => "csharp",
        getEOL: () => "\n",
        getFullModelRange: () => ({
          startLineNumber: 1,
          startColumn: 1,
          endLineNumber: 1,
          endColumn: 17,
        }),
      },
      {
        rootPath,
        relativePath: "Program.cs",
        bridge: lspBridge,
        tabSize: 4,
        insertSpaces: true,
      },
    );
    expect(csEdits).toEqual([
      {
        range: { startLineNumber: 1, startColumn: 1, endLineNumber: 1, endColumn: 13 },
        text: "public class A { }",
      },
    ]);

    // Prettier fallback when LSP is absent
    const tsEdits = await computeDocumentFormattingEdits(
      {
        getValue: () => "const   x={a:1,b:2};",
        getLanguageId: () => "typescript",
        getEOL: () => "\n",
        getFullModelRange: () => ({
          startLineNumber: 1,
          startColumn: 1,
          endLineNumber: 1,
          endColumn: 21,
        }),
      },
      {
        rootPath,
        relativePath: "src/demo.ts",
        bridge: null,
        tabSize: 2,
        insertSpaces: true,
      },
    );
    expect(tsEdits).toHaveLength(1);
    expect(tsEdits[0]?.text).toContain("const x = { a: 1, b: 2 };");
  });
});

function cursor(line: number) {
  return { startLineNumber: line, endLineNumber: line, startColumn: 1, endColumn: 1 };
}

describe("Documentation replacement boundaries", () => {
  it("replaces XML above a long attribute stack from any attribute or declaration", () => {
    const attributes = [
      "    [Fact]",
      '    [InlineData("]", new int[] { 2, 3 })]',
      ...Array.from({ length: 6 }, (_, i) => "    [InlineData(" + i + ")]"),
    ];
    const signature =
      "    public async ValueTask<(int, string?)> ReadAsync<T>(T value) => await Read(value);";
    const preserved = [...attributes, signature].join("\r\n");
    const source = "    /// <summary>\r\n    /// Old\r\n    /// </summary>\r\n" + preserved;
    const model = createFakeTextModel(source, "\r\n");
    for (const line of [1, 4, 5, 9, 12]) {
      const [doc] = detectAiCodeContext(model, cursor(line), [], "csharp", "Tests.cs");
      expect(doc?.declaration).toMatchObject({
        kind: "method",
        name: "ReadAsync",
        attributeStartLineNumber: 4,
        declarationLineNumber: 12,
        existingDocStartLineNumber: 1,
        signatureText: signature,
      });
      expect(doc?.beforeText).toBe(source);
      expect(assembleDocCommentReplacement(doc!, "/// <summary>New</summary>\n" + preserved)).toBe(
        "    /// <summary>\r\n    /// New\r\n    /// </summary>\r\n" + preserved,
      );
      expect(assembleDocCommentReplacement(doc!, "No comment")).toBe(source);
    }
  });

  it.each([
    [
      "public sealed partial class Store<T>(IReadOnlyList<T> items) : Base(items)",
      "class",
      "Store",
    ],
    ["public readonly record struct Point(int X, int Y);", "record", "Point"],
    ["public IReadOnlyList<Foo>? Items => GetItems();", "property", "Items"],
    ["(int id, string? name)? Lookup(int id) => null;", "method", "Lookup"],
    ["public Dictionary<int, List<(string?, int)>>? Map<T>(T key) => null;", "method", "Map"],
    ["public Service(int id) => Id = id;", "constructor", "Service"],
    ['[Fact] [Trait("A", "B")] public void Run() => Test();', "method", "Run"],
  ])("identifies %s", (line, kind, name) => {
    expect(detectDeclarationAtLine(createFakeTextModel(line), 1, "csharp")).toMatchObject({
      kind,
      name,
    });
  });

  it("stops an expression-bodied member at its semicolon despite literal braces and comments", () => {
    const line = 'public string Text => "{"; // not a block';
    const model = createFakeTextModel(line + "\npublic void Unrelated() {}");
    expect(detectDeclarationAtLine(model, 1, "csharp")?.snippetText).toBe(line);
  });

  it("keeps JsonSerializable(typeof(...)) attributes and removes misplaced XML", () => {
    const source = [
      "[JsonSerializable(\n    typeof(Foo[]))]",
      "/// Old",
      "[JsonSerializable(typeof(List<Bar>))]",
      "internal partial class Context : JsonSerializerContext {}",
    ];
    const model = createFakeTextModel(source.join("\n"));
    for (const line of [1, 2, 3, 4, 5]) {
      expect(detectDeclarationAtLine(model, line, "csharp")).toMatchObject({
        name: "Context",
        attributeStartLineNumber: 1,
        declarationLineNumber: 5,
      });
    }
    const [doc] = detectAiCodeContext(model, cursor(1), [], "csharp", "Context.cs");
    expect(assembleDocCommentReplacement(doc!, "<summary>\nNew\n</summary>")).toBe(
      ["/// <summary>", "/// New", "/// </summary>", source[0], source[2], source[3]].join("\n"),
    );
  });

  it.each([
    ["class Example:", '  """Old"""', "  "],
    ["    def f(self):", "        '''Old\n        text\n        '''", "        "],
    [
      "@cached\nasync def read(\n    key: str = ')',\n) -> str: # header",
      '\tr"""Old\n\ntext"""',
      "\t",
    ],
  ])("replaces just the existing Python docstring for %s", (header, oldDoc, indent) => {
    const suffix = "  # keep\n" + indent + 'value = """Other"""';
    const model = createFakeTextModel(header + "\n" + oldDoc + suffix);
    const [doc] = detectAiCodeContext(model, cursor(1), [], "python", "example.py");
    expect(doc?.beforeText).toBe(header + "\n" + oldDoc);
    expect(doc?.targetRange.endLineNumber).toBe((header + "\n" + oldDoc).split("\n").length);
    expect(assembleDocCommentReplacement(doc!, '"""New"""\nreturn 0')).toBe(
      header + "\n" + indent + '"""New"""',
    );
  });

  it("infers body indentation and declines incomplete docstrings or inline bodies", () => {
    const actions = (body: string) =>
      detectAiCodeContext(createFakeTextModel("def f():" + body), cursor(1), [], "python", "a.py");
    const [doc] = actions("\n  return 42");
    expect(assembleDocCommentReplacement(doc!, "Answer")).toBe('def f():\n  """Answer"""');
    expect(actions('\n    """unfinished')).toEqual([]);
    expect(actions(" return 42")).toEqual([]);
    expect(actions(' """inline"""')).toEqual([]);
  });
});

function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((done) => {
    resolve = done;
  });
  return { promise, resolve };
}

function bindFixture(language = "typescript") {
  const rootPath = "/repo";
  const text = "export function old() {}";
  const state = { readOnly: false, editable: true, version: 7, rootPath };
  const position = { lineNumber: 1, column: 17 };
  const token = { isCancellationRequested: false, onCancellationRequested: vi.fn() };
  const model = {
    ...createFakeTextModel(text),
    uri: { path: "a.ts" },
    getLanguageId: () => language,
    isDisposed: () => false,
    getWordAtPosition: () => ({ word: "old", startColumn: 17, endColumn: 20 }),
    getVersionId: () => state.version,
    getValue: vi.fn(() => text),
    getFullModelRange: () => ({ ...cursor(1), endColumn: text.length + 1 }),
    getOptions: () => ({ tabSize: 2, insertSpaces: true }),
  };
  const commands = new Map<string, (accessor: unknown, key: unknown) => Promise<void>>();
  const actions: Monaco.editor.IActionDescriptor[] = [];
  const disposable = { dispose: vi.fn() };
  const editor = {
    getModel: vi.fn(() => model),
    getPosition: () => position,
    getOption: () => state.readOnly,
    focus: vi.fn(),
    trigger: vi.fn(),
    executeEdits: vi.fn(() => {
      state.version++;
      return true;
    }),
    pushUndoStop: vi.fn(),
    addAction(action: Monaco.editor.IActionDescriptor) {
      actions.push(action);
      return disposable;
    },
  };
  const register = <P>() =>
    vi.fn<(selector: Monaco.languages.LanguageSelector, provider: P) => Monaco.IDisposable>(
      () => disposable,
    );
  const activations = new Map<string, () => void>();
  const languages = {
    onLanguage(id: string, activate: () => void) {
      activations.set(id, activate);
      return { dispose: () => activations.delete(id) };
    },
    typescript: { getTypeScriptWorker: async () => {}, getJavaScriptWorker: async () => {} },
    CodeActionTriggerType: { Invoke: 1 },
    registerCodeActionProvider: register<Monaco.languages.CodeActionProvider>(),
    registerImplementationProvider: register<Monaco.languages.ImplementationProvider>(),
    registerRenameProvider: register<Monaco.languages.RenameProvider>(),
    registerDocumentFormattingEditProvider:
      register<Monaco.languages.DocumentFormattingEditProvider>(),
  };
  const api = {
    languages,
    KeyMod: { CtrlCmd: 8, Alt: 4 },
    KeyCode: { Enter: 1, KeyB: 2, KeyL: 3 },
    Range: class {
      constructor(
        public startLineNumber: number,
        public startColumn: number,
        public endLineNumber: number,
        public endColumn: number,
      ) {}
    },
    editor: {
      EditorOption: { readOnly: 1 },
      getModelMarkers: () => [],
      registerCommand(id: string, handler: (accessor: unknown, key: unknown) => Promise<void>) {
        commands.set(id, handler);
        return disposable;
      },
    },
  };
  const bridge = {
    currentState: "ready" as const,
    requestRename: vi.fn<LspRequestAdapter["requestRename"]>().mockResolvedValue(null),
    sendCustomRequest: vi.fn<LspRequestAdapter["sendCustomRequest"]>().mockResolvedValue(null),
  };
  const open = vi.fn<(session: AiModalSession) => void>();
  const jump = vi.fn();
  const notify = vi.fn();
  const write = vi.fn().mockResolvedValue(undefined);
  const read = vi
    .fn<() => Promise<WorkspaceDiskFileSnapshot>>()
    .mockResolvedValue({ content: "old", etag: "v1" });
  const ed = editor as unknown as Monaco.editor.IStandaloneCodeEditor;
  const binding = bindIdeActionsAndAi(api as unknown as typeof Monaco, ed, {
    rootPath: () => state.rootPath,
    resolveRelativePath: () => "a.ts",
    lspBridge: bridge,
    isEditable: () => state.editable,
    onOpenModal: open,
    onOpenLocation: jump,
    onNotify: notify,
    readFile: read,
    writeFile: write,
  });
  const active = model as unknown as Monaco.editor.ITextModel;
  const code = languages.registerCodeActionProvider.mock.calls[0]![1];
  const rename = languages.registerRenameProvider.mock.calls[0]![1];
  const format = languages.registerDocumentFormattingEditProvider.mock.calls[0]![1];
  const implementation = languages.registerImplementationProvider.mock.calls[0]![1];
  const menu = () =>
    code.provideCodeActions(active, cursor(1) as Monaco.Range, { markers: [], trigger: 1 }, token);
  const run = (key: number) => actions.find((a) => a.keybindings?.includes(key))!.run(ed);
  const execute = (item: Monaco.languages.CodeAction) =>
    commands.get(item.command!.id)!(undefined, item.command!.arguments![0]);
  const requestRename = () =>
    rename.provideRenameEdits(active, position as Monaco.Position, " fresh ", token);
  const requestFormat = () =>
    format.provideDocumentFormattingEdits(active, model.getOptions(), token);
  const requestImplementation = () =>
    implementation.provideImplementation(active, position as Monaco.Position, token);
  return {
    binding,
    activations,
    languages,
    resolveRename: () => rename.resolveRenameLocation!(active, position as Monaco.Position, token),
    state,
    position,
    token,
    editor,
    bridge,
    model,
    open,
    jump,
    notify,
    write,
    read,
    menu,
    run,
    execute,
    requestRename,
    requestFormat,
    requestImplementation,
  };
}

describe("bindIdeActionsAndAi Monaco integration", () => {
  const range = { start: { line: 0, character: 0 }, end: { line: 0, character: 3 } };
  const edit = { range, newText: "fresh" };
  const a = { uri: "file:///repo/a.ts", range };
  const b = { uri: "file:///repo/b.ts", range };
  const renameResult = {
    changes: {
      "a.ts": [
        { ...edit, range: { start: { line: 0, character: 16 }, end: { line: 0, character: 19 } } },
      ],
      "b.ts": [edit],
    },
  };

  it("registers one F2 provider with exact scores and wildcard fallback", async () => {
    const f = bindFixture();
    const register = f.languages.registerRenameProvider;
    expect(register).toHaveBeenCalledOnce();
    const selector = register.mock.calls[0]![0];
    for (const language of [
      "csharp",
      "typescript",
      "javascript",
      "typescriptreact",
      "javascriptreact",
    ]) {
      expect(score(selector, undefined, language, true)).toBe(10);
    }
    expect(score(selector, undefined, "elixir", true)).toBe(5);
    expect(await f.resolveRename()).toMatchObject({ text: "old" });
  });

  it("keeps a single live F2 provider after a lazy worker claims the same score", async () => {
    const f = bindFixture();
    const register = f.languages.registerRenameProvider;
    const first = register.mock.results[0]!.value;
    f.activations.get("typescript")!();
    await Promise.resolve();
    expect(first.dispose).toHaveBeenCalledOnce();
    expect(register).toHaveBeenCalledTimes(2);
    expect(register.mock.calls[1]).toEqual(register.mock.calls[0]);
    f.activations.get("javascript")!();
    f.binding.dispose();
    await Promise.resolve();
    expect(register).toHaveBeenCalledTimes(2);
  });

  it.each(["typescript", "javascript", "typescriptreact", "javascriptreact", "python", "csharp"])(
    "yields to an offline worker only for editable script languages (%s)",
    async (language) => {
      const f = bindFixture(language);
      Object.assign(f.bridge, { currentState: "connecting" });
      for (const result of [await f.resolveRename(), await f.requestRename()]) {
        if (["python", "csharp"].includes(language)) expect(result?.rejectReason).toBeTruthy();
        else expect(result).toBeUndefined();
      }
      f.state.readOnly = true;
      expect((await f.resolveRename())?.rejectReason).toBeTruthy();
      expect((await f.requestRename())?.rejectReason).toBeTruthy();
      expect(f.bridge.requestRename).not.toHaveBeenCalled();
    },
  );

  it("keeps the LSP version through F2 and aborts stale workspace edits", async () => {
    const f = bindFixture();
    f.bridge.requestRename.mockResolvedValue(
      normalizeWorkspaceEdit(
        {
          changes: { [b.uri]: [edit] },
          documentChanges: [{ textDocument: { uri: a.uri, version: 6 }, edits: [edit] }],
        },
        "/repo",
      ),
    );
    await f.requestRename();
    expect(f.notify).toHaveBeenCalledWith("error", expect.stringContaining("版本"));
    expect(f.write).not.toHaveBeenCalled();
    expect(f.editor.executeEdits).not.toHaveBeenCalled();
  });

  it.each(["readOnly", "conflict", "saving", "isBinary", "isTooLarge", "missingModel"])(
    "rejects a protected background tab before any mutation (%s)",
    async (flag) => {
      const f = bindFixture();
      const model = f.model as unknown as Monaco.editor.ITextModel;
      await expect(
        applyWorkspaceTextEdits(
          ["a.ts", "disk.ts", "b.ts"].map((relativePath) => ({ relativePath, edits: [edit] })),
          {
            rootPath: "/repo",
            inspectOpenTab: (path) =>
              path === "disk.ts"
                ? null
                : path === "a.ts"
                  ? { model }
                  : { model: flag === "missingModel" ? null : model, [flag]: true },
            activeEditor: f.editor as unknown as Monaco.editor.ICodeEditor,
            readFile: f.read,
            writeFile: f.write,
          },
        ),
      ).rejects.toThrow("b.ts");
      expect(f.editor.executeEdits).not.toHaveBeenCalled();
      expect(f.write).not.toHaveBeenCalled();
    },
  );

  it.each(["readOnly", "isBinary"])("reads all disk targets before writing (%s)", async (flag) => {
    const f = bindFixture();
    f.read
      .mockResolvedValueOnce({ content: "old" })
      .mockResolvedValueOnce({ content: "old", [flag]: true });
    await expect(
      applyWorkspaceTextEdits(
        ["a", "b"].map((relativePath) => ({ relativePath, edits: [edit] })),
        { rootPath: "/repo", readFile: f.read, writeFile: f.write },
      ),
    ).rejects.toThrow();
    expect(f.read).toHaveBeenCalledTimes(2);
    expect(f.write).not.toHaveBeenCalled();
  });

  it.each([false, true])(
    "rolls back completed writes in reverse order, reports rollback failure=%s",
    async (fail) => {
      const f = bindFixture();
      const modified = vi.fn();
      f.write
        .mockResolvedValueOnce({ etag: "updated" })
        .mockResolvedValueOnce(undefined)
        .mockRejectedValueOnce(new Error("disk full"));
      if (fail) f.write.mockRejectedValueOnce(new Error("etag"));
      await expect(
        applyWorkspaceTextEdits(
          ["a", "b", "c"].map((relativePath) => ({ relativePath, edits: [edit] })),
          {
            rootPath: "/repo",
            readFile: f.read,
            writeFile: f.write,
            onDiskFilesModified: modified,
          },
        ),
      ).rejects.toThrow(fail ? /回滚未完全成功.*b/ : /已回滚/);
      expect(f.write.mock.calls[3]![0]).toMatchObject({ relativePath: "b", content: "old" });
      expect(f.write.mock.calls[3]![0]).not.toHaveProperty("expectedEtag");
      expect(f.write.mock.calls[4]![0]).toMatchObject({
        relativePath: "a",
        content: "old",
        expectedEtag: "updated",
      });
      expect(modified).toHaveBeenCalledExactlyOnceWith(["a", "b"]);
    },
  );

  it("notifies about rollback even after cancellation during a rename write", async () => {
    const f = bindFixture();
    f.bridge.requestRename.mockResolvedValue({
      changes: { ...renameResult.changes, "c.ts": [edit] },
    });
    f.write.mockImplementationOnce(async () => {
      f.token.isCancellationRequested = true;
      return { etag: "new" };
    });
    await f.requestRename();
    expect(f.write).toHaveBeenCalledTimes(2);
    expect(f.write.mock.calls[1]![0]).toMatchObject({
      relativePath: "b.ts",
      content: "old",
      expectedEtag: "new",
    });
    expect(f.notify).toHaveBeenCalledWith("error", expect.stringContaining("已回滚"));
    expect(f.editor.executeEdits).not.toHaveBeenCalled();
  });

  it("rechecks background tab protection after an asynchronous disk read", async () => {
    const f = bindFixture();
    let saving = false;
    await expect(
      applyWorkspaceTextEdits(
        ["a.ts", "b.ts"].map((relativePath) => ({ relativePath, edits: [edit] })),
        {
          rootPath: "/repo",
          inspectOpenTab: (path) =>
            path === "a.ts"
              ? { model: f.model as unknown as Monaco.editor.ITextModel, saving }
              : null,
          readFile: async () => {
            saving = true;
            return { content: "old" };
          },
          writeFile: f.write,
        },
      ),
    ).rejects.toThrow("a.ts");
    expect(f.write).not.toHaveBeenCalled();
  });

  it("reports the first failed write when the rename token was cancelled in flight", async () => {
    const f = bindFixture();
    f.bridge.requestRename.mockResolvedValue(renameResult);
    f.write.mockImplementationOnce(async () => {
      f.token.isCancellationRequested = true;
      throw new Error("disk full");
    });
    await f.requestRename();
    expect(f.notify).toHaveBeenCalledWith("error", expect.stringMatching(/b.ts.*disk full/));
    expect(f.editor.executeEdits).not.toHaveBeenCalled();
  });

  it("Alt+Enter lists LSP and AI actions without opening AI and awaits invoked commands", async () => {
    const f = bindFixture();
    await f.run(5);
    expect(f.editor.trigger).toHaveBeenCalledWith("mistyberry.ide", "editor.action.quickFix", null);
    const pending = deferred<unknown>();
    f.bridge.sendCustomRequest
      .mockResolvedValueOnce([{ title: "Fix", command: "fix" }])
      .mockReturnValueOnce(pending.promise);
    const list = (await f.menu())!;
    expect(f.bridge.sendCustomRequest).toHaveBeenCalledExactlyOnceWith(
      "textDocument/codeAction",
      expect.anything(),
    );
    expect(list.actions.map((action) => action.kind)).toEqual([
      "quickfix",
      "mistyberry.ai",
      "mistyberry.ai",
    ]);
    expect(f.open).not.toHaveBeenCalled();
    await f.execute(list.actions[1]!);
    expect(f.open).toHaveBeenCalledExactlyOnceWith(
      expect.objectContaining({
        kind: "ai",
        action: expect.objectContaining({ actionKind: "generate-doc-comment" }),
      }),
    );
    const session = f.open.mock.calls[0]![0];
    const result = f.execute(list.actions[0]!);
    expect(result).toBeInstanceOf(Promise);
    expect(f.bridge.sendCustomRequest).toHaveBeenLastCalledWith("workspace/executeCommand", {
      command: "fix",
      arguments: [],
    });
    pending.resolve({ changes: { [a.uri]: [edit] } });
    await result;
    expect(f.editor.executeEdits).toHaveBeenCalledTimes(1);
    if (session.kind !== "ai") throw new Error("Expected AI session");
    expect(session.applyEdit("stale").ok).toBe(false);
    list.dispose();
    await f.execute(list.actions[2]!);
    expect(f.open).toHaveBeenCalledTimes(1);
  });

  it("drops follow-up workspace edits after cancellation or a same-version model switch", async () => {
    for (const cancel of [true, false]) {
      const f = bindFixture();
      const pending = deferred<unknown>();
      f.bridge.sendCustomRequest
        .mockResolvedValueOnce([{ title: "Fix", command: "fix" }])
        .mockReturnValueOnce(pending.promise);
      const list = (await f.menu())!;
      const job = f.execute(list.actions[0]!);
      if (cancel) f.token.isCancellationRequested = true;
      else f.editor.getModel.mockReturnValue({ ...f.model });
      pending.resolve({ changes: { [a.uri]: [edit] } });
      await job;
      expect(f.editor.executeEdits).not.toHaveBeenCalled();
      expect(f.write).not.toHaveBeenCalled();
    }
  });

  it("F2 commits disk edits before its own model change cancels Monaco and reports the total once", async () => {
    const f = bindFixture();
    f.bridge.requestRename.mockResolvedValue(renameResult);
    f.editor.executeEdits.mockImplementation(() => {
      f.state.version++;
      f.token.isCancellationRequested = true;
      return true;
    });
    expect(await f.requestRename()).toEqual({ edits: [] });
    expect(f.bridge.requestRename).toHaveBeenCalledWith("a.ts", 0, 16, "fresh");
    expect(f.write).toHaveBeenCalledWith(
      expect.objectContaining({ relativePath: "b.ts", content: "fresh", expectedEtag: "v1" }),
    );
    expect(f.write).toHaveBeenCalledBefore(f.editor.executeEdits);
    expect(f.notify).toHaveBeenCalledExactlyOnceWith("success", "已重命名 2 个文件中的 2 处引用");
  });

  it.each(["cancel", "changed", "readOnly", "diskReadOnly", "disposed"])(
    "aborts F2 preflight on %s",
    async (reason) => {
      const f = bindFixture();
      f.bridge.requestRename.mockResolvedValue(renameResult);
      const disk = deferred<WorkspaceDiskFileSnapshot>();
      f.read.mockReturnValueOnce(disk.promise);
      const job = f.requestRename();
      await vi.waitFor(() => expect(f.read).toHaveBeenCalled());
      if (reason === "cancel") f.token.isCancellationRequested = true;
      if (reason === "changed") f.state.version++;
      if (reason === "readOnly") f.state.readOnly = true;
      if (reason === "disposed") f.binding.dispose();
      disk.resolve({ content: "old", readOnly: reason === "diskReadOnly" });
      await job;
      expect(f.write).not.toHaveBeenCalled();
      expect(f.editor.executeEdits).not.toHaveBeenCalled();
      expect(f.notify).not.toHaveBeenCalledWith("success", expect.anything());
    },
  );

  it("Ctrl+Alt+B jumps to one hit and opens a preview picker for multiple locations", async () => {
    const f = bindFixture();
    f.state.readOnly = true;
    f.bridge.sendCustomRequest.mockResolvedValueOnce(b).mockResolvedValueOnce([a, b, b]);
    await f.run(14);
    expect(f.jump).toHaveBeenCalledExactlyOnceWith(
      expect.objectContaining({ relativePath: "b.ts", lineNumber: 1 }),
    );
    expect(f.open).not.toHaveBeenCalled();
    await f.run(14);
    expect(f.jump).toHaveBeenCalledTimes(1);
    expect(f.open).toHaveBeenCalledWith({
      kind: "implementations",
      symbolName: "old",
      items: [
        expect.objectContaining({ relativePath: "a.ts", preview: "export function old() {}" }),
        expect.objectContaining({ relativePath: "b.ts", preview: "old" }),
      ],
    });
  });

  it("discards stale implementation results even while loading previews", async () => {
    const f = bindFixture();
    const disk = deferred<WorkspaceDiskFileSnapshot>();
    f.bridge.sendCustomRequest.mockResolvedValueOnce([a, b]).mockResolvedValueOnce(a);
    f.read.mockReturnValueOnce(disk.promise);
    const first = f.run(14);
    await vi.waitFor(() => expect(f.read).toHaveBeenCalled());
    await f.run(14);
    disk.resolve({ content: "stale" });
    await first;
    expect(f.jump).toHaveBeenCalledTimes(1);
    expect(f.open).not.toHaveBeenCalled();
  });

  it("Ctrl+Alt+L respects LSP no-op, falls back lazily on unsupported, and guards stale provider results", async () => {
    const f = bindFixture();
    f.bridge.sendCustomRequest
      .mockResolvedValueOnce([])
      .mockRejectedValueOnce(new Error("unsupported"));
    await f.run(15);
    expect(f.model.getValue).not.toHaveBeenCalled();
    await f.run(15);
    expect(f.editor.executeEdits).toHaveBeenCalledWith("mistyberry.format", [
      expect.objectContaining({ text: "export function old() {}\n" }),
    ]);
    const pending = deferred<unknown>();
    f.bridge.sendCustomRequest.mockReturnValueOnce(pending.promise);
    const provider = f.requestFormat();
    f.state.rootPath = "/elsewhere";
    pending.resolve([edit]);
    expect(await provider).toEqual([]);
  });

  it("checks both editability guards at menu selection and on format/rename", async () => {
    const f = bindFixture();
    f.bridge.sendCustomRequest.mockResolvedValue([{ title: "Fix", command: "fix" }]);
    const list = (await f.menu())!;
    f.state.readOnly = true;
    await f.execute(list.actions[0]!);
    await f.execute(list.actions[1]!);
    expect((await f.menu())?.actions.map((item) => item.title)).toEqual(["✨ AI 生成单元测试"]);
    expect(await f.requestFormat()).toEqual([]);
    f.state.readOnly = false;
    f.state.editable = false;
    await f.run(15);
    await f.requestRename();
    expect(f.bridge.requestRename).not.toHaveBeenCalled();
    expect(f.bridge.sendCustomRequest).toHaveBeenCalledTimes(1);
    expect(f.open).not.toHaveBeenCalled();
  });

  it("suppresses cancelled providers before dispatch and after awaiting LSP", async () => {
    const f = bindFixture();
    const pending = deferred<unknown>();
    f.bridge.sendCustomRequest.mockReturnValue(pending.promise);
    const menu = f.menu();
    const format = f.requestFormat();
    f.token.isCancellationRequested = true;
    pending.resolve(null);
    expect(await menu).toBeUndefined();
    expect(await format).toEqual([]);
    await f.menu();
    await f.requestImplementation();
    await f.requestRename();
    await f.requestFormat();
    expect(f.model.getValue).not.toHaveBeenCalled();
    expect(f.bridge.sendCustomRequest).toHaveBeenCalledTimes(2);
    expect(f.bridge.requestRename).not.toHaveBeenCalled();
  });
});

describe("AI replacement whitespace", () => {
  it.each(["    return x;", "\t  return x;  "])("preserves the exact indentation of %j", (code) => {
    for (const reply of [
      code,
      "\r\n" + code + "\n\n",
      "Text\n\x60\x60\x60python\n\n" + code + "\r\n\x60\x60\x60\n",
    ]) {
      expect(extractCodeFromAiReply(reply)).toBe(code);
      expect(extractCodeFromAiReply(reply, "old")).toBe(code);
      expect(extractCodeFromAiReply(reply, "old\n")).toBe(code + "\n");
      expect(extractCodeFromAiReply(reply, "old\r\n")).toBe(code + "\r\n");
    }
  });

  it("preserves leading horizontal indentation end-to-end through createDefaultIdeAiInvoker", async () => {
    const { createDefaultIdeAiInvoker, applyWorkspaceTextEdits } =
      await import("../helpers/ideActionsAndAi");
    const indented = "    return 1;\n    next();";
    const invokerViaAdmin = createDefaultIdeAiInvoker({
      aiAdmin: {
        models: async () => ({ items: [{ id: "m1", enabled: true, source: "ai" as const }] }),
        complete: async () => ({
          model: "m1",
          provider: "p1",
          message: {
            role: "Assistant" as const,
            parts: [{ type: "text" as const, text: indented }],
          },
        }),
      },
      appBackend: { request: vi.fn() },
    } as never);
    const adminOut = await invokerViaAdmin({
      actionKind: "fix-diagnostic",
      mode: "replace",
      systemPrompt: "sys",
      userPrompt: "usr",
      combinedPrompt: "sys\nusr",
      languageId: "python",
      relativePath: "a.py",
    });
    expect(extractCodeFromAiReply(adminOut, "    old()\n")).toBe(indented + "\n");

    const invokerViaBackend = createDefaultIdeAiInvoker({
      aiAdmin: {
        models: async () => ({ items: [] }),
        complete: vi.fn(),
      },
      appBackend: {
        request: vi.fn(async (req: { path: string }) => {
          if (req.path === "/engines") {
            return {
              status: 200,
              bodyText: JSON.stringify({ models: [{ id: "codex-1", isDefault: true }] }),
            };
          }
          return {
            status: 200,
            bodyText: JSON.stringify({ engine: "codex", model: "codex-1", message: indented }),
          };
        }),
      },
    } as never);
    const backendOut = await invokerViaBackend({
      actionKind: "fix-diagnostic",
      mode: "replace",
      systemPrompt: "sys",
      userPrompt: "usr",
      combinedPrompt: "sys\nusr",
      languageId: "python",
      relativePath: "a.py",
    });
    expect(extractCodeFromAiReply(backendOut, "    old()\n")).toBe(indented + "\n");

    // Closed-tab positive version & open-tab version: 0 mismatch rejection
    await expect(
      applyWorkspaceTextEdits(
        [
          {
            relativePath: "closed.ts",
            version: 3,
            edits: [
              {
                range: { start: { line: 0, character: 0 }, end: { line: 0, character: 1 } },
                newText: "x",
              },
            ],
          },
        ],
        {
          rootPath: "/ws",
          readFile: async () => ({ content: "a" }),
          writeFile: async () => ({}),
        },
      ),
    ).rejects.toThrow(/版本不匹配|version mismatch/i);

    const openModel = {
      isDisposed: () => false,
      getVersionId: () => 5,
      pushEditOperations: vi.fn(),
    };
    await expect(
      applyWorkspaceTextEdits(
        [
          {
            relativePath: "open.ts",
            version: 0,
            edits: [
              {
                range: { start: { line: 0, character: 0 }, end: { line: 0, character: 1 } },
                newText: "x",
              },
            ],
          },
        ],
        {
          rootPath: "/ws",
          findOpenModel: () => openModel as never,
        },
      ),
    ).rejects.toThrow(/版本不匹配|version mismatch/i);
  });
});
