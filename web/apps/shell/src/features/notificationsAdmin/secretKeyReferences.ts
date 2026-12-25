import { parseSecretRecordPath as parsePath, parseSecretRecordPaths } from "../secrets/recordPaths";
const referencePrefix = "vault:kv:";
const invalidResponse = () => new Error("密钥目录响应格式错误");

function hasValidUnicode(value: string): boolean {
  for (let index = 0; index < value.length; index += 1) {
    const unit = value.charCodeAt(index);
    if (unit >= 0xd800 && unit <= 0xdbff) {
      const next = value.charCodeAt(index + 1);
      if (!(next >= 0xdc00 && next <= 0xdfff)) return false;
      index += 1;
    } else if (unit >= 0xdc00 && unit <= 0xdfff) {
      return false;
    }
  }
  return true;
}

function parseKey(value: unknown): string {
  if (typeof value !== "string" || value.length < 1 || value.length > 256) throw invalidResponse();
  if (!hasValidUnicode(value)) throw invalidResponse();
  return value;
}

function encodeReference(path: string, key: string): string {
  const bytes = new TextEncoder().encode(JSON.stringify({ path, key }));
  let binary = "";
  for (const byte of bytes) binary += String.fromCharCode(byte);
  const encoded = btoa(binary).replaceAll("+", "-").replaceAll("/", "_").replace(/=+$/, "");
  const reference = `${referencePrefix}${encoded}`;
  if (reference.length > 4096) throw invalidResponse();
  return reference;
}

/** Convert secret record metadata into value-free, path-qualified vault references. */
export function parseSecretKeyReferences(value: unknown): string[] {
  if (!Array.isArray(value)) throw invalidResponse();
  const references = new Set<string>();
  for (const item of value) {
    if (typeof item !== "object" || item === null || Array.isArray(item)) throw invalidResponse();
    const fields = Object.keys(item);
    if (fields.length !== 2 || !fields.includes("path") || !fields.includes("keys"))
      throw invalidResponse();
    const source = item as Record<string, unknown>;
    const path = parsePath(source.path);
    if (!Array.isArray(source.keys)) throw invalidResponse();
    for (const rawKey of source.keys) references.add(encodeReference(path, parseKey(rawKey)));
  }
  return [...references];
}

/** Encode complete, value-free record paths without requesting or selecting secret fields. */
export function parseSecretRecordReferences(value: unknown): string[] {
  return parseSecretRecordPaths(value).map((path) => {
    const bytes = new TextEncoder().encode(path);
    let binary = "";
    for (const byte of bytes) binary += String.fromCharCode(byte);
    return `vault:record:${btoa(binary).replaceAll("+", "-").replaceAll("/", "_").replace(/=+$/, "")}`;
  });
}
