import type { DesktopResourceQuerySchema } from "@mistyberry/desktop-sdk";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
export interface SampleRow {
  id: number;
  name: string;
  category: string;
}
export const sampleRows: SampleRow[] = Array.from({ length: 24 }, (_, index) => ({
  id: index + 1,
  name: `示例项目 ${String(index + 1).padStart(2, "0")}`,
  category: index % 2 ? "存储" : "窗口",
}));
export const columns: NonNullable<VxeTableGridOptions<SampleRow>["columns"]> = [
  { field: "id", title: "编号", width: 100, sortable: true },
  { field: "name", title: "名称", minWidth: 180, sortable: true },
  { field: "category", title: "分类", minWidth: 120 },
  { title: "操作", width: 110, slots: { default: "actions" } },
];
export const sampleSchema: DesktopResourceQuerySchema = {
  resource: "laboratory.sample",
  action: "read",
  fields: [
    { name: "id", label: "编号", valueType: "integer", operators: ["eq"], sortable: true },
    { name: "name", label: "名称", valueType: "text", operators: ["contains"], sortable: true },
    { name: "category", label: "分类", valueType: "text", operators: ["eq"], sortable: false },
  ],
  view: {
    filters: [
      { field: "name", label: "名称", control: "text", operator: "contains" },
      {
        field: "category",
        label: "分类",
        control: "select",
        operator: "eq",
        options: [
          { label: "存储", value: "存储" },
          { label: "窗口", value: "窗口" },
        ],
      },
    ],
    sortableFields: ["id", "name"],
    defaultSort: [{ field: "id", direction: "asc" }],
  },
};
