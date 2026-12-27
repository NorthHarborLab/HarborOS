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

// 版本化测试夹具只需本仓库的契约, 可在独立检出环境执行
const seeds: SeedGroup[] = [
  { key: "enum.audit-export-status", name: "导出状态", items: [{ value: "published", label: "已发布", color: "success", description: null, sort: 1 }] },
  { key: "enum.security-phase", name: "认证阶段", items: [{ value: "pre-auth", label: "认证前", color: "info", description: null, sort: 1 }] },
  { key: "enum.customer-business-value", name: "发放状态", items: [{ value: "released", label: "已发放", color: "success", description: null, sort: 1 }] },
  { key: "enum.storage-entry-status", name: "存储状态", items: [{ value: "ready", label: "已就绪", color: "success", description: null, sort: 1 }] },
  { key: "enum.default-state", name: "默认状态", items: [{ value: "false", label: "非默认", color: "neutral", description: null, sort: 1 }] },
  { key: "enum.configuration-value-type", name: "配置类型", items: [{ value: "decimal", label: "小数", color: "info", description: null, sort: 1 }] },
];
const dictionaries = new Map<string, DesktopEnumDictionary>();
const colors: readonly DesktopEnumDictionaryEntry["color"][] = [
  "danger",
  "info",
  "neutral",
  "primary",
  "success",
  "warning",
];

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
