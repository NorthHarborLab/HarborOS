import type { DesktopJsonValue } from "@mistyberry/desktop-sdk";
import { t } from "../i18n";
import { parseSecretData } from "./secretData";
import type { SecretData } from "./types";

export type SecretValueType = "string" | "number" | "boolean" | "null" | "object" | "array";
export interface SecretValueNode {
  id: string;
  type: SecretValueType;
  text: string;
  boolean: boolean;
  entries: SecretFieldNode[];
  items: SecretValueNode[];
}
export interface SecretFieldNode {
  id: string;
  key: string;
  value: SecretValueNode;
}
let sequence = 0;
const id = () => `secret-field-${++sequence}`;
export function emptyNode(type: SecretValueType = "string"): SecretValueNode {
  return { id: id(), type, text: "", boolean: false, entries: [], items: [] };
}
export function changeNodeType(node: SecretValueNode, type: SecretValueType): void {
  node.type = type;
  node.text = "";
  node.boolean = false;
  node.entries = [];
  node.items = [];
}
function fromValue(value: DesktopJsonValue): SecretValueNode {
  if (value === null) return emptyNode("null");
  if (Array.isArray(value)) {
    const node = emptyNode("array");
    node.items = value.map(fromValue);
    return node;
  }
  if (typeof value === "object") {
    const node = emptyNode("object");
    node.entries = Object.entries(value).map(([key, item]) => ({
      id: id(),
      key,
      value: fromValue(item),
    }));
    return node;
  }
  if (typeof value === "boolean") {
    const node = emptyNode("boolean");
    node.boolean = value;
    return node;
  }
  const node = emptyNode(typeof value === "number" ? "number" : "string");
  node.text = String(value);
  return node;
}
export function formFromData(data: SecretData): SecretValueNode {
  return fromValue(data);
}
const numberPattern = /^-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?$/;
function encode(node: SecretValueNode, location: string): string {
  if (node.type === "string") return JSON.stringify(node.text);
  if (node.type === "number") {
    const value = node.text.trim();
    if (!numberPattern.test(value)) throw new Error(t("form.invalidNumber", { location }));
    const native = Number(value);
    if (!Number.isFinite(native)) throw new Error(t("form.numberOutOfRange", { location }));
    const coefficient = value.split(/[eE]/, 1)[0]!.replace(/[+\-.0]/g, "");
    if (native === 0 && coefficient !== "")
      throw new Error(t("form.numberUnderflow", { location }));
    return value;
  }
  if (node.type === "boolean") return node.boolean ? "true" : "false";
  if (node.type === "null") return "null";
  if (node.type === "array")
    return `[${node.items.map((item, index) => encode(item, `${location}[${index}]`)).join(",")}]`;
  const keys = new Set<string>();
  return `{${node.entries
    .map((entry, index) => {
      if (!entry.key) throw new Error(t("form.emptyKey", { location, index: index + 1 }));
      if (["__proto__", "constructor"].includes(entry.key))
        throw new Error(t("form.forbiddenKey", { location, key: entry.key }));
      if (keys.has(entry.key))
        throw new Error(t("form.duplicateKey", { location, key: entry.key }));
      keys.add(entry.key);
      return `${JSON.stringify(entry.key)}:${encode(entry.value, `${location}.${entry.key}`)}`;
    })
    .join(",")}}`;
}
export function serializeSecretForm(root: SecretValueNode): { json: string; data: SecretData } {
  if (root.type !== "object") throw new Error(t("form.rootMustBeObject"));
  if (root.entries.length === 0) throw new Error(t("form.atLeastOneField"));
  const compact = encode(root, t("form.rootLocation"));
  const data = parseSecretData(compact);
  return { json: JSON.stringify(data, null, 2), data };
}
