export const archiveLimit = 48 * 1024 * 1024;
const registry = "https://open-vsx.org/api/";
export interface Listing {
  namespace: string;
  name: string;
  version: string;
  displayName?: string;
  description?: string;
  files: { download: string };
}
export async function search(query: string, signal: AbortSignal): Promise<Listing[]> {
  const url = new URL("-/search", registry);
  url.searchParams.set("query", query);
  url.searchParams.set("size", "25");
  const result = await fetch(url, { signal, credentials: "omit", referrerPolicy: "no-referrer" });
  if (!result.ok) throw Error("Open VSX 查询失败 (" + result.status + ")");
  const data: { extensions: Listing[] } = await result.json();
  return data.extensions.filter((x) => x.files?.download && x.name && x.namespace);
}
export async function download(item: Listing, signal: AbortSignal) {
  const url = new URL(item.files.download);
  if (!url.href.startsWith(registry) || !url.pathname.endsWith(".vsix"))
    throw Error("无效的 Open VSX 包地址");
  const result = await fetch(url, { signal, credentials: "omit", referrerPolicy: "no-referrer" });
  if (!result.ok || !result.body) throw Error("无法下载扩展 (" + result.status + ")");
  const reader = result.body.getReader();
  const chunks: Uint8Array<ArrayBuffer>[] = [];
  let total = 0;
  while (true) {
    const { done, value } = await reader.read();
    if (done) break;
    total += value.length;
    if (total > archiveLimit) {
      await reader.cancel();
      throw Error("扩展包超过 48 MiB");
    }
    chunks.push(new Uint8Array(value));
  }
  return new Uint8Array(await new Blob(chunks).arrayBuffer());
}
