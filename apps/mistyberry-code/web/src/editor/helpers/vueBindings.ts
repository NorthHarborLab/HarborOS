import { optionBindings } from "./vueOptions";
import { parse } from "@babel/parser";
import type { CallExpression, TSType, TSTypeElement } from "@babel/types";
import type { VueScript } from "./vueScript";

export interface TemplateBinding {
  name: string;
  start: number;
  value: string;
  fallback?: { start: number; length: number };
}

// 只为模板建立作用域。原脚本的检查和补全始终使用未改写的源码。
export function templateBindings(text: string, script: VueScript) {
  const code = text.slice(script.start, script.end);
  const body = parse(code, {
    sourceType: "module",
    errorRecovery: true,
    attachComment: false,
    plugins: [
      "typescript",
      "decorators-legacy",
      ...(script.extension.endsWith("x") ? ["jsx" as const] : []),
    ],
  }).program.body;
  if (!script.setup) return optionBindings(body, script.start);
  const factories = new Map<string, string>();
  const types = new Map<string, TSTypeElement[]>();
  const props = new Map<string, TemplateBinding>();
  const bindings = new Map<string, TemplateBinding>();
  const declared = new Set<string>();

  function members(type: TSType) {
    if (type.type === "TSTypeLiteral") return type.members;
    if (type.type === "TSTypeReference" && type.typeName.type === "Identifier")
      return types.get(type.typeName.name);
  }
  function collectProps(call: CallExpression) {
    const type = call.typeParameters?.params[0];
    const options = call.arguments[0];
    const entries = type
      ? members(type)
      : options?.type === "ObjectExpression"
        ? options.properties
        : [];
    for (const member of entries ?? []) {
      if (
        member.type !== "TSPropertySignature" &&
        member.type !== "TSMethodSignature" &&
        member.type !== "ObjectProperty"
      )
        continue;
      if (member.computed || member.key.type !== "Identifier") continue;
      const key = member.key;
      props.set(key.name, {
        name: key.name,
        start: script.start + key.start!,
        value: "__mistyberryProps." + key.name,
      });
    }
    return { start: script.start + call.start!, length: call.end! - call.start! };
  }
  for (const statement of body) {
    if (statement.type === "TSInterfaceDeclaration")
      types.set(statement.id.name, statement.body.body);
    if (
      statement.type === "TSTypeAliasDeclaration" &&
      statement.typeAnnotation.type === "TSTypeLiteral"
    )
      types.set(statement.id.name, statement.typeAnnotation.members);
    if (statement.type === "ImportDeclaration")
      for (const spec of statement.specifiers) {
        declared.add(spec.local.name);
        if (
          statement.source.value === "vue" &&
          spec.type === "ImportSpecifier" &&
          spec.imported.type === "Identifier"
        )
          factories.set(spec.local.name, spec.imported.name);
      }
    if (statement.type === "FunctionDeclaration" || statement.type === "ClassDeclaration")
      if (statement.id) declared.add(statement.id.name);
  }
  let propsCall: ReturnType<typeof collectProps> | undefined;
  for (const statement of body) {
    if (statement.type === "ExpressionStatement") {
      const call = statement.expression;
      if (
        call.type === "CallExpression" &&
        call.callee.type === "Identifier" &&
        call.callee.name === "defineProps"
      )
        propsCall = collectProps(call);
    }
    if (statement.type !== "VariableDeclaration") continue;
    for (const { id, init } of statement.declarations) {
      if (id.type === "Identifier") declared.add(id.name);
      if (id.type === "ObjectPattern")
        for (const item of id.properties) {
          if (item.type !== "ObjectProperty") continue;
          const value = item.value.type === "AssignmentPattern" ? item.value.left : item.value;
          if (value.type === "Identifier") declared.add(value.name);
        }
      if (init?.type !== "CallExpression" || init.callee.type !== "Identifier") continue;
      if (init.callee.name === "defineProps") propsCall = collectProps(init);
      if (init.callee.name === "withDefaults") {
        const inner = init.arguments[0];
        if (
          inner?.type === "CallExpression" &&
          inner.callee.type === "Identifier" &&
          inner.callee.name === "defineProps"
        )
          propsCall = collectProps(inner);
      }
      if (id.type !== "Identifier") continue;
      if (init.callee.name === "defineModel") {
        bindings.set(id.name, {
          name: id.name,
          start: script.start + id.start!,
          value: id.name + ".value",
        });
        continue;
      }
      const factory = factories.get(init.callee.name);
      if (factory !== "ref" && factory !== "shallowRef" && factory !== "computed") continue;
      // 如果工作区没有 Vue 声明，从调用的类型参数或初值推断。其余情况优先采用真实 Ref.value。
      const fallback = factory === "computed" ? "__mistyberryComputed" : "__mistyberryRef";
      bindings.set(id.name, {
        name: id.name,
        start: script.start + id.start!,
        value: "__mistyberryValue(" + id.name + ", " + fallback,
        fallback: { start: script.start + init.callee.end!, length: init.end! - init.callee.end! },
      });
    }
  }
  for (const [name, prop] of props) if (!declared.has(name)) bindings.set(name, prop);
  return { propsCall, bindings: [...bindings.values()] };
}
