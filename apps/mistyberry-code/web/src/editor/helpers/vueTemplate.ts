import {
  ElementTypes,
  NodeTypes,
  type TemplateChildNode,
  type ExpressionNode,
} from "@vue/compiler-dom";
import { templateBindings } from "./vueBindings";
import { VueProjection } from "./vueProjection";
import type { VueScript } from "./vueScript";

const support = `
declare const $attrs:Readonly<Record<string,unknown>>;
declare const $slots:Readonly<Record<string,((...args:unknown[])=>unknown)|undefined>>;
declare function $emit(event:string,...args:unknown[]):void;
type __MistyBerryEvent<T> = T extends keyof HTMLElementEventMap ? HTMLElementEventMap[T] : Event;
type __MistyBerryProp<T> = T extends {type:infer P} ? __MistyBerryProp<P> :
  T extends StringConstructor ? string : T extends NumberConstructor ? number :
  T extends BooleanConstructor ? boolean : T extends readonly (infer V)[] ? __MistyBerryProp<V> :
  T extends new (...args:never[])=>infer I ? I : unknown;
declare function defineProps<const T extends object>(options:T):{
  readonly [K in keyof T]: __MistyBerryProp<T[K]> | (T[K] extends {required:true}|{default:unknown}|BooleanConstructor|{type:BooleanConstructor} ? never : undefined)
};
declare function defineProps<T>():Readonly<T>;
declare function defineModel<T>(...args:unknown[]):{value:T};
declare function defineEmits<T>():T;
declare function withDefaults<T,D>(props:T,defaults:D):T & Required<Pick<T, keyof T & keyof D>>;
declare function __mistyberryRef<T>(value:T):T;
declare function __mistyberryRef<T>():T|undefined;
declare function __mistyberryComputed<T>(fn:(()=>T)|{get:()=>T}):T;
declare function __mistyberryValue<R,T>(ref:R,fallback:T):[unknown] extends [R] ? T : R extends {readonly value:infer V} ? V : T;
declare function __mistyberryRows<T>(items:T):Array<
  T extends readonly (infer V)[] ? [V,number,undefined] :
  T extends number|string ? [T,number,undefined] :
  T extends Iterable<infer V> ? [V,number,undefined] :
  T extends object ? [T[keyof T],keyof T,number] : never>;
`;

// 模板代码仅供本地语言服务读取，永远不编译运行。
export function projectTemplate(source: string, script: VueScript, children: TemplateChildNode[]) {
  const output = new VueProjection(source);
  const context = templateBindings(source, script);
  if (!context) return;
  const { bindings } = context;
  output.origin(script.start, script.end - script.start);
  output.append("\n;" + support);
  if ("options" in context) {
    output.append("const __mistyberryOptions = ");
    output.origin(context.options.start, context.options.length);
    output.append(" as const;\n");
  }
  if ("propsCall" in context && context.propsCall) {
    const { propsCall } = context;
    output.append("const __mistyberryProps = ");
    output.origin(propsCall.start, propsCall.length);
    output.append(";\n");
  }
  output.append("const __mistyberryScope = {\n");
  for (const { name, value, fallback } of bindings) {
    output.append(name + ": " + value);
    if (fallback) {
      output.origin(fallback.start, fallback.length);
      output.append(")");
    }
    output.append(",\n");
  }
  output.append("};\nfunction __mistyberryTemplate(){\nlet {");
  for (const binding of bindings) {
    output.origin(binding.start, binding.name.length);
    output.append(",");
  }
  output.append("}=__mistyberryScope;\n");
  let count = 0,
    loops = 0;
  function expression(node: ExpressionNode | undefined) {
    if (!node || node.type !== NodeTypes.SIMPLE_EXPRESSION) {
      output.append("undefined");
      return;
    }
    count++;
    output.expression(node.loc, node.content);
  }
  function value(node: ExpressionNode) {
    output.append("void (");
    expression(node);
    output.append(");\n");
  }
  function visit(nodes: TemplateChildNode[], depth: number) {
    if (depth > 100 || count > 2048) return;
    for (const child of nodes) {
      if (count > 2048) return;
      if (child.type === NodeTypes.INTERPOLATION) {
        value(child.content);
        continue;
      }
      if (child.type !== NodeTypes.ELEMENT) continue;
      const directives = child.props.filter((prop) => prop.type === NodeTypes.DIRECTIVE);
      const branch = directives.find((item) => ["if", "else-if", "else"].includes(item.name));
      if (branch) {
        if (branch.name !== "if") output.append("else ");
        if (branch.name !== "else") {
          output.append("if (");
          expression(branch.exp);
          output.append(")");
        }
        output.append("{\n");
      }
      const loop = directives.find((item) => item.name === "for")?.forParseResult;
      if (loop) {
        const list = "__mistyberryItems" + ++loops;
        output.append("const " + list + " = __mistyberryRows(");
        expression(loop.source);
        output.append(");\nfor(const [");
        for (const alias of [loop.value, loop.key, loop.index]) {
          if (alias) expression(alias);
          output.append(",");
        }
        output.append("] of " + list + ") {\n");
      }
      for (const item of directives) {
        if (item === branch || item.name === "for" || item.name === "slot") continue;
        if (item.arg && item.arg.type === NodeTypes.SIMPLE_EXPRESSION && !item.arg.isStatic)
          value(item.arg);
        if (!item.exp) {
          if (
            item.name === "bind" &&
            item.arg?.type === NodeTypes.SIMPLE_EXPRESSION &&
            item.arg.isStatic &&
            /^[\p{ID_Start}$_][\p{ID_Continue}$]*$/u.test(item.arg.content)
          )
            value(item.arg);
          continue;
        }
        if (item.name === "on" && item.arg) {
          const event =
            child.tagType === ElementTypes.ELEMENT &&
            item.arg.type === NodeTypes.SIMPLE_EXPRESSION &&
            item.arg.isStatic
              ? JSON.stringify(item.arg.content)
              : "string";
          output.append("{ let $event = null! as __MistyBerryEvent<" + event + ">;\n");
          if (item.exp.loc.source.includes(";")) expression(item.exp);
          else value(item.exp);
          output.append("\n}\n");
        } else value(item.exp);
      }
      // 插槽参数的类型由子组件提供，不能把插槽局部变量当成当前 setup 的成员。
      if (!directives.some((item) => item.name === "slot" && item.exp))
        visit(child.children, depth + 1);
      if (loop) output.append("}\n");
      if (branch) output.append("}\n");
    }
  }
  visit(children, 0);
  output.append("\n}");
  return count ? output : undefined;
}
