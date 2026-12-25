export type DesktopResourceFilterScalar = string | number | boolean | null;

export interface DesktopResourceFilter {
  field: string;
  operator: string;
  value: DesktopResourceFilterScalar | DesktopResourceFilterScalar[];
}

export interface DesktopResourceSort {
  field: string;
  direction: "asc" | "desc";
}

export interface DesktopResourceQuery {
  filters: DesktopResourceFilter[];
  sort: DesktopResourceSort[];
}

export type DesktopResourceQueryValueType =
  | "text"
  | "integer"
  | "decimal"
  | "boolean"
  | "datetime"
  | "guid";

export interface DesktopResourceQueryOption {
  label: string;
  value: string;
}

export interface DesktopResourceQueryOptionSource {
  kind: "enum" | "database" | "dictionary" | "custom";
  key: string;
  valueField?: string;
  labelField?: string;
}

export interface DesktopResourceQueryOptionProvider {
  kind: "database" | "dictionary";
  key: string;
  label: string;
  valueFields: { name: string; label: string; valueType: DesktopResourceQueryValueType }[];
  labelFields: { name: string; label: string }[];
}

export interface DesktopResourceQueryField {
  name: string;
  label: string;
  valueType: DesktopResourceQueryValueType;
  operators: string[];
  sortable: boolean;
  options?: DesktopResourceQueryOption[];
}

export type DesktopResourceFilterControl =
  | "text"
  | "number"
  | "select"
  | "boolean"
  | "date"
  | "date-range";

export interface DesktopResourceFilterView {
  field: string;
  label: string;
  control: DesktopResourceFilterControl;
  operator: string;
  placeholder?: string;
  options?: DesktopResourceQueryOption[];
  optionSource?: DesktopResourceQueryOptionSource;
}

export interface DesktopResourceQueryView {
  filters: DesktopResourceFilterView[];
  sortableFields: string[];
  defaultSort: DesktopResourceSort[];
}

export interface DesktopResourceQuerySchema {
  resource: string;
  action: string;
  fields: DesktopResourceQueryField[];
  view: DesktopResourceQueryView;
  resourceFields?: string[];
  visibleFields?: string[];
}

export interface DesktopResourceQueryDefinition {
  action: string;
  fields: DesktopResourceQueryField[];
}
