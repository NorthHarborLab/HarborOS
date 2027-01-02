import { describe, expect, it } from "vitest";
import ts from "typescript";
import { inspectVue } from "../helpers/vueScript";
import { projectTemplate } from "../helpers/vueTemplate";

function inspect(text: string) {
  const { scripts, template, issues } = inspectVue(text);
  expect(issues).toEqual([]);
  return projectTemplate(text, scripts[0]!, template!);
}

const registry = ts.createDocumentRegistry();
let serial = 0;
function service(source: string) {
  const projection = inspect(source)!;
  const file = "/test.vue.template" + ++serial + ".ts";
  const host: ts.LanguageServiceHost = {
    getCompilationSettings: () => ({
      strict: true,
      skipLibCheck: true,
      module: ts.ModuleKind.ESNext,
      target: ts.ScriptTarget.ESNext,
      moduleDetection: ts.ModuleDetectionKind.Force,
    }),
    getScriptFileNames: () => [file],
    getScriptVersion: () => "1",
    getScriptSnapshot: (name) => {
      const text = name === file ? projection.text : ts.sys.readFile(name);
      return text === undefined ? undefined : ts.ScriptSnapshot.fromString(text);
    },
    getCurrentDirectory: () => "/",
    getDefaultLibFileName: ts.getDefaultLibFilePath,
    fileExists: ts.sys.fileExists,
    readFile: ts.sys.readFile,
  };
  const worker = ts.createLanguageService(host, registry);
  const errors = [
    ...worker.getSyntacticDiagnostics(file),
    ...worker.getSemanticDiagnostics(file),
  ].flatMap((item) => {
    if (item.start === undefined) return [];
    const span = projection.sourceRange(item.start, item.start + (item.length ?? 0));
    return span ? [[item.code, source.slice(span.start, span.end)]] : [];
  });
  function definition(name: string) {
    const offset = projection.generatedPosition(source.lastIndexOf(name))!;
    const target = worker.getDefinitionAtPosition(file, offset)?.[0]?.textSpan;
    if (!target) return;
    return projection.sourceRange(target.start, target.start + target.length, true)?.start;
  }
  return { errors, worker, projection, file, definition };
}
function component(script: string, template: string, lang = "ts") {
  return (
    '<script lang="' + lang + '" setup>' + script + "</script><template>" + template + "</template>"
  );
}

