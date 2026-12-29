import { t } from "../i18n";

const recordPrefix = "vault:record:";
const kvPrefix = "vault:kv:";

export interface SecretBinding {
  path: string;
  key: string;
}

export interface SenderSecretReferenceView {
  kind: "record" | "kv" | "invalid";
  label: string;
  path?: string;
  binding?: SecretBinding;
}

function base64Url(bytes: Uint8Array): string {
  let binary = "";
  for (const byte of bytes) binary += String.fromCharCode(byte);
  return btoa(binary).replaceAll("+", "-").replaceAll("/", "_").replace(/=+$/u, "");
}

function decodeText(reference: string, prefix: string): string | undefined {
  if (!reference.startsWith(prefix) || reference.length > 4096) return undefined;
  const encoded = reference.slice(prefix.length);
  if (!encoded || !/^[A-Za-z0-9_-]+$/u.test(encoded)) return undefined;
  const padded = encoded
    .replaceAll("-", "+")
    .replaceAll("_", "/")
    .padEnd(encoded.length + ((4 - (encoded.length % 4)) % 4), "=");
  const bytes = Uint8Array.from(atob(padded), (value) => value.charCodeAt(0));
  const text = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true }).decode(bytes);
  return base64Url(new TextEncoder().encode(text)) === encoded ? text : undefined;
}

function encode(prefix: string, value: object): string {
  const reference = `${prefix}${base64Url(new TextEncoder().encode(JSON.stringify(value)))}`;
  if (reference.length > 4096) throw new Error(t("errSecretRefLength"));
  return reference;
}

function decode(reference: string, prefix: string): unknown {
  const text = decodeText(reference, prefix);
  return text === undefined ? undefined : (JSON.parse(text) as unknown);
}

function normalizedPath(value: unknown): string | undefined {
  if (
    typeof value !== "string" ||
    value !== value.trim() ||
    !/^[A-Za-z0-9\u4e00-\u9fff][A-Za-z0-9\u4e00-\u9fff._-]*(?:\/[A-Za-z0-9\u4e00-\u9fff._-]+)*$/u.test(
      value,
    ) ||
    value.split("/").some((segment) => segment === "." || segment === "..") ||
    value.length > 512
  )
    return undefined;
  const bytes = new TextEncoder().encode(value);
  return new TextDecoder("utf-8", { fatal: true, ignoreBOM: true }).decode(bytes) === value
    ? value
    : undefined;
}

function binding(value: unknown): SecretBinding | undefined {
  if (!value || typeof value !== "object" || Array.isArray(value)) return undefined;
  const source = value as Record<string, unknown>;
  const path = normalizedPath(source.path);
  if (
    Object.keys(source).join(",") !== "path,key" ||
    !path ||
    typeof source.key !== "string" ||
    !source.key.length ||
    source.key.length > 256
  )
    return undefined;
  const bytes = new TextEncoder().encode(source.key);
  if (new TextDecoder("utf-8", { fatal: true, ignoreBOM: true }).decode(bytes) !== source.key)
    return undefined;
  return { path, key: source.key };
}

export function vaultRecordReference(path: string): string {
  const normalized = normalizedPath(path);
  if (!normalized) throw new Error(t("errSecretRecordPath"));
  return `${recordPrefix}${base64Url(new TextEncoder().encode(normalized))}`;
}

export function parseVaultRecordReference(reference: string): string | undefined {
  try {
    const path = normalizedPath(decodeText(reference, recordPrefix));
    return path && vaultRecordReference(path) === reference ? path : undefined;
  } catch {
    return undefined;
  }
}

export function vaultSecretReference(value: SecretBinding): string {
  const normalized = binding(value);
  if (!normalized) throw new Error(t("errSecretRecordOrKey"));
  return encode(kvPrefix, normalized);
}

export function senderSecretReferenceView(reference: string): SenderSecretReferenceView {
  if (reference.startsWith(recordPrefix)) {
    const path = parseVaultRecordReference(reference);
    return path
      ? { kind: "record", path, label: path }
      : { kind: "invalid", label: t("invalidSecretRecordRef") };
  }
  if (reference.startsWith(kvPrefix)) {
    try {
      const value = binding(decode(reference, kvPrefix));
      if (!value || vaultSecretReference(value) !== reference)
        return { kind: "invalid", label: t("invalidSecretRef") };
      return { kind: "kv", binding: value, label: `${value.path} · ${value.key}` };
    } catch {
      return { kind: "invalid", label: t("invalidSecretRef") };
    }
  }
  return {
    kind: "invalid",
    label: reference ? t("invalidSecretRef") : t("unconfigured"),
  };
}
