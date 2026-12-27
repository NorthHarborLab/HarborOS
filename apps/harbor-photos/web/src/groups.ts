import type { Album, Asset } from "./library";

export type Kind = "manual" | "person" | "scene" | "place";
export interface Group extends Album {
  kind: Kind;
  items: Asset[];
}

export function groupsOf(items: Asset[], albums: Album[], t: (zh: string, en: string) => string) {
  const groups = new Map<string, Group>();
  const scenes: Record<string, string> = {
    night: t("暗光", "Low light"),
    green: t("绿植", "Greenery"),
    sky: t("蓝天", "Blue skies"),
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
  for (const album of albums) group("manual", album.id, album.name);
  let unnamed = 0;
  for (const asset of items) {
    for (const id of asset.albums) groups.get("manual" + id)?.items.push(asset);
    for (const person of asset.people) {
      const name =
        person.name ??
        groups.get("person" + person.id)?.name ??
        t("未命名人物 ", "Person ") + ++unnamed;
      group("person", person.id, name).items.push(asset);
    }
    if (asset.scene)
      group("scene", asset.scene, scenes[asset.scene] ?? asset.scene).items.push(asset);
    if (asset.place) group("place", asset.place, asset.place).items.push(asset);
  }
  return [...groups.values()];
}
