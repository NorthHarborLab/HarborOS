import { it, expect } from "vitest";
import { fixture, buffer, rootPath } from "./projectFixture";
import { projectImports } from "../helpers/projectImports";
import { within } from "../helpers/projectConfig";
it("按最近配置合并相对 extends，沿别名、转导出与循环引用只访问一次", async () => {
  const f = fixture({
    "tsconfig.json": "invalid",
    "ui/tsconfig.json": '{ // JSONC\n "extends":"../base","compilerOptions":{"strict":false,},}',
    "base.json": JSON.stringify({
      compilerOptions: {
        strict: true,
        noImplicitAny: true,
        baseUrl: ".",
        paths: { "@/*": ["missing/*", "ui/*"] },
      },
    }),
    "ui/api/index.ts": "export { x } from '../value.js'",
    "ui/value.ts": "import './main';export const x=3",
    "ui/other.ts": "throw 1",
  });
  const result = await f.run("ui/main.ts", "import {x} from '@/api';");
  expect([...result.dependencies.keys()]).toEqual(["ui/api/index.ts", "ui/value.ts"]);
  expect(result.options.flags).toEqual({ strict: false, noImplicitAny: true });
  expect(result.options.config).toBe("ui/tsconfig.json");
  expect(result.missing).toBe(0);
  expect(f.paths).toEqual(["ui/tsconfig.json", "base.json", "ui/api/index.ts", "ui/value.ts"]);
  expect(f.tree).toHaveBeenCalledTimes(3);
});
it("读取 JS 配置和包的声明文件，不执行或加载包入口", async () => {
  const f = fixture({
    "jsconfig.json": '{"compilerOptions":{"checkJs":true}}',
    "node_modules/demo/package.json": '{"types":"./lib/main.d.ts","main":"run.js"}',
    "node_modules/demo/lib/main.d.ts": "export type X=number;",
    "node_modules/demo/run.js": "throw 1",
    "node_modules/@types/other/index.d.ts": "export const x:number;",
  });
  const result = await f.run("ui.js", "const x=require('demo'); import('other');");
  expect(result.options.flags.checkJs).toBe(true);
  expect(result.dependencies.size).toBe(2);
  expect(result.options.paths.demo).toEqual(["node_modules/demo/lib/main.d.ts"]);
  expect(f.paths).not.toContain("node_modules/demo/run.js");
});
it("Vue 内联脚本读取未保存的同根依赖，排除模板、外链和其他项目", async () => {
  const f = fixture({ "src/a.ts": "throw 1" });
  const tab = buffer("src/a.ts", "export const x=7");
  const result = await f.run(
    "src/App.vue",
    `<script setup lang="ts">import {x} from "./a"</script><script src="external.js"></script><template>import "bad"</template>`,
    [tab, { ...tab, rootPath: "/other", content: "wrong" }],
  );
  expect(result.dependencies.get("src/a.ts")).toBe(tab.content);
  expect(f.paths).toEqual([]);
  expect(result.missing).toBe(0);
});
it("识别静态和动态导入、类型和 JSX，忽略文本、注释和动态表达式", () => {
  const input = `// import './fake'
 const sample="require('x')";
 import type {Q} from "./types";
 type Device=import('./d').Device;
 export * from './api';
 import('./next'); import(v);
 const a=<p/>;`;
  expect(projectImports("main.tsx", input).names.sort()).toEqual([
    "./api",
    "./d",
    "./next",
    "./types",
  ]);
});
it("阻止越界、网络、隐藏和忽略路径，不读取无关文件", async () => {
  const f = fixture({
    "ignored/x.ts": "ignore",
    ".hidden.ts": "private",
    "tsconfig.json": '{"compilerOptions":{"paths":{"outside":["../foreign"]}}}',
  });
  const r = await f.run(
    "main.ts",
    "import '../escape';import './ignored/x';import './.hidden';import 'outside';import 'https://host/a';",
  );
  expect(f.paths).toEqual(["tsconfig.json"]);
  expect(r.missing).toBe(5);
  expect(r.partial).toBe(true);
  for (const path of [
    "../other",
    "/home/demo",
    "C:/secret",
    "%2e%2e/a",
    "\\root",
    "file:///test",
    ".git/config",
    "a\nfile",
  ])
    expect(within("", path)).toBeUndefined();
});
it("预算耗尽时明确标记不完整，不再发出额外的文件读取", async () => {
  const files: Record<string, string> = {};
  for (let g = 0; g < 3; g++) {
    const groupImports: string[] = [];
    for (let i = 0; i < 90; i++) {
      const name = `p${g}_${i}.ts`;
      files[name] = "export const n=0;";
      groupImports.push(`import './${name}';`);
    }
    files[`g${g}.ts`] = groupImports.join("\n");
  }
  const f = fixture(files);
  const r = await f.run("main.ts", "import './g0';\nimport './g1';\nimport './g2';", [], () => true, {
    fileCountLimit: 240,
  });
  expect(r.limited).toBe(true);
  expect(f.paths.length).toBeLessThanOrEqual(239);
});
it("按 UTF-8 字节限制过大文件和聚合内容", async () => {
  const f = fixture({ "big.ts": "中".repeat(180000), "a.ts": "export {}" });
  const result = await f.run("main.ts", "import './big';import './a';", [], () => true, {
    fileByteLimit: 512 * 1024,
  });
  expect(result.limited).toBe(true);
  expect(f.paths).toEqual(["a.ts"]);
});
it("读取中撤销权限，丢弃迟到结果并停止后续读取", async () => {
  const f = fixture({ "a.ts": "import './next';", "next.ts": "export {};" });
  let active = true;
  const read = f.readFile.getMockImplementation()!;
  f.readFile.mockImplementationOnce(async (root, name) => {
    const result = await read(root, name);
    active = false;
    return result;
  });
  await expect(f.run("main.ts", "import './a';", [], () => active)).rejects.toThrow("取消");
  expect(f.paths).toEqual(["a.ts"]);
});
it("拒绝跨工作区响应和错误的目录范围", async () => {
  const f = fixture({ "a.ts": "export {}" });
  const read = f.readFile.getMockImplementation()!;
  f.readFile.mockImplementationOnce(async (root, path) => ({
    ...(await read(root, path)),
    rootPath: "/other",
  }));
  await expect(f.run("main.ts", "import './a';")).rejects.toThrow("依赖文件");
  f.tree.mockResolvedValueOnce({ rootPath, relativePath: "other", branch: null, items: [] });
  await expect(f.run("main.ts", "import './a';")).rejects.toThrow("项目目录");
});
it("配置循环、路径越界和读取拒绝均停止分析", async () => {
  await expect(
    fixture({ "tsconfig.json": '{"extends":"./tsconfig"}' }).run("a.ts", ""),
  ).rejects.toThrow("循环");
  await expect(
    fixture({ "tsconfig.json": '{"compilerOptions":{"baseUrl":".."}}' }).run("a.ts", ""),
  ).rejects.toThrow("baseUrl");
  const f = fixture({ "a.ts": "export {}" });
  f.readFile.mockRejectedValueOnce(new Error("403"));
  await expect(f.run("main.ts", "import './a';")).rejects.toThrow("403");
});
