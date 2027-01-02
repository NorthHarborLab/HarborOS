import type { FaceMark } from "./faces-data";
import type { Policy, ShareOptions } from "./sharing";
import { markRaw } from "vue";
import { defineStore } from "pinia";
import { createDesktopClient, useAppFeedback } from "@mistyberry/desktop-sdk";
import { load, mediaAccess, originalLimit, type Source } from "./sources";
import { initialSettings } from "./index-settings";
import { emptyFilter, type DisplayFilter } from "./display-filter";
export { syncPhotoLocale, uiMessages } from "./messages";

export interface Album {
  id: string;
  name: string;
  rule?: string | null;
  order?: "newest" | "oldest" | "name" | "rating";
}
export interface Asset {
  source: string;
  key: string;
  path: string;
  modified: number;
  size: number;
  pixels?: number | null;
  albums: string[];
  covers?: string[];
  detail?: {
    rating: number;
    picked?: number | null;
    caption?: string | null;
    corrected?: number | null;
    offset?: number | null;
    exif?: number | null;
    camera?: string | null;
    lens?: string | null;
    zone?: string | null;
    visual?: string | null;
    ocr?: string | null;
    failure?: string | null;
  };
  favorite?: boolean;
  tags?: string[];
  people: FaceMark[];
  scene: string | null;
  scenes?: Array<{ key: string; group: string; zh: string; en: string; manual: boolean }> | null;
  sceneEdited?: boolean;
  place: string | null;
  placeName?: string | null;
  example?: boolean;
  semantic?: boolean;
  category?: number | null;
  scanned: boolean;
  taken: number | null;
}
interface Info {
  name: string;
  size: number;
  type: string;
}
export interface Share extends Partial<ShareOptions> {
  id: string;
  sent: boolean;
  album?: string;
  policy?: string;
  sender: string;
  recipient: string;
  created: number;
  info?: Info;
}
export type Media = Asset | Share;
export const client = createDesktopClient();
export const feedback = useAppFeedback(client);
export const label = (item: Media) => ("key" in item ? item.path : (item.info?.name ?? ""));
export const video = (item: Media) =>
  !("id" in item && item.download === false) && /\.(mp4|m4v|mov|webm|mkv|avi)$/i.test(label(item));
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
    sharePage: 0,
    moreShares: false,
    sent: false,
    skipped: 0,
    displayFilter: emptyFilter(),
    next: null as string | null,
    loading: false,
    revision: 0,
    policies: [] as Policy[],
    settings: { ...initialSettings },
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
    async more() {
      if (!this.next || this.loading) return;
      const revision = this.revision;
      this.loading = true;
      try {
        const data = JSON.parse(await request("/gallery", "GET", undefined, { cursor: this.next }));
        if (revision !== this.revision) return;
        const seen = new Set(this.items.map(identity));
        this.items.push(
          ...data.items.filter((x: Asset) => !seen.has(identity(x))).map((x: Asset) => markRaw(x)),
        );
        this.next = data.next;
        this.skipped += data.skipped;
      } finally {
        this.loading = false;
      }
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
            s.largeVideo !== this.sources[i]?.largeVideo ||
            s.derive !== this.sources[i]?.derive ||
            s.completed !== this.sources[i]?.completed ||
            s.failures !== this.sources[i]?.failures,
        )
      ) {
        const revision = ++this.revision;
        const limit = sharing ? 0 : this.items.length;
        const priorFilter = this.displayFilter;
        const gallery = JSON.parse(await request("/gallery")) as {
          next: string | null;
          items: Asset[];
          albums: Album[];
          skipped: number;
          displayFilter: DisplayFilter;
        };
        while (gallery.next && gallery.items.length < limit) {
          const extra = JSON.parse(
            await request("/gallery", "GET", undefined, { cursor: gallery.next }),
          );
          if (revision !== this.revision) return;
          gallery.items.push(...extra.items);
          gallery.next = extra.next;
          gallery.skipped += extra.skipped;
        }
        if (revision !== this.revision) return;
        if (priorFilter === this.displayFilter)
          this.displayFilter = gallery.displayFilter ?? emptyFilter();
        this.next = gallery.next;
        this.sources = sources;
        this.items = [...new Map(gallery.items.map((x) => [identity(x), markRaw(x)])).values()];
        this.albums = gallery.albums;
        this.skipped = gallery.skipped;
      }
      if (sharing) {
        const side = this.sent ? "sent" : "received";
        const page = String(this.sharePage);
        const shared = JSON.parse(await request("/shares", "GET", undefined, { side, page }));
        this.shares = shared.items;
        this.moreShares = shared.more;
        this.policies = JSON.parse(await request("/collections"));
      }
    },
    async preview(item: Media, hd: boolean, signal: AbortSignal) {
      const key = "source" in item ? item.source + "/" + item.key : "shared/" + item.id;
      const path =
        this.access(item) === "preview"
          ? "/small/" + key
          : "/render/" + key + (hd ? "/hd" : "/thumb");
      const ticket = await client.appBackend.createStreamTicket({ path });
      if (!ticket.directUrl) throw new Error("ticket");
      const response = await fetch(ticket.directUrl, {
        signal,
        credentials: "omit",
        cache: "no-store",
      });
      if (!response.ok) throw new Error("render");
      return response.blob();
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
