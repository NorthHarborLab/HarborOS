import type { DesktopHostRepositoryPackageItem } from "@mistyberry/desktop-sdk";
import catalogUrl from "./debian.json.gz?url";

export interface PackageText {
  name: string;
  nameZh: string;
  summary: string;
  summaryZh: string;
  source: string;
}

export type PackageCatalog = ReadonlyMap<string, PackageText>;

export async function readCatalog(bytes: ArrayBuffer): Promise<PackageCatalog> {
  // Vite serves .gz with Content-Encoding; packaged assets can arrive still compressed.
  const header = new Uint8Array(bytes, 0, 2);
  const response =
    header[0] === 0x1f && header[1] === 0x8b
      ? new Response(new Blob([bytes]).stream().pipeThrough(new DecompressionStream("gzip")))
      : new Response(bytes);
  const rows: string[][] = await response.json();
  const entries = new Map<string, PackageText>();
  for (const row of rows) {
    if (
      !Array.isArray(row) ||
      row.length !== 6 ||
      !row.every((value) => typeof value === "string")
    ) {
      throw new Error("Debian 软件包词典记录无效");
    }
    const [key, name, nameZh, summary, summaryZh, source] = row;
    if (
      !key ||
      !/^[a-z0-9][a-z0-9+.-]*$/.test(key) ||
      !name ||
      !nameZh ||
      !summary ||
      summaryZh === undefined ||
      !source
    ) {
      throw new Error("Debian 软件包词典格式错误");
    }
    entries.set(key, { name, nameZh, summary, summaryZh, source });
  }
  return entries;
}

export async function loadCatalog(): Promise<PackageCatalog> {
  const response = await fetch(catalogUrl);
  if (!response.ok || !response.body) throw new Error("无法读取 Debian 软件包词典");
  return readCatalog(await response.arrayBuffer());
}

// apt-cache search accepts POSIX regular expressions. Only expand validated dictionary
// keys, and keep the resulting query within the Host endpoint's 128-character limit.
export function repositoryQuery(query: string, catalog: PackageCatalog) {
  const needle = query.toLowerCase();
  if (catalog.has(needle) && /[+.]/.test(needle)) {
    const literal = needle.replace(/[+.]/g, "\\$&");
    if (literal.length <= 128) return { query: literal, limited: false };
  }
  if (!/\p{Script=Han}/u.test(query) || !catalog.size) return { query, limited: false };
  const matches: { key: string; score: number }[] = [];
  for (const [key, entry] of catalog) {
    const title = entry.nameZh.toLowerCase();
    const score =
      title === needle
        ? 0
        : title.includes(needle)
          ? 1
          : entry.summaryZh.toLowerCase().includes(needle)
            ? 2
            : -1;
    if (score >= 0)
      matches.push({
        key,
        score: score * 3 + (entry.source === "reviewed" ? 0 : entry.source === "machine" ? 2 : 1),
      });
  }
  matches.sort((a, b) => a.score - b.score || a.key.length - b.key.length);
  const names: string[] = [];
  let length = 4;
  for (const match of matches) {
    const escaped = match.key.replace(/[+.]/g, "\\$&");
    length += escaped.length + (names.length ? 1 : 0);
    if (length > 128) break;
    names.push(escaped);
  }
  return {
    query: names.length ? `^(${names.join("|")})$` : query,
    limited: names.length < matches.length,
  };
}

export function orderRepositoryItems(items: DesktopHostRepositoryPackageItem[], query: string) {
  const needle = query.toLowerCase();
  const rank = (name: string) => (name === needle ? 0 : name.startsWith(needle) ? 1 : 2);
  return [...items].sort((a, b) => rank(a.name) - rank(b.name));
}
