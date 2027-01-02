import { reactive } from "vue";
import { describe, expect, it, vi } from "vitest";
import type * as Monaco from "monaco-editor";
import {
  CodeVisionCancelledError,
  aggregateSymbolBlame,
  bindCodeVision,
  createConcurrencyLimiter,
  extractFallbackSymbols,
  formatCodeVisionRelativeTime,
  parseAndDedupeLspLocations,
  parseLspDocumentSymbols,
  type BindCodeVisionOptions,
  type CodeVisionLspAdapter,
  type CodeVisionPeekCommitPayload,
  type CodeVisionPeekLocationsPayload,
  type GitBlameLineDto,
  type GitBlameResponseDto,
} from "../helpers/codeVision";

describe("Code Vision — LSP & Fallback Symbol Extraction", () => {
  it("masks C# raw and interpolated raw strings with matching delimiter lengths", () => {
    const code = [
      "class Service {",
      '  string json = """',
      '    { "quoted": "value",',
      '      "fake": "}" }',
      "    public void Ghost() {}",
      '    """;',
      '  string sql = $$""""',
      '    """ } {{name}}',
      "    class Fake {}",
      '    """";',
      '  public string Render() => """{"ok": true}""";',
      "  /* 🚢 */ public void Real() {}",
      "}",
    ];
    const symbols = extractFallbackSymbols(code.join("\r\n"), "cs");
    expect(symbols.map((s) => [s.name, s.startLine, s.endLine])).toEqual([
      ["Service", 1, 13],
      ["Render", 11, 11],
      ["Real", 12, 12],
    ]);
    expect(symbols[2]?.selectionColumn).toBe(code[11]!.indexOf("Real") + 1);
  });

  it("tracks C# split generic signatures and excludes fields and local calls", () => {
    const source = [
      "public abstract class Store {",
      "  private int value = Compute();",
      "  public virtual",
      "    Task<Result<T>>",
      "    Load<T>(",
      "      T input = default)",
      "    where T : new() =>",
      "      Task.FromResult(new Result<T> {",
      "        Value = input",
      "      });",
      "  int Count(int max = 5) => max;",
      "  public string Label",
      "    => Name();",
      "  public void Save() {",
      "    void Local() {}",
      "    Local();",
      "  }",
      "}",
    ].join("\n");
    const symbols = extractFallbackSymbols(source, "csharp");
    expect(symbols.map((s) => [s.name, s.startLine, s.endLine, s.supportsImplementations])).toEqual(
      [
        ["Store", 1, 18, true],
        ["Load", 3, 10, true],
        ["Count", 11, 11, false],
        ["Label", 12, 13, false],
        ["Save", 14, 17, false],
      ],
    );
    expect(symbols[1]).toMatchObject({
      selectionLine: 5,
      selectionColumn: 5,
      containerName: "Store",
    });
  });

  it("extracts only Vue SFC script declarations, preserving inline and multiline setup offsets", () => {
    const lines = [
      "<template><div>function fake() {}</div></template>",
      "<!-- <script>function decoy() {}</script> -->",
      "<script>export function plain() {}</script>",
      "<script",
      '  lang="ts" setup>const f = async <T>(',
      "  input: T,",
      ") => input",
      "function submit() { const local = () => 0 }</script>",
      "<style>.card { color: red }</style>",
    ];
    const symbols = extractFallbackSymbols(lines.join("\r\n"), "vue");
    expect(symbols.map((s) => [s.name, s.selectionLine, s.selectionColumn, s.endLine])).toEqual([
      ["plain", 3, lines[2]!.indexOf("plain") + 1, 3],
      ["f", 5, lines[4]!.indexOf("f =") + 1, 7],
      ["submit", 8, 10, 8],
    ]);
  });

  it("handles semicolon-free JS arrows and TS methods with default arguments", () => {
    expect(
      extractFallbackSymbols("const f = x => x\nconst g = () => /[}]/", "js").map((s) => [
        s.name,
        s.endLine,
      ]),
    ).toEqual([
      ["f", 1],
      ["g", 2],
    ]);
    const ts = "class Driver {\n  run(fn: () => void = () => {}) { fn() }\n  reset = () => 1\n}";
    expect(extractFallbackSymbols(ts, "ts").map((s) => s.name)).toEqual(["Driver", "run", "reset"]);
  });

  it("associates Python decorators with just their method and folds multiline headers", () => {
    const code = [
      "class Base(abc.ABC):",
      "    @abc.abstractmethod",
      "    @decorator(",
      "        1,",
      "    )",
      "    async def load(",
      "        self, key: str = ')',",
      "    ) -> str: ...",
      "    def real(self):",
      '        """doc',
      "def fake(): pass",
      '        """',
      "        return True",
      "def last(): pass",
    ].join("\n");
    expect(
      extractFallbackSymbols(code, "py").map((s) => [
        s.name,
        s.startLine,
        s.endLine,
        s.supportsImplementations,
      ]),
    ).toEqual([
      ["Base", 1, 13, true],
      ["load", 6, 8, true],
      ["real", 9, 13, false],
      ["last", 14, 14, false],
    ]);
  });

  it("respects exclusive LSP end lines when deriving blame spans", () => {
    const symbols = parseLspDocumentSymbols([
      {
        kind: 12,
        name: "run",
        range: {
          start: { line: 0, character: 0 },
          end: { line: 3, character: 0 },
        },
      },
    ]);
    expect(symbols[0]?.endLine).toBe(3);
  });

  it("extracts hierarchical DocumentSymbol[] inside namespaces and skips trivial 1-line properties", () => {
    const sourceLines = [
      "namespace MistyBerry.Demo;",
      "public interface IOrderService",
      "{",
      "    Task SubmitAsync(string id);",
      "}",
      "public abstract class OrderServiceBase : IOrderService",
      "{",
      "    public string Id { get; set; }",
      "    public string DisplayName",
      "    {",
      "        get => Id;",
      "    }",
      "    protected OrderServiceBase(string id)",
      "    {",
      "        Id = id;",
      "    }",
      "    public abstract Task SubmitAsync(string id);",
      "}",
    ];

    const rawLspSymbols = [
      {
        name: "MistyBerry.Demo",
        kind: 3, // Namespace
        range: { start: { line: 0, character: 0 }, end: { line: 17, character: 1 } },
        selectionRange: { start: { line: 0, character: 10 }, end: { line: 0, character: 21 } },
        children: [
          {
            name: "IOrderService",
            kind: 11, // Interface
            range: { start: { line: 1, character: 0 }, end: { line: 4, character: 1 } },
            selectionRange: { start: { line: 1, character: 17 }, end: { line: 1, character: 30 } },
            children: [
              {
                name: "SubmitAsync(string)",
                kind: 6, // Method
                range: { start: { line: 3, character: 4 }, end: { line: 3, character: 32 } },
                selectionRange: {
                  start: { line: 3, character: 9 },
                  end: { line: 3, character: 20 },
                },
              },
            ],
          },
          {
            name: "OrderServiceBase",
            kind: 5, // Class
            range: { start: { line: 5, character: 0 }, end: { line: 17, character: 1 } },
            selectionRange: { start: { line: 5, character: 22 }, end: { line: 5, character: 38 } },
            children: [
              {
                name: "Id",
                kind: 7, // 1-line Property -> skipped by default
                range: { start: { line: 7, character: 4 }, end: { line: 7, character: 34 } },
                selectionRange: {
                  start: { line: 7, character: 18 },
                  end: { line: 7, character: 20 },
                },
              },
              {
                name: "DisplayName",
                kind: 7, // Multi-line Property -> included
                range: { start: { line: 8, character: 4 }, end: { line: 11, character: 5 } },
                selectionRange: {
                  start: { line: 8, character: 18 },
                  end: { line: 8, character: 29 },
                },
              },
              {
                name: "OrderServiceBase",
                kind: 9, // Constructor
                range: { start: { line: 12, character: 4 }, end: { line: 15, character: 5 } },
                selectionRange: {
                  start: { line: 12, character: 14 },
                  end: { line: 12, character: 30 },
                },
                children: [
                  {
                    // Local helper inside constructor must not clutter Code Vision
                    name: "innerHelper",
                    kind: 12,
                    range: { start: { line: 13, character: 8 }, end: { line: 13, character: 25 } },
                    selectionRange: {
                      start: { line: 13, character: 8 },
                      end: { line: 13, character: 19 },
                    },
                  },
                ],
              },
              {
                name: "SubmitAsync",
                kind: 6, // Abstract method
                range: { start: { line: 16, character: 4 }, end: { line: 16, character: 48 } },
                selectionRange: {
                  start: { line: 16, character: 25 },
                  end: { line: 16, character: 36 },
                },
              },
            ],
          },
        ],
      },
    ];

    const parsed = parseLspDocumentSymbols(rawLspSymbols, { lines: sourceLines });
    expect(
      parsed.map((s) => `${s.category}:${s.name}@${s.selectionLine}:${s.selectionColumn}`),
    ).toEqual([
      "interface:IOrderService@2:18",
      "method:SubmitAsync@4:10",
      "class:OrderServiceBase@6:23",
      "property:DisplayName@9:19",
      "constructor:OrderServiceBase@13:15",
      "method:SubmitAsync@17:26",
    ]);

    // Interface, interface member, abstract class, and abstract method all support implementations
    expect(parsed.find((s) => s.name === "IOrderService")?.supportsImplementations).toBe(true);
    expect(
      parsed.find((s) => s.name === "SubmitAsync" && s.containerName === "IOrderService")
        ?.supportsImplementations,
    ).toBe(true);
    expect(parsed.find((s) => s.name === "OrderServiceBase")?.supportsImplementations).toBe(true);
    expect(
      parsed.find((s) => s.name === "SubmitAsync" && s.containerName === "OrderServiceBase")
        ?.supportsImplementations,
    ).toBe(true);
    expect(parsed.find((s) => s.category === "constructor")?.supportsImplementations).toBe(false);
  });

  it("parses flat SymbolInformation[], filters foreign URIs, and refines identifier column", () => {
    const lines = [
      "export class PaymentGateway {",
      "  public async chargeCard(amount: number): Promise<boolean> {",
      "    return amount > 0;",
      "  }",
      "}",
    ];
    const flat = [
      {
        name: "PaymentGateway",
        kind: 5,
        location: {
          uri: "file:///workspace/src/pay.ts",
          range: { start: { line: 0, character: 0 }, end: { line: 4, character: 1 } },
        },
      },
      {
        name: "chargeCard",
        kind: 6,
        containerName: "PaymentGateway",
        location: {
          uri: "file:///workspace/src/pay.ts",
          // Flat SymbolInformation often starts at column 2 ("public ...") rather than "chargeCard"
          range: { start: { line: 1, character: 2 }, end: { line: 3, character: 3 } },
        },
      },
      {
        name: "OtherFileClass",
        kind: 5,
        location: {
          uri: "file:///workspace/src/other.ts",
          range: { start: { line: 0, character: 0 }, end: { line: 2, character: 1 } },
        },
      },
    ];

    const symbols = parseLspDocumentSymbols(flat, {
      expectedUri: "file:///workspace/src/pay.ts",
      lines,
    });
    expect(symbols).toHaveLength(2);
    expect(symbols[0]?.name).toBe("PaymentGateway");
    expect(symbols[0]?.selectionColumn).toBe(14);
    expect(symbols[1]?.name).toBe("chargeCard");
    expect(symbols[1]?.selectionColumn).toBe(16);
    expect(symbols[1]?.startLine).toBe(2);
    expect(symbols[1]?.endLine).toBe(4);
  });

  it("extracts fallback symbols accurately for C#, TypeScript/Vue, and Python without LSP", () => {
    const csharpCode = [
      "namespace MistyBerry.Core;",
      "// class FakeCommentClass { }",
      "public interface IRepository<T>",
      "{",
      "    Task<T?> FindAsync(string id);",
      "}",
      "public sealed class UserRepository : IRepository<string>",
      "{",
      '    private const string BracesInString = "{ class Nope {} }";',
      "    public string TrivialProp { get; set; } = string.Empty;",
      "    public UserRepository()",
      "    {",
      "    }",
      "    public async Task<string?> FindAsync(string id)",
      "    {",
      "        if (string.IsNullOrEmpty(id))",
      "        {",
      "            return null;",
      "        }",
      "        return await Task.FromResult(id);",
      "    }",
      "}",
    ].join("\n");

    const csSymbols = extractFallbackSymbols(csharpCode, "csharp");
    expect(csSymbols.map((s) => `${s.category}:${s.name}[${s.startLine}-${s.endLine}]`)).toEqual([
      "interface:IRepository[3-6]",
      "method:FindAsync[5-5]",
      "class:UserRepository[7-22]",
      "constructor:UserRepository[11-13]",
      "method:FindAsync[14-21]",
    ]);

    const tsCode = [
      "export interface StorageDriver {",
      "  read(key: string): Promise<string | null>;",
      "}",
      "export abstract class BaseDriver implements StorageDriver {",
      "  abstract read(key: string): Promise<string | null>;",
      "  constructor(protected readonly prefix: string) {}",
      "}",
      "export async function createDriver(prefix: string): Promise<StorageDriver | null> {",
      "  if (!prefix) {",
      "    return null;",
      "  }",
      "  return null;",
      "}",
      "export const normalizeKey = (raw: string): string => {",
      "  return raw.trim();",
      "};",
    ].join("\n");

    const tsSymbols = extractFallbackSymbols(tsCode, "typescript");
    expect(tsSymbols.map((s) => `${s.category}:${s.name}[${s.startLine}-${s.endLine}]`)).toEqual([
      "interface:StorageDriver[1-3]",
      "method:read[2-2]",
      "class:BaseDriver[4-7]",
      "method:read[5-5]",
      "constructor:constructor[6-6]",
      "function:createDriver[8-13]",
      "function:normalizeKey[14-16]",
    ]);
    expect(tsSymbols.find((s) => s.name === "BaseDriver")?.supportsImplementations).toBe(true);

    const pyCode = [
      "class WorkerPool(Protocol):",
      "    def submit(",
      "        self,",
      "        job_id: str,",
      "    ) -> None:",
      '        """Multi-line docstring',
      "        with unindented line inside docstring",
      '        """',
      "        ...",
      "",
      "async def run_pipeline(items: list[str]) -> int:",
      "    def local_helper(x: str) -> str:",
      "        return x.strip()",
      "    return len(items)",
    ].join("\n");

    const pySymbols = extractFallbackSymbols(pyCode, "python");
    expect(pySymbols.map((s) => `${s.category}:${s.name}[${s.startLine}-${s.endLine}]`)).toEqual([
      "interface:WorkerPool[1-9]",
      "method:submit[2-9]",
      "function:run_pipeline[11-14]",
    ]);
  });
});

