import type { Asset } from "./library";

const ruleScenes: Record<string, string> = {
  night: "夜晚 夜景 暗光 low light night",
  sky: "天空 蓝天 blue skies",
  green: "绿色 绿植 植物 greenery",
  warm: "暖色 warm tones",
  other: "其他 other",
};

const tones: Record<string, string> = {
  night: "暗光 low light",
  sky: "蓝色调 blue tones",
  green: "绿色调 green tones",
  warm: "暖色 warm tones",
};
const formatters = new Map<string, Intl.DateTimeFormat>();
export function dayKey(at: number, zone: string) {
  if (!formatters.has(zone))
    formatters.set(
      zone,
      new Intl.DateTimeFormat("sv-SE", {
        year: "numeric",
        month: "2-digit",
        day: "2-digit",
        timeZone: zone,
      }),
    );
  return formatters.get(zone)!.format(at);
}

export function matches(
  item: Asset,
  query: string,
  zone = "UTC",
  scope: "rule" | "browse" = "rule",
) {
  if (!query.trim()) return true;
  const info = item.detail;
  const people = item.people.flatMap((person) => [person.name, person.alias]).join(" ");
  const fields: Record<string, string | undefined | null> = {
    camera: info?.camera,
    lens: info?.lens,
    tag: item.tags?.join(" "),
    person: people,
    place: [item.place, item.placeName].join(" "),
    scene:
      scope === "rule"
        ? ruleScenes[item.scene ?? ""]
        : [tones[item.scene ?? ""], ...(item.scenes ?? []).flatMap((x) => [x.zh, x.en])].join(" "),
    ocr: info?.ocr,
    folder: item.path?.slice(0, Math.max(0, item.path.lastIndexOf("/"))),
  };
  const text = [
    ...Object.values(fields),
    item.path,
    scope === "rule" ? item.scene : null,
    info?.caption,
  ]
    .join(" ")
    .toLowerCase();
  return (query.toLowerCase().match(/-?(?:\w+:)?"[^"]+"|\S+/g) ?? []).every((term) => {
    const exclude = term.startsWith("-") && term.length > 1;
    const value = (exclude ? term.slice(1) : term).replaceAll('"', "");
    let ok = false;
    const i = value.indexOf(":");
    const field = value.slice(0, i),
      valuePart = value.slice(i + 1);
    if (value === "★") ok = !!item.favorite;
    else if (i > 0 && Object.hasOwn(fields, field))
      ok = !!fields[field]?.toLowerCase().includes(valuePart);
    else if (field === "rating" && i > 0)
      ok = /^[0-5]$/.test(valuePart) && (info?.rating ?? 0) >= Number(valuePart);
    else if (i > 0 && (field === "from" || field === "to")) {
      const day = dayKey(item.taken ?? item.modified, zone);
      ok =
        /^\d{4}-\d{2}-\d{2}$/.test(valuePart) &&
        (field === "from" ? day >= valuePart : day <= valuePart);
    } else if (i > 0 && field === "type")
      ok = (/\.(mp4|m4v|mov|webm|mkv|avi)$/i.test(item.path) ? "video" : "photo") === valuePart;
    else if (value === "!failed") ok = !!info?.failure;
    else ok = text.includes(value);
    return exclude ? !ok : ok;
  });
}

export function difference(a: string, b: string) {
  if (!/^[a-f0-9]{22}$/.test(a) || !/^[a-f0-9]{22}$/.test(b)) return Infinity;
  let score = 0;
  for (let i = 0; i < 16; i++) {
    let xor = parseInt(a[i]!, 16) ^ parseInt(b[i]!, 16);
    while (xor) {
      score++;
      xor &= xor - 1;
    }
  }
  for (let i = 16; i < 22; i += 2)
    score += Math.abs(parseInt(a.slice(i, i + 2), 16) - parseInt(b.slice(i, i + 2), 16)) / 16;
  return score;
}

export function representative(group: Asset[]) {
  return group.reduce((first, item) => {
    const rank = (x: Asset) => x.detail?.picked ?? (x.favorite ? 1 : 0);
    return rank(item) > rank(first) ? item : first;
  });
}

// Compare a bounded number of neighbors in capture order, so long bursts stay linear.
export function stacks(items: Asset[]) {
  const recent: Asset[] = [];
  const exact = new Map<string, Asset>();
  const groups = new Map<Asset, Asset[]>();
  for (const asset of items) {
    const hash = asset.detail?.visual;
    const first =
      hash &&
      (exact.get(hash) ??
        recent.find(
          (other) =>
            Math.abs((other.taken ?? other.modified) - (asset.taken ?? asset.modified)) < 30000 &&
            difference(hash, other.detail!.visual!) <= 9,
        ));
    if (first) {
      groups.get(first)!.push(asset);
      exact.set(hash!, first);
    } else {
      groups.set(asset, [asset]);
      if (hash) {
        exact.set(hash, asset);
        recent.unshift(asset);
        if (recent.length > 12) recent.pop();
      }
    }
  }
  return [...groups.values()].filter((g) => g.length > 1);
}
