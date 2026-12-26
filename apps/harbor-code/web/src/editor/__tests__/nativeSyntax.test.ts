import { Parser, Language } from "web-tree-sitter";
import { afterAll, beforeAll, describe, expect, it } from "vitest";
import { collectSyntax, visibleSymbols } from "../helpers/nativeSymbols";
import type { SyntaxLanguage } from "../definitions/nativeSyntax";

const parsers = new Map<SyntaxLanguage, Parser>();
beforeAll(async () => {
  await Parser.init();
  for (const lang of ["python", "csharp"] as const) {
    const parser = new Parser();
    parser.setLanguage(
      await Language.load(
        "node_modules/" +
          (lang === "python"
            ? "tree-sitter-python/tree-sitter-python"
            : "tree-sitter-c-sharp/tree-sitter-c_sharp") +
          ".wasm",
      ),
    );
    parsers.set(lang, parser);
  }
});
afterAll(() => parsers.forEach((p) => p.delete()));

function inspect(lang: SyntaxLanguage, source: string) {
  const tree = parsers.get(lang)!.parse(source)!;
  try {
    return collectSyntax(tree, lang);
  } finally {
    tree.delete();
  }
}

describe("实际离线语言包", () => {
  it.each([
    [
      "python",
      "class Box:\n def display(self): pass\nclass Other:\n def hidden(self): pass\nbox=Box()\nbox.display()",
    ],
    [
      "csharp",
      "class Box {public void display(){} } class Other {void hidden(){} void Demo(){var box = new Box();box.display();}}",
    ],
  ] as const)("%s 推断本文件实例的声明位置和成员，排除其他类", (language, source) => {
    const { symbols, issues } = inspect(language, source);
    expect(issues).toEqual([]);
    const members = visibleSymbols(symbols, source.lastIndexOf("display"), "box");
    expect(members.map((x) => x.name)).toEqual(["display"]);
    expect(members[0]?.start).toBe(source.indexOf("display"));
    expect(visibleSymbols(symbols, source.length, "missing")).toEqual([]);
  });
  it.each([
    ["python", "# 🎈中文\r\nitem = )"],
    ["csharp", "// 🎈中文\r\nclass Test { public string Name = ; }"],
  ] as const)("%s 非法语法在有代理对和 CRLF 的下一行", (lang, source) => {
    const { issues } = inspect(lang, source);
    expect(issues.length).toBeGreaterThan(0);
    expect(issues[0]!.start).toBeGreaterThan(source.indexOf("\n"));
    expect(issues[0]!.end).toBeLessThanOrEqual(source.length);
  });
  it("Python 空语句块仍报告缩进问题", () => {
    const { issues } = inspect("python", "if True:\nprint(42)");
    expect(issues[0]?.message).toContain("缩进");
  });
  it("C# 缺少分号", () => {
    const { issues } = inspect("csharp", "class Test { int name }");
    expect(issues[0]?.message).toContain(";");
  });
  it("Python 实例属性、默认参数和方法内作用域", () => {
    const source =
      "class Light:\n def __init__(self):\n  self.on=False\n def flip(self, state: bool=True):\n  local = state\n  return self.on\nother = Light()";
    const { symbols } = inspect("python", source);
    const position = source.lastIndexOf("self.on");
    expect(visibleSymbols(symbols, position, "self").map((x) => x.name)).toEqual([
      "__init__",
      "on",
      "flip",
    ]);
    expect(visibleSymbols(symbols, position).map((x) => x.name)).toContain("state");
    expect(visibleSymbols(symbols, source.length).map((x) => x.name)).not.toContain("local");
  });
  it("C# 属性、目标类型 new 和参数", () => {
    const source =
      "class Light { public bool On { get; set; } public void Run(Light arg){ Light lamp = new(); lamp.On=arg.On; } }";
    const { symbols } = inspect("csharp", source);
    for (const receiver of ["lamp", "arg", "this"]) {
      expect(
        visibleSymbols(symbols, source.lastIndexOf("arg.On"), receiver).map((x) => x.name),
      ).toEqual(["On", "Run"]);
    }
  });
  it("注释和字符串中看似声明的文本不成为候选", () => {
    const { symbols } = inspect("python", '# class One:\nvalue="def run(b): pass"');
    expect(symbols.map((s) => s.name)).toEqual(["value"]);
  });
});
