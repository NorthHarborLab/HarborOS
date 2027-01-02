import { beforeAll, afterAll, it, expect } from "vitest";
import { Language, Parser } from "web-tree-sitter";
import { fixture, buffer } from "./projectFixture";
import { pythonImports } from "../helpers/pythonImports";
import { loadPythonSources } from "../helpers/pythonSources";
import type { ProjectFileLimits } from "../helpers/projectFiles";
import { definitionPath, languageRange } from "../helpers/languageProtocol";

let parser: Parser;
beforeAll(async () => {
  await Parser.init();
  parser = new Parser();
  parser.setLanguage(
    await Language.load("node_modules/tree-sitter-python/tree-sitter-python.wasm"),
  );
});
afterAll(() => parser.delete());

function inspect(text: string) {
  const tree = parser.parse(text)!;
  try {
    return pythonImports(tree);
  } finally {
    tree.delete();
  }
}
function project(files: Record<string, string>) {
  const f = fixture(files);
  return {
    ...f,
    load: (
      text: string,
      path = "main.py",
      tabs: ReturnType<typeof buffer>[] = [],
      valid = () => true,
      limits?: ProjectFileLimits,
    ) =>
      loadPythonSources(
        f,
        buffer(path, text),
        tabs,
        valid,
        async (code) => inspect(code),
        inspect(text),
        limits,
      ),
  };
}

it("真实 Python 语法树排除注释和字符串，保留相对路径、别名与括号导入", () => {
  const result = inspect(
    "# import fake\ns='import other'\nimport a as X, b.c\nif enabled:\n  from ..数据 import (User as U, helper)\nfrom . import child\nfrom mod import *\nimportlib.import_module('skip')",
  );
  expect(result.modules).toEqual([
    "mod",
    ".",
    ".child",
    "..数据",
    "..数据.User",
    "..数据.helper",
    "a",
    "b.c",
  ]);
  expect(result.partial).toBe(true);
});
it("以最近配置定位额外路径，解析包、相对引用、中文和循环", async () => {
  const f = project({
    "pyrightconfig.json": "{}",
    "demo/pyrightconfig.json":
      '{ // test\n "extraPaths":["../shared"], "typeCheckingMode":"strict",}',
    "shared/pkg/__init__.py": "from .数据 import User",
    "shared/pkg/数据.py": "from . import fields",
    "shared/pkg/fields.py": "from .数据 import User",
    "shared/pkg/other.py": "do_not_read()",
  });
  const result = await f.load("from pkg import User", "demo/main.py");
  expect(result.config).toBe("demo/pyrightconfig.json");
  expect(result.mode).toBe("strict");
  expect(result.extraPaths).toContain("shared");
  expect([...result.sources.keys()].sort()).toEqual([
    "demo/main.py",
    "shared/pkg/__init__.py",
    "shared/pkg/fields.py",
    "shared/pkg/数据.py",
  ]);
  expect(f.paths).not.toContain("pyrightconfig.json");
  expect(new Set(f.paths).size).toBe(f.paths.length);
});
it("同项目未保存内容优先，类型存根优先于实现", async () => {
  const f = project({
    "src/lib.py": "wrong",
    "src/lib.pyi": "class Library: ...",
    "src/dep.py": "wrong",
  });
  const result = await f.load("import lib,dep", "app.py", [
    buffer("src/dep.py", "local"),
    { ...buffer("src/dep.py", "foreign"), rootPath: "/other" },
  ]);
  expect(result.sources.get("src/lib.pyi")).toBe("class Library: ...");
  expect(result.sources.get("src/dep.py")).toBe("local");
  expect(f.paths).toEqual(["src/lib.pyi"]);
});
it("拒绝越界、隐藏路径、解释器目录与动态导入，未执行配置", async () => {
  const f = project({
    "pyrightconfig.json": JSON.stringify({
      extraPaths: ["../../outside", "/etc", ".secret", "node_modules"],
      extends: "/outside/secret",
    }),
    "venv/user.py": "wrong",
    ".secret/user.py": "wrong",
    "user.py": "wrong",
    "node_modules/user.py": "wrong",
  });
  const result = await f.load("from ... import user\nimport venv.user\n__import__('user')");
  expect(result.partial).toBe(true);
  expect(f.paths).toEqual(["pyrightconfig.json"]);
  await expect(f.load("", "../outside.py")).rejects.toThrow();
  await expect(f.load("", "main.ts")).rejects.toThrow();
});
it("取消时停止等待中的读取并拒绝错误工作区", async () => {
  const f = project({ "data.py": "x=1" });
  let active = true;
  f.readFile.mockImplementationOnce(async () => {
    active = false;
    throw new Error("失效");
  });
  await expect(f.load("import data", "main.py", [], () => active)).rejects.toThrow("失效");
  await expect(f.load("import data", "main.py", [], () => false)).rejects.toThrow("已取消");
  f.tree.mockResolvedValueOnce({ rootPath: "/other", relativePath: "", branch: null, items: [] });
  await expect(f.load("import data")).rejects.toThrow("不符");
});
it("文件数、文本字节和导入数量有上限", async () => {
  const files: Record<string, string> = {};
  for (let g = 0; g < 3; g++) {
    const groupNames: string[] = [];
    for (let i = 0; i < 90; i++) {
      const name = `m${g}_${i}`;
      files[`${name}.py`] = "a=1";
      groupNames.push(name);
    }
    files[`g${g}.py`] = `import ${groupNames.join(", ")}`;
  }
  const f = project(files);
  const result = await f.load("import g0, g1, g2", "main.py", [], () => true, {
    fileCountLimit: 240,
  });
  expect(result.sources.size).toBeLessThanOrEqual(240);
  await expect(
    f.load("中".repeat(180000), "main.py", [], () => true, { fileByteLimit: 512 * 1024 }),
  ).rejects.toThrow();
});
it("无配置时允许同目录模块，有包时优先于同名的普通文件", async () => {
  const f = project({
    "tools/decl.py": "class Local: ...",
    "tools/pkg/__init__.py": "",
    "tools/pkg/model.py": "name='x'",
    "tools/pkg.py": "skip",
  });
  const result = await f.load("import decl, pkg.model", "tools/app.py");
  expect(result.extraPaths).toContain("tools");
  expect(result.sources.has("tools/decl.py")).toBe(true);
  expect(result.sources.has("tools/pkg/model.py")).toBe(true);
  expect(f.paths).not.toContain("tools/pkg.py");
});
it("定义跳转只接收已加载的虚拟文件和有效范围", () => {
  const files = new Map([["lib/组件.py", ""]]);
  expect(definitionPath("file:///project/lib/%E7%BB%84%E4%BB%B6.py", files)).toBe("lib/组件.py");
  for (const uri of [
    "file:///etc/config",
    "file:///project/lib/other.py",
    "file:///project/%",
    "file:///typeshed-fallback/stdlib/builtins.pyi",
    "file:///project/lib/../lib/组件.py",
  ])
    expect(definitionPath(uri, files)).toBeUndefined();
  expect(
    languageRange({ start: { line: 2, character: 4 }, end: { line: 2, character: 9 } }),
  ).toEqual({ startLineNumber: 3, startColumn: 5, endLineNumber: 3, endColumn: 10 });
  expect(
    languageRange({ start: { line: 5, character: 6 }, end: { line: 5, character: 4 } }),
  ).toBeUndefined();
});
