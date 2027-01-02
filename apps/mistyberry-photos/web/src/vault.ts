import { gcm } from "@noble/ciphers/aes.js";
import { sha256 } from "@noble/hashes/sha2.js";
import { scryptAsync } from "@noble/hashes/scrypt.js";
import { bytesToHex, concatBytes, hexToBytes } from "@noble/hashes/utils.js";

const utf8 = new TextEncoder();
const block = 131072;
const random = (n: number) => crypto.getRandomValues(new Uint8Array(n));
const decode = (bytes: Uint8Array) => new TextDecoder("utf-8", { fatal: true }).decode(bytes);
export function base64(bytes: Uint8Array) {
  let text = "";
  for (let i = 0; i < bytes.length; i += 8192)
    text += String.fromCharCode(...bytes.subarray(i, i + 8192));
  return btoa(text);
}
export const binary = (text: string) => Uint8Array.from(atob(text), (c) => c.charCodeAt(0));
const context = (domain: string) => utf8.encode("mistyberry-photos/v1/" + domain);

export function encrypt(key: Uint8Array, domain: string, bytes: Uint8Array) {
  const iv = random(12);
  return concatBytes(iv, gcm(key, iv, context(domain)).encrypt(bytes));
}
export function decrypt(key: Uint8Array, domain: string, bytes: Uint8Array) {
  if (bytes.length < 28) throw Error("short");
  return gcm(key, bytes.slice(0, 12), context(domain)).decrypt(bytes.slice(12));
}
export const proof = (key: Uint8Array) =>
  bytesToHex(sha256(concatBytes(context("authorize"), key)));
const derive = (password: string, salt: Uint8Array) =>
  scryptAsync(password.normalize("NFC"), salt, { N: 32768, r: 8, p: 3, dkLen: 32, asyncTick: 8 });
export async function wrap(account: string, password: string, master: Uint8Array = random(32)) {
  if (password.length < 12 || master.length !== 32) throw Error("password");
  const salt = random(16),
    recovery = random(32);
  const key = await derive(password, salt);
  try {
    const header = JSON.stringify({
      v: 1,
      account,
      salt: base64(salt),
      password: base64(encrypt(key, account + "/password", master)),
      recovery: base64(encrypt(recovery, account + "/recovery", master)),
    });
    return { master, header, recovery: bytesToHex(recovery) };
  } finally {
    key.fill(0);
    recovery.fill(0);
  }
}
export async function unwrap(header: string, secret: string, recovery = false, account?: string) {
  const h = JSON.parse(header);
  if (
    h.v !== 1 ||
    typeof h.account !== "string" ||
    (account !== undefined && h.account !== account) ||
    binary(h.salt).length !== 16
  )
    throw Error("header");
  const key = recovery ? hexToBytes(secret.trim()) : await derive(secret, binary(h.salt));
  try {
    const mode = recovery ? "recovery" : "password";
    if (key.length !== 32 || binary(h[mode]).length !== 60) throw Error("format");
    return decrypt(key, h.account + "/" + mode, binary(h[mode]));
  } finally {
    key.fill(0);
  }
}

