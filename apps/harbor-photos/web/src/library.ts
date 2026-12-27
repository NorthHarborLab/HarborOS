import { defineStore } from "pinia";
import { createDesktopClient } from "@harbor/desktop-sdk";
import { load, mediaAccess, originalLimit, type Source } from "./sources";

export interface Album {
  id: string;
  name: string;
}
export interface Asset {
  source: string;
  key: string;
  path: string;
  modified: number;
  size: number;
  albums: string[];
  people: { id: string; name: string | null; crop: [number, number, number, number] }[];
  scene: string | null;
  place: string | null;
  scanned: boolean;
  taken: number | null;
}
interface Info {
  name: string;
  size: number;
  type: string;
}
export interface Share {
  id: string;
  sent: boolean;
  sender: string;
  recipient: string;
  created: number;
  info?: Info;
}
export type Media = Asset | Share;
export const client = createDesktopClient();
export const label = (item: Media) => ("key" in item ? item.path : (item.info?.name ?? ""));
export const video = (item: Media) => /\.(mp4|m4v|mov|webm)$/i.test(label(item));
export const identity = (item: Media) => ("key" in item ? item.source + item.key : item.id);
export const reference = ({ source, key }: Asset) => ({ source, key });

export async function request(
  path: string,
  method: "GET" | "POST" | "DELETE" = "GET",
  body?: unknown,
  query?: Record<string, string>,
) {
  const res = await client.appBackend.request({ path, method, body, query });
  if (res.status < 200 || res.status >= 300) throw new Error("request_failed");
  return res.bodyText;
}
export const useLibrary = defineStore("library", {
  state: () => ({
    en: false,
    zone: "UTC",
    sources: [] as Source[],
    items: [] as Asset[],
    albums: [] as Album[],
    shares: [] as Share[],
    skipped: 0,
  }),
  actions: {
    t(zh: string, en: string) {
      return this.en ? en : zh;
    },
    access(item: Media) {
      if ("source" in item)
        return mediaAccess(
          this.sources.find((s) => s.id === item.source),
          item.path,
          item.size,
        );
      return item.info ? "shared" : "missing";
    },
    async refresh(force: boolean, sharing: boolean) {
      const sources = await load(client.appBackend);
      if (
        force ||
        this.sources.length !== sources.length ||
        sources.some(
          (s, i) =>
            s.id !== this.sources[i]?.id ||
            s.preview !== this.sources[i]?.preview ||
            s.media !== this.sources[i]?.media ||
            s.completed !== this.sources[i]?.completed ||
            s.failures !== this.sources[i]?.failures,
        )
      ) {
        const gallery = JSON.parse(await request("/gallery")) as {
          items: Asset[];
          albums: Album[];
          skipped: number;
        };
        this.sources = sources;
        this.items = gallery.items.sort(
          (a, b) => (b.taken ?? b.modified) - (a.taken ?? a.modified),
        );
        this.albums = gallery.albums;
        this.skipped = gallery.skipped;
      }
      if (sharing) this.shares = JSON.parse(await request("/shares")) as Share[];
    },
    async blob(item: Media, signal: AbortSignal) {
      const access = this.access(item);
      if (access === "missing" || access === "restricted" || access === "oversize")
        throw new Error(access);
      if ("source" in item && access === "preview") {
        const data = await request("/sources/" + item.source + "/preview", "GET", undefined, {
          path: item.path,
        });
        return new Blob([decode(data)], {
          type: /\.png$/i.test(item.path)
            ? "image/png"
            : /\.webp$/i.test(item.path)
              ? "image/webp"
              : "image/jpeg",
        });
      }
      const base =
        "key" in item ? "/media/" + item.source + "/" + item.key + "/" : "/shares/" + item.id + "/";
      const info = "info" in item ? item.info : (JSON.parse(await request(base + "info")) as Info);
      if (!info || info.size > originalLimit || info.size <= 0) throw new Error("unavailable");
      const parts: BlobPart[] = [];
      for (let i = 0; i < Math.ceil(info.size / 1048576); i++) {
        signal.throwIfAborted();
        parts.push(decode(await request(base + i)));
      }
      const blob = new Blob(parts, { type: info.type });
      if (blob.size !== info.size) throw new Error("incomplete");
      return blob;
    },
  },
});
function decode(data: string) {
  const raw = atob(data);
  const bytes = new Uint8Array(raw.length);
  for (let i = 0; i < bytes.length; i++) bytes[i] = raw.charCodeAt(i);
  return bytes;
}
