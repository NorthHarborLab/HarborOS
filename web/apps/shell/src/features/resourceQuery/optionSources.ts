import type {
  DesktopResourceQueryOption,
  DesktopResourceQueryOptionProvider,
  DesktopResourceQueryOptionSource,
  DesktopResourceQuerySchema,
} from "@desktop/contracts";

interface OptionRow {
  id?: string;
  key?: string;
  code?: string;
  name?: string;
  username?: string;
  displayName?: string;
}
export interface OptionPage {
  items: OptionRow[];
  total: number;
}
export type OptionRequest = (path: string) => Promise<OptionPage>;

const databaseProviders: DesktopResourceQueryOptionProvider[] = [
  {
    kind: "database",
    key: "identity.people",
    label: "人员",
    valueFields: [
      { name: "id", label: "人员 ID", valueType: "guid" },
      { name: "username", label: "用户名", valueType: "text" },
    ],
    labelFields: [
      { name: "displayName", label: "姓名" },
      { name: "username", label: "用户名" },
    ],
  },
  {
    kind: "database",
    key: "identity.roles",
    label: "角色",
    valueFields: [
      { name: "id", label: "角色 ID", valueType: "guid" },
      { name: "code", label: "角色代码", valueType: "text" },
    ],
    labelFields: [
      { name: "name", label: "角色名称" },
      { name: "code", label: "角色代码" },
    ],
  },
];
const databasePaths: Record<string, string> = {
  "identity.people": "/api/identity/admin/people",
  "identity.roles": "/api/identity/admin/roles",
};

/** Reads the real total across pages; never treats a fixed first page as complete. */
async function allRows(path: string, request: OptionRequest): Promise<OptionRow[]> {
  const rows: OptionRow[] = [];
  let page = 1;
  while (true) {
    const separator = path.includes("?") ? "&" : "?";
    const result = await request(`${path}${separator}page=${page}&pageSize=100`);
    if (!Array.isArray(result.items) || !Number.isSafeInteger(result.total) || result.total < 0)
      throw new Error("下拉项分页响应无效");
    if (result.total > 5_000) throw new Error("下拉项超过 5000 条，请使用更精确的数据来源");
    rows.push(...result.items);
    if (rows.length >= result.total) return rows;
    if (!result.items.length) throw new Error("下拉项分页提前结束，请刷新后重试");
    page++;
  }
}

export async function optionProviders(): Promise<DesktopResourceQueryOptionProvider[]> {
  return structuredClone(databaseProviders);
}

function scalar(row: OptionRow, field: string): string {
  const value = Reflect.get(row, field);
  if (typeof value !== "string" && typeof value !== "number" && typeof value !== "boolean")
    throw new Error(`下拉项缺少 ${field} 字段或没有明文读取权限`);
  if (typeof value === "number" && !Number.isSafeInteger(value))
    throw new Error("下拉项数值请以字符串保存，避免精度丢失");
  return String(value);
}

async function sourceOptions(
  source: DesktopResourceQueryOptionSource,
  request: OptionRequest,
): Promise<DesktopResourceQueryOption[]> {
  if (source.kind !== "database") throw new Error("数据字典下拉项来源已下线");
  const provider = databaseProviders.find((item) => item.key === source.key);
  if (
    !provider ||
    !provider.valueFields.some((field) => field.name === source.valueField) ||
    !provider.labelFields.some((field) => field.name === source.labelField)
  )
    throw new Error("数据库下拉项来源或字段未登记");
  const path = databasePaths[source.key]!;
  const rows = await allRows(path, request);
  const options = rows.map((row) => ({
    label: scalar(row, source.labelField!),
    value: scalar(row, source.valueField!),
  }));
  const unique = new Map<string, DesktopResourceQueryOption>();
  for (const option of options) {
    if (!option.label.trim() || !option.value.trim()) throw new Error("下拉项文字和值不能为空");
    const existing = unique.get(option.value);
    if (existing && existing.label !== option.label)
      throw new Error("下拉项存在相同值但不同文字，请修正数据来源");
    unique.set(option.value, option);
  }
  return [...unique.values()];
}

export async function resolveQueryOptions(
  schema: DesktopResourceQuerySchema,
  request: OptionRequest,
): Promise<DesktopResourceQuerySchema> {
  const filters = await Promise.all(
    schema.view.filters.map(async (filter) => {
      const source = filter.optionSource;
      if (!source) return filter;
      if (filter.control !== "select") throw new Error("非下拉筛选不能配置选项来源");
      if (source.kind === "custom") {
        if (source.key !== filter.field || !filter.options?.length)
          throw new Error("自定义下拉项配置无效");
        return filter;
      }
      if (source.kind === "enum") {
        const field = schema.fields.find((item) => item.name === filter.field);
        if (source.key !== filter.field || !field?.options?.length)
          throw new Error("服务未声明该字段的枚举选项");
        return { ...filter, options: filter.options ?? field.options };
      }
      return { ...filter, options: await sourceOptions(source, request) };
    }),
  );
  return { ...schema, view: { ...schema.view, filters } };
}