export interface Entry {
  id: string;
  meta: string;
  total: number;
}
export interface Original {
  source: string;
  key: string;
}
export interface Info {
  name: string;
  type: string;
  size: number;
  thumb?: string;
  origin?: Original;
}
export interface Result {
  header?: string;
  account?: string;
  data?: string;
  items?: Entry[];
}
export type Call = (action: string, body?: Record<string, unknown>) => Promise<Result>;
function valid(info: Info, total: number) {
  if (
    !/^(image\/(jpeg|png|webp|heic|heif|avif|gif|tiff|x-raw)|video\/(webm|mp4|quicktime|x-matroska|x-msvideo))$/.test(
      info.type,
    ) ||
    typeof info.name !== "string" ||
    !Number.isSafeInteger(info.size) ||
    info.size <= 0 ||
    info.size > 2 ** 31 ||
    total !== Math.ceil(info.size / block)
  )
    throw Error("metadata");
  return info;
}
export function metadata(key: Uint8Array, entry: Entry): Info {
  if (!/^[a-f0-9]{32}$/.test(entry.id)) throw Error("id");
  return valid(
    JSON.parse(decode(decrypt(key, entry.id + "/meta", binary(entry.meta)))),
    entry.total,
  );
}
const domain = (e: Entry, i: number) => [e.id, e.total, i].join("/");
export async function seal(
  key: Uint8Array,
  call: Call,
  info: Info,
  read: (part: number) => Promise<Uint8Array>,
  stop: AbortSignal,
) {
  const id = bytesToHex(random(16)),
    total = Math.ceil(info.size / block);
  valid(info, total);
  const meta = base64(encrypt(key, id + "/meta", utf8.encode(JSON.stringify(info))));
  const entry = { id, total, meta };
  stop.throwIfAborted();
  await call("start", { ...entry });
  const hash = sha256.create();
  for (let part = 0; part < total; part++) {
    stop.throwIfAborted();
    const plain = await read(part);
    stop.throwIfAborted();
    if (plain.length !== Math.min(block, info.size - part * block)) throw Error("length");
    const aad = domain(entry, part);
    const data = base64(encrypt(key, aad, plain));
    const response = await call("part", { id, part, data });
    stop.throwIfAborted();
    const persisted = decrypt(key, aad, binary(response.data!));
    hash.update(persisted);
    persisted.fill(0);
    if (response.data !== data) throw Error("verify");
  }
  stop.throwIfAborted();
  await call("commit", { id, size: info.size, digest: bytesToHex(hash.digest()), ...info.origin });
  return entry;
}

export async function retrieve(
  key: Uint8Array,
  call: Call,
  entry: Entry,
  stop: AbortSignal,
  backupHeader?: string,
) {
  const info = metadata(key, entry);
  const parts: BlobPart[] = [];
  if (backupHeader) {
    const json = utf8.encode(
      JSON.stringify({ format: "mistyberry-vault-1", header: backupHeader, entry }),
    );
    const length = new Uint8Array(4);
    new DataView(length.buffer).setUint32(0, json.length);
    parts.push(length, json);
  }
  for (let part = 0; part < entry.total; part++) {
    stop.throwIfAborted();
    const result = await call("part", { id: entry.id, part });
    stop.throwIfAborted();
    const bytes = binary(result.data!);
    const plain = decrypt(key, domain(entry, part), bytes);
    if (plain.length !== Math.min(block, info.size - part * block)) throw Error("length");
    parts.push(backupHeader ? bytes : new Uint8Array(plain));
    plain.fill(0);
  }
  return new Blob(parts, { type: backupHeader ? "application/octet-stream" : info.type });
}

export async function restore(
  key: Uint8Array,
  call: Call,
  file: Blob,
  secret: string,
  recovery: boolean,
  stop: AbortSignal,
) {
  const length = new DataView(await file.slice(0, 4).arrayBuffer()).getUint32(0);
  if (length > 200000) throw Error("header");
  const { format, header, entry } = JSON.parse(await file.slice(4, 4 + length).text());
  if (format !== "mistyberry-vault-1" || typeof header !== "string" || header.length > 2048)
    throw Error("format");
  const old = await unwrap(header, secret, recovery);
  try {
    const info = metadata(old, entry);
    delete info.origin;
    if (file.size !== 4 + length + info.size + entry.total * 28) throw Error("size");
    return await seal(
      key,
      call,
      info,
      async (part) => {
        const pos = 4 + length + part * (block + 28);
        return decrypt(
          old,
          domain(entry, part),
          new Uint8Array(await file.slice(pos, pos + block + 28).arrayBuffer()),
        );
      },
      stop,
    );
  } finally {
    old.fill(0);
  }
}
