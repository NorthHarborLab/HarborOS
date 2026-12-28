import { matches, stacks, representative } from "./discover";
import type { Album, Asset } from "./library";

export type Kind =
  | "manual"
  | "person"
  | "scene"
  | "tone"
  | "place"
  | "folder"
  | "favorite"
  | "tag"
  | "similar";
export interface Group extends Album {
  kind: Kind;
  items: Asset[];
  image?: Asset;
  crop?: [number, number, number, number];
  parent?: string;
}

export function groupsOf(
  items: Asset[],
  albums: Album[],
  t: (zh: string, en: string) => string,
  zone = "UTC",
) {
  const groups = new Map<string, Group>();
  const covers = new Map<string, number>();
  const scenes: Record<string, string> = {
    night: t("暗光", "Low light"),
    green: t("绿色调", "Green tones"),
    sky: t("蓝色调", "Blue tones"),
    warm: t("暖色", "Warm tones"),
    other: t("其他", "Other"),
  };
  function group(kind: Kind, id: string, name: string) {
    const key = kind + id;
    let entry = groups.get(key);
    if (!entry) {
      entry = { id, kind, name, items: [] };
      groups.set(key, entry);
    }
    return entry;
  }
  const rules = albums.filter((a) => a.rule);
  for (const album of albums) Object.assign(group("manual", album.id, album.name), album);
  let unnamed = 0;
  for (const asset of items) {
    if (asset.path && asset.source) {
      const folder = asset.path.slice(0, Math.max(0, asset.path.lastIndexOf("/")));
      const parts = folder.split("/");
      let parent: string | undefined;
      let path = "";
      for (const part of parts) {
        path = path ? path + "/" + part : part;
        const entry = group("folder", asset.source + "/" + path, part || t("根目录", "Root"));
        entry.parent = parent;
        entry.items.push(asset);
        parent = entry.id;
      }
    }
    if (asset.favorite) group("favorite", "favorites", t("收藏", "Favorites")).items.push(asset);
    for (const tag of asset.tags ?? []) group("tag", tag, tag).items.push(asset);
    for (const album of rules) {
      if (matches(asset, album.rule!, zone)) groups.get("manual" + album.id)?.items.push(asset);
    }
    for (const id of asset.albums) groups.get("manual" + id)?.items.push(asset);
    for (const id of asset.covers ?? []) {
      const book = groups.get("manual" + id);
      if (book && asset.albums.includes(id)) book.image = asset;
    }
    for (const person of asset.people) {
      if (
        person.hidden ||
        person.ignored ||
        person.suggestion ||
        (person.publication && person.publication !== "person")
      )
        continue;
      const name =
        person.name ??
        groups.get("person" + person.id)?.name ??
        t("未命名人物 ", "Person ") + ++unnamed;
      const entry = group("person", person.id, name);
      if (entry.items.at(-1) !== asset) entry.items.push(asset);
      const rank = person.cover ? 101 : (person.quality ?? 0);
      if (rank > (covers.get(person.id) ?? -1)) {
        covers.set(person.id, rank);
        entry.image = asset;
        entry.crop = person.crop;
      }
    }
    for (const scene of asset.scenes ?? [])
      group("scene", scene.key, t(scene.zh, scene.en)).items.push(asset);
    if (asset.scene && asset.scene !== "other" && scenes[asset.scene])
      group("tone", asset.scene, scenes[asset.scene]!).items.push(asset);
    if (asset.place) group("place", asset.place, asset.placeName || asset.place).items.push(asset);
  }
  for (const batch of stacks(items)) {
    const first = batch[0]!;
    const g = group(
      "similar",
      first.source + first.key,
      t("相似照片", "Similar photos") + " " + (first.path.split("/").pop() ?? ""),
    );
    g.items = batch;
    g.image = representative(batch);
  }
  for (const g of groups.values()) {
    if (g.order === "oldest") g.items.reverse();
    if (g.order === "name") g.items.sort((a, b) => a.path.localeCompare(b.path));
    if (g.order === "rating")
      g.items.sort((a, b) => (b.detail?.rating ?? 0) - (a.detail?.rating ?? 0));
    g.image ??= g.items[0];
  }
  return [...groups.values()];
}