describe("Code Vision — Git Blame Span Aggregation & Relative Time", () => {
  const baseNowSec = Math.floor(Date.parse("2026-12-26T12:00:00Z") / 1000);
  const baseNowMs = baseNowSec * 1000;

  it("handles sparse out-of-order blame, zero SHAs and repeated authors", () => {
    const line = (line: number, sha: string, authorTimeUnix: number) => ({
      line,
      sha,
      shortSha: "",
      authorTimeUnix,
      author: "  Alice ",
      summary: "change",
      uncommitted: false,
    });
    const lines = [
      line(20, "outside", 100),
      line(13, "00000000", 95),
      line(12, "12345678", 42),
      line(10, "older", 10),
    ];
    expect(aggregateSymbolBlame(lines, 10, 13)).toMatchObject({
      hasUncommitted: true,
      authors: ["Alice"],
      shortSha: "1234567",
      extraAuthorCount: 0,
    });
    expect(aggregateSymbolBlame(lines, 14, 19)).toBeNull();
    expect(aggregateSymbolBlame(lines, 13, 10)).toBeNull();
  });

  it("formats Chinese relative time across all buckets accurately", () => {
    expect(formatCodeVisionRelativeTime(baseNowSec - 15, baseNowMs)).toBe("刚刚");
    expect(formatCodeVisionRelativeTime(baseNowSec - 5 * 60, baseNowMs)).toBe("5 分钟前");
    expect(formatCodeVisionRelativeTime(baseNowSec - 2 * 3600, baseNowMs)).toBe("2 小时前");
    expect(formatCodeVisionRelativeTime(baseNowSec - 3 * 86_400, baseNowMs)).toBe("3 天前");
    expect(
      formatCodeVisionRelativeTime(
        Math.floor(Date.parse("2026-10-05T08:30:00Z") / 1000),
        baseNowMs,
      ),
    ).toBe("2026-10-05");
  });

  it("aggregates multi-author spans, picks latest commit, and handles uncommitted lines", () => {
    const blameLines: GitBlameLineDto[] = [
      {
        line: 10,
        sha: "1111111111111111111111111111111111111111",
        shortSha: "1111111",
        author: "Alice",
        authorTimeUnix: baseNowSec - 5 * 86_400,
        summary: "初始化服务骨架",
        uncommitted: false,
      },
      {
        line: 11,
        sha: "2222222222222222222222222222222222222222",
        shortSha: "2222222",
        author: "MistyBerry",
        authorTimeUnix: baseNowSec - 2 * 3600,
        summary: "优化超时重试逻辑",
        uncommitted: false,
      },
      {
        line: 12,
        sha: "3333333333333333333333333333333333333333",
        shortSha: "3333333",
        author: "Bob",
        authorTimeUnix: baseNowSec - 2 * 86_400,
        summary: "补充日志埋点",
        uncommitted: false,
      },
    ];

    const multi = aggregateSymbolBlame(blameLines, 10, 12, { nowMs: baseNowMs });
    expect(multi).not.toBeNull();
    expect(multi?.latestSha).toBe("2222222222222222222222222222222222222222");
    expect(multi?.shortSha).toBe("2222222");
    expect(multi?.author).toBe("MistyBerry");
    expect(multi?.extraAuthorCount).toBe(2);
    expect(multi?.authors).toEqual(["MistyBerry", "Alice", "Bob"]);
    expect(multi?.summary).toBe("优化超时重试逻辑");
    expect(multi?.hasUncommitted).toBe(false);
    expect(multi?.label).toBe("MistyBerry (+2 人) · 2 小时前");

    // Mixed committed + uncommitted line inside method span
    const mixedLines: GitBlameLineDto[] = [
      ...blameLines,
      {
        line: 13,
        sha: "0000000000000000000000000000000000000000",
        shortSha: "0000000",
        author: "Not Committed Yet",
        authorTimeUnix: baseNowSec,
        summary: "",
        uncommitted: true,
      },
    ];
    const mixed = aggregateSymbolBlame(mixedLines, 11, 13, { nowMs: baseNowMs });
    expect(mixed?.hasUncommitted).toBe(true);
    expect(mixed?.allUncommitted).toBe(false);
    expect(mixed?.latestSha).toBe("2222222222222222222222222222222222222222");
    expect(mixed?.label).toBe("MistyBerry (+1 人) · 2 小时前 (含未提交修改)");

    // Brand-new uncommitted symbol span
    const uncommittedOnly = aggregateSymbolBlame(mixedLines, 13, 13, { nowMs: baseNowMs });
    expect(uncommittedOnly?.hasUncommitted).toBe(true);
    expect(uncommittedOnly?.allUncommitted).toBe(true);
    expect(uncommittedOnly?.latestSha).toBe("");
    expect(uncommittedOnly?.label).toBe("未提交修改");
  });
});

