import { t } from "../locale";
import type { VxeTableGridOptions } from "@harbor/desktop-sdk/ui/grid";
import { columnFieldKey } from "../helpers/exportAndGrid";
import type {
  DesktopDbColumnInfo,
  DesktopDbIndexInfo,
  DesktopDbResultColumn,
  GridFlatRow,
} from "./types";

export type GridColumns<Row extends object> = NonNullable<VxeTableGridOptions<Row>["columns"]>;

export function buildDynamicResultColumns(
  columns: readonly DesktopDbResultColumn[],
  sortable: boolean,
): GridColumns<GridFlatRow> {
  if (columns.length === 0) {
    return [
      {
        field: "__rowKey",
        title: t("状态"),
        minWidth: 160,
      },
    ];
  }
  return [
    {
      type: "seq",
      title: t("序号"),
      width: 64,
      fixed: "left",
    },
    ...columns.map((col, idx) => {
      const field = columnFieldKey(idx);
      const title = col.dataType ? `${col.name} (${col.dataType})` : col.name;
      return {
        field,
        title,
        minWidth: Math.min(280, Math.max(128, col.name.length * 10 + 48)),
        sortable,
        slots: { default: "cell" },
      };
    }),
  ];
}

export function buildTableStructureColumns(): GridColumns<DesktopDbColumnInfo> {
  return [
    {
      field: "name",
      title: t("列名"),
      minWidth: 180,
      slots: { default: "name" },
    },
    {
      field: "dataType",
      title: t("数据类型"),
      minWidth: 150,
      slots: { default: "dataType" },
    },
    {
      field: "isPrimaryKey",
      title: t("主键"),
      width: 96,
      slots: { default: "pk" },
    },
    {
      field: "nullable",
      title: t("允许 NULL"),
      width: 112,
      slots: { default: "nullable" },
    },
    {
      field: "defaultValue",
      title: t("默认值"),
      minWidth: 180,
      slots: { default: "defaultValue" },
    },
    {
      field: "actions",
      title: t("操作"),
      width: 176,
      align: "right",
      fixed: "right",
      slots: { default: "actions" },
    },
  ];
}

export interface TableIndexRow extends DesktopDbIndexInfo {
  columnsText: string;
}

export function buildTableIndexColumns(): GridColumns<TableIndexRow> {
  return [
    {
      field: "name",
      title: t("索引名称"),
      minWidth: 220,
      slots: { default: "name" },
    },
    {
      field: "unique",
      title: t("唯一约束"),
      width: 116,
      slots: { default: "unique" },
    },
    {
      field: "columnsText",
      title: t("包含列"),
      minWidth: 260,
      slots: { default: "columnsText" },
    },
  ];
}
