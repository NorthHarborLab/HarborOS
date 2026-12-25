import type {
  VxeGridInstance,
  VxeGridListeners,
  VxeGridProps as NativeVxeGridProps,
  VxeGridSlots,
} from "vxe-table";
import type { VNode } from "vue";
import type { ActiveFilterItem } from "./activeFilters";

export interface VxeGridQueryResult<Row> {
  page: { total: number };
  result: Row[];
  exportRows?: () => Promise<Row[]>;
}

export type VxeTableGridOptions<Row extends object> = NativeVxeGridProps<Row>;

export interface DesktopGridFilterAction {
  active?: boolean | (() => boolean);
  label?: string;
  onClick: () => Promise<void> | void;
}

export interface DesktopGridToolbarFeatures {
  export?: boolean;
  filter?: false | DesktopGridFilterAction;
  refresh?: boolean | (() => Promise<void> | void);
  settings?: boolean;
  views?: boolean;
}

export interface DesktopGridViewAdapter {
  apply(value: unknown): Promise<void> | void;
  capture(): unknown;
}

export interface VxeGridProps<Row extends object> {
  permissionResource?: string | (() => string);
  permissionAction?: string;
  permissionFieldAliases?: Readonly<Record<string, string>>;
  class?: string;
  gridClass?: string;
  gridEvents?: VxeGridListeners<Row>;
  gridOptions: VxeTableGridOptions<Row>;
  persistenceKey?: string;
  tableFeatures?: DesktopGridToolbarFeatures;
  tableTitle?: string;
  activeFilters?: () => readonly ActiveFilterItem[];
  onFiltersChange?: () => Promise<void> | void;
  viewAdapter?: DesktopGridViewAdapter;
  /** Resource dependencies. Defaults to permissionResource; never automatically refreshes. */
  dataResources?: readonly string[];
  dataRefreshBlocked?: () => boolean;
}

export type DesktopVxeGridSlots<Row extends object> = VxeGridSlots<Row> & {
  "table-title"?: () => VNode[];
  "toolbar-actions"?: () => VNode[];
  "toolbar-tools"?: () => VNode[];
};

export interface VxeGridApi<Row extends object> {
  readonly grid: VxeGridInstance<Row> | undefined;
  readonly isMounted: boolean;
  /** Refresh the current page; silent polling keeps the rendered table visible. */
  query(params?: Record<string, unknown>, options?: { silent?: boolean }): Promise<void>;
  reload(params?: Record<string, unknown>): Promise<void>;
  setGridOptions(options: Partial<VxeTableGridOptions<Row>>): void;
}