describe("Code Vision — Reference Deduplication, Concurrency Limiter & Caching", () => {
  it("deduplicates Location and LocationLink entries and excludes self-declaration", () => {
    const raw = [
      // Self-declaration returned by some LSP servers even when includeDeclaration is false
      {
        uri: "file:///workspace/src/service.ts",
        range: { start: { line: 4, character: 9 }, end: { line: 4, character: 19 } },
      },
      // Duplicate reference #1
      {
        uri: "file:///workspace/src/caller.ts",
        range: { start: { line: 19, character: 4 }, end: { line: 19, character: 14 } },
      },
      {
        uri: "file:///workspace/src/caller.ts",
        range: { start: { line: 19, character: 4 }, end: { line: 19, character: 14 } },
      },
      // LocationLink entry
      {
        targetUri: "file:///workspace/src/app.ts",
        targetRange: { start: { line: 7, character: 0 }, end: { line: 7, character: 30 } },
        targetSelectionRange: {
          start: { line: 7, character: 12 },
          end: { line: 7, character: 22 },
        },
      },
    ];

    const locations = parseAndDedupeLspLocations(raw, {
      rootPath: "/workspace",
      excludeDeclaration: {
        relativePath: "src/service.ts",
        line: 5,
        column: 10,
      },
    });

    expect(locations).toEqual([
      {
        uri: "file:///workspace/src/app.ts",
        relativePath: "src/app.ts",
        line: 8,
        column: 13,
        endLine: 8,
        endColumn: 23,
      },
      {
        uri: "file:///workspace/src/caller.ts",
        relativePath: "src/caller.ts",
        line: 20,
        column: 5,
        endLine: 20,
        endColumn: 15,
      },
    ]);
  });

  it("enforces max concurrency of 3 and evicts queued tasks immediately upon cancellation", async () => {
    const limiter = createConcurrencyLimiter(3);
    let currentInFlight = 0;
    let peakInFlight = 0;
    const executedIds: number[] = [];
    const resolvers: (() => void)[] = [];

    const tokens = Array.from({ length: 6 }, () => makeManualToken());
    const promises = tokens.map((token, idx) =>
      limiter.run(
        () =>
          new Promise<number>((resolve) => {
            executedIds.push(idx);
            currentInFlight++;
            peakInFlight = Math.max(peakInFlight, currentInFlight);
            resolvers.push(() => {
              currentInFlight--;
              resolve(idx);
            });
          }),
        token,
      ),
    );

    await Promise.resolve();
    expect(peakInFlight).toBe(3);
    expect(limiter.activeCount).toBe(3);
    expect(limiter.pendingCount).toBe(3);

    // Cancel task #4 while it is still queued!
    tokens[4]!.cancel();
    await expect(promises[4]).rejects.toBeInstanceOf(CodeVisionCancelledError);
    expect(limiter.pendingCount).toBe(2);

    // Drain remaining tasks
    while (resolvers.length > 0) {
      const next = resolvers.shift();
      next?.();
      await new Promise((r) => setTimeout(r, 0));
    }

    const settled = await Promise.allSettled(promises);
    expect(peakInFlight).toBe(3);
    expect(executedIds).toEqual([0, 1, 2, 3, 5]);
    expect(settled[4]?.status).toBe("rejected");
  });

  const makeManualToken = () => {
    let cancelled = false;
    const listeners: ((event: unknown) => void)[] = [];
    return {
      get isCancellationRequested() {
        return cancelled;
      },
      onCancellationRequested(cb: (event: unknown) => void) {
        listeners.push(cb);
        return {
          dispose: () => {
            const i = listeners.indexOf(cb);
            if (i >= 0) listeners.splice(i, 1);
          },
        };
      },
      cancel() {
        cancelled = true;
        for (const fn of [...listeners]) {
          fn(undefined);
        }
      },
    };
  };

  function setup(options: Partial<BindCodeVisionOptions> = {}) {
    const registeredCommands = new Map<string, (...args: unknown[]) => void>();
    let registeredProvider: Monaco.languages.CodeLensProvider | null = null;

    class MockRange {
      constructor(
        public readonly startLineNumber: number,
        public readonly startColumn: number,
        public readonly endLineNumber: number,
        public readonly endColumn: number,
      ) {}
    }

    class MockEmitter<T> {
      private listeners: ((e: T) => void)[] = [];
      public readonly event = (listener: (e: T) => void) => {
        this.listeners.push(listener);
        return { dispose: () => {} };
      };
      public fire(value: T): void {
        for (const fn of this.listeners) {
          fn(value);
        }
      }
      public dispose(): void {
        this.listeners = [];
      }
    }

    const mockMonaco = {
      Range: MockRange,
      Emitter: MockEmitter,
      editor: {
        registerCommand(id: string, handler: (...args: unknown[]) => void) {
          registeredCommands.set(id, handler);
          return {
            dispose: () => {
              registeredCommands.delete(id);
            },
          };
        },
      },
      languages: {
        registerCodeLensProvider(_selector: unknown, provider: Monaco.languages.CodeLensProvider) {
          registeredProvider = provider;
          return {
            dispose: () => {
              registeredProvider = null;
            },
          };
        },
      },
    } as unknown as typeof Monaco;

    let versionId = 1;
    const codeText = ["export interface Greeter {", "  greet(name: string): string;", "}"].join(
      "\n",
    );

    let onEdit: () => void = () => {};
    let onDispose: () => void = () => {};
    const mockModel = {
      uri: { toString: () => "file:///workspace/src/greeter.ts" },
      isDisposed: () => false,
      getVersionId: () => versionId,
      getValue: () => codeText,
      getLanguageId: () => "typescript",
      getLineCount: () => 3,
      onDidChangeContent(cb: () => void) {
        onEdit = cb;
        return {
          dispose() {
            onEdit = () => {};
          },
        };
      },
      onWillDispose(cb: () => void) {
        onDispose = cb;
        return {
          dispose() {
            onDispose = () => {};
          },
        };
      },
    } as unknown as Monaco.editor.ITextModel;

    const sendCustomRequest = vi.fn(async (method: string): Promise<unknown> => {
      if (method === "textDocument/documentSymbol") {
        return [
          {
            name: "Greeter",
            kind: 11,
            range: { start: { line: 0, character: 0 }, end: { line: 2, character: 1 } },
            selectionRange: { start: { line: 0, character: 17 }, end: { line: 0, character: 24 } },
          },
        ];
      }
      if (method === "textDocument/references") {
        return [
          {
            uri: "file:///workspace/src/main.ts",
            range: { start: { line: 3, character: 6 }, end: { line: 3, character: 13 } },
          },
        ];
      }
      if (method === "textDocument/implementation") {
        return [
          {
            uri: "file:///workspace/src/politeGreeter.ts",
            range: { start: { line: 0, character: 13 }, end: { line: 0, character: 26 } },
          },
          {
            uri: "file:///workspace/src/casualGreeter.ts",
            range: { start: { line: 0, character: 13 }, end: { line: 0, character: 26 } },
          },
        ];
      }
      return [];
    });

    const bridge: CodeVisionLspAdapter = {
      currentState: "ready",
      sendCustomRequest,
    };

    const nowSec = Math.floor(Date.parse("2026-12-26T12:00:00Z") / 1000);
    const fetchGitBlame = vi.fn(async (): Promise<GitBlameResponseDto> => ({
      path: "src/greeter.ts",
      isTracked: true,
      lines: [
        {
          line: 1,
          sha: "abcdef1234567890abcdef1234567890abcdef12",
          shortSha: "abcdef1",
          author: "MistyBerry",
          authorTimeUnix: nowSec - 3600,
          summary: "新增 Greeter 接口定义",
          uncommitted: false,
        },
      ],
    }));

    const peekedLocations: CodeVisionPeekLocationsPayload[] = [];
    const peekedCommits: CodeVisionPeekCommitPayload[] = [];

    const controller = bindCodeVision(mockMonaco, {
      resolveModel: () => ({ rootPath: "/workspace", relativePath: "src/greeter.ts" }),
      getLspBridge: () => bridge,
      fetchGitBlame,
      now: () => nowSec * 1000,
      locale: "zh-CN",
      onPeekLocations: (payload) => peekedLocations.push(payload),
      onPeekCommit: (payload) => peekedCommits.push(payload),
      ...options,
    });

    expect(registeredProvider).not.toBeNull();
    const token = {
      isCancellationRequested: false,
      onCancellationRequested: () => ({ dispose: () => {} }),
    } as unknown as Monaco.CancellationToken;

    if (!registeredProvider) throw new Error("Provider was not registered");
    const provider: Monaco.languages.CodeLensProvider = registeredProvider;
    const provide = (cancel = token) => provider.provideCodeLenses(mockModel, cancel);
    const resolve = (lens: Monaco.languages.CodeLens, cancel = token) =>
      provider.resolveCodeLens!(mockModel, lens, cancel);
    return {
      controller,
      registeredCommands,
      sendCustomRequest,
      fetchGitBlame,
      peekedLocations,
      peekedCommits,
      provider,
      mockModel,
      token,
      provide,
      resolve,
      edit() {
        versionId++;
        onEdit();
      },
      disposeModel: () => onDispose(),
    };
  }

  it.each(["object", "getter"])(
    "refreshes Monaco when reactive %s settings change",
    async (mode) => {
      const enabled = reactive({ references: false, gitBlame: false });
      const { controller, provider, provide, resolve, sendCustomRequest, fetchGitBlame } = setup({
        enabled: mode === "object" ? enabled : () => ({ ...enabled }),
      });
      const refresh = vi.fn();
      provider.onDidChange?.(refresh);
      expect((await provide())?.lenses).toEqual([]);
      expect(sendCustomRequest).not.toHaveBeenCalled();
      enabled.references = true;
      const list = await provide();
      expect(list?.lenses).toHaveLength(2);
      expect(fetchGitBlame).not.toHaveBeenCalled();
      enabled.gitBlame = true;
      expect((await provide())?.lenses).toHaveLength(3);
      enabled.references = false;
      expect((await provide())?.lenses).toHaveLength(1);
      expect((await resolve(list!.lenses[0]!))?.command).toBeUndefined();
      expect(sendCustomRequest).toHaveBeenCalledTimes(1);
      enabled.gitBlame = false;
      expect((await provide())?.lenses).toHaveLength(0);
      expect(refresh).toHaveBeenCalledTimes(4);
      controller.dispose();
      enabled.references = true;
      expect(refresh).toHaveBeenCalledTimes(4);
    },
  );

  it("restarts the 500ms quiet period on every edit and cancels stale waits", async () => {
    vi.useFakeTimers({ now: 0 });
    const { controller, provider, provide, edit, disposeModel, sendCustomRequest } = setup({
      now: Date.now,
    });
    try {
      const refresh = vi.fn();
      provider.onDidChange?.(refresh);
      await provide();
      edit();
      const previous = provide();
      await vi.advanceTimersByTimeAsync(300);
      edit();
      expect((await previous)?.lenses).toEqual([]);
      const token = makeManualToken();
      const cancelled = provide(token);
      token.cancel();
      expect((await cancelled)?.lenses).toEqual([]);
      const current = provide();
      await vi.advanceTimersByTimeAsync(499);
      expect(sendCustomRequest).toHaveBeenCalledTimes(1);
      expect(refresh).not.toHaveBeenCalled();
      await vi.advanceTimersByTimeAsync(1);
      expect((await current)?.lenses).toHaveLength(3);
      expect(sendCustomRequest).toHaveBeenCalledTimes(2);
      expect(refresh).toHaveBeenCalledTimes(1);
      edit();
      const closed = provide();
      disposeModel();
      expect((await closed)?.lenses).toEqual([]);
      expect(vi.getTimerCount()).toBe(0);
    } finally {
      controller.dispose();
      vi.useRealTimers();
    }
  });

  it("cancels one subscriber without poisoning a shared reference request", async () => {
    const { controller, provide, resolve, sendCustomRequest } = setup();
    const first = await provide();
    const second = await provide();
    const token = makeManualToken();
    const cancelled = resolve(first!.lenses[0]!, token);
    const live = resolve(second!.lenses[0]!);
    token.cancel();
    expect((await cancelled)?.command).toBeUndefined();
    expect((await live)?.command?.title).toBe("1 个引用");
    expect(sendCustomRequest).toHaveBeenCalledTimes(2);
    controller.dispose();
  });

  it("discards stale in-flight responses and queued resolutions when edited", async () => {
    const { controller, provide, resolve, edit, sendCustomRequest } = setup({ maxConcurrency: 1 });
    const list = await provide();
    let finish: (result: unknown) => void = () => {};
    sendCustomRequest.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          finish = resolve;
        }),
    );
    const first = resolve(list!.lenses[0]!);
    const queued = resolve(list!.lenses[1]!);
    await Promise.resolve();
    expect(sendCustomRequest).toHaveBeenCalledTimes(2);
    edit();
    expect((await first)?.command).toBeUndefined();
    expect((await queued)?.command).toBeUndefined();
    finish([]);
    expect((await resolve(list!.lenses[0]!))?.command).toBeUndefined();
    expect(sendCustomRequest).toHaveBeenCalledTimes(2);
    controller.dispose();
  });

  it("avoids dispatch after immediate cancellation and retries transient LSP failures", async () => {
    const { controller, provide, resolve, sendCustomRequest } = setup();
    const list = await provide();
    const lens = list!.lenses[0]!;
    const token = makeManualToken();
    const pending = resolve(lens, token);
    token.cancel();
    expect((await pending)?.command).toBeUndefined();
    expect(sendCustomRequest).toHaveBeenCalledTimes(1);
    sendCustomRequest.mockRejectedValueOnce(new Error("offline"));
    expect((await resolve(lens))?.command).toBeUndefined();
    expect((await resolve(lens))?.command?.title).toBe("1 个引用");
    expect(sendCustomRequest).toHaveBeenCalledTimes(3);
    controller.dispose();
  });

  it("isolates paths that reuse a model version and rejects stale targets", async () => {
    let relativePath = "src/greeter.ts";
    const { controller, provide, resolve, sendCustomRequest, fetchGitBlame } = setup({
      resolveModel: () => ({ rootPath: "/workspace", relativePath }),
    });
    const old = await provide();
    await resolve(old!.lenses[0]!);
    relativePath = "src/second.ts";
    const next = await provide();
    expect((await resolve(old!.lenses[1]!))?.command).toBeUndefined();
    await resolve(next!.lenses[0]!);
    expect(sendCustomRequest).toHaveBeenCalledTimes(4);
    expect(fetchGitBlame).toHaveBeenCalledTimes(2);
    controller.dispose();
  });

  it("drops pending symbol loads when a reactive setting disables the feature", async () => {
    const enabled = reactive({ references: true, gitBlame: false });
    const { controller, provide, sendCustomRequest } = setup({ enabled });
    let finish: (result: unknown) => void = () => {};
    sendCustomRequest.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          finish = resolve;
        }),
    );
    const pending = provide();
    await Promise.resolve();
    enabled.references = false;
    expect((await pending)?.lenses).toEqual([]);
    finish([]);
    enabled.references = true;
    expect((await provide())?.lenses).toHaveLength(2);
    expect(sendCustomRequest).toHaveBeenCalledTimes(2);
    controller.dispose();
  });

  it("hides disk attribution until the edited file is saved, then refetches", async () => {
    let dirty = false;
    const f = setup({ isDirty: () => dirty, debounceMs: 0 });
    expect((await f.provide())?.lenses).toHaveLength(3);
    dirty = true;
    f.edit();
    expect((await f.provide())?.lenses).toHaveLength(2);
    expect(f.fetchGitBlame).toHaveBeenCalledOnce();
    dirty = false;
    f.controller.invalidateBlame("src/greeter.ts");
    expect((await f.provide())?.lenses).toHaveLength(3);
    expect(f.fetchGitBlame).toHaveBeenCalledTimes(2);
    f.controller.dispose();
  });

  it("invalidates another model's reference and implementation counts after debounce", async () => {
    vi.useFakeTimers();
    const f = setup({
      debounceMs: 40,
      resolveModel: (model) => ({
        rootPath: "/workspace",
        relativePath: model.uri.toString().split("/").pop()!,
      }),
    });
    try {
      let editOther = () => {};
      const other = {
        ...f.mockModel,
        uri: { toString: () => "file:///workspace/src/other.ts" },
        onDidChangeContent(cb: () => void) {
          editOther = cb;
          return { dispose() {} };
        },
        onWillDispose() {
          return { dispose() {} };
        },
      } as unknown as Monaco.editor.ITextModel;
      await f.provider.provideCodeLenses(other, f.token);
      const resolveCounts = async () => {
        const list = (await f.provide())!;
        await f.resolve(list.lenses[0]!);
        await f.resolve(list.lenses[1]!);
      };
      await resolveCounts();
      f.sendCustomRequest.mockClear();
      editOther();
      await vi.advanceTimersByTimeAsync(39);
      await resolveCounts();
      expect(f.sendCustomRequest).not.toHaveBeenCalled();
      await vi.advanceTimersByTimeAsync(1);
      await resolveCounts();
      expect(f.sendCustomRequest.mock.calls.map(([name]) => name)).toEqual([
        "textDocument/references",
        "textDocument/implementation",
      ]);
      f.controller.clearCaches();
      await resolveCounts();
      expect(f.sendCustomRequest).toHaveBeenCalledTimes(5);
      expect(f.fetchGitBlame).toHaveBeenCalledTimes(3);
    } finally {
      f.controller.dispose();
      vi.useRealTimers();
    }
  });

  it("retries failed blame and invalidates only the requested file", async () => {
    const { controller, provide, fetchGitBlame } = setup();
    fetchGitBlame.mockRejectedValueOnce(new Error("offline"));
    expect((await provide())?.lenses).toHaveLength(2);
    expect((await provide())?.lenses).toHaveLength(3);
    controller.invalidateBlame("src/other.ts");
    await provide();
    expect(fetchGitBlame).toHaveBeenCalledTimes(2);
    controller.invalidateBlame("src/greeter.ts");
    await provide();
    expect(fetchGitBlame).toHaveBeenCalledTimes(3);
    controller.dispose();
  });

  it("caches resolved references per (relativePath, modelVersion), invalidates on version bump, and invokes peek callbacks", async () => {
    const {
      controller,
      registeredCommands,
      sendCustomRequest,
      fetchGitBlame,
      peekedLocations,
      peekedCommits,
      provide,
      resolve,
      edit,
    } = setup({ debounceMs: 0 });
    const list1 = await provide();
    expect(list1?.lenses).toHaveLength(3); // References + Implementations + Git Author

    const [refLens, implLens, blameLens] = list1!.lenses;
    expect(blameLens?.command?.title).toBe("MistyBerry · 1 小时前");

    const resolvedRef = await resolve(refLens!);
    const resolvedImpl = await resolve(implLens!);
    expect(resolvedRef?.command?.title).toBe("1 个引用");
    expect(resolvedImpl?.command?.title).toBe("2 个实现");
    expect(sendCustomRequest).toHaveBeenCalledTimes(3); // documentSymbol + references + implementation

    // Re-providing and re-resolving at the SAME modelVersion must hit cache (0 additional LSP or blame calls!)
    const list2 = await provide();
    await resolve(list2!.lenses[0]!);
    await resolve(list2!.lenses[1]!);
    expect(sendCustomRequest).toHaveBeenCalledTimes(3);
    expect(fetchGitBlame).toHaveBeenCalledTimes(1);

    // Clicking the lenses invokes onPeekLocations & onPeekCommit with structured payloads
    const refCmd = registeredCommands.get(resolvedRef!.command!.id);
    refCmd?.(null, ...(resolvedRef!.command!.arguments ?? []));
    expect(peekedLocations).toHaveLength(1);
    expect(peekedLocations[0]?.kind).toBe("references");
    expect(peekedLocations[0]?.symbolName).toBe("Greeter");
    expect(peekedLocations[0]?.locations).toHaveLength(1);

    const blameCmd = registeredCommands.get(blameLens!.command!.id);
    blameCmd?.(null, ...(blameLens!.command!.arguments ?? []));
    expect(peekedCommits).toHaveLength(1);
    expect(peekedCommits[0]?.shortSha).toBe("abcdef1");
    expect(peekedCommits[0]?.symbolName).toBe("Greeter");

    // Bumping modelVersion invalidates symbol & location caches while keeping disk Git blame cached
    edit();
    const list3 = await provide();
    await resolve(list3!.lenses[0]!);
    expect(sendCustomRequest).toHaveBeenCalledTimes(5); // new documentSymbol + new references
    expect(fetchGitBlame).toHaveBeenCalledTimes(1);

    controller.dispose();
  });
});
