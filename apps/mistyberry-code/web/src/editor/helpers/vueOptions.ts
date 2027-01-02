import type { ObjectExpression, ObjectMethod, ObjectProperty, Statement } from "@babel/types";
import type { TemplateBinding } from "./vueBindings";

function returnedObject(item: ObjectProperty | ObjectMethod) {
  const fn = item.type === "ObjectMethod" ? item : item.value;
  if (
    fn.type !== "ObjectMethod" &&
    fn.type !== "ArrowFunctionExpression" &&
    fn.type !== "FunctionExpression"
  )
    return;
  const body = fn.body;
  if (body.type === "ObjectExpression") return body;
  if (body.type !== "BlockStatement") return;
  const result = body.body.find((statement) => statement.type === "ReturnStatement")?.argument;
  if (result?.type === "ObjectExpression") return result;
}

export function optionBindings(body: Statement[], offset: number) {
  const declaration = body.find((node) => node.type === "ExportDefaultDeclaration")?.declaration;
  const options =
    declaration?.type === "CallExpression" &&
    declaration.callee.type === "Identifier" &&
    declaration.callee.name === "defineComponent"
      ? declaration.arguments[0]
      : declaration;
  if (options?.type !== "ObjectExpression") return;
  const bindings = new Map<string, TemplateBinding>();
  function collect(object: ObjectExpression, value: (name: string) => string) {
    for (const prop of object.properties) {
      if (prop.type === "SpreadElement" || prop.computed || prop.key.type !== "Identifier")
        continue;
      const name = prop.key.name;
      bindings.set(name, { name, start: offset + prop.key.start!, value: value(name) });
    }
  }
  for (const item of options.properties) {
    if (item.type === "SpreadElement" || item.computed || item.key.type !== "Identifier") continue;
    const key = item.key.name;
    if (key === "data" || key === "setup") {
      const result = returnedObject(item);
      if (result) collect(result, (name) => "__mistyberryOptions." + key + "()." + name);
      continue;
    }
    if (item.type !== "ObjectProperty" || item.value.type !== "ObjectExpression") continue;
    if (key === "computed")
      collect(item.value, (name) => "__mistyberryComputed(__mistyberryOptions.computed." + name + ")");
    if (key === "methods") collect(item.value, (name) => "__mistyberryOptions.methods." + name);
    if (key === "props")
      collect(item.value, (name) => "defineProps(__mistyberryOptions.props)." + name);
  }
  if (!bindings.size) return;
  return {
    bindings: [...bindings.values()],
    options: { start: offset + options.start!, length: options.end! - options.start! },
  };
}
