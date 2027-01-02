import { describe, expect, it } from "vitest";
import { zipSync, strToU8 } from "fflate";
import { parseVsix } from "../extensions/vsix";
import { iconFor } from "../extensions/types";
import { renderMarkdown } from "../extensions/markdown";
import { formatSource, parserFor } from "../extensions/format";
import { category } from "../extensions/tokens";

function fixture(contributes: object, extra: Record<string, string> = {}) {
  const files = {
    "extension/package.json": JSON.stringify({
      publisher: "mistyberry",
      name: "sample",
      version: "1.0.0",
      main: "./danger.js",
      contributes,
    }),
    "extension/danger.js": "throw Error('must never run')",
    ...extra,
  };
  return zipSync(Object.fromEntries(Object.entries(files).map(([p, s]) => [p, strToU8(s)])));
}
describe("声明式扩展", () => {
  it("限定身份并提取语言、片段、语法和主题，忽略脚本", () => {
    const archive = fixture(
      {
        languages: [{ id: "demo", extensions: [".demo"], configuration: "./config.json" }],
        grammars: [{ scopeName: "source.demo", language: "demo", path: "syntax.json" }],
        snippets: [{ language: "demo", path: "snip.json" }],
        themes: [{ label: "Night", path: "colors.json" }],
      },
      {
        "extension/config.json": '{"comments":{"lineComment":"//"},"brackets":[["{","}"]]}',
        "extension/syntax.json": '{"scopeName":"source.demo","patterns":[]}',
        "extension/snip.json": '{"test":{"body":["line","end"],"prefix":["a","b"]}}',
        "extension/colors.json":
          '{"colors":{"editor.background":"#101010","editor.foreground":"url(x)"}}',
      },
    );
    const item = parseVsix(archive, "MistyBerry.sample");
    expect(item.scripted).toBe(true);
    expect(item.languages[0]?.comments?.lineComment).toBe("//");
    expect(item.grammars[0]?.scope).toBe("source.demo");
    expect(item.snippets.map((s) => s.prefix)).toEqual(["a", "b"]);
    expect(item.themes[0]?.colors).toEqual({ "editor.background": "#101010" });
    expect(JSON.stringify(item)).not.toContain("danger.js");
    expect(() => parseVsix(archive, "other.publisher")).toThrow();
  });
  it("拒绝越界和纯脚本扩展", () => {
    expect(() => parseVsix(fixture({}))).toThrow(/声明式/);
    expect(() => parseVsix(fixture({ snippets: [{ path: "../unsafe.json" }] }))).toThrow(/路径/);
    expect(() => parseVsix(fixture({}, { "extension/../file.json": "{}" }))).toThrow();
  });
  it("识别嵌套主题的路径和多段后缀，屏蔽脚本 SVG", () => {
    const item = parseVsix(
      fixture(
        { iconThemes: [{ path: "./themes/icons.json" }] },
        {
          "extension/themes/icons.json": JSON.stringify({
            iconDefinitions: {
              test: { iconPath: "../icons/good.svg" },
              bad: { iconPath: "../icons/bad.svg" },
            },
            fileExtensions: { "test.ts": "test", ts: "bad" },
          }),
          "extension/icons/good.svg": '<svg xmlns="http://www.w3.org/2000/svg"></svg>',
          "extension/icons/bad.svg": "<svg><script>alert()</script></svg>",
        },
      ),
    );
    expect(iconFor(item.icons!, "a/b.test.ts", false, false)).toBe("test");
    expect(item.icons?.images.bad).toBeUndefined();
  });
  it("TextMate 嵌套作用域优先使用精确类别", () => {
    expect(category(["source.go", "meta.function", "string.quoted"])).toBe(1);
    expect(category(["source.toml", "constant.numeric.integer"])).toBe(2);
  });
});
it("Markdown 渲染列表、表格和围栏，不执行文档中的 HTML 或请求外链", () => {
  const html = renderMarkdown(
    "# Title\n\n- task\n\n| a | b |\n|---|---|\n| 1 | 2 |\n\n```ts\nlet i=1\n```\n<script>x()</script>\n![img](https://example.org/x.png)",
  );
  expect(html).toContain("<table>");
  expect(html).toContain("<li>");
  expect(html).toContain("language-ts");
  expect(html).not.toMatch(/<script|<img|https:/);
});
it.each([
  ["a.ts", "const a:number=1"],
  ["a.js", "let a=1"],
  ["data.json", '{"a":1}'],
  ["README.md", "# Header"],
  ["file.yml", "items: [1,2]"],
  ["a.vue", "<template><p>Test</p></template>"],
  ["a.css", "a{color:red}"],
  ["a.graphql", "query { viewer { id } }"],
])("格式化 %s，二次结果稳定", async (path, source) => {
  const result = await formatSource(path, source, 2, false);
  expect(result).not.toBe(source);
  expect(await formatSource(path, result, 2, false)).toBe(result);
});
it("格式化失败不产生可写回的结果", async () => {
  expect(parserFor("a.py")).toBeUndefined();
  await expect(formatSource("a.ts", "const =", 2, false)).rejects.toThrow();
});
