import { readFileSync } from "node:fs";
import type { DesktopEnumDictionary, DesktopEnumDictionaryEntry } from "@desktop/contracts";

interface SeedGroup {
  key: string;
  name: string;
  items: Array<{
    value: string;
    label: string;
    color: DesktopEnumDictionaryEntry["color"];
    description: string | null;
    sort: number;
  }>;
}

const source = readFileSync(
  new URL("../../../../src/hosts/Harbor.Workbench/enum-dictionaries.json", import.meta.url),
  "utf8",
);
const seeds = JSON.parse(source) as SeedGroup[];
const dictionaries = new Map<string, DesktopEnumDictionary>();
const colors: readonly DesktopEnumDictionaryEntry["color"][] = [
  "danger",
  "info",
  "neutral",
  "primary",
  "success",
  "warning",
];

// Browser fixtures share the module's initial data with the EF initializer
for (const seed of seeds.filter((group) => group.key.startsWith("enum."))) {
  if (dictionaries.has(seed.key)) {
    throw new Error(`重复的枚举分组: ${seed.key}`);
  }
  const items: DesktopEnumDictionaryEntry[] = [];
  for (const item of [...seed.items].sort((left, right) => left.sort - right.sort)) {
    if (!colors.includes(item.color) || items.some((entry) => entry.value === item.value)) {
      throw new Error(`无效或重复的枚举值: ${seed.key}/${item.value}`);
    }
    items.push({
      value: item.value,
      label: item.label,
      color: item.color,
      ...(item.description === null ? {} : { description: item.description }),
    });
  }
  if (!items.length) {
    throw new Error(`枚举种子没有条目: ${seed.key}`);
  }
  dictionaries.set(seed.key, { key: seed.key, name: seed.name, version: "fixture-seed-1", items });
}
if (!dictionaries.size) {
  throw new Error("枚举种子为空");
}

export function enumDictionaryFixture(key: string): DesktopEnumDictionary | undefined {
  return dictionaries.get(key);
}
