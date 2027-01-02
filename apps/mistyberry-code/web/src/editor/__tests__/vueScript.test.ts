import { describe, expect, it } from "vitest";
import { inspectVue, scriptAt, isVueMacro } from "../helpers/vueScript";

describe("离线 Vue 脚本", () => {
  it("保留多行模板、中文、代理对和 CRLF 的 UTF-16 偏移", () => {
    const code = '\r\nconst text: number = "中文";\r\n';
    const source = '<template>🏠中文</template>\r\n<script setup lang="ts">' + code + "</script>";
    const { scripts, issues } = inspectVue(source);
    expect(issues).toEqual([]);
    const start = source.indexOf(code);
    expect(scripts).toEqual([{ setup: true, extension: "ts", start, end: start + code.length }]);
    expect(scriptAt(scripts, start - 1)).toBeUndefined();
    expect(scriptAt(scripts, start + code.length)).toBe(scripts[0]);
    expect(scriptAt(scripts, start + code.length + 1)).toBeUndefined();
  });
  it("只分析顶层支持的内联脚本", () => {
    const { scripts } = inspectVue(
      '<template><script>nested</script></template><!-- <script>comment</script> --><script src="./other.js">ignore</script><script lang="coffee">ignore</script><script>const a=1</script><script setup lang="tsx">const b=<div/></script>',
    );
    expect(scripts.map((s) => s.extension)).toEqual(["js", "tsx"]);
  });
  it.each(["ts", "js", "tsx", "jsx"])("保留 %s 脚本正文", (ext) => {
    const src = '<script lang="' + ext + '">const name="🎈"</script>';
    const item = inspectVue(src).scripts[0]!;
    expect(src.slice(item.start, item.end)).toBe('const name="🎈"');
  });
  it("模板错误使用源码位置", () => {
    const source = "<template><span></template>";
    const issue = inspectVue(source).issues[0]!;
    expect(issue.start).toBe(source.indexOf("<span>"));
  });
  it("只忽略未定义的 Vue 编译宏", () => {
    expect(isVueMacro("2304", "defineProps")).toBe(true);
    expect(isVueMacro("2322", "defineProps")).toBe(false);
    expect(isVueMacro("2304", "myDefineProps")).toBe(false);
  });
});
