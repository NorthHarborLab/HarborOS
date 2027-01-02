import { t } from "../locale";
import type { VxeTableGridOptions } from "@mistyberry/desktop-sdk/ui/grid";
import { columnFieldKey } from "../helpers/exportAndGrid";
import type {
  DesktopDbColumnInfo,
  DesktopDbIndexInfo,
  DesktopDbResultColumn,
  GridFlatRow,
} from "./types";

export type GridColumns<Row extends object> = NonNullable<VxeTableGridOptions<Row>["columns"]>;

export interface BuildDynamicResultColumnsOptions {
  /**
   * Custom header slot name (defaults to `"colHeader"` so `ResultGrid` renders
   * 100% verbatim backend column case `col.name` + dataType badge without CSS text-transform).
   */
  headerSlot?: string | false;
}

export function buildDynamicResultColumns(
  columns: readonly DesktopDbResultColumn[],
  sortable: boolean,
  options?: BuildDynamicResultColumnsOptions,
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
  const headerSlot = options?.headerSlot === undefined ? "colHeader" : options.headerSlot;
  return [
    {
      type: "seq",
      title: t("序号"),
      width: 64,
      fixed: "left",
    },
    ...columns.map((col, idx) => {
      const field = columnFieldKey(idx);
      const dataTypeLen = col.dataType ? col.dataType.length * 7 + 16 : 0;
      return {
        field,
        // Preserve 100% exact original case of backend column name (zero case folding).
        title: col.name,
        params: {
          rawColumnName: col.name,
          dataType: col.dataType ?? null,
        },
        minWidth: Math.min(320, Math.max(132, col.name.length * 9 + dataTypeLen + 42)),
        sortable,
        slots: headerSlot ? { header: headerSlot, default: "cell" } : { default: "cell" },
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