describe("Vue 模板中的项目类型", () => {
  it("在 HTML 实体、代理对和 CRLF 之后精确定位属性错误", () => {
    const source = component(
      "\r\nconst row={label:'中文'};\r\n",
      '🎉\r\n<span :title="row &amp;&amp; row.missing">{{ row.label }}</span>',
    );
    const check = service(source);
    expect(check.errors).toEqual([[2339, "missing"]]);
    const index = source.indexOf("missing");
    const pos = check.projection.generatedPosition(index)!;
    expect(check.projection.text.slice(pos, pos + 7)).toBe("missing");
    expect(check.projection.text.replaceAll("\r\n", "")).not.toContain("\n");
    expect(check.definition("label")).toBe(source.indexOf("label"));
  });
  it("循环作用域能区分外层与内层同名变量、索引及解构", () => {
    const source = component(
      "const item=1, rows=[{item:{id:42}}];",
      '<div v-for="({item}, i) in rows" :key="i.toFixed()">{{item.id}} {{item.bad}}</div>{{ item.toFixed() }}',
    );
    const check = service(source);
    expect(check.errors).toEqual([[2339, "bad"]]);
    expect(check.definition("id")).toBe(source.indexOf("id"));
  });
  it("检查条件收窄、事件、动态绑定和外层表达式", () => {
    const source = component(
      "const row = {} as {title:string}|undefined; const key='title';",
      '<div v-if="row" :[key]="row.title" @click="row.title.toFixed(); $event.stopPropagation()">{{row.title}}</div><div v-else>无</div>{{row.title}}',
    );
    expect(service(source).errors).toEqual([
      [2551, "toFixed"],
      [18048, "row"],
    ]);
  });
  it("宏定义的属性可在模板使用并跳回原处，局部变量优先", () => {
    const source = component(
      "interface Props { row:{id:number}; title:number } const props=defineProps<Props>(); const title='test';",
      "{{ props.row.id }} {{title.toUpperCase()}} {{row.missing}}",
    );
    const check = service(source);
    expect(check.errors).toEqual([[2339, "missing"]]);
    expect(check.definition("row")).toBe(source.indexOf("row"));
  });
  it("自动解包导入别名的 ref 与 computed，保留普通 value 属性", () => {
    const source = component(
      "import {ref as r,computed} from 'vue'; const row=r({id:1}); const other=computed(()=>({value:1}));const plain={value:2};",
      "{{ row.id }} {{row.unknown}} {{plain.value}} {{other.bad}}",
    );
    const check = service(source);
    expect(check.errors).toEqual([
      [2339, "unknown"],
      [2339, "bad"],
    ]);
    expect(check.definition("row")).toBe(source.indexOf("row"));
  });
  it("只为模板表达式提供补全，JS setup 保持词法作用域", () => {
    const source = component("const item={uniqueMember:123}", "<span>{{item.}}</span>", "js");
    const { worker, projection, file } = service(source);
    const pos = projection.generatedPosition(source.indexOf(".}") + 1)!;
    expect(
      worker
        .getCompletionsAtPosition(file, pos, {})
        ?.entries.some((e) => e.name === "uniqueMember"),
    ).toBe(true);
    expect(projection.generatedPosition(source.indexOf("span"))).toBeUndefined();
    expect(projection.generatedPosition(source.indexOf("item"))).toBeUndefined();
    expect(projection.sourceRange(0, 5)).toBeUndefined();
  });
  it("运行时声明、模型与可选属性仍按模板上下文推断", () => {
    const source = component(
      "defineProps({count:{type:Number,required:true},enabled:Boolean});const title=defineModel<string>();",
      "{{count.toFixed()}} {{enabled.valueOf()}} {{title.toUpperCase()}} {{count.invalid}}",
    );
    expect(service(source).errors).toEqual([[2339, "invalid"]]);
  });
  it("解包后的属性和内联类型声明也能跳转回原文件", () => {
    const source = component(
      "import {ref} from 'vue';const row=ref({key:1});defineProps<{entry:{field:string}}>();",
      "{{ row.key }} {{ entry.field }}",
    );
    const result = service(source);
    expect(result.definition("key")).toBe(source.indexOf("key"));
    expect(result.definition("field")).toBe(source.indexOf("field"));
  });
  it("Options API 提取数据、方法、计算属性和组件参数", () => {
    const source = component(
      "export default defineComponent({props:{flag:Boolean},data(){return {user:{name:'Ann'}}},computed:{title(){return 'text'}},methods:{show(name:string){return name}}})",
      "<span v-if='flag' @click='show(user.name)'>{{title.toUpperCase()}} {{user.invalid}} {{show(1)}}</span>",
    ).replace(" setup>", ">");
    const result = service(source);
    expect(result.errors).toEqual([
      [2339, "invalid"],
      [2345, "1"],
    ]);
    expect(result.definition("user")).toBe(source.indexOf("user"));
  });
  it("区分原生键盘事件和鼠标事件并允许 Vue 内置实例属性", () => {
    const source = component(
      "const ready=true;",
      `<button v-bind="$attrs" @keydown="$emit('key', $event.key)" @click="$event.key">{{ready}}</button>`,
    );
    expect(service(source).errors).toEqual([[2339, "key"]]);
  });
  it("跳过外部模板、非 HTML 语言和没有表达式的静态内容", () => {
    for (const attr of ['src="./view.html"', 'lang="pug"']) {
      expect(
        inspectVue("<template " + attr + ">{{ missing }}</template>").template,
      ).toBeUndefined();
    }
    expect(inspect(component("const a=1", "静态内容"))).toBeUndefined();
  });
});
