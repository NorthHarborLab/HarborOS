import { sha256 } from "@noble/hashes/sha2.js";
import { bytesToHex } from "@noble/hashes/utils.js";
import type { Asset } from "./library";
import type { Source } from "./sources";

type Original = Pick<Asset, "source" | "key" | "path" | "size">;
type RecordKey = { scope: string; key: string; relative?: string; digest?: string };
export interface Archive {
  account: string;
  items: RecordKey[];
}

const encoder = new TextEncoder();
const fingerprint = (value: string) => bytesToHex(sha256(encoder.encode(value)));
const valid = (s?: string) => !!s && /^[a-f0-9]{64}$/.test(s);

// 只从当前账号已核权的图库挑选目标。备份中的字段不能直接用于拼接读取请求。
export async function linkArchive(
  data: Archive,
  sources: Pick<Source, "id" | "root">[],
  media: Original[],
  read: (item: Original) => Promise<{ size: number; digest: string }>,
  restore: boolean,
  progress: (done: number, total: number) => void,
): Promise<string[]> {
  const folders = new Map(
    sources.map((s) => [
      s.id,
      {
        root: s.root,
        scope: fingerprint(data.account + "/" + s.root),
      },
    ]),
  );
  const index = new Map<string, Original[]>();
  for (const item of media) {
    const folder = folders.get(item.source);
    if (!folder) throw Error("expired-source");
    const key = restore ? fingerprint(item.path) : folder.scope + item.key;
    const group = index.get(key) ?? [];
    group.push(item);
    index.set(key, group);
  }
  const used = new Set<string>();
  const targets = new Set<string>();
  const locations = new Map<string, string>();
  const plan = data.items.map((row) => {
    if (restore && (!valid(row.relative) || !valid(row.digest))) throw Error("missing-proof");
    const candidates = index.get(restore ? row.relative! : row.scope + row.key) ?? [];
    const local = candidates.filter((x) => folders.get(x.source)?.scope === row.scope);
    const matches = local.length ? local : candidates;
    const item = matches[0];
    if (!item || matches.length !== 1 || used.has(item.source + item.key))
      throw Error("missing-or-ambiguous");
    used.add(item.source + item.key);
    const { root, scope } = folders.get(item.source)!;
    if (locations.has(row.scope) && locations.get(row.scope) !== scope) throw Error("split-folder");
    locations.set(row.scope, scope);
    targets.add(root);
    return { item, scope, row };
  });
  if (targets.size !== locations.size) throw Error("merged-folders");

  const verified: RecordKey[] = [];
  progress(0, plan.length);
  for (const { item, scope, row } of plan) {
    const { digest, size } = await read(item);
    if (!valid(digest) || size !== item.size || (restore && row.digest !== digest))
      throw Error("file-changed");
    verified.push({ scope, key: item.key, relative: fingerprint(item.path), digest });
    progress(verified.length, plan.length);
  }
  for (const [i, proof] of verified.entries()) Object.assign(data.items[i]!, proof);
  return [...targets];
}
